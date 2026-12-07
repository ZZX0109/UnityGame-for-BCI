using System;
using System.Collections.Generic;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    public enum DexterousInputLabMode
    {
        Keyboard = 0,
        Piano = 1,
        FreePractice = 2,
    }

    /// <summary>
    /// The sole scene adapter for the public contact chain. Each Update uses
    /// current Elena fingertip transforms and accepted routed frame context
    /// to submit contact observations. LateUpdate drains the Host exactly
    /// once and fans the already-decided events to text and piano consumers.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Dexterous Input Host Event Router")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(20)]
    public sealed class HostContactBatchRouter : MonoBehaviour
    {
        private sealed class TargetRoute
        {
            public GraspGeometryTarget Geometry;
            public bool Keyboard;
            public bool Piano;
            public KeyboardTargetDescriptor KeyboardDescriptor;
            public int Priority;
        }

        private struct StampedContext
        {
            public double Time;
            public FingertipEventContext Context;
        }

        public VirtualHandHost host;
        public HandInputRouter inputRouter;
        public ElenaSkinContactSampler[] handSamplers = new ElenaSkinContactSampler[2];
        public DexterousInputLabBridge keyboard;
        public PianoLabSceneDriver piano;
        public InteractiveHandPoseController softwarePoseSource;
        public Transform board;
        public GraspGeometryTarget[] targets = Array.Empty<GraspGeometryTarget>();
        public GraspGeometryTarget neutralTarget;
        public KeyboardTargetDescriptor[] keyboardTargetDescriptors = Array.Empty<KeyboardTargetDescriptor>();
        [Min(0.005f)] public float maximumCandidateDistanceM = 0.045f;
        [Min(0.001f)] public float targetSwitchPenetrationM = 0.002f;

        private readonly Dictionary<int, TargetRoute> routeByObject = new Dictionary<int, TargetRoute>();
        private readonly Dictionary<int, int> activeObjectByActor = new Dictionary<int, int>();
        private readonly FingertipEventContext[] contextByActor = new FingertipEventContext[FingertipIdentity.Count];
        private readonly List<StampedContext>[] contextHistory = new List<StampedContext>[FingertipIdentity.Count];
        private readonly List<FingerContactEvent> pianoBatch = new List<FingerContactEvent>(32);
        private readonly List<FingertipEventContext> pianoContexts = new List<FingertipEventContext>(32);
        private readonly string[] lastInputSource = new string[2];
        private readonly string[] lastOrigin = new string[2];
        private readonly long[] lastEpoch = new long[2];
        private readonly bool[] hadContext = new bool[2];
        private int pendingCancelFrames;
        private string lastRefusal = string.Empty;
        private FingerContactEvent[] lastDrained = Array.Empty<FingerContactEvent>();

        public DexterousInputLabMode Mode { get; private set; } = DexterousInputLabMode.Keyboard;
        public int SubmitAttempts { get; private set; }
        public int HostSubmitRefusals { get; private set; }
        public int ValidSampleSubmitAccepts { get; private set; }
        public int ValidSampleSubmitRefusals { get; private set; }
        public int InvalidSampleSubmitRefusals { get; private set; }
        public int DrainCalls { get; private set; }
        public int DrainedEventCount { get; private set; }
        public int SourceChangeCount { get; private set; }
        public int MissingFrameCount { get; private set; }
        public int MissingSamplerCount { get; private set; }
        public string LastRefusal => lastRefusal;
        public IReadOnlyList<FingerContactEvent> LastDrainedEvents => lastDrained;
        public IReadOnlyDictionary<int, int> ActiveObjectByActor => activeObjectByActor;

        private void Awake()
        {
            for (int i = 0; i < contextHistory.Length; i++) contextHistory[i] = new List<StampedContext>(64);
            RebuildTargetRoutes();
        }

        public void RebuildTargetRoutes()
        {
            routeByObject.Clear();
            var descriptors = new Dictionary<int, KeyboardTargetDescriptor>();
            if (keyboardTargetDescriptors != null)
            {
                for (int i = 0; i < keyboardTargetDescriptors.Length; i++)
                    descriptors[keyboardTargetDescriptors[i].ObjectId] = keyboardTargetDescriptors[i];
            }
            var pianoIds = new HashSet<int>();
            if (piano != null && piano.KeyMap != null)
                foreach (int id in piano.KeyMap.Keys) pianoIds.Add(id);

            if (targets != null)
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    GraspGeometryTarget geometry = targets[i];
                    if (geometry == null) continue;
                    string reason = string.Empty;
                    if (geometry.objectId <= 0 || !geometry.TryValidate(out reason))
                    {
                        lastRefusal = "invalid_target:" + geometry.objectId + ":" +
                            (geometry.objectId <= 0 ? "invalid_object_id" : reason);
                        continue;
                    }
                    var route = new TargetRoute { Geometry = geometry, Priority = 0 };
                    if (descriptors.TryGetValue(geometry.objectId, out KeyboardTargetDescriptor descriptor))
                    {
                        route.Keyboard = true;
                        route.KeyboardDescriptor = descriptor;
                        route.Priority = descriptor.Kind == KeyboardTargetKind.Function ? 3 : 1;
                    }
                    route.Piano = pianoIds.Contains(geometry.objectId);
                    if (route.Piano && geometry.targetId != null && geometry.targetId.Contains("#"))
                        route.Priority = Math.Max(route.Priority, 2);
                    routeByObject[geometry.objectId] = route;
                }
            }
            if (neutralTarget != null && neutralTarget.objectId > 0 &&
                neutralTarget.TryValidate(out _))
                routeByObject[neutralTarget.objectId] = new TargetRoute { Geometry = neutralTarget };
        }

        public void SetMode(DexterousInputLabMode mode)
        {
            if (!Enum.IsDefined(typeof(DexterousInputLabMode), mode) || Mode == mode) return;
            Mode = mode;
            pendingCancelFrames = Math.Max(pendingCancelFrames, 1);
        }

        /// <summary>Require every live finger to separate before accepting the next mode's targets.</summary>
        public void CancelContactsForModeChange()
        {
            pendingCancelFrames = Math.Max(pendingCancelFrames, 1);
        }

        /// <summary>
        /// Preview the same routed target and signed-distance calculation used
        /// by the live submission path. This is read-only and grants no contact
        /// authority; it lets an operator align a fingertip without guessing
        /// which target volume currently owns the candidate.
        /// </summary>
        public bool TryGetContactPreview(FingerContactHand hand, FingerContactFinger finger,
            out string targetLabel, out float signedDistanceM)
        {
            targetLabel = string.Empty;
            signedDistanceM = 0f;
            if ((uint)hand > (uint)FingerContactHand.Right ||
                (uint)finger > (uint)FingerContactFinger.Little ||
                handSamplers == null || (uint)hand >= (uint)handSamplers.Length ||
                handSamplers[(int)hand] == null ||
                !handSamplers[(int)hand].TryGetTipTransform(finger, out Transform tip, out _) ||
                tip == null)
                return false;

            int actor = (int)hand * 5 + (int)finger;
            TargetRoute route = SelectTarget(actor, tip.position,
                out GraspGeometryTarget.Projection projection);
            if (route == null || !projection.GeometryValid)
                return false;

            if (route.Keyboard)
                targetLabel = string.IsNullOrWhiteSpace(route.KeyboardDescriptor.Label)
                    ? route.Geometry.targetId : route.KeyboardDescriptor.Label;
            else if (route.Piano)
                targetLabel = route.Geometry.targetId;
            else
                targetLabel = "neutral";

            signedDistanceM = projection.SignedDistanceM;
            return true;
        }

        private void Update()
        {
            if (host == null || inputRouter == null) return;
            if (pendingCancelFrames > 0)
            {
                SubmitInvalidFrameForAllTrackedActors();
                pendingCancelFrames--;
                return;
            }

            for (int handIndex = 0; handIndex < 2; handIndex++)
                SubmitHandFrame((FingerContactHand)handIndex);
        }

        private void SubmitHandFrame(FingerContactHand hand)
        {
            SeatedHandSide side = hand == FingerContactHand.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!inputRouter.TryGetRoutedFrame(side, out HandTrackingFrame routedFrame,
                    out long routedEpoch, out long routedRevision, out bool measured))
            {
                MissingFrameCount++;
                lastRefusal = "missing_routed_frame:" + hand;
                return;
            }
            if (!host.TryGetContactFrame(side, out HandTrackingFrame frame,
                    out long epoch, out long revision))
            {
                MissingFrameCount++;
                lastRefusal = inputRouter.IsFreshRoutedSample(side)
                    ? "host_rejected_contact_frame:" + hand
                    : "stale_routed_frame:" + hand;
                return;
            }
            if (epoch != routedEpoch || revision != routedRevision ||
                frame.timestamp != routedFrame.timestamp)
            {
                MissingFrameCount++;
                lastRefusal = "routed_epoch_revision_mismatch:" + hand;
                return;
            }

            bool sourceChanged = hadContext[(int)hand] &&
                (!string.Equals(lastInputSource[(int)hand], frame.inputSource, StringComparison.Ordinal) ||
                 !string.Equals(lastOrigin[(int)hand], frame.trackingOriginId, StringComparison.Ordinal) ||
                 lastEpoch[(int)hand] != epoch);
            if (sourceChanged) SourceChangeCount++;
            lastInputSource[(int)hand] = frame.inputSource;
            lastOrigin[(int)hand] = frame.trackingOriginId;
            lastEpoch[(int)hand] = epoch;
            hadContext[(int)hand] = true;

            var context = new FingertipEventContext
            {
                HasFrameContext = true,
                Timestamp = frame.timestamp,
                Epoch = epoch,
                Revision = revision,
                InputSource = frame.inputSource,
                PoseControlSource = measured ? "authorized_tracked_device" :
                    softwarePoseSource != null && frame.inputSource == "replay"
                        ? softwarePoseSource.ControlSourceLabel : "unmeasured_" + frame.inputSource,
                IsMeasured = measured,
                AssistanceActive = false,
                SourceChanged = sourceChanged,
            };

            ElenaSkinContactSampler sampler = handSamplers != null && handSamplers.Length > (int)hand
                ? handSamplers[(int)hand] : null;
            if (sampler == null)
            {
                lastRefusal = "missing_hand_sampler:" + hand;
                MissingSamplerCount++;
                return;
            }

            var truth = measured ? FingerContactTruthSource.EngineCollision
                : FingerContactTruthSource.InferredContact;
            for (int fingerIndex = 0; fingerIndex < 5; fingerIndex++)
            {
                FingerContactFinger finger = (FingerContactFinger)fingerIndex;
                int actor = (int)hand * 5 + fingerIndex;
                contextByActor[actor] = context;
                RecordContext(actor, frame.timestamp, context);
                if (!sampler.TryGetTipTransform(finger, out Transform tip, out _))
                {
                    SubmitInvalidActor(hand, finger, actor, epoch, revision, truth, frame.timestamp);
                    lastRefusal = "tip_unavailable:" + hand + "." + finger;
                    continue;
                }

                TargetRoute route = SelectTarget(actor, tip.position, out GraspGeometryTarget.Projection projection);
                if (route == null || !projection.GeometryValid)
                {
                    SubmitInvalidActor(hand, finger, actor, epoch, revision, truth, frame.timestamp);
                    lastRefusal = "target_projection_invalid:" + hand + "." + finger;
                    continue;
                }

                var sample = new FingerContactSample
                {
                    Hand = hand,
                    Finger = finger,
                    ObjectId = route.Geometry.objectId,
                    SignedDistance = projection.SignedDistanceM,
                    Point = tip.position,
                    Normal = projection.SurfaceNormalWorld,
                    Time = frame.timestamp,
                    Valid = IsFinite(tip.position) && IsFinite(projection.SignedDistanceM) &&
                        IsFinite(projection.SurfaceNormalWorld),
                    TruthSource = truth,
                };
                SubmitAttempts++;
                if (!host.SubmitFingerContact(sample, epoch, revision))
                {
                    HostSubmitRefusals++;
                    if (sample.Valid) ValidSampleSubmitRefusals++;
                    lastRefusal = "host_contact_submit_refused:" + hand + "." + finger +
                        ":epoch=" + epoch + ":revision=" + revision;
                }
                else if (sample.Valid)
                {
                    ValidSampleSubmitAccepts++;
                }
            }
        }

        private void SubmitInvalidFrameForAllTrackedActors()
        {
            for (int handIndex = 0; handIndex < 2; handIndex++)
            {
                FingerContactHand hand = (FingerContactHand)handIndex;
                SeatedHandSide side = hand == FingerContactHand.Left
                    ? SeatedHandSide.Left : SeatedHandSide.Right;
                if (!host.TryGetContactFrame(side, out HandTrackingFrame frame,
                        out long epoch, out long revision) ||
                    !inputRouter.TryGetRoutedFrame(side, out _, out long routedEpoch,
                        out long routedRevision, out bool measured) ||
                    epoch != routedEpoch || revision != routedRevision)
                    continue;

                var truth = measured ? FingerContactTruthSource.EngineCollision
                    : FingerContactTruthSource.InferredContact;
                for (int fingerIndex = 0; fingerIndex < 5; fingerIndex++)
                {
                    int actor = handIndex * 5 + fingerIndex;
                    contextByActor[actor] = new FingertipEventContext
                    {
                        HasFrameContext = true,
                        Timestamp = frame.timestamp,
                        Epoch = epoch,
                        Revision = revision,
                        InputSource = frame.inputSource,
                        PoseControlSource = measured ? "authorized_tracked_device" : "software_pose_source",
                        IsMeasured = measured,
                        SourceChanged = false,
                    };
                    RecordContext(actor, frame.timestamp, contextByActor[actor]);
                    SubmitInvalidActor(hand, (FingerContactFinger)fingerIndex,
                        actor, epoch, revision, truth, frame.timestamp);
                }
            }
        }

        private void SubmitInvalidActor(FingerContactHand hand, FingerContactFinger finger,
            int actor, long epoch, long revision, FingerContactTruthSource truth, double sampleTime)
        {
            Vector3 point = Vector3.zero;
            if (handSamplers != null && handSamplers.Length > (int)hand &&
                handSamplers[(int)hand] != null &&
                handSamplers[(int)hand].TryGetTipTransform(finger, out Transform tip, out _))
                point = tip.position;
            var sample = new FingerContactSample
            {
                Hand = hand,
                Finger = finger,
                ObjectId = activeObjectByActor.TryGetValue(actor, out int current)
                    ? current : neutralTarget != null ? neutralTarget.objectId : 1,
                Point = point,
                Normal = Vector3.up,
                Time = sampleTime,
                Valid = false,
                TruthSource = truth,
            };
            SubmitAttempts++;
            if (!host.SubmitFingerContact(sample, epoch, revision))
            {
                HostSubmitRefusals++;
                InvalidSampleSubmitRefusals++;
            }
        }

        private void RecordContext(int actor, double time, FingertipEventContext context)
        {
            List<StampedContext> history = contextHistory[actor];
            history.Add(new StampedContext { Time = time, Context = context });
            if (history.Count > 256) history.RemoveRange(0, history.Count - 256);
        }

        private FingertipEventContext ContextForEvent(int actor, double time)
        {
            if ((uint)actor >= (uint)contextHistory.Length) return default;
            List<StampedContext> history = contextHistory[actor];
            if (history == null || history.Count == 0) return default;
            int best = -1;
            double bestDelta = double.PositiveInfinity;
            for (int i = history.Count - 1; i >= 0; i--)
            {
                double delta = Math.Abs(history[i].Time - time);
                if (delta < bestDelta)
                {
                    best = i;
                    bestDelta = delta;
                    if (delta <= 1e-9) break;
                }
                if (history[i].Time < time && delta > bestDelta) break;
            }
            return best >= 0 && bestDelta <= 0.25d ? history[best].Context : default;
        }

        private TargetRoute SelectTarget(int actor, Vector3 point,
            out GraspGeometryTarget.Projection selectedProjection)
        {
            selectedProjection = default;
            if (activeObjectByActor.TryGetValue(actor, out int activeId) &&
                routeByObject.TryGetValue(activeId, out TargetRoute activeRoute) &&
                IsModeEnabled(activeRoute) && activeRoute.Geometry.TryProject(point, out var activeProjection))
            {
                TargetRoute bestContact = null;
                GraspGeometryTarget.Projection bestContactProjection = default;
                if (targets != null)
                {
                    for (int i = 0; i < targets.Length; i++)
                    {
                        GraspGeometryTarget candidate = targets[i];
                        if (candidate == null || candidate.objectId == activeId ||
                            !routeByObject.TryGetValue(candidate.objectId, out TargetRoute candidateRoute) ||
                            !IsModeEnabled(candidateRoute) ||
                            !candidate.TryProject(point, out var candidateProjection))
                            continue;
                        if (candidateProjection.SignedDistanceM <= -targetSwitchPenetrationM &&
                            (bestContact == null || candidateRoute.Priority > bestContact.Priority ||
                             candidateProjection.SignedDistanceM < bestContactProjection.SignedDistanceM))
                        {
                            bestContact = candidateRoute;
                            bestContactProjection = candidateProjection;
                        }
                    }
                }
                if (bestContact != null)
                {
                    selectedProjection = bestContactProjection;
                    return bestContact;
                }
                selectedProjection = activeProjection;
                return activeRoute;
            }

            TargetRoute best = null;
            float bestDistance = float.PositiveInfinity;
            float bestSigned = float.PositiveInfinity;
            if (targets != null)
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    GraspGeometryTarget candidate = targets[i];
                    if (candidate == null ||
                        !routeByObject.TryGetValue(candidate.objectId, out TargetRoute candidateRoute) ||
                        !IsModeEnabled(candidateRoute) ||
                        !candidate.TryProject(point, out var projection))
                        continue;
                    float absDistance = Mathf.Abs(projection.SignedDistanceM);
                    bool withinSelection = absDistance <= maximumCandidateDistanceM ||
                        projection.SignedDistanceM < 0f;
                    if (!withinSelection) continue;
                    bool candidateInside = projection.SignedDistanceM < 0f;
                    bool bestInside = bestSigned < 0f;
                    bool better = candidateInside
                        ? !bestInside || candidateRoute.Priority > best.Priority ||
                          candidateRoute.Priority == best.Priority && projection.SignedDistanceM < bestSigned
                        : !bestInside && (absDistance < bestDistance ||
                          Mathf.Approximately(absDistance, bestDistance) &&
                          (best == null || candidateRoute.Priority > best.Priority));
                    if (!better) continue;
                    best = candidateRoute;
                    selectedProjection = projection;
                    bestDistance = absDistance;
                    bestSigned = projection.SignedDistanceM;
                }
            }
            if (best != null) return best;
            if (neutralTarget != null && neutralTarget.TryProject(point, out selectedProjection) &&
                routeByObject.TryGetValue(neutralTarget.objectId, out TargetRoute neutralRoute))
                return neutralRoute;
            return null;
        }

        private bool IsModeEnabled(TargetRoute route)
        {
            if (route == null) return false;
            switch (Mode)
            {
                case DexterousInputLabMode.Keyboard: return route.Keyboard;
                case DexterousInputLabMode.Piano: return route.Piano;
                case DexterousInputLabMode.FreePractice: return route.Keyboard || route.Piano;
                default: return false;
            }
        }

        private void LateUpdate()
        {
            if (host == null) return;
            // This is intentionally the only Host drain in DexterousInputLab.
            lastDrained = host.DrainFingerContactEvents();
            DrainCalls++;
            if (lastDrained == null) lastDrained = Array.Empty<FingerContactEvent>();
            DrainedEventCount += lastDrained.Length;

            pianoBatch.Clear();
            pianoContexts.Clear();
            for (int i = 0; i < lastDrained.Length; i++)
            {
                FingerContactEvent contact = lastDrained[i];
                if ((uint)contact.Hand > (uint)FingerContactHand.Right ||
                    (uint)contact.Finger > (uint)FingerContactFinger.Little)
                {
                    lastRefusal = "host_emitted_invalid_actor:" + contact.Sequence;
                    continue;
                }
                int actor = (int)contact.Hand * 5 + (int)contact.Finger;
                bool terminal = contact.Type == FingerContactEventType.Up ||
                    contact.Type == FingerContactEventType.Cancel;
                TargetRoute route = null;
                if (terminal && activeObjectByActor.TryGetValue(actor, out int activeId))
                    routeByObject.TryGetValue(activeId, out route);
                if (route == null) routeByObject.TryGetValue(contact.ObjectId, out route);

                if (route == null)
                {
                    lastRefusal = "unknown_host_object:" + contact.ObjectId + ":seq=" + contact.Sequence;
                    continue;
                }
                FingertipEventContext eventContext = ContextForEvent(actor, contact.Time);
                if (route.Keyboard && keyboard != null)
                    keyboard.ConsumeHostEvent(contact, route.KeyboardDescriptor, eventContext);
                if (route.Piano)
                {
                    pianoBatch.Add(contact);
                    pianoContexts.Add(eventContext);
                }

                if (contact.Type == FingerContactEventType.Down)
                    activeObjectByActor[actor] = contact.ObjectId;
                else if (terminal)
                    activeObjectByActor.Remove(actor);
            }
            if (piano != null && pianoBatch.Count > 0)
                piano.ConsumeAuthorizedBatch(pianoBatch, pianoContexts);

            if (keyboard != null)
            {
                FingertipEventContext tickContext = AnyContext();
                keyboard.TickFunctionKeys(Time.realtimeSinceStartupAsDouble, tickContext);
            }
        }

        private FingertipEventContext AnyContext()
        {
            for (int i = 0; i < contextByActor.Length; i++)
                if (contextByActor[i].HasFrameContext) return contextByActor[i];
            return default;
        }

        public int GetActiveHolders(int objectId)
        {
            int count = 0;
            foreach (KeyValuePair<int, int> entry in activeObjectByActor)
                if (entry.Value == objectId) count++;
            return count;
        }

        private static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
