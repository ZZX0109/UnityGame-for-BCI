using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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
        NineKey = 3,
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
        [Range(.001f,.009f)] public float pianoWhiteTravelM=.005f;
        [Range(.001f,.009f)] public float pianoBlackTravelM=.004f;
        struct Approach { public int id; public long epoch; public bool armed; }
        readonly Approach[] approaches=new Approach[10];
        private sealed class TargetRoute
        {
            public GraspGeometryTarget Geometry;
            public bool Keyboard;
            public bool Piano;
            public KeyboardTargetDescriptor KeyboardDescriptor;
            public int Priority;
        }

        private struct PreparedHandFrame
        {
            public ElenaSkinContactSampler Sampler;
            public FingertipEventContext Context;
            public bool KeyboardGuarded;
        }

        private struct StampedContext
        {
            public double Time;
            public FingertipEventContext Context;
        }

        /// <summary>
        /// Latest actual sampler observation per hand/finger. This is separate
        /// from Host events so a valid spatial candidate can be distinguished
        /// from an accepted Down and from a piano/text result.
        /// </summary>
        private struct ContactSampleDiagnostic
        {
            public bool HasSample;
            public FingerContactHand Hand;
            public FingerContactFinger Finger;
            public int ObjectId;
            public string TargetId;
            public Vector3 Point;
            public Vector3 Normal;
            public float SignedDistanceM;
            public float? PhysicalKeyClearanceM;
            public bool Valid;
            public bool CandidateSelected;
            public bool SubmitAccepted;
            public string SubmitRefusal;
            public double FrameTimestamp;
            public long Epoch;
            public long Revision;
            public string InputSource;
            public string PoseControlSource;
            public bool Measured;
        }

        public VirtualHandHost host;
        public HandInputRouter inputRouter;
        public ElenaSkinContactSampler[] handSamplers = new ElenaSkinContactSampler[2];
        public DexterousInputLabBridge keyboard;
        public PianoLabSceneDriver piano;
        public InteractiveHandPoseController softwarePoseSource;
        public Transform board;
        public Renderer keyboardHousing;
        public Renderer nineKeyHousing;
        public GraspGeometryTarget[] targets = Array.Empty<GraspGeometryTarget>();
        public GraspGeometryTarget neutralTarget;
        public KeyboardTargetDescriptor[] keyboardTargetDescriptors = Array.Empty<KeyboardTargetDescriptor>();
        public KeyboardTargetDescriptor[] nineKeyTargetDescriptors = Array.Empty<KeyboardTargetDescriptor>();
        [Min(0.005f)] public float maximumCandidateDistanceM = 0.045f;
        [Min(0.005f)] public float targetSwitchPenetrationM = 0.006f;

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
        private readonly ContactSampleDiagnostic[] latestSamples =
            new ContactSampleDiagnostic[FingertipIdentity.Count];
        private readonly PreparedHandFrame[] preparedFrames = new PreparedHandFrame[2];
        private KeyboardSurfaceContact keyboardSurface;
        private int pendingCancelFrames;
        private string lastRefusal = string.Empty;
        private FingerContactEvent[] lastDrained = Array.Empty<FingerContactEvent>();

        public DexterousInputLabMode Mode { get; private set; } = DexterousInputLabMode.Keyboard;
        public bool UsesQwerty => Mode == DexterousInputLabMode.Keyboard || Mode == DexterousInputLabMode.FreePractice;
        public bool UsesNineKey => Mode == DexterousInputLabMode.NineKey;
        public bool UsesPiano => Mode == DexterousInputLabMode.Piano || Mode == DexterousInputLabMode.FreePractice;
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
            if (board != null && keyboardHousing != null && nineKeyHousing != null)
                keyboardSurface = new KeyboardSurfaceContact(board, keyboardHousing, nineKeyHousing,
                    keyboardTargetDescriptors, nineKeyTargetDescriptors, targets);
        }

        private void OnDisable()
        {
            keyboardSurface?.Clear();
        }

        private void OnDestroy()
        {
            keyboardSurface?.Dispose();
        }

        public void RebuildTargetRoutes()
        {
            routeByObject.Clear();
            if(piano) PianoKeySurface.Layout(piano.keysRoot);
            var descriptors = new Dictionary<int, KeyboardTargetDescriptor>();
            foreach (var layout in new[] { keyboardTargetDescriptors, nineKeyTargetDescriptors })
            {
                if (layout == null) continue;
                foreach (KeyboardTargetDescriptor descriptor in layout)
                    descriptors[descriptor.ObjectId] = descriptor;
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
            if (keyboardSurface != null &&
                keyboardSurface.TryGetReading(actor, maximumCandidateDistanceM, out var readback))
            {
                targetLabel = routeByObject[readback.ObjectId].KeyboardDescriptor.Label;
                signedDistanceM = readback.ClearanceM;
                return true;
            }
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
            keyboardSurface?.BeginFrame(UsesQwerty, UsesNineKey);
            bool cancelFrame = pendingCancelFrames > 0;
            if (cancelFrame)
            {
                Array.Clear(approaches,0,approaches.Length);
                SubmitInvalidFrameForAllTrackedActors();
                pendingCancelFrames--;
                if (keyboardSurface == null) return;
            }

            // Resolve both posed visual hands before either finger can submit a contact.
            for (int i = 0; i < preparedFrames.Length; i++)
                preparedFrames[i] = PrepareHandFrame((FingerContactHand)i, cancelFrame);
            keyboardSurface?.FinishFrame();
            if (cancelFrame) return;

            for (int i = 0; i < preparedFrames.Length; i++)
                if (preparedFrames[i].Sampler != null)
                    SubmitHandFrame((FingerContactHand)i, preparedFrames[i]);
                else Array.Clear(approaches,i*5,5);
        }

        private PreparedHandFrame PrepareHandFrame(FingerContactHand hand, bool cancelFrame)
        {
            SeatedHandSide side = hand == FingerContactHand.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!inputRouter.TryGetRoutedFrame(side, out HandTrackingFrame routedFrame,
                    out long routedEpoch, out long routedRevision, out bool measured))
            {
                MissingFrameCount++;
                lastRefusal = "missing_routed_frame:" + hand;
                return default;
            }
            if (!host.TryGetContactFrame(side, out HandTrackingFrame frame,
                    out long epoch, out long revision))
            {
                MissingFrameCount++;
                lastRefusal = inputRouter.IsFreshRoutedSample(side)
                    ? "host_rejected_contact_frame:" + hand
                    : "stale_routed_frame:" + hand;
                return default;
            }
            if (epoch != routedEpoch || revision != routedRevision ||
                frame.timestamp != routedFrame.timestamp)
            {
                MissingFrameCount++;
                lastRefusal = "routed_epoch_revision_mismatch:" + hand;
                return default;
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
                return default;
            }

            var truth = measured ? FingerContactTruthSource.EngineCollision
                : FingerContactTruthSource.InferredContact;
            bool desktop = keyboardSurface != null && !measured &&
                softwarePoseSource != null &&
                string.Equals(frame.inputSource, "replay", StringComparison.Ordinal) &&
                string.Equals(frame.trackingOriginId, softwarePoseSource.TrackingOriginId, StringComparison.Ordinal);
            if (desktop && !PrepareDesktopSurface(hand, frame, sampler))
            {
                if (!cancelFrame)
                    for (int digit = 0; digit < 5; digit++)
                        SubmitInvalidActor(hand, (FingerContactFinger)digit, (int)hand * 5 + digit,
                            epoch, revision, truth, frame.timestamp);
                lastRefusal = "desktop_skin_unavailable:" + hand;
                return default;
            }
            return new PreparedHandFrame
            {
                Sampler = sampler,
                Context = context,
                KeyboardGuarded = desktop && keyboardSurface.HasActiveLayout,
            };
        }

        private void SubmitHandFrame(FingerContactHand hand, in PreparedHandFrame prepared)
        {
            ElenaSkinContactSampler sampler = prepared.Sampler;
            FingertipEventContext context = prepared.Context;
            bool guarded = prepared.KeyboardGuarded;
            var truth = context.IsMeasured ? FingerContactTruthSource.EngineCollision :
                FingerContactTruthSource.InferredContact;
            long epoch = context.Epoch;
            long revision = context.Revision;

            for (int fingerIndex = 0; fingerIndex < 5; fingerIndex++)
            {
                FingerContactFinger finger = (FingerContactFinger)fingerIndex;
                int actor = (int)hand * 5 + fingerIndex;
                contextByActor[actor] = context;
                RecordContext(actor, context.Timestamp, context);
                if (!sampler.TryGetTipTransform(finger, out Transform tip, out _))
                {
                    SubmitInvalidActor(hand, finger, actor, epoch, revision, truth, context.Timestamp);
                    lastRefusal = "tip_unavailable:" + hand + "." + finger;
                    continue;
                }

                Vector3 point = tip.position;
                TargetRoute route;
                Vector3 normal;
                float distance;
                float? physicalClearance = null;
                if (guarded && keyboardSurface.TryGetReading(actor, maximumCandidateDistanceM, out var readback))
                {
                    route = routeByObject[readback.ObjectId];
                    point = readback.PointWorld;
                    normal = board.up;
                    distance = keyboardSurface.SwitchDistance(actor, readback);
                    physicalClearance = readback.ClearanceM;
                }
                else
                {
                    route = SelectTarget(actor, point, out GraspGeometryTarget.Projection projection);
                    if (route == null || !projection.GeometryValid)
                    {
                        SubmitInvalidActor(hand, finger, actor, epoch, revision, truth, context.Timestamp);
                        lastRefusal = "target_projection_invalid:" + hand + "." + finger;
                        continue;
                    }

                    normal = projection.SurfaceNormalWorld;
                    // Only distal skin can begin a guarded key press. A bone-only observation can release it.
                    distance = guarded && route.Keyboard ? maximumCandidateDistanceM + 0.001f :
                        projection.SignedDistanceM;
                    if(route.Piano)
                    {
                        var prev=approaches[actor];
                        bool armed=distance>=0 || (prev.id==route.Geometry.objectId && prev.epoch==epoch && prev.armed);
                        approaches[actor]=new Approach{id=route.Geometry.objectId,epoch=epoch,armed=armed};
                        physicalClearance=distance;
                        distance=PianoKeySurface.Switch(distance,route.Geometry.targetId.Contains("#")?
                            pianoBlackTravelM:pianoWhiteTravelM,armed);
                    }
                }
                if(!route.Piano) approaches[actor]=default;

                var sample = new FingerContactSample
                {
                    Hand = hand,
                    Finger = finger,
                    ObjectId = route.Geometry.objectId,
                    SignedDistance = distance,
                    Point = point,
                    Normal = normal,
                    Time = context.Timestamp,
                    Valid = IsFinite(point) && IsFinite(distance) && IsFinite(normal),
                    TruthSource = truth,
                };
                SubmitAttempts++;
                bool submitAccepted = host.SubmitFingerContact(sample, epoch, revision);
                latestSamples[actor] = new ContactSampleDiagnostic
                {
                    HasSample = true,
                    Hand = hand,
                    Finger = finger,
                    ObjectId = route.Geometry.objectId,
                    TargetId = route.Geometry.targetId,
                    Point = sample.Point,
                    Normal = sample.Normal,
                    SignedDistanceM = sample.SignedDistance,
                    PhysicalKeyClearanceM = physicalClearance,
                    Valid = sample.Valid,
                    CandidateSelected = route.Geometry != neutralTarget &&
                        (physicalClearance ?? distance) <= maximumCandidateDistanceM,
                    SubmitAccepted = submitAccepted,
                    SubmitRefusal = submitAccepted ? string.Empty : "host_contact_submit_refused",
                    FrameTimestamp = context.Timestamp,
                    Epoch = epoch,
                    Revision = revision,
                    InputSource = context.InputSource,
                    PoseControlSource = context.PoseControlSource,
                    Measured = context.IsMeasured,
                };
                if (!submitAccepted)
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

        private bool PrepareDesktopSurface(FingerContactHand hand, HandTrackingFrame frame,
            ElenaSkinContactSampler sampler)
        {
            ControllerHandPair pair = inputRouter.controllerPair;
            FirstPersonWrist wrist = pair == null ? null :
                hand == FingerContactHand.Left ? pair.leftWrist : pair.rightWrist;
            return keyboardSurface.PrepareHand((int)hand, wrist,
                new Pose(frame.wristPosition, frame.wristRotation), sampler);
        }

        internal bool TryGetKeyboardTravel(int objectId, out float travelM)
        {
            travelM = 0f;
            return keyboardSurface != null && keyboardSurface.TryGetTravel(objectId, out travelM);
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
            approaches[actor]=default;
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
            if(UsesPiano && targets!=null)
            {
                TargetRoute visible=null;
                foreach(var key in targets)
                {
                    if(!key || !routeByObject.TryGetValue(key.objectId,out var route) || !route.Piano ||
                       !PianoKeySurface.Footprint(key,point,out var top) || top.SignedDistanceM>maximumCandidateDistanceM)
                        continue;
                    if(visible!=null && (top.SignedDistanceM>selectedProjection.SignedDistanceM ||
                       (Mathf.Approximately(top.SignedDistanceM,selectedProjection.SignedDistanceM) &&
                       route.Priority<=visible.Priority))) continue;
                    visible=route;
                    selectedProjection=top;
                }
                if(visible!=null)
                {
                    if(selectedProjection.SignedDistanceM < -visible.Geometry.boxSizeM.y)
                        return null;
                    return visible;
                }
            }
            if (activeObjectByActor.TryGetValue(actor, out int activeId) &&
                routeByObject.TryGetValue(activeId, out TargetRoute activeRoute) &&
                !activeRoute.Piano && IsModeEnabled(activeRoute) && activeRoute.Geometry.TryProject(point, out var activeProjection))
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
                            candidateRoute.Piano || !IsModeEnabled(candidateRoute) ||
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
                        candidateRoute.Piano || !IsModeEnabled(candidateRoute) ||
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
            if (route.Keyboard)
                return route.KeyboardDescriptor.Kind == KeyboardTargetKind.Digit ? UsesNineKey : UsesQwerty;
            return route.Piano && UsesPiano;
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

        /// <summary>
        /// Export aggregate Host routing counters plus the latest real Elena
        /// fingertip samples. Candidates remain observations; Host events and
        /// application results are recorded by their respective consumers.
        /// </summary>
        public string ExportDiagnostics()
        {
            var sb = new StringBuilder(2048);
            sb.Append("{\"submit_attempts\":").Append(SubmitAttempts)
                .Append(",\"host_submit_refusals\":").Append(HostSubmitRefusals)
                .Append(",\"valid_sample_submit_accepts\":").Append(ValidSampleSubmitAccepts)
                .Append(",\"valid_sample_submit_refusals\":").Append(ValidSampleSubmitRefusals)
                .Append(",\"invalid_sample_submit_refusals\":").Append(InvalidSampleSubmitRefusals)
                .Append(",\"missing_frames\":").Append(MissingFrameCount)
                .Append(",\"missing_samplers\":").Append(MissingSamplerCount)
                .Append(",\"source_changes\":").Append(SourceChangeCount)
                .Append(",\"drain_calls\":").Append(DrainCalls)
                .Append(",\"drained_events\":").Append(DrainedEventCount)
                .Append(",\"last_refusal\":\"").Append(JsonEscape(lastRefusal)).Append("\"")
                .Append(",\"latest_samples\":[");

            bool first = true;
            for (int i = 0; i < latestSamples.Length; i++)
            {
                ContactSampleDiagnostic sample = latestSamples[i];
                if (!sample.HasSample) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"hand\":\"").Append(sample.Hand)
                    .Append("\",\"finger\":\"").Append(sample.Finger)
                    .Append("\",\"object_id\":").Append(sample.ObjectId)
                    .Append(",\"target_id\":\"").Append(JsonEscape(sample.TargetId)).Append("\"")
                    .Append(",\"point_m\":[").Append(Number(sample.Point.x)).Append(',')
                    .Append(Number(sample.Point.y)).Append(',').Append(Number(sample.Point.z)).Append(']')
                    .Append(",\"normal\":[").Append(Number(sample.Normal.x)).Append(',')
                    .Append(Number(sample.Normal.y)).Append(',').Append(Number(sample.Normal.z)).Append(']')
                    .Append(",\"signed_distance_m\":").Append(Number(sample.SignedDistanceM))
                    .Append(",\"physical_key_clearance_m\":")
                    .Append(sample.PhysicalKeyClearanceM.HasValue ? Number(sample.PhysicalKeyClearanceM.Value) : "null")
                    .Append(",\"valid\":").Append(sample.Valid ? "true" : "false")
                    .Append(",\"candidate_selected\":").Append(sample.CandidateSelected ? "true" : "false")
                    .Append(",\"submit_accepted\":").Append(sample.SubmitAccepted ? "true" : "false")
                    .Append(",\"submit_refusal\":\"").Append(JsonEscape(sample.SubmitRefusal)).Append("\"")
                    .Append(",\"frame_timestamp\":").Append(Number(sample.FrameTimestamp))
                    .Append(",\"epoch\":").Append(sample.Epoch)
                    .Append(",\"revision\":").Append(sample.Revision)
                    .Append(",\"input_source\":\"").Append(JsonEscape(sample.InputSource)).Append("\"")
                    .Append(",\"pose_source\":\"").Append(JsonEscape(sample.PoseControlSource)).Append("\"")
                    .Append(",\"measured\":").Append(sample.Measured ? "true" : "false")
                    .Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string Number(float value) => float.IsNaN(value) || float.IsInfinity(value)
            ? "null" : value.ToString("R", CultureInfo.InvariantCulture);
        private static string Number(double value) => double.IsNaN(value) || double.IsInfinity(value)
            ? "null" : value.ToString("R", CultureInfo.InvariantCulture);

        private static string JsonEscape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"")
                .Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        }

        private static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
