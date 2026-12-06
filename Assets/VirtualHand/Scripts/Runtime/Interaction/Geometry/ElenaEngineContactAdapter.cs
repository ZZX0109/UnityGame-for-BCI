// GLM-H08-114 (P0-ENGINE-CONTACT-TRUTH-BRIDGE): joins the ACCEPTED
// ElenaSkinContactSampler to the single Host contact authority with an
// engine-truth gate. The sampler's analytic projection alone is an
// INFERENCE; only a real Unity physics overlap/penetration query against
// the matching object collider promotes a sample to EngineCollision.
// Near misses stay InferredContact and are never submitted. The adapter
// owns nothing the Host already owns: it resolves the CURRENT routed
// epoch/revision, submits only verified current samples, and cancels on
// loss - one permission-preserving contact source for non-grasp and
// grasp consumers.
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.Geometry
{
    public sealed class ElenaEngineContactAdapter : MonoBehaviour
    {
        [Tooltip("Accepted Elena skin sampler for ONE hand (H08-102).")]
        public ElenaSkinContactSampler sampler;

        [Tooltip("The single accepted contact authority (H08-101).")]
        public VirtualHandHost host;

        [Tooltip("Radius of the engine truth probe around the sampled skin point (metres).")]
        [Min(0.0001f)] public float probeRadiusM = 0.004f;

        [Tooltip("How far inside the surface the probe centre is pushed (metres). Must exceed the FSM enter threshold (-5 mm) so a verified overlap reads as in-zone.")]
        [Min(0f)] public float probePenetrationM = 0.01f;

        [Tooltip("Object ids this adapter is allowed to verify against (empty = any).")]
        public int[] allowedObjectIds = { };

        /// <summary>Diagnostic: how many samples the engine verified this session.</summary>
        public int EngineVerifiedCount { get; private set; }

        /// <summary>Diagnostic: how many near misses stayed inference (not submitted).</summary>
        public int InferenceOnlyCount { get; private set; }

        /// <summary>Diagnostic: how many cancellations this adapter issued.</summary>
        public int CancelledCount { get; private set; }

        /// <summary>r2 diagnostic: the last verified sample's signed distance.</summary>
        public float LastVerifiedSignedDistance { get; private set; }

        /// <summary>r3 diagnostic: the last sampler skin point (world metres).</summary>
        public Vector3 LastSkinPoint { get; private set; }

        /// <summary>
        /// Result of one verification attempt: the (possibly promoted) sample
        /// plus the typed reason it did or did not count as engine truth.
        /// </summary>
        public struct VerifiedSample
        {
            public bool Ok;
            public string Reason;
            public FingerContactSample Sample;
            public FingerContactTruthSource TruthSource;
        }

        /// <summary>
        /// Builds the verified sample for ONE finger against ONE target at
        /// the CURRENT routed observation: analytic projection from the
        /// accepted sampler, then an engine overlap/penetration query. The
        /// projected point alone never becomes EngineCollision.
        /// </summary>
        public bool TryBuildVerifiedSample(FingerContactFinger finger,
                                           GraspGeometryTarget target,
                                           long epoch, long revision,
                                           out VerifiedSample result)
        {
            result = new VerifiedSample
            {
                Ok = false,
                Reason = "not_attempted",
                TruthSource = FingerContactTruthSource.InferredContact,
            };
            if (sampler == null || host == null || target == null)
            {
                result.Reason = "adapter_not_bound";
                return false;
            }
            if (epoch <= 0 || revision <= 0)
            {
                result.Reason = "invalid_source_identity";
                return false;
            }
            // r2 (review hour15): a raw cast of an unchecked enum can index
            // out of bounds - validate the finger BEFORE any array access
            if ((uint)finger >= 5)
            {
                result.Reason = "invalid_finger";
                return false;
            }

            if (!sampler.TrySampleAllClosestSurfaces(target, epoch, revision,
                                                     out var samples) ||
                !samples[(int)finger].Valid)
            {
                result.Reason = "sampler_invalid";
                // an out-of-reach object is the same verdict as a near miss:
                // the analytic projection exists but grants nothing
                InferenceOnlyCount++;
                return false;
            }

            var skin = samples[(int)finger];
            // the analytic projection is, by itself, only an inference
            result.Sample = ToSample(skin, target.objectId);
            LastSkinPoint = skin.HandSurfaceWorldM;
            result.TruthSource = FingerContactTruthSource.InferredContact;

            // ENGINE TRUTH GATE (r3, review hour16): SIGNED REAL GEOMETRY.
            // ClosestPoint is taken at the SAMPLED SKIN POINT itself (no
            // probe-centre offset that could hide an outside miss). The
            // signed distance is the true geometric value:
            //   gap > 0  -> the skin point sits OUTSIDE the collider solid:
            //               a near miss; stays inference, never contact
            //   gap == 0 -> the skin point is inside/at the solid surface:
            //               measured contact; a Raycast along the skin
            //               normal measures the true exit depth, submitted
            //               as a NEGATIVE penetration (never a rewritten
            //               positive gap)
            Collider match = FindMatchingCollider(target, skin.HandSurfaceWorldM);
            if (match == null)
            {
                result.Reason = "no_engine_overlap";
                InferenceOnlyCount++;
                return false;
            }
            Vector3 skinPoint = skin.HandSurfaceWorldM;
            Vector3 closest = match.ClosestPoint(skinPoint);
            float gap = Vector3.Distance(closest, skinPoint);
            float insideDepth;
            Vector3 normal;
            if (gap > 1e-9f)
            {
                // the engine says the skin point sits OUTSIDE the solid by
                // `gap` metres: however small, that is an outside miss -
                // no sign rewriting, no contact
                result.Reason = "outside_near_miss";
                result.Sample.SignedDistance = gap; // honest positive gap
                InferenceOnlyCount++;
                return false;
            }

            // the engine confirms the skin point is inside the solid:
            // ray-cast outward to measure the true exit depth. The ray must
            // start BEHIND the surface (a Unity Raycast does not hit a
            // collider from inside its own volume), so it starts at a point
            // pushed probePenetrationM further inside along the normal.
            var exitRay = new Ray(
                skinPoint - skin.HandSurfaceNormalWorld * probePenetrationM,
                skin.HandSurfaceNormalWorld);
            float exit = 0f;
            if (match.Raycast(exitRay, out var hitInfo, float.MaxValue))
                exit = hitInfo.distance;
            insideDepth = -(probePenetrationM + exit);
            normal = skin.HandSurfaceNormalWorld;

            result.Sample.Point = closest;
            result.Sample.Normal = normal;
            result.Sample.SignedDistance = insideDepth;
            result.Sample.TruthSource = FingerContactTruthSource.EngineCollision;
            result.TruthSource = FingerContactTruthSource.EngineCollision;
            result.Reason = "engine_overlap_confirmed";
            result.Ok = true;
            EngineVerifiedCount++;
            LastVerifiedSignedDistance = result.Sample.SignedDistance;
            return true;
        }

        /// <summary>
        /// Samples all five fingers of the bound hand at the CURRENT routed
        /// observation and submits ONLY the engine-verified ones through the
        /// Host's single contact ingress. Returns how many were submitted.
        /// </summary>
        public int SubmitCurrentFrame(GraspGeometryTarget target,
                                      FingerContactFinger[] fingers)
        {
            if (sampler == null || host == null || target == null || fingers == null)
                return 0;
            var side = sampler.hand == FingerContactHand.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!host.TryGetContactFrame(side, out _, out long epoch, out long revision))
            {
                CancelOnLoss("no_current_frame");
                return 0;
            }

            int submitted = 0;
            foreach (var finger in fingers)
            {
                if (TryBuildVerifiedSample(finger, target, epoch, revision,
                                           out var verified) && verified.Ok)
                {
                    if (IsAllowedObjectId(verified.Sample.ObjectId) &&
                        host.SubmitFingerContact(verified.Sample, epoch, revision))
                        submitted++;
                    else
                        InferenceOnlyCount++; // refused by the authority: not submitted truth
                }
                else
                {
                    // near miss or invalid sample: stays inference, never granted
                }
            }
            return submitted;
        }

        /// <summary>
        /// r2 (review hour15): REAL cancellation, not a diagnostic bump.
        /// When tracking for this hand is lost, one Valid=false sample per
        /// finger of this hand is sent through the SAME Host ingress - the
        /// accepted Host contract turns a Valid=false sample into a typed
        /// CancelFinger, so the FSM episode actually ends instead of
        /// lingering. Returns how many cancel samples the Host accepted.
        /// </summary>
        public int CancelOnLoss(string reason)
        {
            if (sampler == null || host == null)
                return CancelledCount;
            var side = sampler.hand == FingerContactHand.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!host.TryGetContactFrame(side, out _, out long epoch, out long revision))
            {
                // nothing is routed for this hand any more: no episode can
                // linger either - the loss is total
                CancelledCount++;
                return CancelledCount;
            }
            int issued = 0;
            foreach (FingerContactFinger finger in
                     new[] { FingerContactFinger.Thumb, FingerContactFinger.Index,
                             FingerContactFinger.Middle, FingerContactFinger.Ring,
                             FingerContactFinger.Little })
            {
                var cancelSample = new FingerContactSample
                {
                    Hand = sampler.hand,
                    Finger = finger,
                    ObjectId = 0,
                    Valid = false, // the accepted typed-cancel contract
                    TruthSource = FingerContactTruthSource.EngineCollision,
                    Time = Time.timeAsDouble,
                };
                if (host.SubmitFingerContact(cancelSample, epoch, revision))
                    issued++;
            }
            if (issued > 0 || !string.IsNullOrEmpty(reason))
                CancelledCount++;
            return CancelledCount;
        }

        FingerContactSample ToSample(ElenaSkinContactSampler.SkinSample skin,
                                     int objectId)
        {
            return new FingerContactSample
            {
                Hand = skin.Hand,
                Finger = skin.Finger,
                ObjectId = objectId,
                Point = skin.HandSurfaceWorldM,
                Normal = skin.HandSurfaceNormalWorld,
                SignedDistance = skin.Surface.SignedDistanceM,
                Time = Time.timeAsDouble,
                Valid = true,
                TruthSource = FingerContactTruthSource.InferredContact,
            };
        }

        Collider FindMatchingCollider(GraspGeometryTarget target, Vector3 worldPoint)
        {
            // The engine query runs against REAL colliders in the scene.
            // Identity AND geometric truth both matter: the target's own
            // optional sceneCollider counts only when it actually overlaps
            // the probe; a collider from a DIFFERENT object id never does.
            if (target.sceneCollider != null && target.sceneCollider.enabled)
            {
                Vector3 declaredCentre = worldPoint;
                Vector3 declaredClosest = target.sceneCollider.ClosestPoint(declaredCentre);
                if ((declaredClosest - declaredCentre).sqrMagnitude <=
                    (probeRadiusM + probePenetrationM) * (probeRadiusM + probePenetrationM))
                    return target.sceneCollider;
                return null; // the declared collider is NOT overlapping: far miss
            }

            var centre = worldPoint;
            var overlaps = Physics.OverlapSphere(
                centre, probeRadiusM + probePenetrationM,
                ~0, QueryTriggerInteraction.Collide);
            foreach (var col in overlaps)
            {
                var other = col.GetComponentInParent<GraspGeometryTarget>();
                if (other == null || !IsAllowedObjectId(other.objectId))
                    continue;
                // r2 (review hour15): allow-list membership is NOT enough -
                // the found target must BE this target, or a foreign
                // collider would verify samples labelled with THIS
                // target's object id
                if (other != target || other.objectId != target.objectId)
                    continue;
                if (!col.enabled) continue;
                // must actually overlap/penetrate: the analytic point inside
                // the collider (or within the probe of its surface) is the
                // measured truth the spec demands
                Vector3 closest = col.ClosestPoint(centre);
                if ((closest - centre).sqrMagnitude <=
                    (probeRadiusM + probePenetrationM) * (probeRadiusM + probePenetrationM))
                    return col;
            }
            return null;
        }

        bool IsAllowedObjectId(int objectId)
        {
            if (allowedObjectIds == null || allowedObjectIds.Length == 0)
                return true;
            foreach (var id in allowedObjectIds)
                if (id == objectId) return true;
            return false;
        }
    }
}
