using System;
using Neuralife.VirtualHand.StreamTime;
using System.Collections.Generic;
using Neuralife.VirtualHand.Tracking;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Management;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Reads OpenXR-backed XR Hands and feeds official 26-joint samples into
    /// this provider's existing validated source seam. HandInputRouter remains
    /// the only hand-control writer; FullBodyPoseController remains the only
    /// upper-limb skeleton writer.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/XR Hands Pose Provider")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-20)]
    public sealed class XRHandsPoseProvider : MonoBehaviour, IHandPoseProvider, ITrackedJointEpochSource
    {
        public string ProviderName => "XR Hands";
        public bool IsActive => isActiveAndEnabled && (_source != null
            ? _source.IsRunning && (HasAuthority(_leftStream) || HasAuthority(_rightStream))
            : _subsystemRunning);
        public string SourceCategory => _source == null ? "device" : _source.InputSource;
        public bool IsRunning => isActiveAndEnabled && _subsystemRunning;
        public double Timestamp => _sourceFrameTimestamp;
        public string TrackingOriginId => string.IsNullOrWhiteSpace(trackingOriginId)
            ? "OpenXR.LocalTrackingSpace" : trackingOriginId;
        public string InputSource => "device";

        [Header("OpenXR source")]
        [Tooltip("Stable identifier for the XR Hands tracking space. Change it when the source coordinate frame changes.")]
        public string trackingOriginId = "OpenXR.LocalTrackingSpace";
        [Tooltip("Transform that maps XR tracking-space poses into Unity world coordinates.")]
        public Transform trackingOrigin;

        [Header("Tracking")]
        [Tooltip("How many consecutive missing frames before the hand is marked lost.")]
        [Range(1, 30)]
        public int maxMissingFrames = 5;

        [Range(0.016f, 0.5f)]
        public float smoothing = 0.08f;

        [Header("Calibration")]
        [Tooltip("Offset added to the tracked wrist position (local to the wrist).")]
        public Vector3 wristPositionOffset = Vector3.zero;

        [Tooltip("Euler offset applied to the tracked wrist rotation.")]
        public Vector3 wristRotationOffsetEuler = Vector3.zero;

        const int XrJointCount = Tracking.TrackedJointSourceSeam.JointCount;

        bool _subsystemRunning;
        XRHandSubsystem _subsystem;
        VirtualHandHost _host;
        double _sourceFrameTimestamp = double.NegativeInfinity;
        readonly Tracking.TrackedJointSample[] _leftSourceSamples = new Tracking.TrackedJointSample[XrJointCount];
        readonly Tracking.TrackedJointSample[] _rightSourceSamples = new Tracking.TrackedJointSample[XrJointCount];
        readonly bool[] _sourceFresh = new bool[2];
        readonly bool[] _sourceTracked = new bool[2];
        readonly long[] _sourceEpoch = new long[2];

        Vector3 _lastLeftWrist, _lastRightWrist;
        Quaternion _lastLeftRot = Quaternion.identity, _lastRightRot = Quaternion.identity;
        float[] _leftPose = new float[20], _rightPose = new float[20];
        float[] _leftTarget = new float[20], _rightTarget = new float[20];

        // A lease authorizes the previously retargeted pose without creating a new sample.
        // TryGetRetargetedControls remains a fresh-only diagnostic for the latest poll.
        public float[] GetPose(SeatedHandSide side)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return null;
            if (_source == null)
                return side == SeatedHandSide.Left ? _leftPose : _rightPose;
            if (!TryGetAcceptedFrame(side, out _, out _, out _))
                return null;
            return side == SeatedHandSide.Left ? _leftLastControls : _rightLastControls;
        }

        public bool TryGetWrist(SeatedHandSide side,
                                out Vector3 worldPosition,
                                out Quaternion worldRotation)
        {
            if (_source != null)
            {
                if ((side != SeatedHandSide.Left && side != SeatedHandSide.Right) ||
                    !TryGetAcceptedFrame(side, out HandTrackingFrame frame, out _, out _) ||
                    !frame.wristPositionValid || !frame.wristRotationValid)
                {
                    worldPosition = Vector3.zero;
                    worldRotation = Quaternion.identity;
                    return false;
                }

                Transform origin = ResolveTrackingOrigin();
                if (!origin || !HasUnitScale(origin.lossyScale))
                {
                    worldPosition = Vector3.zero;
                    worldRotation = Quaternion.identity;
                    return false;
                }
                worldRotation = (origin.rotation * frame.wristRotation).normalized;
                worldPosition = origin.TransformPoint(frame.wristPosition);
                worldRotation = (worldRotation * Quaternion.Euler(wristRotationOffsetEuler)).normalized;
                worldPosition += worldRotation * wristPositionOffset;
                return IsFinite(worldPosition) && IsValidRotation(worldRotation);
            }

            worldPosition = side == SeatedHandSide.Left ? _lastLeftWrist : _lastRightWrist;
            worldRotation = side == SeatedHandSide.Left ? _lastLeftRot : _lastRightRot;
            return _subsystemRunning;
        }

        void OnEnable()
        {
            BindHost();
            BindSubsystem();
        }

        void Update()
        {
            BindHost();
            BindSubsystem();
            // GLM-H02-021 rework 7: the production consumer of the injectable
            // source seam. Every real Unity tick polls the attached H03
            // source once and routes fresh-per-side frames through the checked
            // typed adapter -> layout bridge -> live retargeter sink. Without
            // an attached source this is a no-op and the provider stays inert.
            if (_source != null)
            {
                PollFromSource();
                return; // injected samples already went through the joint filter
            }

            float dt = Time.deltaTime;
            float k = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / Mathf.Max(0.016f, smoothing));
            if (float.IsNaN(k) || float.IsInfinity(k)) k = 1f;

            for (int i = 0; i < 20; i++)
            {
                _leftPose[i]  = Mathf.Lerp(_leftPose[i],  _leftTarget[i],  k);
                _rightPose[i] = Mathf.Lerp(_rightPose[i], _rightTarget[i], k);
            }
        }

        void BindHost()
        {
            if (!_host) _host = GetComponent<VirtualHandHost>();
            if (!_host || !_host.inputRouter || _host.inputRouter.TrackedSource != this)
                return;

            ITrackedJointSource attached = _host.AttachedTrackedSource;
            if (attached == null)
                _host.SetTrackedSource(this, trustedDevice: true);
        }

        void BindSubsystem()
        {
            XRHandSubsystem current = null;
            XRGeneralSettings settings = XRGeneralSettings.Instance;
            XRManagerSettings manager = settings ? settings.Manager : null;
            if (manager != null && manager.activeLoader != null)
                current = manager.activeLoader.GetLoadedSubsystem<XRHandSubsystem>();

            if (_subsystem != current)
            {
                MarkSourceMissing(SeatedHandSide.Left);
                MarkSourceMissing(SeatedHandSide.Right);
                UnbindSubsystem();
                _subsystem = current;
                if (_subsystem != null)
                    _subsystem.updatedHands += OnUpdatedHands;
            }

            bool running = _subsystem != null && _subsystem.running;
            if (_subsystemRunning && !running)
            {
                MarkSourceMissing(SeatedHandSide.Left);
                MarkSourceMissing(SeatedHandSide.Right);
            }
            _subsystemRunning = running;
        }

        void UnbindSubsystem()
        {
            if (_subsystem != null)
                _subsystem.updatedHands -= OnUpdatedHands;
            _subsystem = null;
            _subsystemRunning = false;
        }

        void OnDisable()
        {
            UnbindSubsystem();
            MarkSourceMissing(SeatedHandSide.Left);
            MarkSourceMissing(SeatedHandSide.Right);
            if (ReferenceEquals(_source, this))
                SetSource(null);
            ResetStream(_leftStream);
            ResetStream(_rightStream);
            _leftTypedValid = _rightTypedValid = _leftControlsValid = _rightControlsValid = false;
        }

        void OnUpdatedHands(
            XRHandSubsystem subsystem,
            XRHandSubsystem.UpdateSuccessFlags flags,
            XRHandSubsystem.UpdateType updateType)
        {
            if (!isActiveAndEnabled || updateType != XRHandSubsystem.UpdateType.Dynamic)
                return;

            _subsystemRunning = subsystem != null && subsystem.running;
            if (!_subsystemRunning)
            {
                MarkSourceMissing(SeatedHandSide.Left);
                MarkSourceMissing(SeatedHandSide.Right);
                return;
            }

            double timestamp = Time.realtimeSinceStartupAsDouble;
            if (timestamp <= _sourceFrameTimestamp)
                timestamp = _sourceFrameTimestamp + 0.000001d;
            _sourceFrameTimestamp = timestamp;

            ProcessHand(subsystem.leftHand, SeatedHandSide.Left, flags,
                XRHandSubsystem.UpdateSuccessFlags.LeftHandRootPose,
                XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints);
            ProcessHand(subsystem.rightHand, SeatedHandSide.Right, flags,
                XRHandSubsystem.UpdateSuccessFlags.RightHandRootPose,
                XRHandSubsystem.UpdateSuccessFlags.RightHandJoints);
        }

        void ProcessHand(
            XRHand hand, SeatedHandSide side,
            XRHandSubsystem.UpdateSuccessFlags flags,
            XRHandSubsystem.UpdateSuccessFlags rootFlag,
            XRHandSubsystem.UpdateSuccessFlags jointsFlag)
        {
            int sideIndex = SideIndex(side);
            if (!hand.isTracked || (flags & rootFlag) == 0 || (flags & jointsFlag) == 0)
            {
                MarkSourceMissing(side);
                return;
            }

            Tracking.TrackedJointSample[] samples = SourceSamples(side);
            bool wristValid = false;
            for (int i = 0; i < XrJointCount; i++)
            {
                XRHandJointID id = XRHandJointIDUtility.FromIndex(i);
                bool valid = hand.GetJoint(id).TryGetPose(out Pose pose) &&
                    IsFinite(pose.position) && IsValidRotation(pose.rotation);
                if (!valid) pose = new Pose(Vector3.zero, Quaternion.identity);
                samples[i] = new Tracking.TrackedJointSample
                {
                    JointId = (int)id,
                    Pose = pose,
                    IsValid = valid
                };
                if ((int)id == (int)XRHandJointID.Wrist)
                    wristValid = valid;
            }

            if (!wristValid)
            {
                MarkSourceMissing(side);
                return;
            }

            _sourceFresh[sideIndex] = true;
            _sourceTracked[sideIndex] = true;
        }

        void MarkSourceMissing(SeatedHandSide side)
        {
            int sideIndex = SideIndex(side);
            if (sideIndex < 0) return;
            _sourceFresh[sideIndex] = false;
            if (_sourceTracked[sideIndex])
            {
                _sourceTracked[sideIndex] = false;
                _sourceEpoch[sideIndex]++;
            }
        }

        Tracking.TrackedJointSample[] SourceSamples(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _leftSourceSamples : _rightSourceSamples;

        static int SideIndex(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? 0 : side == SeatedHandSide.Right ? 1 : -1;

        Transform ResolveTrackingOrigin()
        {
            if (trackingOrigin) return trackingOrigin;
            if (transform.parent) return transform.parent;
            return transform;
        }

        public long GetSourceEpoch(SeatedHandSide side)
        {
            int index = SideIndex(side);
            return index < 0 ? -1 : _sourceEpoch[index];
        }

        public bool TryGetJoints(SeatedHandSide side, out Tracking.TrackedJointSample[] samples)
        {
            int index = SideIndex(side);
            if (index < 0 || !IsRunning || !_sourceFresh[index])
            {
                samples = null;
                return false;
            }

            _sourceFresh[index] = false;
            samples = SourceSamples(side);
            return true;
        }

        // ------------------------------------------------------------------
        // GLM-H02-021 rework 4: the production public-payload ingress.
        //
        // An XR/source integration submits an EXPLICIT 26-object typed
        // payload HERE: every PublicJointSample carries its own declared
        // official ID, validity and provenance, and the bridge refuses any
        // payload whose declared IDs contradict the canonical sequence
        // (including the legacy Palm=1/Wrist=2 mislabel) instead of
        // manufacturing IDs from array indices. Null per-joint validity can
        // not occur by construction — Valid is a typed field on the sample.
        //
        // On acceptance the bridged legacy table (enum-indexed, slot 0 empty)
        // is consumed by the LIVE retargeter: HandJointRetargeter.FillControls
        // produces the 20-control array that is pushed into the calibrated
        // pose sink (SetCalibratedPose) and exposed via
        // TryGetRetargetedControls. A refused payload invalidates the side
        // and leaves the previously retargeted controls untouched (fail
        // closed).
        // ------------------------------------------------------------------
        private readonly PublicJointSample[] _leftLegacySlots = new PublicJointSample[27];
        private readonly PublicJointSample[] _rightLegacySlots = new PublicJointSample[27];
        private bool _leftPayloadValid, _rightPayloadValid;
        private readonly float[] _leftLastControls = new float[20];
        private readonly float[] _rightLastControls = new float[20];
        private bool _leftControlsValid, _rightControlsValid;

        /// <summary>Whether the latest submitted public payload for the side passed the bridge.</summary>
        public bool IsPayloadValid(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _leftPayloadValid : _rightPayloadValid;

        /// <summary>The bridged legacy slots for the side (read-only view).</summary>
        public PublicJointSample[] GetLegacySlots(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _leftLegacySlots : _rightLegacySlots;

        /// <summary>
        /// The 20-control retargeter output computed from the latest accepted
        /// payload for the side. Returns false (and leaves
        /// <paramref name="destination"/> untouched) when no payload has been
        /// accepted since the last refusal — fail closed.
        /// </summary>
        public bool TryGetRetargetedControls(SeatedHandSide side, float[] destination)
        {
            bool valid = side == SeatedHandSide.Left ? _leftControlsValid : _rightControlsValid;
            var last = side == SeatedHandSide.Left ? _leftLastControls : _rightLastControls;
            if (!valid || destination == null || destination.Length != 20)
                return false;
            Array.Copy(last, destination, 20);
            return true;
        }

        /// <summary>
        /// Ingest an explicit 26-object typed payload (object i declares its
        /// own official ID, validity and provenance) through the joint layout
        /// bridge, then feed the bridged legacy table to the live
        /// <see cref="HandJointRetargeter.FillControls"/> production path.
        /// A refused payload (wrong length, sentinel ID, mislabelled
        /// sequence) invalidates the side and does not touch the retargeted
        /// controls of the previous acceptance.
        /// </summary>
        public bool SubmitTypedJointPayload(SeatedHandSide side, PublicJointSample[] typedPayload)
            => _source == null && RetargetTypedPayload(side, typedPayload);

        bool RetargetTypedPayload(SeatedHandSide side, PublicJointSample[] typedPayload)
        {
            var target = side == SeatedHandSide.Left ? _leftLegacySlots : _rightLegacySlots;

            var check = JointLayoutBridge.ToLegacySlots(typedPayload, target);
            if (side == SeatedHandSide.Left) _leftPayloadValid = check.Ok;
            else _rightPayloadValid = check.Ok;
            if (!check.Ok)
            {
                if (side == SeatedHandSide.Left) _leftControlsValid = false;
                else _rightControlsValid = false;
                return false;
            }

            // production wiring: enum-indexed consumption of the bridged table
            var poses = new Pose[(int)TrackedJointLayout.JointCount];
            var validity = new bool[(int)TrackedJointLayout.JointCount];
            for (int slot = 1; slot <= JointLayoutBridge.PublicCount; slot++)
            {
                poses[slot] = target[slot].Value;
                validity[slot] = target[slot].Valid;
            }

            var controls = new float[20];
            var fallback = _source == null || !Finite(Stream(side).LastAccepted) ? null
                : side == SeatedHandSide.Left ? _leftLastControls : _rightLastControls;
            HandJointRetargeter.FillControls(controls, poses, validity, fallback);
            SetCalibratedPose(side, controls);

            var last = side == SeatedHandSide.Left ? _leftLastControls : _rightLastControls;
            Array.Copy(controls, last, 20);
            if (side == SeatedHandSide.Left) _leftControlsValid = true;
            else _rightControlsValid = true;
            return true;
        }

        /// <summary>
        /// Typed-payload builder requiring EXPLICIT source IDs (rework 5):
        /// the caller declares the official joint ID for every object — the
        /// builder never derives an ID from the array index. A null/mismatched
        /// validity array marks every joint INVALID (fail closed); validity
        /// never defaults to true.
        /// </summary>
        public static PublicJointSample[] BuildTypedPayload(
            Pose[] jointPoses, TrackedJoint[] declaredIds, bool[] validity, string provenance)
        {
            if (jointPoses == null || jointPoses.Length != JointLayoutBridge.PublicCount)
                throw new ArgumentException("jointPoses must hold exactly 26 poses");
            if (declaredIds == null || declaredIds.Length != JointLayoutBridge.PublicCount)
                throw new ArgumentException("declaredIds must hold exactly 26 official joint IDs");
            var payload = new PublicJointSample[JointLayoutBridge.PublicCount];
            for (int i = 0; i < payload.Length; i++)
            {
                bool valid = validity != null && validity.Length == jointPoses.Length && validity[i];
                payload[i] = new PublicJointSample(declaredIds[i], jointPoses[i], valid, provenance);
            }
            return payload;
        }

        /// <summary>
        /// The canonical declared-ID list (Wrist=1 .. LittleTip=26) for sources
        /// that genuinely emit the official sequence — passed explicitly, so
        /// the call site still states where the IDs come from.
        /// </summary>
        public static TrackedJoint[] CanonicalDeclaredIds()
        {
            var ids = new TrackedJoint[JointLayoutBridge.PublicCount];
            for (int i = 0; i < ids.Length; i++) ids[i] = (TrackedJoint)(i + 1);
            return ids;
        }

        /// <summary>
        /// Updates the internal target from a calibrated joint array.
        /// Called by the retargeter once per XR update.
        /// </summary>
        public void SetCalibratedPose(SeatedHandSide side, float[] jointValues20)
        {
            if (jointValues20 == null || jointValues20.Length != 20)
                return;
            float[] target = side == SeatedHandSide.Left ? _leftTarget : _rightTarget;
            System.Array.Copy(jointValues20, target, 20);
        }

        public void SetWrist(SeatedHandSide side, Vector3 worldPos, Quaternion worldRot)
        {
            if (side == SeatedHandSide.Left)
            {
                _lastLeftWrist = worldPos;
                _lastLeftRot = worldRot * Quaternion.Euler(wristRotationOffsetEuler);
            }
            else
            {
                _lastRightWrist = worldPos;
                _lastRightRot = worldRot * Quaternion.Euler(wristRotationOffsetEuler);
            }
        }

        // ---- GLM-H03-011: injectable source seam (package-free) ----

        private Tracking.ITrackedJointSource _source;
        bool _measuredSource;
        IHandStreamClock _clock = new SystemHandStreamClock();
        readonly StreamSide _leftStream = new StreamSide();
        readonly StreamSide _rightStream = new StreamSide();

        sealed class StreamSide
        {
            internal SegmentController Segment;
            internal TrackingStabilityFilter Filter;
            internal double LatestSeen = double.NegativeInfinity;
            internal double LastAccepted = double.NegativeInfinity;
            internal string Source, Origin;
            internal long Accepted, Epoch;
            internal long DeclaredEpoch = -1;
            internal HandTrackingFrame AcceptedFrame;
        }

        StreamSide Stream(SeatedHandSide side) => side == SeatedHandSide.Left ? _leftStream : _rightStream;

        static bool HasAuthority(StreamSide stream) => stream.Segment?.CheckTimeout() == SegmentState.Open;

        /// <summary>Number of distinct input samples accepted on the given side.</summary>
        public long AcceptedSamples(SeatedHandSide side) => Stream(side).Accepted;

        internal bool TryGetAcceptedFrame(SeatedHandSide side, out HandTrackingFrame frame,
                                          out long epoch, out long revision)
        {
            frame = default;
            epoch = revision = 0;
            if ((side != SeatedHandSide.Left && side != SeatedHandSide.Right) ||
                !isActiveAndEnabled || _source == null || !_source.IsRunning)
                return false;

            var stream = Stream(side);
            if (!HasAuthority(stream))
                return false;

            frame = stream.AcceptedFrame;
            epoch = stream.Epoch;
            revision = stream.Accepted;
            return true;
        }

        internal bool IsMeasuredFrame(in HandTrackingFrame frame) =>
            _measuredSource && !frame.isMirrored &&
            string.Equals(frame.inputSource, "device", StringComparison.Ordinal);

        /// <summary>Use the replay clock before attaching the first source.</summary>
        public void SetStreamClock(IHandStreamClock clock)
        {
            if (_source != null)
                throw new InvalidOperationException("Set the clock before attaching a tracked source.");
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        static void ResetStream(StreamSide stream)
        {
            stream.Segment?.ResetSegment();
            stream.Filter = null;
            stream.LastAccepted = double.NegativeInfinity;
            stream.AcceptedFrame = default;
        }

        /// <summary>Attach a display/replay source. Its label alone cannot grant contact authority.</summary>
        public void SetSource(ITrackedJointSource source) => AttachSource(source, false);

        /// <summary>Called by the host's trusted device integration after it verifies source provenance.</summary>
        internal void SetMeasuredSource(ITrackedJointSource source) => AttachSource(source, true);

        /// <summary>
        /// The source currently attached, or null. Read-only identity so a
        /// caller can prove it owns the route before detaching it, instead of
        /// blind-clearing a route that may belong to a live device.
        /// </summary>
        internal ITrackedJointSource AttachedSource => _source;

        /// <summary>True when the attached source came through the trusted device path.</summary>
        internal bool AttachedSourceIsMeasured => _measuredSource;

        void AttachSource(ITrackedJointSource source, bool measured)
        {
            if (ReferenceEquals(_source, source) && _measuredSource == measured) return;
            _source = source;
            _measuredSource = measured;
            ResetStream(_leftStream);
            ResetStream(_rightStream);
            _leftStream.Segment = new SegmentController(_clock, 0.25);
            _rightStream.Segment = new SegmentController(_clock, 0.25);
            _leftStream.LatestSeen = _rightStream.LatestSeen = double.NegativeInfinity;
            _leftStream.DeclaredEpoch = _rightStream.DeclaredEpoch = -1;
            _leftStream.Source = _rightStream.Source = null;
            _leftTypedValid = _rightTypedValid = _leftControlsValid = _rightControlsValid = false;
        }

        /// <summary>
        /// Pull the latest data from the attached source once and store the
        /// resulting HandTrackingFrame snapshot. Returns false (and leaves the
        /// previous state untouched) when no source is attached, the source has
        /// stopped, or it has no newer data. The per-hand TryGetJoints boolean
        /// is authoritative: false with non-null samples is treated as "no
        /// newer data" and never ingested. Frame provenance (tracking origin,
        /// input source) is passed through verbatim from what the source
        /// declares — never hardcoded, and a device label appears only when
        /// the source itself declares one. Does not claim device capability.
        /// </summary>
        public bool UpdateFromSource()
        {
            if (_source == null || !_source.IsRunning)
            {
                // rework 7: a stopped source produces nothing fresh on either
                // side — the previously accepted payloads/controls are no
                // longer backed by live data and must not survive as fresh
                _leftFreshThisPoll = false;
                _rightFreshThisPoll = false;
                _leftPayloadValid = false;
                _rightPayloadValid = false;
                _leftControlsValid = false;
                _rightControlsValid = false;
                return false;
            }

            _leftFreshThisPoll = ReadSide(SeatedHandSide.Left, ref _lastLeftFrame, out _leftPolledEpoch);
            _rightFreshThisPoll = ReadSide(SeatedHandSide.Right, ref _lastRightFrame, out _rightPolledEpoch);
            return _leftFreshThisPoll || _rightFreshThisPoll;
        }

        bool ReadSide(SeatedHandSide side, ref HandTrackingFrame frame, out long? epoch)
        {
            bool fresh = _source.TryGetJoints(side, out var samples);
            epoch = (_source as ITrackedJointEpochSource)?.GetSourceEpoch(side);
            if (fresh)
                frame = TrackedJointSourceSeam.BuildFrame(side, samples, _source.Timestamp,
                                                          _source.TrackingOriginId, _source.InputSource);
            return fresh;
        }

        // rework 7: per-side freshness from the source's OWN TryGetJoints
        // boolean — the authoritative "new data this poll" signal. A cached
        // frame without this flag is a stale snapshot, never recycled.
        private bool _leftFreshThisPoll, _rightFreshThisPoll;
        private long? _leftPolledEpoch, _rightPolledEpoch;

        private HandTrackingFrame _lastLeftFrame;
        private HandTrackingFrame _lastRightFrame;

        /// <summary>Latest assembled snapshot for one hand (invalid frame when none yet).</summary>
        public HandTrackingFrame GetFrame(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _lastLeftFrame : _lastRightFrame;

        // ---- GLM-H02-021 rework 6: the real Poll path consumes the typed adapter ----

        private bool _leftTypedValid, _rightTypedValid;

        /// <summary>Whether the latest poll produced a checked typed payload for the side.</summary>
        public bool IsTypedPayloadValid(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _leftTypedValid : _rightTypedValid;

        /// <summary>
        /// Poll the injectable source AND consume it through the checked typed
        /// adapter (rework 7): UpdateFromSource pulls fresh-per-side data
        /// through the H03 seam, and ONLY a side that actually produced a new
        /// frame is consumed — a stale side is never recycled into the
        /// bridge. The consumed payload is the frame's DECLARED typed payload
        /// (the source's own official IDs, captured by BuildFrame) — no
        /// positional i+1 reconstruction, and a null validity is impossible
        /// by construction (Valid is a typed field). When the source has no
        /// new data for a side or has stopped, that side's FRESH CONTROLS are
        /// invalidated (not just the typed-validity flag): the previous
        /// acceptance must never survive as fresh output.
        /// Returns true when at least one side produced a new accepted frame.
        /// </summary>
        public bool PollFromSource()
        {
            UpdateFromSource();

            bool leftConsumed = ConsumeTypedSide(SeatedHandSide.Left, _lastLeftFrame, _leftFreshThisPoll, _leftPolledEpoch);
            bool rightConsumed = ConsumeTypedSide(SeatedHandSide.Right, _lastRightFrame, _rightFreshThisPoll, _rightPolledEpoch);
            return leftConsumed || rightConsumed;
        }

        bool ConsumeTypedSide(SeatedHandSide side, HandTrackingFrame frame, bool freshThisPoll, long? polledEpoch)
        {
            bool isLeft = side == SeatedHandSide.Left;
            if (isLeft) _leftPayloadValid = _leftTypedValid = _leftControlsValid = false;
            else _rightPayloadValid = _rightTypedValid = _rightControlsValid = false;
            var stream = Stream(side);

            if (_source == null || !_source.IsRunning)
            {
                ResetStream(stream);
                stream.LatestSeen = double.NegativeInfinity;
                return false;
            }

            if (polledEpoch.HasValue)
            {
                long declaredEpoch = polledEpoch.Value;
                if (declaredEpoch < 0 || declaredEpoch < stream.DeclaredEpoch)
                    return false;
                if (declaredEpoch != stream.DeclaredEpoch)
                {
                    ResetStream(stream);
                    stream.DeclaredEpoch = declaredEpoch;
                    stream.LatestSeen = double.NegativeInfinity;
                }
            }

            // Poll the monotonic deadline even if the source produces no callback.
            if (stream.Segment.CheckTimeout() == SegmentState.TimedOut)
                ResetStream(stream);
            if (!freshThisPoll)
                return false;

            if (!Finite(frame.timestamp) || frame.timestamp < 0 ||
                string.IsNullOrWhiteSpace(frame.trackingOriginId) ||
                string.IsNullOrWhiteSpace(frame.inputSource))
            {
                ResetStream(stream);
                return false;
            }

            if (frame.trackingOriginId != stream.Origin || frame.inputSource != stream.Source)
            {
                ResetStream(stream);
                stream.Origin = frame.trackingOriginId;
                stream.Source = frame.inputSource;
                stream.LatestSeen = double.NegativeInfinity;
            }
            // The H03 seam has no sequence number. Its declared per-hand source
            // timestamp is the sample identity inside an origin/source segment.
            if (frame.timestamp <= stream.LatestSeen)
                return false;
            stream.LatestSeen = frame.timestamp;

            var declared = frame.declaredTypedPayload;
            if (!JointLayoutBridge.ValidatePayload(declared).Ok || !frame.AnyJointValid)
            {
                ResetStream(stream);
                return false;
            }

            var positions = new Vector3[JointLayoutBridge.PublicCount];
            var rotations = new Quaternion[JointLayoutBridge.PublicCount];
            for (int i = 0; i < declared.Length; i++)
            {
                var joint = declared[i];
                if (!joint.Valid)
                {
                    rotations[i] = Quaternion.identity;
                    continue;
                }
                var rotation = joint.Value.rotation;
                var position = joint.Value.position;
                var normSquared = Quaternion.Dot(rotation, rotation);
                if (!Finite(position.x) || !Finite(position.y) || !Finite(position.z) ||
                    !Finite(normSquared) || normSquared < 1e-10f)
                {
                    ResetStream(stream);
                    return false;
                }
                positions[i] = position;
                rotations[i] = Quaternion.Normalize(rotation);
            }

            // The first frame is a pass-through in the existing filter. Only
            // subsequent frames use elapsed source time, never host arrival time.
            double dt = stream.Filter == null ? 1.0 / 60.0 : frame.timestamp - stream.LastAccepted;
            stream.Filter ??= new TrackingStabilityFilter(JointLayoutBridge.PublicCount);
            stream.Filter.ProcessWithRotations(positions, rotations, frame.jointValidity, dt);

            var filtered = new PublicJointSample[declared.Length];
            for (int i = 0; i < declared.Length; i++)
            {
                var joint = declared[i];
                var pose = joint.Valid
                    ? new Pose(stream.Filter.FilteredPosition(i), stream.Filter.FilteredRotation(i))
                    : joint.Value;
                filtered[i] = new PublicJointSample(joint.Id, pose, joint.Valid, joint.Provenance);
            }
            if (!RetargetTypedPayload(side, filtered))
            {
                ResetStream(stream);
                return false;
            }

            stream.LastAccepted = frame.timestamp;
            stream.AcceptedFrame = frame;
            stream.Accepted++;
            if (stream.Segment.State != SegmentState.Open)
            {
                stream.Epoch++;
                stream.Segment.TryOpen(side + "-" + stream.Epoch, stream.Source + ":" + stream.Origin);
            }
            stream.Segment.Touch();
            if (isLeft) _leftTypedValid = true;
            else _rightTypedValid = true;
            return true;
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsValidRotation(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;

        static bool HasUnitScale(Vector3 scale) =>
            IsFinite(scale.x) && IsFinite(scale.y) && IsFinite(scale.z) &&
            Mathf.Abs(scale.x - 1f) <= 0.0001f &&
            Mathf.Abs(scale.y - 1f) <= 0.0001f &&
            Mathf.Abs(scale.z - 1f) <= 0.0001f;

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
