using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Preview;
using Neuralife.VirtualHand.Interaction.Manipulation;
using Neuralife.VirtualHand.StreamTime;
using Neuralife.VirtualHand.Tracking;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp
{
    public enum ContactGraspReplayLayout
    {
        Separated = 0,
        LeftSphere = 1,
        BothSphere = 2,
        RightSphere = 3,
        LeftCube = 4,
        SeparatedCube = 5,
        LeftTripodSphere = 6,
        LeftPowerSphere = 7,
    }

    /// <summary>
    /// Non-owning R18 experiment adapter. It selects one deterministic geometry
    /// candidate per finger, submits it through VirtualHandHost, and maps only
    /// coordinator-authorized transitions through the existing preview mapper.
    /// It creates no contact state, grasp state, object ownership or physics.
    /// </summary>
    [DefaultExecutionOrder(20)]
    [DisallowMultipleComponent]
    public sealed class ContactGraspLabDriver : MonoBehaviour
    {
        public const string SchemaVersion = "neuralife.contact-grasp-trace/1.0.0";
        public const string SourceType = "REPLAY";
        const float ReplaySeparatedDistanceM = 0.02f;

        [Header("Production components")]
        public VirtualHandHost host;
        public HandInputRouter inputRouter;
        public XRHandsPoseProvider trackedProvider;
        public ElenaSkinContactSampler[] handSamplers = Array.Empty<ElenaSkinContactSampler>();
        public GraspGeometryTarget[] targets = Array.Empty<GraspGeometryTarget>();
        public PalmAcceptedObservationRecorder palmRuntimeRecorder;

        [Header("Optional authorized command consumer")]
        [Tooltip("Optional component implementing IGraspPreviewCommandSink. Commands are fanned out after the existing mapper validates them; this component receives no raw contacts or ownership authority.")]
        public MonoBehaviour additionalPreviewCommandSink;

        [Header("Replay placement policy")]
        [Tooltip("R18 keeps this enabled. Physical labs disable it so Rigidbody targets are never teleported to fingertips during runtime.")]
        public bool repositionTargetsForReplay = true;
        [Tooltip("R18 keeps this enabled. External deterministic labs disable it and set replay wrist poses explicitly.")]
        public bool configureReplayHandPlacement = true;
        [Tooltip("Optional replay-only policy: select an actual Elena skin vertex near the frozen FSM enter depth instead of the absolute closest vertex. Disabled by default so R18/H09 behavior is unchanged.")]
        public bool usePreferredReplayContactDepth;
        [Range(-0.02f, 0f)] public float preferredReplayContactDepthM = -0.0055f;
        public bool UseReplaySurfaceContact { get; set; }
        public const float ReplaySkinToleranceM = 0.0009f;

        [Header("Deterministic experiment")]
        public bool autoRun = true;
        [Min(0.02f)] public float autoStepIntervalS = 0.12f;
        public string exportRelativePath =
            "Assets/VirtualHand/Experiments/ContactGrasp/ContactGraspTrace.ndjson";

        [Header("Visualization")]
        public Transform[] contactPointMarkers = Array.Empty<Transform>();
        public LineRenderer[] contactNormalLines = Array.Empty<LineRenderer>();
        public TextMesh statusText;

        [Serializable]
        public sealed class TraceRecord
        {
            public string EvidenceBasis;
            public bool Touch, Swept, GripIntent;
            public int SweepVertex;
            public Vector3 SweepFromLocalM, SweepToLocalM;
            public int RenderFrame;
            public double ReceivedTime;
            public string RecordKind;
            public string ScenarioId;
            public string Phase;
            public string SampleId;
            public string SourceType;
            public string CoordinateFrame;
            public string Unit;
            public FingerContactHand Hand;
            public FingerContactFinger Finger;
            public bool HasFinger;
            public bool HasSourceObservation;
            public int ObjectId;
            public string TargetId;
            public long SourceEpoch;
            public long Revision;
            public double SourceTimestamp;
            public double DecisionTime;
            public ulong EventSequence;
            public ulong TransitionSequence;
            public ulong TriggeringEventSequence;
            public ulong CommandSequence;
            public bool GeometryValidity;
            public bool SubmissionAccepted;
            public FingerContactTruthSource ContactTruthSource;
            public Vector3 ContactPosition;
            public Vector3 ContactNormal;
            public float SignedDistanceM;
            public string ContactEvent;
            public string CancelReason;
            public string GraspTransition;
            public string GraspMode;
            public bool HasOwner;
            public string OwnerHand;
            public string ReceiverHand;
            public string PreviewCommand;
            public bool MapperAccepted;
            public string MapperRefusal;
            public bool HasMapperObservation;
            public FingerContactHand MapperObservationHand;
            public long MapperObservationEpoch;
            public long MapperObservationRevision;
            public bool Validity;
            public string InvalidReason;
            public int FixedStepIndex;
            public Vector3 HandSurfaceWorldM;
            public float MinimumSkinDistanceM;
            public float MinimumOtherSkinDistanceM;
            public bool SkinClearanceMeasured;
            public Vector3 WristPositionM;
            public Vector3 PalmPositionM;
            public string ParticipatingFingers;
        }

        sealed class ObservationContext
        {
            public bool Valid;
            public long Epoch;
            public long Revision;
            public double SourceTimestamp;
            public Pose PalmPose;
        }

        readonly struct Candidate
        {
            public readonly GraspGeometryTarget Target;
            public readonly ElenaSkinContactSampler.SkinSample Sample;

            public Candidate(GraspGeometryTarget target,
                             ElenaSkinContactSampler.SkinSample sample)
            {
                Target = target;
                Sample = sample;
            }
        }

        readonly struct AutoStage
        {
            public readonly string Scenario;
            public readonly string Phase;
            public readonly ContactGraspReplayLayout Layout;
            public readonly int Repeats;
            public readonly long LeftEpoch;
            public readonly long RightEpoch;
            public readonly bool Running;

            public AutoStage(string scenario, string phase,
                             ContactGraspReplayLayout layout, int repeats,
                             long leftEpoch = 1, long rightEpoch = 1,
                             bool running = true)
            {
                Scenario = scenario;
                Phase = phase;
                Layout = layout;
                Repeats = repeats;
                LeftEpoch = leftEpoch;
                RightEpoch = rightEpoch;
                Running = running;
            }
        }

        sealed class DeterministicReplaySource : ITrackedJointEpochSource
        {
            readonly TrackedJointSample[] _left = MakeJoints(-0.08f);
            readonly TrackedJointSample[] _right = MakeJoints(0.08f);
            bool _leftFresh;
            bool _rightFresh;
            public bool LastLeftTryFresh { get; private set; }
            public int LeftTryCount { get; private set; }

            public bool ValidateLeft(out string reason)
            {
                for (int i = 0; i < _left.Length; i++)
                {
                    Pose pose = _left[i].Pose;
                    if (!Finite(pose))
                    {
                        reason = string.Format(CultureInfo.InvariantCulture,
                            "invalid_joint_{0}:p={1:R},{2:R},{3:R};q={4:R},{5:R},{6:R},{7:R};q2={8:R}",
                            i, pose.position.x, pose.position.y, pose.position.z,
                            pose.rotation.x, pose.rotation.y, pose.rotation.z,
                            pose.rotation.w,
                            Quaternion.Dot(pose.rotation, pose.rotation));
                        return false;
                    }
                }
                reason = string.Empty;
                return true;
            }

            public double Timestamp { get; private set; }
            public bool IsRunning { get; private set; }
            public string TrackingOriginId => "contact-grasp-lab-origin";
            public string InputSource => "replay";
            public long LeftEpoch { get; private set; } = 1;
            public long RightEpoch { get; private set; } = 1;

            public void Publish(double timestamp, long leftEpoch, long rightEpoch,
                                bool running)
            {
                Timestamp = timestamp;
                LeftEpoch = leftEpoch;
                RightEpoch = rightEpoch;
                IsRunning = running;
                _leftFresh = _rightFresh = running;
            }

            public void SetWristX(float leftX, float rightX)
            {
                TranslateX(_left, leftX - _left[0].Pose.position.x);
                TranslateX(_right, rightX - _right[0].Pose.position.x);
            }

            public void SetWristPose(FingerContactHand hand, Pose target)
            {
                TransformJoints(hand == FingerContactHand.Left ? _left : _right, target);
            }

            public void SetFingerCurl(FingerContactHand hand,
                                      FingerContactFinger finger,
                                      float normalizedCurl)
            {
                TrackedJointSample[] joints = hand == FingerContactHand.Left
                    ? _left : _right;
                TrackedJoint[] chain = HandJointRetargeter.ChainOf((int)finger);
                if (chain.Length < 2)
                    throw new ArgumentOutOfRangeException(nameof(finger));

                Pose wrist = joints[(int)TrackedJoint.Wrist - 1].Pose;
                Quaternion wristRotation = NormalizeRotation(wrist.rotation);
                Vector3 reference = wristRotation * Vector3.up;
                Vector3 bendAxis = wristRotation * Vector3.right;
                Vector3 direction = Quaternion.AngleAxis(
                    90f * Mathf.Clamp01(normalizedCurl), bendAxis) * reference;
                var segmentLengths = new float[chain.Length - 1];
                for (int i = 0; i < segmentLengths.Length; i++)
                {
                    int parentIndex = (int)chain[i] - 1;
                    int childIndex = (int)chain[i + 1] - 1;
                    segmentLengths[i] = Vector3.Distance(
                        joints[parentIndex].Pose.position,
                        joints[childIndex].Pose.position);
                    if (!Finite(segmentLengths[i]) || segmentLengths[i] <= 1e-6f)
                        segmentLengths[i] = 0.018f;
                }

                // The public replay remains an official 26-joint source. Only
                // the selected finger chain changes: Wrist and Palm are left
                // byte-for-byte untouched, segment lengths are preserved, and
                // every parent orientation remains the routed wrist basis used
                // by HandJointRetargeter.FingerCurl.
                for (int i = 0; i < chain.Length - 1; i++)
                {
                    int parentIndex = (int)chain[i] - 1;
                    int childIndex = (int)chain[i + 1] - 1;
                    Pose parent = joints[parentIndex].Pose;
                    Pose child = joints[childIndex].Pose;
                    parent.rotation = wristRotation;
                    child.position = parent.position + direction * segmentLengths[i];
                    child.rotation = wristRotation;
                    joints[parentIndex].Pose = parent;
                    joints[childIndex].Pose = child;
                }
            }

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                if (side == SeatedHandSide.Left)
                {
                    samples = _left;
                    bool fresh = IsRunning && _leftFresh;
                    LastLeftTryFresh = fresh;
                    LeftTryCount++;
                    _leftFresh = false;
                    return fresh;
                }
                samples = _right;
                bool rightFresh = IsRunning && _rightFresh;
                _rightFresh = false;
                return rightFresh;
            }

            public long GetSourceEpoch(SeatedHandSide side) =>
                side == SeatedHandSide.Left ? LeftEpoch : RightEpoch;

            static void TranslateX(TrackedJointSample[] joints, float delta)
            {
                if (Mathf.Abs(delta) < 1e-8f) return;
                for (int i = 0; i < joints.Length; i++)
                {
                    Pose pose = joints[i].Pose;
                    pose.position.x += delta;
                    joints[i].Pose = pose;
                }
            }

            static void TransformJoints(TrackedJointSample[] joints, Pose target)
            {
                Pose current = joints[0].Pose;
                Quaternion targetRotation = NormalizeRotation(target.rotation);
                Quaternion currentRotation = NormalizeRotation(current.rotation);
                Quaternion deltaRotation = NormalizeRotation(targetRotation *
                    Quaternion.Inverse(currentRotation));
                for (int i = 0; i < joints.Length; i++)
                {
                    Pose pose = joints[i].Pose;
                    pose.position = target.position + deltaRotation *
                        (pose.position - current.position);
                    pose.rotation = NormalizeRotation(deltaRotation *
                        NormalizeRotation(pose.rotation));
                    joints[i].Pose = pose;
                }
            }

            static Quaternion NormalizeRotation(Quaternion value)
            {
                float normSquared = Quaternion.Dot(value, value);
                if (!Finite(normSquared) || normSquared < 1e-10f)
                    throw new InvalidOperationException(
                        "replay joint rotation must be finite and non-zero");
                float inverse = 1f / Mathf.Sqrt(normSquared);
                return new Quaternion(value.x * inverse, value.y * inverse,
                    value.z * inverse, value.w * inverse);
            }

            static TrackedJointSample[] MakeJoints(float wristX)
            {
                var joints = new TrackedJointSample[26];
                for (int i = 0; i < joints.Length; i++)
                {
                    int id = i + 1;
                    int finger = Mathf.Max(0, (id - 3) / 5);
                    int segment = Mathf.Max(0, (id - 3) % 5);
                    joints[i] = new TrackedJointSample
                    {
                        JointId = id,
                        Pose = new Pose(
                            new Vector3(wristX + (finger - 2) * 0.012f,
                                        0.03f + segment * 0.018f, 0f),
                            Quaternion.identity),
                        IsValid = true,
                    };
                }
                return joints;
            }
        }

        readonly List<TraceRecord> _records = new List<TraceRecord>();
        readonly List<FingerContactEvent> _lastContactEvents =
            new List<FingerContactEvent>();
        readonly List<GraspTransition> _lastGraspTransitions =
            new List<GraspTransition>();
        readonly ObservationContext[] _observations =
            { new ObservationContext(), new ObservationContext() };
        readonly ObservationContext[] _lastAcceptedObservations =
            { new ObservationContext(), new ObservationContext() };
        readonly int[] _replayContactEligibilityMasks = { 0x1f, 0x1f };
        readonly int[] _replayContactTargetObjectIds = { 0, 0 };
        readonly List<AcceptedRuntimeObservation> _acceptedPalmThisStep =
            new List<AcceptedRuntimeObservation>();
        readonly string[] _contactStates = new string[10];
        DeterministicReplaySource _source;
        ManualHandStreamClock _replayClock;
        RecordingGraspPreviewCommandSink _sink;
        IGraspPreviewCommandSink _commandSink;
        GraspConstraintCommandMapper _mapper;
        ContactGraspAcceptedDiagnostics _acceptedDiagnostics;
        GraspGeometryTarget[] _orderedTargets;
        AutoStage[] _autoStages;
        int _autoStageIndex;
        int _autoRepeatIndex;
        int _sampleSequence;
        double _sourceTimestamp;
        float _nextAutoStep;
        bool _initialized;
        bool _autoComplete;
        AuthorizedHandInputGrant _manualGraspGrant;
        VirtualHandHost _manualHost;
        ElenaSkinContactSampler[] _manualSamplers;
        Transform[] _manualWrists;
        public VirtualHandHost ActiveGraspHost => _manualHost ? _manualHost : host;
        GraspGeometryTarget[] _manualGraspTargets;
        int _manualFixedStep;
        public const string ManualGraspScenario = "FreeTabletopGrasp";

        public IReadOnlyList<TraceRecord> Records => _records;
        /// <summary>Host-owned contact events drained during the latest replay step.</summary>
        public IReadOnlyList<FingerContactEvent> LastContactEvents => _lastContactEvents;
        /// <summary>Coordinator-owned transitions drained during the latest replay step.</summary>
        public IReadOnlyList<GraspTransition> LastGraspTransitions => _lastGraspTransitions;
        public string LastReplayDiagnostic { get; private set; } = string.Empty;
        public IReadOnlyList<GraspPreviewCommand> PreviewCommands =>
            _sink?.Commands ?? Array.Empty<GraspPreviewCommand>();
        public ContactGraspAcceptedDiagnostics AcceptedDiagnostics =>
            _acceptedDiagnostics;
        public bool AutoComplete => _autoComplete;
        public bool CanUseManualRoute => host != null &&
            (host.AttachedTrackedSource == null || ReferenceEquals(host.AttachedTrackedSource, _source));

        void Start()
        {
            Initialize();
            _nextAutoStep = Time.time;
        }

        void OnDestroy()
        {
            if (host != null)
                host.AuthorizeDeterministicReplayContacts(false);
        }

        void OnDisable()
        {
            if (!_initialized)
                return;
            EndManualGrasp();

            // Replay capability belongs to this enabled experiment instance.
            // Detaching also resets provider epochs; a later enable therefore
            // runs Initialize and explicitly opts in from a clean route.
            if (host != null)
            {
                host.AuthorizeDeterministicReplayContacts(false);
                host.SetTrackedSource(null, trustedDevice: false);
            }
            foreach (ElenaSkinContactSampler sampler in handSamplers ??
                     Array.Empty<ElenaSkinContactSampler>())
                sampler?.InvalidateAcceptedSnapshot();
            palmRuntimeRecorder?.ClearAcceptedRuntimeObservations();
            _records.Clear();
            _source = null;
            _replayClock = null;
            _sink = null;
            _commandSink = null;
            _mapper = null;
            _acceptedDiagnostics = null;
            _acceptedPalmThisStep.Clear();
            _lastContactEvents.Clear();
            _lastGraspTransitions.Clear();
            _orderedTargets = null;
            _autoStages = null;
            _autoStageIndex = _autoRepeatIndex = _sampleSequence = 0;
            _sourceTimestamp = 0d;
            for (int i = 0; i < _lastAcceptedObservations.Length; i++)
                _lastAcceptedObservations[i].Valid = false;
            _replayContactEligibilityMasks[0] = 0x1f;
            _replayContactEligibilityMasks[1] = 0x1f;
            _replayContactTargetObjectIds[0] = 0;
            _replayContactTargetObjectIds[1] = 0;
            _autoComplete = false;
            _initialized = false;
        }

        void Update()
        {
            if (!autoRun || _autoComplete || Time.time < _nextAutoStep)
                return;
            _nextAutoStep = Time.time + Mathf.Max(0.02f, autoStepIntervalS);
            RunNextAutoStep();
        }

        public void Initialize()
        {
            if (_initialized)
                return;
            if (host == null)
                host = GetComponentInChildren<VirtualHandHost>(true);
            if (host == null)
                throw new InvalidOperationException("contact_grasp_host_missing");
            if (inputRouter == null)
                inputRouter = host.inputRouter != null ? host.inputRouter :
                    host.GetComponent<HandInputRouter>();
            if (trackedProvider == null && inputRouter != null)
                trackedProvider = inputRouter.TrackedSource;
            if (inputRouter == null || trackedProvider == null)
                throw new InvalidOperationException("contact_grasp_routing_missing");

            handSamplers = (handSamplers ?? Array.Empty<ElenaSkinContactSampler>())
                .Where(value => value != null).OrderBy(value => (int)value.hand).ToArray();
            if (handSamplers.Length != 2 || handSamplers[0].hand != FingerContactHand.Left ||
                handSamplers[1].hand != FingerContactHand.Right)
                throw new InvalidOperationException("exactly_one_sampler_per_hand_required");
            foreach (ElenaSkinContactSampler sampler in handSamplers)
                if (!sampler.TryResolve(out string reason))
                    throw new InvalidOperationException(sampler.hand + "_sampler:" + reason);

            _orderedTargets = (targets ?? Array.Empty<GraspGeometryTarget>())
                .Where(value => value != null)
                .OrderBy(value => value.objectId)
                .ThenBy(value => value.targetId, StringComparer.Ordinal).ToArray();
            if (_orderedTargets.Length < 3 ||
                _orderedTargets.Select(value => value.objectId).Distinct().Count() !=
                _orderedTargets.Length)
                throw new InvalidOperationException("sphere_cube_cylinder_targets_required");

            _source = new DeterministicReplaySource();
            // This experiment consumes a declared replay timeline. Stream
            // liveness must therefore advance with that same timeline rather
            // than editor wall time: BakeMesh-heavy evidence steps can exceed
            // the 250 ms live-device timeout even though every replay sample is
            // contiguous. A fresh manual clock is installed before attaching
            // the new source on every reset/re-initialization.
            _replayClock = new ManualHandStreamClock();
            trackedProvider.SetStreamClock(_replayClock);
            host.SetTrackedSource(_source, trustedDevice: false);
            host.AuthorizeDeterministicReplayContacts(true);
            _sink = new RecordingGraspPreviewCommandSink();
            if (additionalPreviewCommandSink != null &&
                !(additionalPreviewCommandSink is IGraspPreviewCommandSink))
                throw new InvalidOperationException(
                    "additional_preview_sink_must_implement_IGraspPreviewCommandSink");
            _commandSink = additionalPreviewCommandSink is IGraspPreviewCommandSink extra
                ? new CompositeGraspPreviewCommandSink(_sink, extra)
                : (IGraspPreviewCommandSink)_sink;
            _mapper = new GraspConstraintCommandMapper(_commandSink);
            _acceptedDiagnostics = new ContactGraspAcceptedDiagnostics(
                _orderedTargets);
            _autoStages = RequiredStages();
            for (int i = 0; i < _contactStates.Length; i++)
                _contactStates[i] = "Free";
            _replayContactEligibilityMasks[0] = 0x1f;
            _replayContactEligibilityMasks[1] = 0x1f;
            _replayContactTargetObjectIds[0] = 0;
            _replayContactTargetObjectIds[1] = 0;
            _initialized = true;
        }

        /// <summary>
        /// Detach ONLY the replay source this experiment created, so a
        /// presentation mode can hand the tracked route to an authorized
        /// software lane. A route this lab does not own — in particular a
        /// trusted device — is never cleared: the call returns false and the
        /// caller must refuse instead of forcing a global clear.
        /// The component stays enabled; no re-initialisation is triggered here,
        /// so a later <see cref="ActivateOwnedReplaySource"/> reuses the same
        /// source identity rather than minting a second one.
        /// </summary>
        public bool DeactivateOwnedReplaySource()
        {
            if (host == null)
                return false;
            if (host.AttachedTrackedSource == null)
            {
                // Already exclusive. Replay contact authority must still be
                // revoked so a stale grant cannot outlive the detach.
                host.AuthorizeDeterministicReplayContacts(false);
                return true;
            }
            if (!_initialized || _source == null)
                return false; // an initialized lab that never registered is not the owner
            if (!host.TryDetachTrackedSource(_source))
                return false; // foreign or measured route: not ours to clear
            host.AuthorizeDeterministicReplayContacts(false);
            return true;
        }

        /// <summary>
        /// Re-claim the tracked route with this experiment's own replay source
        /// and give it a fresh stream clock, so re-priming after a pause cannot
        /// reverse the previous clock. Returns false when another source owns
        /// the route; the caller must not steal it.
        /// </summary>
        public bool ActivateOwnedReplaySource()
        {
            Initialize();
            if (host == null || _source == null || trackedProvider == null)
                return false;
            if (ReferenceEquals(host.AttachedTrackedSource, _source))
                return true;
            if (host.AttachedTrackedSource != null)
                return false; // someone else's route
            _replayClock = new ManualHandStreamClock();
            trackedProvider.SetStreamClock(_replayClock);
            host.SetTrackedSource(_source, trustedDevice: false);
            host.AuthorizeDeterministicReplayContacts(true);
            return true;
        }

        /// <summary>
        /// Sets one deterministic replay wrist pose without bypassing the
        /// provider/router path. Physical experiments use this only when
        /// <see cref="configureReplayHandPlacement"/> is disabled.
        /// </summary>
        public void SetReplayHandPose(FingerContactHand hand, Pose pose)
        {
            Initialize();
            if (!Finite(pose))
                throw new ArgumentException("replay wrist pose must be finite", nameof(pose));
            _source.SetWristPose(hand, pose);
        }

        /// <summary>
        /// Changes one deterministic replay finger without bypassing the
        /// provider/router/rig path. Wrist and Palm joint samples are not
        /// modified; the resulting 20-channel pose is still authored only by
        /// <see cref="HandInputRouter"/>.
        /// </summary>
        public void SetReplayFingerCurl(FingerContactHand hand,
                                        FingerContactFinger finger,
                                        float normalizedCurl)
        {
            Initialize();
            if ((uint)hand > (uint)FingerContactHand.Right)
                throw new ArgumentOutOfRangeException(nameof(hand));
            if ((uint)finger > (uint)FingerContactFinger.Little)
                throw new ArgumentOutOfRangeException(nameof(finger));
            if (!Finite(normalizedCurl))
                throw new ArgumentOutOfRangeException(nameof(normalizedCurl));
            _source.SetFingerCurl(hand, finger, normalizedCurl);
        }

        /// <summary>
        /// Declares which fingers in a deterministic experiment are eligible
        /// to submit inferred geometry during the next replay step. Disabled
        /// fingers submit an explicit finite separation sample through
        /// VirtualHandHost, so release, re-entry debounce and ownership still
        /// come exclusively from the existing contact state machine and
        /// coordinator. Production/device input does not use this
        /// experiment-only seam.
        /// </summary>
        public void SetReplayContactEligibilityMask(FingerContactHand hand,
                                                     int fingerMask)
        {
            Initialize();
            if ((uint)hand > (uint)FingerContactHand.Right)
                throw new ArgumentOutOfRangeException(nameof(hand));
            if ((fingerMask & ~0x1f) != 0)
                throw new ArgumentOutOfRangeException(nameof(fingerMask));
            _replayContactEligibilityMasks[(int)hand] = fingerMask;
        }

        /// <summary>
        /// Restricts deterministic replay contact candidates to one stable
        /// object identity. Zero restores the normal all-target competition.
        /// This does not create contacts or ownership; the selected real Elena
        /// sample still passes through the sole Host/FSM/coordinator chain.
        /// </summary>
        public void SetReplayContactTargetObjectId(FingerContactHand hand,
                                                    int objectId)
        {
            Initialize();
            if ((uint)hand > (uint)FingerContactHand.Right)
                throw new ArgumentOutOfRangeException(nameof(hand));
            if (objectId < 0 || objectId > 0 &&
                !_orderedTargets.Any(value => value.objectId == objectId))
                throw new ArgumentOutOfRangeException(nameof(objectId));
            _replayContactTargetObjectIds[(int)hand] = objectId;
        }

        /// <summary>
        /// Returns the current routed palm observation accepted during the
        /// latest replay step. A previous-epoch or pre-loss pose is never
        /// returned as a live anchor update.
        /// </summary>
        public bool TryGetLatestAuthorizedPalm(FingerContactHand hand,
                                                out GraspObservationIdentity identity,
                                                out Pose palmPose,
                                                out double sourceTimestamp)
        {
            if ((uint)hand > (uint)FingerContactHand.Right)
                throw new ArgumentOutOfRangeException(nameof(hand));
            ObservationContext context = _observations[(int)hand];
            identity = context.Valid
                ? new GraspObservationIdentity(hand, context.Epoch, context.Revision)
                : default;
            palmPose = context.PalmPose;
            sourceTimestamp = context.SourceTimestamp;
            return context.Valid;
        }

        // Optional manual desk policy, evaluated only after all current samples exist.
        // A policy may narrow the host's support masks but never create contacts.
        public Func<FingerContactHand,int,int> ManualCandidateSelector;

        public readonly struct ManualGraspProximity
        {
            public bool ValidSkinClearance => ManualSkinRefusal(true,MinimumSkinDistanceM).Length==0;
            internal readonly ElenaSkinContactSampler.SkinSample[] _samples;
            internal readonly float OtherSkin;
            public readonly float MinimumSkinDistanceM;
            public readonly int SupportMask;
            public readonly string RejectionReason;

            internal ManualGraspProximity(ElenaSkinContactSampler.SkinSample[] samples,
                float minimumSkinDistanceM, int supportMask, string rejectionReason, float otherSkin)
            {
                _samples = samples;
                OtherSkin = otherSkin;
                MinimumSkinDistanceM = minimumSkinDistanceM;
                SupportMask = supportMask;
                RejectionReason = rejectionReason;
            }

            public ElenaSkinContactSampler.SkinSample Sample(int digit) => _samples[digit];
            public float DistanceM(FingerContactFinger finger) =>
                _samples == null ? float.NaN : _samples[(int)finger].Surface.SignedDistanceM;
        }

        ManualGraspProximity?[,] _manualProximity;
        internal struct SurfaceHistory
        {
            internal int Instance, ObjectId;
            internal double Stamp;
            internal bool Continues(GraspGeometryTarget target, long epoch, long revision, int step, double stamp)
            {
                return target && Instance==target.GetInstanceID() && ObjectId==target.objectId &&
                    Epoch==epoch && Step>0 && Step+1==step && revision==Revision+1 &&
                    stamp>Stamp && stamp-Stamp<=.15;
            }
            public long Epoch, Revision;
            public int Step, Vertex;
            public bool Touch;
            public Vector3 Point;
        }
        SurfaceHistory[,,] _history;
        readonly long[] _seenEpoch = new long[2], _seenRevision = new long[2];
        public readonly bool[] ManualIntent = { true, true };

        void ObserveSurface(int slot, GraspGeometryTarget target, ElenaSkinContactSampler.SkinSample[] skin,
            FingerContactHand hand, long epoch, long revision, double stamp, int supports, string refusal)
        {
            for (int d=0; d<skin.Length; d++)
            {
                var sample=skin[d];
                ref var old=ref _history[(int)hand,slot,d];
                bool continuous=old.Continues(target,epoch,revision,_manualFixedStep,stamp);
                float gap=sample.Surface.SignedDistanceM;
                bool touch=sample.Valid && gap>=-.002f &&
                    gap <= (old.Touch && continuous ?
                        VirtualHandHost.ManualContactExitM : VirtualHandHost.ManualContactEnterM);
                Vector3 local=target.transform.InverseTransformPoint(sample.HandSurfaceWorldM);
                Vector3 end=local;
                if(continuous && old.Vertex!=sample.SourceVertexIndex)
                {
                    if(_manualSamplers[(int)hand].TryReadSnapshotVertex(epoch,revision,old.Vertex,d,out var now))
                        end=target.transform.InverseTransformPoint(now);
                    else continuous=false;
                }
                bool swept=sample.Valid && continuous && !old.Touch && !touch &&
                    (end-old.Point).sqrMagnitude>.000004f &&
                    target.SweptTouch(old.Point,end,VirtualHandHost.ManualContactEnterM);
                if (touch || (continuous && old.Touch) || swept || gap < -.002f)
                {
                    var row=GeometryRow(ManualGraspScenario,"manual",stamp,epoch,revision,new Candidate(target,sample),gap,false);
                    row.RecordKind="surface_observation";
                    row.SourceType="MANUAL";
                    row.EvidenceBasis="skin_vertex";
                    row.Touch=touch;
                    row.Swept=swept;
                    if(swept)
                    {
                        row.SweepVertex=old.Vertex;
                        row.SweepFromLocalM=old.Point;
                        row.SweepToLocalM=end;
                    }
                    row.GripIntent=ManualIntent[(int)hand];
                    row.ContactEvent=!sample.Valid || gap<-.002f ? "Anomaly" :
                        touch ? (old.Touch && continuous ? "Stay" : "Touch") :
                        swept ? "SweptTouch" : "Exit";
                    row.Validity=sample.Valid;
                    row.HandSurfaceWorldM=sample.HandSurfaceWorldM;
                    row.ContactPosition=sample.Surface.SurfaceWorldM;
                    row.ContactNormal=sample.Surface.SurfaceNormalWorld;
                    row.RenderFrame=Time.frameCount;
                    row.ReceivedTime=Time.realtimeSinceStartupAsDouble;
                    row.InvalidReason=refusal.Length!=0 ? refusal :
                        touch && (supports & (1<<d))==0 ? "finger_without_opposing_support" : "";
                    _records.Add(row);
                }
                old=sample.Valid ? new SurfaceHistory { Epoch=epoch,Revision=revision,Step=_manualFixedStep,
                    Instance=target.GetInstanceID(),ObjectId=target.objectId,Stamp=stamp,
                    Point=local,Vertex=sample.SourceVertexIndex,Touch=touch } : default;
            }
        }

        public bool TryGetManualGraspProximity(FingerContactHand hand, int objectId, out ManualGraspProximity proximity)
        {
            proximity = default;
            if (_manualProximity == null || (uint)hand > (uint)FingerContactHand.Right)
                return false;
            for (int i = 0; i < _manualGraspTargets.Length; i++)
            {
                if (_manualGraspTargets[i].objectId == objectId &&
                    _manualProximity[(int)hand, i] is ManualGraspProximity latest)
                {
                    proximity = latest;
                    return true;
                }
            }
            return false;
        }

        public bool BeginManualGrasp(VirtualHandHost manualHost, AuthorizedHandInputGrant grant,
            ElenaSkinContactSampler[] samplers, Transform[] wrists, GraspGeometryTarget[] manualTargets)
        {
            if (!_initialized || _manualGraspGrant != null || !manualHost || grant == null ||
                manualTargets == null || manualTargets.Length == 0 ||
                !manualHost.SetManualGraspContactGrant(grant, articulatedWrist: true))
                return false;
            _manualHost = manualHost;
            _manualSamplers = samplers;
            _manualWrists = wrists;
            _manualGraspGrant = grant;
            _manualGraspTargets = manualTargets;
            _history=new SurfaceHistory[2,manualTargets.Length,5];
            _seenEpoch[0]=_seenEpoch[1]=long.MinValue;

            _manualProximity = new ManualGraspProximity?[2, manualTargets.Length];
            _records.Clear();
            _sampleSequence = 0;
            _mapper = new GraspConstraintCommandMapper(_commandSink);
            manualHost.DrainGraspTransitions();
            manualHost.DrainFingerContactEvents();
            foreach (var observation in _lastAcceptedObservations)
                observation.Valid = false;
            foreach (var sampler in samplers)
                sampler.InvalidateAcceptedSnapshot();
            return true;
        }

        public void EndManualGrasp()
        {
            if (_manualGraspGrant == null)
                return;
            _manualHost.SetManualGraspContactGrant(null);
            ClearStepObservations();
            if (_mapper != null)
                ProcessHostOutputs(ManualGraspScenario, "exit");
            _manualGraspGrant = null;
            _manualProximity = null;
            _manualGraspTargets = null;
            _manualHost = null;
            _manualSamplers = null;
            _manualWrists = null;
            _manualFixedStep = 0;
        }

        int pairedSupport;
        public bool StepManualGrasp(int fixedStep,int previousPair=0)
        {
            if (!isActiveAndEnabled || _manualGraspGrant == null || _mapper == null)
                return false;
            if (fixedStep <= _manualFixedStep) return false;
            _manualFixedStep = fixedStep;
            pairedSupport=previousPair;
            ClearStepObservations();
            Array.Clear(_manualProximity, 0, _manualProximity.Length);
            CaptureManualGrasp(FingerContactHand.Left);
            CaptureManualGrasp(FingerContactHand.Right);
            ProcessHostOutputs(ManualGraspScenario, "manual");
            return true;
        }

        void CaptureManualGrasp(FingerContactHand hand)
        {
            const string phase = "manual";
            bool left = hand == FingerContactHand.Left;
            var side = left ? SeatedHandSide.Left : SeatedHandSide.Right;
            bool routed = _manualHost.TryGetManualGraspObservation(side, _manualGraspGrant,
                out long epoch, out long revision, out double timestamp);
            var observation = BaseRow("hand_sample", ManualGraspScenario, phase, hand);
            observation.HasSourceObservation = observation.Validity = routed;
            observation.SourceEpoch = epoch;
            observation.Revision = revision;
            observation.SourceTimestamp = timestamp;
            if (!routed)
            {
                observation.InvalidReason = "no_authorized_manual_wrist_and_fingers";
                _records.Add(observation);
                return;
            }

            if (_seenEpoch[(int)hand]>epoch ||
                (_seenEpoch[(int)hand]==epoch && revision<=_seenRevision[(int)hand]))
            {
                observation.Validity=false;
                observation.InvalidReason="stale_manual_observation";
                _records.Add(observation);
                return;
            }
            _seenEpoch[(int)hand]=epoch;
            _seenRevision[(int)hand]=revision;
            ElenaSkinContactSampler sampler = _manualSamplers[(int)hand];
            StorePalm(hand, sampler.PalmReference, epoch, revision, timestamp);
            observation.WristPositionM = _manualWrists[(int)hand].position;
            observation.PalmPositionM = _observations[(int)hand].PalmPose.position;
            _records.Add(observation);

            GraspGeometryTarget selected = null;
            ElenaSkinContactSampler.SkinSample[] selectedSamples = null;
            string selectedRejection = string.Empty;
            float selectedSkin = float.NaN;
            float selectedOtherSkin = float.NaN;
            float bestDistance = float.PositiveInfinity;
            int selectedSupportMask = 0;
            bool selectedOwned = false;
            for (int i = 0; i < _manualGraspTargets.Length; i++)
            {
                GraspGeometryTarget target = _manualGraspTargets[i];
                bool owned = _manualHost.GraspCoordinator.TryGetOwner(target.objectId, out var owner)
                             && owner == hand;
                // The other handle is a second validated support, never a second owner.
                // Use exit hysteresis only after a paired step on this same binding.
                bool retaining=owned || (target.gripSpacingM>0 && target.objectId==pairedSupport &&
                    _manualHost.GraspCoordinator.TryGetOwner(target.objectId,out _));
                float supportGap = retaining ? VirtualHandHost.ManualContactExitM : VirtualHandHost.ManualContactEnterM;
                float oppositionLimit = retaining ? -0.1f : -0.4f;
                bool sampled = sampler.TrySampleObjectClearance(target, epoch, revision,
                    out var samples, out float closest, out float otherSkin, out int mask,
                    supportGap, oppositionLimit);
                string rejection = ManualSkinRefusal(sampled,closest);
                if (rejection.Length != 0)
                    mask = 0;
                if (sampled)
                    ObserveSurface(i,target,samples,hand,epoch,revision,timestamp,mask,rejection);
                if (!ManualIntent[(int)hand]) { mask=0; rejection="grip_input_open"; }
                if (sampled)
                    _manualProximity[(int)hand, i] = new ManualGraspProximity(samples, closest, mask, rejection, otherSkin);
                float distance = float.PositiveInfinity;
                if (sampled)
                {
                    for (int finger = 1; finger < samples.Length; finger++)
                        if (mask == 0 || (mask & (1 << finger)) != 0)
                            distance = Mathf.Min(distance, samples[finger].Surface.SignedDistanceM);
                    distance = Mathf.Max(distance, samples[0].Surface.SignedDistanceM);
                }
                if(selected && !PreferManualCandidate(owned,mask,distance,target.objectId,
                    selectedOwned,selectedSupportMask,bestDistance,selected.objectId)) continue;
                selected = target;
                selectedSamples = samples;
                selectedRejection = rejection;
                selectedSkin = closest;
                selectedOtherSkin = otherSkin;
                bestDistance = distance;
                selectedSupportMask = mask;
                selectedOwned = owned;
            }

            if (ManualCandidateSelector != null)
            {
                int choice = ManualCandidateSelector(hand, _manualFixedStep);
                selectedSupportMask = 0;
                selectedRejection = "manual_policy_refused";
                for (int i = 0; i < _manualGraspTargets.Length; ++i)
                {
                    if (_manualGraspTargets[i].objectId != choice ||
                        !(_manualProximity[(int)hand, i] is ManualGraspProximity p)) continue;
                    selected = _manualGraspTargets[i];
                    selectedSamples = p._samples;
                    selectedSkin = p.MinimumSkinDistanceM;
                    selectedOtherSkin = p.OtherSkin;
                    selectedSupportMask = p.SupportMask;
                    selectedRejection = p.RejectionReason;
                    break;
                }
            }

            if (selectedSamples == null)
                return;

            for (int finger = 0; finger < selectedSamples.Length; finger++)
            {
                var skin = selectedSamples[finger];
                var candidate = new Candidate(selected, skin);
                // Close fingertips count only when their measured patch is
                // opposed. Feed separated fingers through the same FSM for Up.
                bool supported = (selectedSupportMask & (1 << finger)) != 0;
                string rejection = selectedRejection;
                if (rejection.Length == 0 && !supported &&
                    skin.Surface.SignedDistanceM <= VirtualHandHost.ManualContactEnterM)
                    rejection = "finger_without_opposing_support";
                bool accepted = _manualHost.SubmitManualGraspContact(
                    new FingerContactSample
                    {
                        Hand = hand,
                        Finger = (FingerContactFinger)finger,
                        ObjectId = selected.objectId,
                        SignedDistance = skin.Surface.SignedDistanceM,
                        Point = skin.Surface.SurfaceWorldM,
                        Normal = skin.Surface.SurfaceNormalWorld,
                        Valid = skin.Valid && rejection.Length == 0,
                        TruthSource = FingerContactTruthSource.InferredContact,
                    }, epoch, revision, _manualGraspGrant);
                var row = GeometryRow(ManualGraspScenario, phase, timestamp, epoch, revision,
                    candidate, skin.Surface.SignedDistanceM, accepted);
                row.HandSurfaceWorldM = skin.HandSurfaceWorldM;
                row.MinimumSkinDistanceM = selectedSkin;
                row.MinimumOtherSkinDistanceM = selectedOtherSkin;
                row.SkinClearanceMeasured = Finite(selectedSkin);
                if (rejection.Length != 0)
                {
                    row.Validity = false;
                    row.InvalidReason = rejection;
                }
                _records.Add(row);
            }
        }

        // Raw surfaces have already been recorded for every prop. Only
        // this winner enters the host, whose debounce is keyed by object.
        internal static string ManualSkinRefusal(bool sampled,float closest) =>
            !sampled || float.IsNaN(closest) || float.IsInfinity(closest) ? "invalid_skin_sample" :
            closest < -0.002f ? "skin_penetration_over_2mm" : string.Empty;

        internal static bool PreferManualCandidate(bool owned,int mask,float gap,int id,
            bool currentOwned,int currentMask,float currentGap,int currentId)
        {
            if(owned!=currentOwned) return owned;
            if((mask!=0)!=(currentMask!=0)) return mask!=0;
            if(gap!=currentGap) return gap<currentGap;
            return id<currentId;
        }

        void ClearStepObservations()
        {
            foreach (var observation in _observations)
                observation.Valid = false;
            _acceptedPalmThisStep.Clear();
            _lastContactEvents.Clear();
            _lastGraspTransitions.Clear();
        }

        void StorePalm(FingerContactHand hand, Transform palm, long epoch, long revision,
                       double timestamp)
        {
            ObservationContext current = _observations[(int)hand];
            ObservationContext latest = _lastAcceptedObservations[(int)hand];
            current.Valid = latest.Valid = true;
            current.Epoch = latest.Epoch = epoch;
            current.Revision = latest.Revision = revision;
            current.SourceTimestamp = latest.SourceTimestamp = timestamp;
            current.PalmPose = latest.PalmPose = new Pose(palm.position, palm.rotation);
        }

        public bool StepReplay(string scenarioId, string phase,
                               ContactGraspReplayLayout layout,
                               double sourceTimestamp, long leftEpoch = 1,
                               long rightEpoch = 1, bool running = true)
        {
            Initialize();
            if (!Finite(sourceTimestamp) || sourceTimestamp < 0d)
                throw new ArgumentOutOfRangeException(nameof(sourceTimestamp));
            _replayClock.Advance(sourceTimestamp);
            ClearStepObservations();
            if (configureReplayHandPlacement)
                ConfigureReplayHandPlacement(layout);
            _source.Publish(sourceTimestamp, leftEpoch, rightEpoch, running);
            bool polled = trackedProvider.PollFromSource();
            inputRouter.RouteInput(1f / 60f);
            // Complete the pose in this physics observation. Rendering the
            // new wrist later in Update would pair it with older skin geometry.
            if (UseReplaySurfaceContact)
                inputRouter.controllerPair?.ApplyBeforeRenderWristSamples(default, default);
            bool leftRouted = inputRouter.TryGetRoutedFrame(SeatedHandSide.Left,
                out _, out long leftRoutedEpoch, out long leftRoutedRevision,
                out _);
            bool leftFresh = inputRouter.IsFreshRoutedSample(SeatedHandSide.Left);
            HandTrackingFrame latestLeft = trackedProvider.GetFrame(
                SeatedHandSide.Left);
            bool sourceValid = _source.ValidateLeft(out string sourceReason);
            if (running && repositionTargetsForReplay)
                ApplyLayout(layout);

            bool captured = false;
            if (running)
            {
                captured |= CaptureHand(FingerContactHand.Left, scenarioId, phase);
                captured |= CaptureHand(FingerContactHand.Right, scenarioId, phase);
            }
            LastReplayDiagnostic = string.Format(CultureInfo.InvariantCulture,
                "poll={0};provider_revision={1};routed={2};routed_epoch={3};" +
                "routed_revision={4};fresh={5};captured={6};frame={7};" +
                "source_running={8};source_left_fresh={9};source_left_tries={10};" +
                "frame_timestamp={11:R};frame_any_joint={12};typed={13};" +
                "payload={14};source_valid={15};source_reason={16}",
                polled, trackedProvider.AcceptedSamples(SeatedHandSide.Left),
                leftRouted, leftRoutedEpoch, leftRoutedRevision, leftFresh,
                captured, Time.frameCount, _source.IsRunning,
                _source.LastLeftTryFresh, _source.LeftTryCount,
                latestLeft.timestamp, latestLeft.AnyJointValid,
                trackedProvider.IsTypedPayloadValid(SeatedHandSide.Left),
                trackedProvider.IsPayloadValid(SeatedHandSide.Left), sourceValid,
                sourceReason);
            ProcessHostOutputs(scenarioId, phase);
            UpdateStatus(scenarioId, phase);
            return captured;
        }

        public string BuildNdjson()
        {
            var builder = new StringBuilder(_records.Count * 512);
            foreach (TraceRecord record in _records)
                builder.Append(Serialize(record)).Append('\n');
            return builder.ToString();
        }

        public string Export(string absolutePath)
        {
            if (string.IsNullOrWhiteSpace(absolutePath))
                throw new ArgumentException("export path is required", nameof(absolutePath));
            string directory = Path.GetDirectoryName(absolutePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(absolutePath, BuildNdjson(), new UTF8Encoding(false));
            return absolutePath;
        }

        [ContextMenu("Export Contact Grasp Trace")]
        public void ExportConfiguredPath()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            Export(Path.GetFullPath(Path.Combine(root, exportRelativePath)));
        }

        void RunNextAutoStep()
        {
            if (_autoStageIndex >= _autoStages.Length)
            {
                _autoComplete = true;
                ExportConfiguredPath();
                palmRuntimeRecorder?.ExportConfiguredPath();
                return;
            }
            AutoStage stage = _autoStages[_autoStageIndex];
            _sourceTimestamp += 1d / 60d;
            StepReplay(stage.Scenario, stage.Phase, stage.Layout, _sourceTimestamp,
                stage.LeftEpoch, stage.RightEpoch, stage.Running);
            _autoRepeatIndex++;
            if (_autoRepeatIndex >= stage.Repeats)
            {
                _autoRepeatIndex = 0;
                _autoStageIndex++;
            }
        }

        bool CaptureHand(FingerContactHand hand, string scenario, string phase)
        {
            SeatedHandSide side = hand == FingerContactHand.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!host.TryGetContactFrame(side, out HandTrackingFrame frame,
                                         out long epoch, out long revision))
                return false;

            ElenaSkinContactSampler sampler = handSamplers[(int)hand];
            int restrictedObjectId = _replayContactTargetObjectIds[(int)hand];
            float surfaceClearance = float.NaN;
            float otherSkinClearance = float.NaN;
            var batches = new Dictionary<GraspGeometryTarget,
                ElenaSkinContactSampler.SkinSample[]>();
            foreach (GraspGeometryTarget target in _orderedTargets)
            {
                if (UseReplaySurfaceContact && target.objectId != restrictedObjectId)
                    continue;
                ElenaSkinContactSampler.SkinSample[] batch;
                if (UseReplaySurfaceContact)
                    sampler.TrySampleObjectClearance(target, epoch, revision,
                        out batch, out surfaceClearance, out otherSkinClearance, out _);
                else if (usePreferredReplayContactDepth)
                    sampler.TrySampleAllSurfacesNearSignedDistance(target, epoch,
                        revision, preferredReplayContactDepthM, out batch);
                else
                    sampler.TrySampleAllClosestSurfaces(target, epoch, revision,
                        out batch);
                batches.Add(target, batch);
            }

            StorePalm(hand, sampler.PalmReference, epoch, revision, frame.timestamp);

            for (int finger = 0; finger < 5; finger++)
            {
                Candidate? best = null;
                foreach (GraspGeometryTarget target in _orderedTargets)
                {
                    if (restrictedObjectId > 0 &&
                        target.objectId != restrictedObjectId)
                        continue;
                    if (!batches.TryGetValue(target, out var batch))
                        continue;
                    ElenaSkinContactSampler.SkinSample sample = batch[finger];
                    if (!sample.Valid || !sample.Surface.GeometryValid)
                        continue;
                    var candidate = new Candidate(target, sample);
                    if (!best.HasValue || IsBetter(candidate, best.Value))
                        best = candidate;
                }

                bool accepted;
                TraceRecord row;
                if (best.HasValue)
                {
                    Candidate candidate = best.Value;
                    bool contactEligible =
                        (_replayContactEligibilityMasks[(int)hand] &
                         (1 << finger)) != 0;
                    bool validSurface = !UseReplaySurfaceContact ||
                        surfaceClearance >= -ReplaySkinToleranceM && otherSkinClearance > 0f;
                    var input = new FingerContactSample
                    {
                        Hand = hand,
                        Finger = (FingerContactFinger)finger,
                        ObjectId = candidate.Target.objectId,
                        SignedDistance = contactEligible
                            ? candidate.Sample.Surface.SignedDistanceM
                            : Mathf.Max(ReplaySeparatedDistanceM,
                                candidate.Sample.Surface.SignedDistanceM),
                        Point = candidate.Sample.Surface.SurfaceWorldM,
                        Normal = candidate.Sample.Surface.SurfaceNormalWorld,
                        Valid = validSurface,
                        TruthSource = FingerContactTruthSource.InferredContact,
                    };
                    accepted = UseReplaySurfaceContact
                        ? host.SubmitReplaySurfaceContact(input, epoch, revision)
                        : host.SubmitFingerContact(input, epoch, revision);
                    row = GeometryRow(scenario, phase, frame.timestamp, epoch, revision,
                        candidate, UseReplaySurfaceContact ? candidate.Sample.Surface.SignedDistanceM :
                            input.SignedDistance, accepted);
                    if (UseReplaySurfaceContact)
                    {
                        row.HandSurfaceWorldM = candidate.Sample.HandSurfaceWorldM;
                        row.MinimumSkinDistanceM = surfaceClearance;
                        row.MinimumOtherSkinDistanceM = otherSkinClearance;
                        row.SkinClearanceMeasured = Finite(surfaceClearance);
                        row.Validity = validSurface;
                        if (!validSurface)
                            row.InvalidReason = "skin_crosses_prop_surface";
                    }
                }
                else
                {
                    var input = new FingerContactSample
                    {
                        Hand = hand,
                        Finger = (FingerContactFinger)finger,
                        Valid = false,
                        TruthSource = FingerContactTruthSource.InferredContact,
                    };
                    accepted = UseReplaySurfaceContact
                        ? host.SubmitReplaySurfaceContact(input, epoch, revision)
                        : host.SubmitFingerContact(input, epoch, revision);
                    row = BaseRow("geometry", scenario, phase, hand);
                    row.HasFinger = true;
                    row.Finger = (FingerContactFinger)finger;
                    row.HasSourceObservation = true;
                    row.SourceEpoch = epoch;
                    row.Revision = revision;
                    row.SourceTimestamp = frame.timestamp;
                    row.ContactTruthSource = input.TruthSource;
                    row.SubmissionAccepted = accepted;
                    row.Validity = false;
                    row.InvalidReason = "no_valid_surface_candidate";
                }
                _records.Add(row);
                UpdateContactVisual(hand, finger, best);
            }

            if (palmRuntimeRecorder != null)
            {
                GraspGeometryTarget relativeTarget = _orderedTargets
                    .OrderBy(value => Vector3.Distance(value.transform.position,
                        sampler.PalmReference.position)).First();
                var handKey = new RoutedHandObservationKey(hand, epoch, revision,
                    frame.timestamp);
                var objectObservation = new TimedObjectPoseObservation(
                    relativeTarget.objectId, relativeTarget.targetId,
                    ShapeOf(relativeTarget),
                    new TimedRigidPose(frame.timestamp, relativeTarget.transform.position,
                        relativeTarget.transform.rotation));
                if (palmRuntimeRecorder.TryRecordAcceptedRuntimeObservation(host, handKey,
                    relativeTarget, objectObservation, scenario,
                    scenario + "-" + hand.ToString().ToLowerInvariant() + "-" + revision,
                    out AcceptedRuntimeObservation accepted, out _))
                    _acceptedPalmThisStep.Add(accepted);
            }
            return true;
        }

        void ProcessHostOutputs(string scenario, string phase)
        {
            VirtualHandHost authority = ActiveGraspHost;
            GraspTransition[] transitions = authority.DrainGraspTransitions();
            FingerContactEvent[] events = authority.DrainFingerContactEvents();
            _lastGraspTransitions.AddRange(transitions);
            _lastContactEvents.AddRange(events);
            _acceptedDiagnostics.ObserveContacts(events);
            foreach (FingerContactEvent contact in events)
            {
                ObservationContext context = _observations[(int)contact.Hand];
                int stateIndex = (int)contact.Hand * 5 + (int)contact.Finger;
                _contactStates[stateIndex] = contact.Type.ToString();
                var row = BaseRow("contact_event", scenario, phase, contact.Hand);
                row.HasFinger = true;
                row.Finger = contact.Finger;
                row.ObjectId = contact.ObjectId;
                row.HasSourceObservation = context.Valid;
                if (context.Valid)
                {
                    row.SourceEpoch = context.Epoch;
                    row.Revision = context.Revision;
                    row.SourceTimestamp = context.SourceTimestamp;
                }
                row.DecisionTime = contact.Time;
                row.EventSequence = contact.Sequence;
                row.ContactTruthSource = contact.TruthSource;
                row.ContactPosition = contact.Point;
                row.ContactNormal = contact.Normal;
                row.ContactEvent = contact.Type.ToString();
                row.CancelReason = contact.CancelReason.ToString();
                row.Validity = true;
                _records.Add(row);
            }

            foreach (AcceptedRuntimeObservation observation in _acceptedPalmThisStep)
                _acceptedDiagnostics.ObserveAcceptedPalm(observation);
            _acceptedDiagnostics.ObserveTransitions(transitions);

            foreach (GraspTransition transition in transitions)
            {
                ObservationContext context = _observations[(int)transition.OwnerHand];
                if (!context.Valid &&
                    (transition.Type == GraspTransitionType.GraspReleased ||
                     transition.Type == GraspTransitionType.GraspCancelled))
                    context = _lastAcceptedObservations[(int)transition.OwnerHand];
                GraspGeometryTarget target = (_manualGraspTargets ?? _orderedTargets).FirstOrDefault(value =>
                    value.objectId == transition.ObjectId);
                Pose objectPose = target != null
                    ? new Pose(target.transform.position, target.transform.rotation) : default;
                var observation = new GraspConstraintObservation(
                    context.Valid
                        ? new GraspObservationIdentity(transition.OwnerHand,
                            context.Epoch, context.Revision)
                        : default,
                    objectPose, context.PalmPose);
                GraspConstraintCommandResult result = _mapper.Submit(transition, observation);

                var row = BaseRow("grasp_transition", scenario, phase,
                    transition.OwnerHand);
                row.ObjectId = transition.ObjectId;
                row.TargetId = target != null ? target.targetId : string.Empty;
                row.HasSourceObservation = context.Valid;
                row.SourceEpoch = context.Epoch;
                row.Revision = context.Revision;
                row.SourceTimestamp = context.SourceTimestamp;
                row.DecisionTime = transition.Time;
                row.TransitionSequence = transition.TransitionSequence;
                row.TriggeringEventSequence = transition.TriggeringEventSequence;
                row.GraspTransition = transition.Type.ToString();
                row.GraspMode = transition.Mode.ToString();
                if (_manualGraspGrant != null)
                    row.ParticipatingFingers = string.Join(",", transition.ParticipatingFingers);
                row.HasOwner = transition.HasOwner;
                row.OwnerHand = transition.OwnerHand.ToString();
                row.ReceiverHand = transition.ReceiverHand?.ToString() ?? string.Empty;
                row.MapperAccepted = result.Accepted;
                row.MapperRefusal = result.Refusal.ToString();
                row.HasMapperObservation = context.Valid;
                row.MapperObservationHand = observation.Identity.Hand;
                row.MapperObservationEpoch = observation.Identity.Epoch;
                row.MapperObservationRevision = observation.Identity.Revision;
                row.Validity = context.Valid;
                row.InvalidReason = context.Valid ? string.Empty : "missing_authorized_observation";
                if (result.HasCommand)
                {
                    row.PreviewCommand = result.Command.Type.ToString();
                    row.CommandSequence = result.Command.CommandSequence;
                }
                _records.Add(row);
            }
        }

        TraceRecord GeometryRow(string scenario, string phase, double sourceTimestamp,
                                long epoch, long revision, Candidate candidate,
                                float submittedSignedDistanceM, bool accepted)
        {
            var row = BaseRow("geometry", scenario, phase,
                candidate.Sample.Hand);
            row.HasFinger = true;
            row.Finger = candidate.Sample.Finger;
            row.ObjectId = candidate.Target.objectId;
            row.TargetId = candidate.Target.targetId;
            row.HasSourceObservation = true;
            row.SourceEpoch = epoch;
            row.Revision = revision;
            row.SourceTimestamp = sourceTimestamp;
            row.GeometryValidity = candidate.Sample.Valid &&
                                   candidate.Sample.Surface.GeometryValid;
            row.SubmissionAccepted = accepted;
            row.ContactTruthSource = FingerContactTruthSource.InferredContact;
            row.ContactPosition = candidate.Sample.Surface.SurfaceWorldM;
            row.ContactNormal = candidate.Sample.Surface.SurfaceNormalWorld;
            // This is the distance submitted to the canonical FSM. Stage 2's
            // main trace separately retains the unmodified analytic geometry
            // distance used by its manipulation gate.
            row.SignedDistanceM = submittedSignedDistanceM;
            row.Validity = row.GeometryValidity;
            row.InvalidReason = row.Validity ? string.Empty : candidate.Sample.InvalidReason;
            return row;
        }

        TraceRecord BaseRow(string kind, string scenario, string phase,
                            FingerContactHand hand) => new TraceRecord
        {
            RecordKind = kind,
            ScenarioId = scenario,
            Phase = phase,
            SampleId = "CG-" + (++_sampleSequence).ToString("D6",
                CultureInfo.InvariantCulture),
            SourceType = _manualGraspGrant == null ? SourceType : "MANUAL",
            FixedStepIndex = _manualFixedStep,
            CoordinateFrame = "unity_world_m; normal=unity_world_unit",
            Unit = "m",
            Hand = hand,
            ContactTruthSource = FingerContactTruthSource.InferredContact,
            TargetId = string.Empty,
            ContactEvent = string.Empty,
            CancelReason = string.Empty,
            GraspTransition = string.Empty,
            GraspMode = string.Empty,
            OwnerHand = string.Empty,
            ReceiverHand = string.Empty,
            PreviewCommand = string.Empty,
            MapperRefusal = string.Empty,
            InvalidReason = string.Empty,
        };

        static bool IsBetter(Candidate candidate, Candidate current)
        {
            float candidateDistance = Mathf.Abs(candidate.Sample.Surface.SignedDistanceM);
            float currentDistance = Mathf.Abs(current.Sample.Surface.SignedDistanceM);
            if (candidateDistance < currentDistance - 1e-7f) return true;
            if (candidateDistance > currentDistance + 1e-7f) return false;
            int objectOrder = candidate.Target.objectId.CompareTo(current.Target.objectId);
            if (objectOrder != 0) return objectOrder < 0;
            int targetOrder = string.Compare(candidate.Target.targetId,
                current.Target.targetId, StringComparison.Ordinal);
            if (targetOrder != 0) return targetOrder < 0;
            return candidate.Sample.SourceVertexIndex < current.Sample.SourceVertexIndex;
        }

        void ApplyLayout(ContactGraspReplayLayout layout)
        {
            foreach (GraspGeometryTarget target in _orderedTargets)
                target.transform.position = new Vector3(0f, -3f - target.objectId * 0.001f, 0f);

            switch (layout)
            {
                case ContactGraspReplayLayout.LeftSphere:
                    FitSphere(Target(GraspGeometryTarget.SurfaceShape.Sphere),
                        FingerContactHand.Left);
                    break;
                case ContactGraspReplayLayout.LeftTripodSphere:
                    FitSphereForFingers(Target(GraspGeometryTarget.SurfaceShape.Sphere),
                        new[] { FingerContactFinger.Thumb, FingerContactFinger.Index,
                                FingerContactFinger.Middle },
                        FingerContactHand.Left);
                    break;
                case ContactGraspReplayLayout.LeftPowerSphere:
                    FitSphereForFingers(Target(GraspGeometryTarget.SurfaceShape.Sphere),
                        new[] { FingerContactFinger.Thumb, FingerContactFinger.Index,
                                FingerContactFinger.Middle, FingerContactFinger.Ring },
                        FingerContactHand.Left);
                    break;
                case ContactGraspReplayLayout.BothSphere:
                    FitSphere(Target(GraspGeometryTarget.SurfaceShape.Sphere),
                        FingerContactHand.Left, FingerContactHand.Right);
                    break;
                case ContactGraspReplayLayout.RightSphere:
                    FitSphere(Target(GraspGeometryTarget.SurfaceShape.Sphere),
                        FingerContactHand.Right);
                    break;
                case ContactGraspReplayLayout.LeftCube:
                    FitBox(Target(GraspGeometryTarget.SurfaceShape.Box),
                        FingerContactHand.Left);
                    break;
                case ContactGraspReplayLayout.SeparatedCube:
                    // Keep the released object's identity closest while every
                    // surface is well outside the exit band. This produces a
                    // real Up instead of fabricating a second ObjectSwitch.
                    Target(GraspGeometryTarget.SurfaceShape.Box).transform.position =
                        new Vector3(0f, -2.5f, 0f);
                    break;
            }
        }

        void ConfigureReplayHandPlacement(ContactGraspReplayLayout layout)
        {
            switch (layout)
            {
                case ContactGraspReplayLayout.LeftSphere:
                case ContactGraspReplayLayout.LeftCube:
                case ContactGraspReplayLayout.LeftTripodSphere:
                case ContactGraspReplayLayout.LeftPowerSphere:
                    _source.SetWristX(-0.08f, 0.45f);
                    break;
                case ContactGraspReplayLayout.RightSphere:
                    _source.SetWristX(-0.45f, 0.08f);
                    break;
                default:
                    _source.SetWristX(-0.08f, 0.08f);
                    break;
            }
        }

        GraspGeometryTarget Target(GraspGeometryTarget.SurfaceShape shape) =>
            _orderedTargets.First(value => value.shape == shape);

        static PalmObjectShape ShapeOf(GraspGeometryTarget target)
        {
            switch (target.shape)
            {
                case GraspGeometryTarget.SurfaceShape.Sphere: return PalmObjectShape.Sphere;
                case GraspGeometryTarget.SurfaceShape.Box: return PalmObjectShape.Cube;
                case GraspGeometryTarget.SurfaceShape.Cylinder: return PalmObjectShape.Cylinder;
                default: throw new InvalidOperationException("plane_not_supported_for_palm_runtime");
            }
        }

        void FitSphere(GraspGeometryTarget target, params FingerContactHand[] hands)
        {
            FitSphereForFingers(target,
                new[] { FingerContactFinger.Thumb, FingerContactFinger.Index }, hands);
        }

        void FitSphereForFingers(GraspGeometryTarget target,
                                 FingerContactFinger[] includedFingers,
                                 params FingerContactHand[] hands)
        {
            var pinchFingers = new[]
                { FingerContactFinger.Thumb, FingerContactFinger.Index };
            List<Vector3> centerTips = GatherGraspTips(hands, pinchFingers);
            Vector3 center = centerTips.Aggregate(Vector3.zero,
                (sum, value) => sum + value) / centerTips.Count;
            List<Vector3> includedTips = GatherGraspTips(hands, includedFingers);
            float radius = includedTips.Max(value => Vector3.Distance(value, center)) + 0.012f;
            target.transform.SetPositionAndRotation(center, Quaternion.identity);
            target.sphereRadiusM = Mathf.Clamp(radius, 0.018f, 0.25f);
        }

        void FitBox(GraspGeometryTarget target, params FingerContactHand[] hands)
        {
            List<Vector3> tips = GatherGraspTips(hands,
                new[] { FingerContactFinger.Thumb, FingerContactFinger.Index });
            Bounds bounds = new Bounds(tips[0], Vector3.zero);
            for (int i = 1; i < tips.Count; i++) bounds.Encapsulate(tips[i]);
            target.transform.SetPositionAndRotation(bounds.center, Quaternion.identity);
            target.boxSizeM = new Vector3(
                Mathf.Max(0.025f, bounds.size.x + 0.052f),
                Mathf.Max(0.025f, bounds.size.y + 0.052f),
                Mathf.Max(0.025f, bounds.size.z + 0.052f));
        }

        List<Vector3> GatherGraspTips(IEnumerable<FingerContactHand> hands,
                                      IEnumerable<FingerContactFinger> fingers)
        {
            var tips = new List<Vector3>();
            foreach (FingerContactHand hand in hands)
            foreach (FingerContactFinger finger in fingers)
            {
                if (!handSamplers[(int)hand].TryGetTipTransform(finger,
                                                               out Transform tip, out _))
                    throw new InvalidOperationException("missing_elena_tip:" + hand + "/" + finger);
                tips.Add(tip.position);
            }
            return tips;
        }

        void UpdateContactVisual(FingerContactHand hand, int finger, Candidate? candidate)
        {
            int index = (int)hand * 5 + finger;
            if (index < contactPointMarkers.Length && contactPointMarkers[index] != null)
            {
                contactPointMarkers[index].gameObject.SetActive(candidate.HasValue);
                if (candidate.HasValue)
                    contactPointMarkers[index].position =
                        candidate.Value.Sample.Surface.SurfaceWorldM;
            }
            if (index < contactNormalLines.Length && contactNormalLines[index] != null)
            {
                contactNormalLines[index].gameObject.SetActive(candidate.HasValue);
                if (candidate.HasValue)
                {
                    Vector3 point = candidate.Value.Sample.Surface.SurfaceWorldM;
                    contactNormalLines[index].positionCount = 2;
                    contactNormalLines[index].SetPosition(0, point);
                    contactNormalLines[index].SetPosition(1, point +
                        candidate.Value.Sample.Surface.SurfaceNormalWorld * 0.025f);
                }
            }
        }

        void UpdateStatus(string scenario, string phase)
        {
            if (statusText == null) return;
            string owners = string.Join(", ", _orderedTargets.Select(target =>
                host.TryGetGraspOwner(target.objectId, out FingerContactHand owner)
                    ? target.objectId + "=" + owner : target.objectId + "=none"));
            statusText.text = scenario + " / " + phase + "\n" +
                "contacts: " + string.Join(" ", _contactStates) + "\n" +
                "owner: " + owners + "\n" +
                "last classified grip: " + (_acceptedDiagnostics?.LatestGripShape.ToString() ??
                    GripShape.None.ToString()) + "\n" +
                "fake commands: " + (_sink?.Count ?? 0);
        }

        static AutoStage[] RequiredStages() => new[]
        {
            new AutoStage("A_LEFT_PINCH", "separated", ContactGraspReplayLayout.Separated, 1),
            new AutoStage("A_LEFT_PINCH", "attach_101_left", ContactGraspReplayLayout.LeftSphere, 2),
            new AutoStage("A_LEFT_PINCH", "upgrade_101_tripod", ContactGraspReplayLayout.LeftTripodSphere, 2),
            new AutoStage("A_LEFT_PINCH", "upgrade_101_power", ContactGraspReplayLayout.LeftPowerSphere, 2),
            new AutoStage("A_LEFT_PINCH", "release_101_left", ContactGraspReplayLayout.Separated, 2),
            new AutoStage("B_HANDOVER", "attach_101_left", ContactGraspReplayLayout.LeftSphere, 2),
            new AutoStage("B_HANDOVER", "receiver_right_grasp", ContactGraspReplayLayout.BothSphere, 2),
            // The first sample reflects the routed-pose pipeline delay; the
            // following two satisfy exit debounce while the object remains at
            // the receiver. Transfer cannot observe the later release layout.
            new AutoStage("B_HANDOVER", "transfer_left_to_right", ContactGraspReplayLayout.RightSphere, 3),
            new AutoStage("B_HANDOVER", "release_101_right", ContactGraspReplayLayout.Separated, 2),
            new AutoStage("C_LOST_SWITCH", "attach_101_left", ContactGraspReplayLayout.LeftSphere, 2),
            new AutoStage("C_LOST_SWITCH", "tracking_lost", ContactGraspReplayLayout.LeftSphere, 1,
                running: false),
            // Provider epoch acceptance and router re-authorization settle
            // before the final cycle submits explicit separated geometry.
            // That accepted separation clears Host anti-stale re-entry.
            new AutoStage("C_LOST_SWITCH", "epoch_2_separation", ContactGraspReplayLayout.Separated, 4,
                leftEpoch: 2, rightEpoch: 2),
            new AutoStage("C_LOST_SWITCH", "recover_101_left", ContactGraspReplayLayout.LeftSphere, 2,
                leftEpoch: 2, rightEpoch: 2),
            new AutoStage("C_LOST_SWITCH", "object_switch_101_to_202", ContactGraspReplayLayout.LeftCube, 2,
                leftEpoch: 2, rightEpoch: 2),
            new AutoStage("C_LOST_SWITCH", "release_202_left", ContactGraspReplayLayout.SeparatedCube, 2,
                leftEpoch: 2, rightEpoch: 2),
        };

        static string Serialize(TraceRecord value)
        {
            var b = new StringBuilder(768).Append('{');
            Field(b, "schema_version", SchemaVersion).Append(',');
            Field(b, "record_kind", value.RecordKind).Append(',');
            Field(b, "scenario_id", value.ScenarioId).Append(',');
            Field(b, "phase", value.Phase).Append(',');
            Field(b, "sample_id", value.SampleId).Append(',');
            Field(b, "source_type", value.SourceType).Append(',');
            if (value.SourceType == "MANUAL")
            {
                Number(b, "fixed_step_index", (long)value.FixedStepIndex).Append(',');
                if (value.RecordKind == "hand_sample")
                {
                    Vector(b, "wrist_position_world_m", value.WristPositionM).Append(',');
                    Vector(b, "palm_position_world_m", value.PalmPositionM).Append(',');
                }
                if (value.RecordKind == "grasp_transition")
                    Field(b, "participating_fingers", value.ParticipatingFingers).Append(',');
            }
            if (value.SkinClearanceMeasured)
            {
                Vector(b, "hand_surface_world_m", value.HandSurfaceWorldM).Append(',');
                Float(b, "minimum_skin_distance_m", value.MinimumSkinDistanceM).Append(',');
                Float(b, "minimum_other_skin_distance_m", value.MinimumOtherSkinDistanceM).Append(',');
            }
            Field(b, "coordinate_frame", value.CoordinateFrame).Append(',');
            Field(b, "unit", value.Unit).Append(',');
            Field(b, "hand", value.Hand.ToString().ToLowerInvariant()).Append(',');
            NullableField(b, "finger", value.HasFinger
                ? value.Finger.ToString().ToLowerInvariant() : null).Append(',');
            Number(b, "object_id", value.ObjectId).Append(',');
            Field(b, "target_id", value.TargetId).Append(',');
            Bool(b, "has_source_observation", value.HasSourceObservation).Append(',');
            NullableNumber(b, "source_epoch", value.HasSourceObservation,
                value.SourceEpoch).Append(',');
            NullableNumber(b, "revision", value.HasSourceObservation,
                value.Revision).Append(',');
            NullableDouble(b, "source_timestamp", value.HasSourceObservation,
                value.SourceTimestamp).Append(',');
            Double(b, "decision_time", value.DecisionTime).Append(',');
            Number(b, "event_sequence", value.EventSequence).Append(',');
            Number(b, "transition_sequence", value.TransitionSequence).Append(',');
            Number(b, "triggering_event_sequence", value.TriggeringEventSequence).Append(',');
            Number(b, "command_sequence", value.CommandSequence).Append(',');
            Bool(b, "geometry_validity", value.GeometryValidity).Append(',');
            Bool(b, "submission_accepted", value.SubmissionAccepted).Append(',');
            Field(b, "contact_truth_source", value.ContactTruthSource.ToString()).Append(',');
            Vector(b, "contact_position", value.ContactPosition).Append(',');
            Vector(b, "contact_normal", value.ContactNormal).Append(',');
            Float(b, "signed_distance_m", value.SignedDistanceM).Append(',');
            Field(b, "contact_event", value.ContactEvent).Append(',');
            Field(b, "cancel_reason", value.CancelReason).Append(',');
            Field(b, "grasp_transition", value.GraspTransition).Append(',');
            Field(b, "grasp_mode", value.GraspMode).Append(',');
            Bool(b, "has_owner", value.HasOwner).Append(',');
            Field(b, "owner_hand", value.OwnerHand).Append(',');
            Field(b, "receiver_hand", value.ReceiverHand).Append(',');
            Field(b, "preview_command", value.PreviewCommand).Append(',');
            Bool(b, "mapper_accepted", value.MapperAccepted).Append(',');
            Field(b, "mapper_refusal", value.MapperRefusal).Append(',');
            Bool(b, "has_mapper_observation", value.HasMapperObservation).Append(',');
            NullableField(b, "mapper_observation_hand", value.HasMapperObservation
                ? value.MapperObservationHand.ToString().ToLowerInvariant() : null).Append(',');
            NullableNumber(b, "mapper_observation_epoch", value.HasMapperObservation,
                value.MapperObservationEpoch).Append(',');
            NullableNumber(b, "mapper_observation_revision", value.HasMapperObservation,
                value.MapperObservationRevision).Append(',');
            Bool(b, "validity", value.Validity).Append(',');
            Field(b, "invalid_reason", value.InvalidReason);
            return b.Append('}').ToString();
        }

        static StringBuilder Field(StringBuilder b, string name, string value) =>
            b.Append('"').Append(name).Append("\":\"").Append(Escape(value ?? string.Empty))
             .Append('"');
        static StringBuilder NullableField(StringBuilder b, string name, string value) =>
            b.Append('"').Append(name).Append("\":")
             .Append(value == null ? "null" : "\"" + Escape(value) + "\"");
        static StringBuilder Number(StringBuilder b, string name, long value) =>
            b.Append('"').Append(name).Append("\":")
             .Append(value.ToString(CultureInfo.InvariantCulture));
        static StringBuilder NullableNumber(StringBuilder b, string name, bool hasValue,
                                            long value) =>
            hasValue ? Number(b, name, value) :
                b.Append('"').Append(name).Append("\":null");
        static StringBuilder Number(StringBuilder b, string name, ulong value) =>
            b.Append('"').Append(name).Append("\":")
             .Append(value.ToString(CultureInfo.InvariantCulture));
        static StringBuilder Double(StringBuilder b, string name, double value) =>
            b.Append('"').Append(name).Append("\":")
             .Append(Finite(value) ? value.ToString("R", CultureInfo.InvariantCulture) : "null");
        static StringBuilder NullableDouble(StringBuilder b, string name, bool hasValue,
                                            double value) =>
            hasValue ? Double(b, name, value) :
                b.Append('"').Append(name).Append("\":null");
        static StringBuilder Float(StringBuilder b, string name, float value) =>
            b.Append('"').Append(name).Append("\":")
             .Append(Finite(value) ? value.ToString("R", CultureInfo.InvariantCulture) : "null");
        static StringBuilder Bool(StringBuilder b, string name, bool value) =>
            b.Append('"').Append(name).Append("\":").Append(value ? "true" : "false");
        static StringBuilder Vector(StringBuilder b, string name, Vector3 value)
        {
            b.Append('"').Append(name).Append("\":");
            if (!Finite(value)) return b.Append("null");
            return b.Append('[').Append(value.x.ToString("R", CultureInfo.InvariantCulture))
                .Append(',').Append(value.y.ToString("R", CultureInfo.InvariantCulture))
                .Append(',').Append(value.z.ToString("R", CultureInfo.InvariantCulture)).Append(']');
        }
        static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"")
            .Replace("\r", "\\r").Replace("\n", "\\n");
        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Finite(Vector3 value) =>
            Finite(value.x) && Finite(value.y) && Finite(value.z);
        static bool Finite(Pose value) => Finite(value.position) &&
            Finite(value.rotation.x) && Finite(value.rotation.y) &&
            Finite(value.rotation.z) && Finite(value.rotation.w) &&
            Quaternion.Dot(value.rotation, value.rotation) > 1e-10f;
    }
}
