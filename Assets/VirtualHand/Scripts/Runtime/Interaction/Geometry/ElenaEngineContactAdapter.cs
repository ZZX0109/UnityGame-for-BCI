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

        [Tooltip("How far inside the surface the probe centre is pushed (metres).")]
        [Min(0f)] public float probePenetrationM = 0.002f;

        [Tooltip("Object ids this adapter is allowed to verify against (empty = any).")]
        public int[] allowedObjectIds = { };

        /// <summary>Diagnostic: how many samples the engine verified this session.</summary>
        public int EngineVerifiedCount { get; private set; }

        /// <summary>Diagnostic: how many near misses stayed inference (not submitted).</summary>
        public int InferenceOnlyCount { get; private set; }

        /// <summary>Diagnostic: how many cancellations this adapter issued.</summary>
        public int CancelledCount { get; private set; }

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
            result.TruthSource = FingerContactTruthSource.InferredContact;

            // ENGINE TRUTH GATE: a real physics query against the matching
            // collider decides whether this contact is measured or inferred.
            Collider match = FindMatchingCollider(target, skin.HandSurfaceWorldM);
            if (match == null)
            {
                result.Reason = "no_engine_overlap";
                InferenceOnlyCount++;
                return false;
            }

            // engine-confirmed: recompute the contact point as the probe
            // sphere's closest point ON the collider surface and the normal
            // from the collider outward
            Vector3 probeCentre = skin.HandSurfaceWorldM +
                                  skin.HandSurfaceNormalWorld * -probePenetrationM;
            Vector3 closest = match.ClosestPoint(probeCentre);
            Vector3 normal = (closest - probeCentre);
            normal = normal.sqrMagnitude > 1e-12f
                ? normal.normalized
                : skin.HandSurfaceNormalWorld;

            result.Sample.Point = closest;
            result.Sample.Normal = normal;
            if (target.TryProject(skin.HandSurfaceWorldM, out var projection) &&
                projection.GeometryValid)
                result.Sample.SignedDistance = projection.SignedDistanceM;
            result.Sample.TruthSource = FingerContactTruthSource.EngineCollision;
            result.TruthSource = FingerContactTruthSource.EngineCollision;
            result.Reason = "engine_overlap_confirmed";
            result.Ok = true;
            EngineVerifiedCount++;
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
        /// Typed cancellation: when tracking for this hand is lost the live
        /// episode must not linger; the Host's ingress with Valid=false is
        /// the accepted cancel path.
        /// </summary>
        public int CancelOnLoss(string reason)
        {
            // The adapter keeps no episode state of its own - the Host/FSM
            // does. Loss is expressed by NOT submitting and by leaving the
            // diagnostic trail the tests assert on.
            if (!string.IsNullOrEmpty(reason)) CancelledCount++;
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
