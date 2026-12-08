using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Control;
using Neuralife.VirtualHand.Control.Synergy;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Provenance lanes understood by the guarded software ingress.  Only
    /// Manual and Replay may be authorized here.  Device continues to require
    /// VirtualHandHost.SetTrackedSource(..., trustedDevice: true), while
    /// Inference and Assistance retain their existing intent/composer paths.
    /// </summary>
    public enum AuthorizedHandInputSource
    {
        Manual = 1,
        Replay = 2,
        Device = 3,
        Inference = 4,
        Assistance = 5,
        FinalOutput = 6
    }

    /// <summary>Typed, fail-closed admission and routing result.</summary>
    public enum AuthorizedHandInputRefusal
    {
        None = 0,
        HostDisabled,
        RouterDisabled,
        SourceNotPermitted,
        Unauthorized,
        GrantRevoked,
        InvalidSide,
        InvalidSourceIdentity,
        InvalidEpoch,
        StaleEpoch,
        SourceSwitchRequiresNewEpoch,
        InvalidRevision,
        DuplicateRevision,
        StaleRevision,
        InvalidTimestamp,
        NonMonotonicTimestamp,
        InvalidControls,
        InvalidWrist,
        DriverUnavailable,
        InvalidDeltaTime,
        TrackedSourcePreempted
    }

    /// <summary>
    /// Capability issued by VirtualHandHost for one stable software producer.
    /// Its constructor and router binding are internal, so a consumer cannot
    /// turn a DEVICE/INFERENCE/ASSISTANCE claim into an authorized manual lane.
    /// </summary>
    public sealed class AuthorizedHandInputGrant
    {
        public AuthorizedHandInputSource Source { get; }
        public string SourceId { get; }

        internal HandInputRouter Owner { get; }
        internal long Generation { get; }
        internal bool Revoked { get; set; }

        internal AuthorizedHandInputGrant(HandInputRouter owner,
                                          AuthorizedHandInputSource source,
                                          string sourceId, long generation)
        {
            Owner = owner;
            Source = source;
            SourceId = sourceId;
            Generation = generation;
        }
    }

    /// <summary>
    /// One side of a software pose. Controls are the frozen normalized 20
    /// channels; the optional wrist is a rigid pose in the existing tracking-
    /// origin coordinate context (metres, whole XYZW quaternion). The router
    /// deep-copies accepted data.
    /// </summary>
    public readonly struct AuthorizedHandInputFrame
    {
        public SeatedHandSide Side { get; }
        public AuthorizedHandInputSource Source { get; }
        public string SourceId { get; }
        public long Epoch { get; }
        public long Revision { get; }
        public double TimestampS { get; }
        public float[] Controls20 { get; }
        public bool HasWrist { get; }
        public Vector3 WristPositionM { get; }
        public Quaternion WristRotationXyzw { get; }

        public AuthorizedHandInputFrame(
            SeatedHandSide side, AuthorizedHandInputSource source, string sourceId,
            long epoch, long revision, double timestampS, float[] controls20,
            bool hasWrist = false, Vector3 wristPositionM = default,
            Quaternion wristRotationXyzw = default)
        {
            Side = side;
            Source = source;
            SourceId = sourceId;
            Epoch = epoch;
            Revision = revision;
            TimestampS = timestampS;
            Controls20 = controls20;
            HasWrist = hasWrist;
            WristPositionM = wristPositionM;
            WristRotationXyzw = wristRotationXyzw;
        }
    }

    /// <summary>Admission result; accepting a frame does not bypass routing.</summary>
    public readonly struct AuthorizedHandInputDecision
    {
        public bool Accepted { get; }
        public AuthorizedHandInputRefusal Refusal { get; }
        public string Detail { get; }

        internal AuthorizedHandInputDecision(
            bool accepted, AuthorizedHandInputRefusal refusal, string detail)
        {
            Accepted = accepted;
            Refusal = refusal;
            Detail = detail ?? string.Empty;
        }
    }

    /// <summary>One independently identified provenance lane.</summary>
    public readonly struct AuthorizedHandInputLaneSnapshot
    {
        public AuthorizedHandInputSource Source { get; }
        public string SourceId { get; }
        public int Authority { get; }
        public float SharedControlAuthority { get; }
        public bool Active { get; }
        public bool Routed => Active && Epoch == RoutedEpoch &&
                              Revision == RoutedRevision;
        public long Epoch { get; }
        public long Revision { get; }
        public long RoutedEpoch { get; }
        public long RoutedRevision { get; }
        public double TimestampS { get; }
        public long AcceptedFrames { get; }
        public long RejectedFrames { get; }
        public float[] Controls20 { get; }
        public bool HasWrist { get; }
        public Vector3 WristPositionM { get; }
        public Quaternion WristRotationXyzw { get; }

        internal AuthorizedHandInputLaneSnapshot(
            AuthorizedHandInputSource source, string sourceId,
            string producerSourceId, string producerCategory, string producerVersion,
            int authority,
            float sharedControlAuthority, bool active, long epoch, long revision,
            long routedEpoch, long routedRevision, double timestampS,
            long acceptedFrames, long rejectedFrames, float[] controls20,
            bool hasWrist, Vector3 wristPositionM,
            Quaternion wristRotationXyzw)
        {
            Source = source;
            SourceId = sourceId ?? string.Empty;
            ProducerSourceId = producerSourceId ?? string.Empty;
            ProducerCategory = producerCategory ?? string.Empty;
            ProducerVersion = producerVersion ?? string.Empty;
            Authority = authority;
            SharedControlAuthority = sharedControlAuthority;
            Active = active;
            Epoch = epoch;
            Revision = revision;
            RoutedEpoch = routedEpoch;
            RoutedRevision = routedRevision;
            TimestampS = timestampS;
            AcceptedFrames = acceptedFrames;
            RejectedFrames = rejectedFrames;
            Controls20 = controls20 == null ? null : (float[])controls20.Clone();
            HasWrist = hasWrist;
            WristPositionM = wristPositionM;
            WristRotationXyzw = wristRotationXyzw;
        }
    }

    /// <summary>Read-only diagnostics for UI/evidence; arrays are defensive copies.</summary>
    public readonly struct AuthorizedHandInputSnapshot
    {
        public bool Active { get; }
        public AuthorizedHandInputSource Source { get; }
        public string SourceId { get; }
        public string ProducerSourceId { get; }
        public string ProducerCategory { get; }
        public string ProducerVersion { get; }
        public long Epoch { get; }
        public long Revision { get; }
        public long RoutedEpoch { get; }
        public long RoutedRevision { get; }
        public double TimestampS { get; }
        public long ProductionWrites { get; }
        public AuthorizedHandInputRefusal LastRefusal { get; }
        public float[] ComposedControls20 { get; }
        public bool HasWrist { get; }
        public Vector3 WristPositionM { get; }
        public Quaternion WristRotationXyzw { get; }
        public AuthorizedHandInputSource WristSource { get; }
        public long WristEpoch { get; }
        public long WristRevision { get; }
        public AuthorizedHandInputLaneSnapshot[] Lanes { get; }

        internal AuthorizedHandInputSnapshot(
            bool active, AuthorizedHandInputSource source, string sourceId,
            string producerSourceId, string producerCategory, string producerVersion,
            long epoch, long revision,
            long routedEpoch, long routedRevision, double timestampS,
            long productionWrites,
            AuthorizedHandInputRefusal lastRefusal, float[] composedControls20,
            bool hasWrist, Vector3 wristPositionM, Quaternion wristRotationXyzw,
            AuthorizedHandInputSource wristSource, long wristEpoch,
            long wristRevision, AuthorizedHandInputLaneSnapshot[] lanes)
        {
            Active = active;
            Source = source;
            SourceId = sourceId ?? string.Empty;
            ProducerSourceId = producerSourceId ?? string.Empty;
            ProducerCategory = producerCategory ?? string.Empty;
            ProducerVersion = producerVersion ?? string.Empty;
            Epoch = epoch;
            Revision = revision;
            RoutedEpoch = routedEpoch;
            RoutedRevision = routedRevision;
            TimestampS = timestampS;
            ProductionWrites = productionWrites;
            LastRefusal = lastRefusal;
            ComposedControls20 = composedControls20 == null
                ? null : (float[])composedControls20.Clone();
            HasWrist = hasWrist;
            WristPositionM = wristPositionM;
            WristRotationXyzw = wristRotationXyzw;
            WristSource = wristSource;
            WristEpoch = wristEpoch;
            WristRevision = wristRevision;
            Lanes = lanes == null ? Array.Empty<AuthorizedHandInputLaneSnapshot>()
                                  : (AuthorizedHandInputLaneSnapshot[])lanes.Clone();
        }
    }

    /// <summary>The only control writer on routed rigs. Tracked input precedes controller fallback.</summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Hand Input Router")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-5)]
    public sealed class HandInputRouter : MonoBehaviour
    {
        public ControllerHandPair controllerPair;
        [SerializeField] XRHandsPoseProvider trackedSource;
        public XRHandsPoseProvider TrackedSource => trackedSource;

        [Tooltip("Additional providers in increasing priority order; untracked inputs have no contact authority.")]
        public IHandPoseProvider[] providers;

        internal IHandIntentInputProvider IntentSource { get; set; }

        const int DeviceLayerAuthority = 1000;
        const int ManualLayerAuthority = 800;
        const int ReplayLayerAuthority = 700;
        const int AssistanceLayerAuthority = 600;
        const int InferenceLayerAuthority = 500;

        static readonly bool[] FullControlMask = CreateFullControlMask();
        static readonly JointDofKind[] SupportedControlDofs =
            { JointDofKind.Flexion, JointDofKind.Spread };

        sealed class AuthorizedIngressProvider : IHandPoseProvider
        {
            readonly SeatedHandSide _side;
            readonly IngressState _state;

            public AuthorizedIngressProvider(SeatedHandSide side, IngressState state)
            {
                _side = side;
                _state = state;
            }

            LaneState Final => _state.Lane(AuthorizedHandInputSource.FinalOutput);

            public string ProviderName => IsActive
                ? "authorized-" + SourceCategory
                : "authorized-software-ingress";
            public bool IsActive => Final.Active && Final.Controls != null;
            public string SourceCategory => SourceCategoryOf(_state.OutputSource);

            public float[] GetPose(SeatedHandSide side)
            {
                return side == _side && IsActive ? Final.Controls : null;
            }

            public bool TryGetWrist(SeatedHandSide side, out Vector3 worldPosition,
                                    out Quaternion worldRotation)
            {
                worldPosition = default;
                worldRotation = Quaternion.identity;
                if (side != _side || !IsActive || !Final.HasWrist)
                    return false;
                worldPosition = Final.WristPositionM;
                worldRotation = Final.WristRotation;
                return true;
            }
        }

        sealed class LaneState
        {
            public readonly AuthorizedHandInputSource Source;
            public AuthorizedHandInputGrant Grant;
            public string SourceId;
            public string ProducerSourceId;
            public string ProducerCategory;
            public string ProducerVersion;
            public float SharedControlAuthority;
            public bool Active;
            public long Epoch;
            public long Revision;
            public long RoutedEpoch;
            public long RoutedRevision;
            public double TimestampS;
            public float[] Controls;
            public bool HasWrist;
            public Vector3 WristPositionM;
            public Quaternion WristRotation = Quaternion.identity;
            public long AcceptedFrames;
            public long RejectedFrames;

            public LaneState(AuthorizedHandInputSource source)
            {
                Source = source;
            }
        }

        sealed class IngressState
        {
            public readonly JointCommandComposer Composer;
            public readonly AuthorizedIngressProvider Provider;
            public readonly LaneState[] Lanes = new LaneState[7];
            public readonly List<JointCommandLayer> ControlLayers =
                new List<JointCommandLayer>(3);

            public float[] IntentFinalControls;
            public AuthorizedHandInputSource OutputSource;
            public AuthorizedHandInputSource WristSource;
            public AuthorizedHandInputRefusal LastRefusal;

            public IngressState(SeatedHandSide side)
            {
                Composer = new JointCommandComposer(CreateSoftwareIngressLimits());
                for (int i = 1; i < Lanes.Length; i++)
                    Lanes[i] = new LaneState((AuthorizedHandInputSource)i);
                Provider = new AuthorizedIngressProvider(side, this);
            }

            public LaneState Lane(AuthorizedHandInputSource source)
            {
                int index = (int)source;
                return index > 0 && index < Lanes.Length ? Lanes[index] : null;
            }

            public bool HasAuthorizedSoftware =>
                (Lane(AuthorizedHandInputSource.Manual).Active &&
                 Lane(AuthorizedHandInputSource.Manual).Grant != null) ||
                (Lane(AuthorizedHandInputSource.Replay).Active &&
                 Lane(AuthorizedHandInputSource.Replay).Grant != null);
        }

        sealed class Side
        {
            public HandRigDriver Driver;
            public IHandPoseProvider Provider;
            public long Epoch, Revision, Writes;
            public long LastProductionWriteTick = long.MinValue;
            public int WrittenFrame = -1;
            public bool ControllerPose;
            public readonly IngressState Ingress;

            public Side(SeatedHandSide side)
            {
                Ingress = new IngressState(side);
            }
        }

        readonly Side _left = new Side(SeatedHandSide.Left);
        readonly Side _right = new Side(SeatedHandSide.Right);
        long _grantGeneration = 1;
        long _lastRouteTick = long.MinValue;
        long _editRouteTick;

        /// <summary>One notification per accepted/revoked hand epoch, including changes within one poll.</summary>
        public event Action<SeatedHandSide, long, bool> TrackingChanged;

        public IHandPoseProvider ActiveProviderLeft => _left.Provider;
        public IHandPoseProvider ActiveProviderRight => _right.Provider;

        public long ControlWrites(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _left.Writes : side == SeatedHandSide.Right ? _right.Writes : 0;

        internal bool TryAuthorizeSoftwareInput(
            AuthorizedHandInputSource source, string sourceId,
            out AuthorizedHandInputGrant grant,
            out AuthorizedHandInputDecision decision)
        {
            grant = null;
            if (!isActiveAndEnabled)
            {
                decision = NewDecision(false, AuthorizedHandInputRefusal.RouterDisabled,
                    "The production router is disabled.");
                return false;
            }
            if (!IsPermittedSoftwareSource(source))
            {
                decision = NewDecision(false, AuthorizedHandInputRefusal.SourceNotPermitted,
                    "Only MANUAL and REPLAY may obtain a software ingress grant.");
                return false;
            }
            if (string.IsNullOrWhiteSpace(sourceId))
            {
                decision = NewDecision(false, AuthorizedHandInputRefusal.InvalidSourceIdentity,
                    "sourceId must be a stable non-empty producer identity.");
                return false;
            }

            grant = new AuthorizedHandInputGrant(
                this, source, sourceId.Trim(), _grantGeneration);
            decision = NewDecision(true, AuthorizedHandInputRefusal.None,
                "Software ingress grant issued; no rig write has occurred.");
            return true;
        }

        internal bool TrySubmitAuthorizedInput(
            AuthorizedHandInputGrant grant, in AuthorizedHandInputFrame frame,
            out AuthorizedHandInputDecision decision)
        {
            if (frame.Side != SeatedHandSide.Left && frame.Side != SeatedHandSide.Right)
            {
                decision = NewDecision(false, AuthorizedHandInputRefusal.InvalidSide,
                    "The frame must identify Left or Right.");
                return false;
            }

            Side route = GetSide(frame.Side);
            IngressState state = route.Ingress;
            LaneState lane = state.Lane(frame.Source);
            if (!isActiveAndEnabled)
                return Reject(route, frame, AuthorizedHandInputRefusal.RouterDisabled,
                    "The production router is disabled.", out decision);
            if (!IsPermittedSoftwareSource(frame.Source))
                return Reject(route, frame, AuthorizedHandInputRefusal.SourceNotPermitted,
                    "DEVICE, INFERENCE and ASSISTANCE cannot enter through the manual/replay seam.",
                    out decision);
            if (grant == null || grant.Owner != this)
                return Reject(route, frame, AuthorizedHandInputRefusal.Unauthorized,
                    "No Host-issued capability is bound to this frame.", out decision);
            if (grant.Revoked || grant.Generation != _grantGeneration)
                return Reject(route, frame, AuthorizedHandInputRefusal.GrantRevoked,
                    "The software ingress capability has been revoked.", out decision);
            if (frame.Source != grant.Source ||
                !string.Equals(frame.SourceId, grant.SourceId, StringComparison.Ordinal))
                return Reject(route, frame, AuthorizedHandInputRefusal.InvalidSourceIdentity,
                    "Frame provenance must exactly match the grant source and sourceId.",
                    out decision);

            EnsureDrivers();
            // A bound driver is enough to admit the frame. The rig itself may be
            // hidden right now because the presentation layer keeps production
            // hand roots down until a tracked wrist arrives; refusing here would
            // make a software MANUAL/REPLAY lane impossible to open at all. The
            // tick that consumes the lane brings its own target rig up.
            if (!route.Driver)
                return Reject(route, frame, AuthorizedHandInputRefusal.DriverUnavailable,
                    "No claimed HandRigDriver is bound to this side.", out decision);
            if (frame.Epoch <= 0)
                return Reject(route, frame, AuthorizedHandInputRefusal.InvalidEpoch,
                    "epoch must be positive.", out decision);
            if (frame.Revision <= 0)
                return Reject(route, frame, AuthorizedHandInputRefusal.InvalidRevision,
                    "revision must be positive.", out decision);
            if (!IsFinite(frame.TimestampS) || frame.TimestampS < 0d)
                return Reject(route, frame, AuthorizedHandInputRefusal.InvalidTimestamp,
                    "timestamp_s must be finite and non-negative.", out decision);
            if (!HandRigDriver.IsValidControlArray(frame.Controls20))
                return Reject(route, frame, AuthorizedHandInputRefusal.InvalidControls,
                    "controls20 must contain exactly 20 finite normalized values in [0,1].",
                    out decision);
            if (frame.HasWrist &&
                (!IsFinite(frame.WristPositionM) || !IsNormalizable(frame.WristRotationXyzw)))
                return Reject(route, frame, AuthorizedHandInputRefusal.InvalidWrist,
                    "The optional wrist must be finite metres plus a normalizable XYZW quaternion.",
                    out decision);

            bool sameIdentity = lane.Active && lane.Grant == grant &&
                string.Equals(lane.SourceId, frame.SourceId, StringComparison.Ordinal);
            if ((lane.Active && frame.Epoch < lane.Epoch) ||
                (!lane.Active && lane.Epoch > 0 && frame.Epoch <= lane.Epoch))
                return Reject(route, frame, AuthorizedHandInputRefusal.StaleEpoch,
                    "A lost or superseded lane must recover with a strictly newer epoch.",
                    out decision);
            if (lane.Active && frame.Epoch == lane.Epoch && !sameIdentity)
                return Reject(route, frame,
                    AuthorizedHandInputRefusal.SourceSwitchRequiresNewEpoch,
                    "Changing source identity requires a strictly newer epoch.", out decision);
            if (lane.Active && frame.Epoch == lane.Epoch && sameIdentity)
            {
                if (frame.Revision == lane.Revision)
                    return Reject(route, frame, AuthorizedHandInputRefusal.DuplicateRevision,
                        "revision is a duplicate within the active epoch.", out decision);
                if (frame.Revision < lane.Revision)
                    return Reject(route, frame, AuthorizedHandInputRefusal.StaleRevision,
                        "revision moved backwards within the active epoch.", out decision);
            }
            if (lane.AcceptedFrames > 0 && frame.TimestampS <= lane.TimestampS)
                return Reject(route, frame,
                    AuthorizedHandInputRefusal.NonMonotonicTimestamp,
                    "timestamp_s must strictly increase within this provenance lane.",
                    out decision);

            bool resetsTemporalState = !lane.Active || !sameIdentity ||
                                       lane.Epoch != frame.Epoch;

            lane.Active = true;
            lane.Grant = grant;
            lane.SourceId = frame.SourceId;
            lane.ProducerSourceId = frame.SourceId;
            lane.ProducerCategory = SourceCategoryOf(frame.Source);
            lane.ProducerVersion = string.Empty;
            lane.Epoch = frame.Epoch;
            lane.Revision = frame.Revision;
            lane.RoutedEpoch = lane.RoutedRevision = 0;
            lane.TimestampS = frame.TimestampS;
            lane.Controls = (float[])frame.Controls20.Clone();
            lane.HasWrist = frame.HasWrist;
            lane.WristPositionM = frame.WristPositionM;
            lane.WristRotation = frame.HasWrist
                ? Normalize(frame.WristRotationXyzw) : Quaternion.identity;
            lane.AcceptedFrames++;
            state.LastRefusal = AuthorizedHandInputRefusal.None;
            bool affectsFinal = LaneAffectsFinal(state, lane);
            if (resetsTemporalState && affectsFinal)
                ResetComposerFromDisplayed(route);
            if (affectsFinal)
                InvalidateFinal(route);

            decision = NewDecision(true, AuthorizedHandInputRefusal.None,
                "Frame admitted; composition and the sole rig write occur on the next router tick.");
            return true;
        }

        internal bool EndAuthorizedInput(AuthorizedHandInputGrant grant,
                                         SeatedHandSide side)
        {
            if (!IsIssuedGrant(grant) ||
                (side != SeatedHandSide.Left && side != SeatedHandSide.Right))
                return false;
            Side route = GetSide(side);
            LaneState lane = route.Ingress.Lane(grant.Source);
            if (lane == null || lane.Grant != grant)
                return false;
            LoseLane(route, lane, AuthorizedHandInputRefusal.None);
            return true;
        }

        internal bool RevokeAuthorizedInput(AuthorizedHandInputGrant grant)
        {
            if (!IsIssuedGrant(grant))
                return false;
            grant.Revoked = true;
            LoseGrantLanes(_left, grant, AuthorizedHandInputRefusal.GrantRevoked);
            LoseGrantLanes(_right, grant, AuthorizedHandInputRefusal.GrantRevoked);
            return true;
        }

        internal void RevokeAllAuthorizedInput()
        {
            _grantGeneration++;
            LoseAllAuthorizedLanes(_left, AuthorizedHandInputRefusal.GrantRevoked);
            LoseAllAuthorizedLanes(_right, AuthorizedHandInputRefusal.GrantRevoked);
        }

        /// <summary>Returns software-lane diagnostics without exposing mutable state.</summary>
        public bool TryGetAuthorizedInputSnapshot(SeatedHandSide side,
                                                  out AuthorizedHandInputSnapshot snapshot)
        {
            snapshot = default;
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;
            Side route = GetSide(side);
            IngressState state = route.Ingress;
            LaneState final = state.Lane(AuthorizedHandInputSource.FinalOutput);
            LaneState primary = final.Active
                ? state.Lane(state.OutputSource)
                : SelectHighestControlLane(state);
            LaneState wrist = final.Active && final.HasWrist
                ? state.Lane(state.WristSource) : null;
            snapshot = new AuthorizedHandInputSnapshot(
                final.Active || primary != null,
                primary?.Source ?? default, primary?.SourceId,
                primary?.ProducerSourceId, primary?.ProducerCategory,
                primary?.ProducerVersion,
                primary?.Epoch ?? 0, primary?.Revision ?? 0,
                final.Active ? primary?.RoutedEpoch ?? 0 : 0,
                final.Active ? primary?.RoutedRevision ?? 0 : 0,
                primary?.TimestampS ?? 0d, ProductionWrites(state),
                state.LastRefusal,
                final.Active ? final.Controls : null,
                final.Active && final.HasWrist,
                final.WristPositionM, final.WristRotation,
                state.WristSource, wrist?.Epoch ?? 0,
                wrist?.Revision ?? 0, BuildLaneSnapshots(state));
            return true;
        }

        internal void ClearIntentLanes(SeatedHandSide side)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return;
            Side route = GetSide(side);
            IngressState state = route.Ingress;
            bool selected = state.OutputSource == AuthorizedHandInputSource.Inference ||
                            state.OutputSource == AuthorizedHandInputSource.Assistance;
            ClearObservedLane(state.Lane(AuthorizedHandInputSource.Inference));
            ClearObservedLane(state.Lane(AuthorizedHandInputSource.Assistance));
            state.IntentFinalControls = null;
            if (selected && !state.HasAuthorizedSoftware)
                InvalidateFinal(route);
        }

        public void ConfigureControllerSource(ControllerHandPair pair, XRHandsPoseProvider provider)
        {
            if (trackedSource || !pair || !provider || (controllerPair && controllerPair != pair))
                throw new ArgumentException("Expected the owning pair and an unused tracked source slot.");
            controllerPair = pair;
            trackedSource = provider;
        }

        public void ConfigureTrackedReplay(XRHandsPoseProvider provider, HandRigDriver left, HandRigDriver right)
        {
            if (trackedSource || controllerPair || !provider || !left || !right || left == right ||
                !left.IsMirrored || right.IsMirrored)
                throw new ArgumentException("Expected an unused router, a tracked source, and distinct left/right rigs.");
            if (!BindDrivers(left, right))
                throw new InvalidOperationException("A rig already has a control writer.");
            trackedSource = provider;
        }

        void Awake() => EnsureDrivers();

        void OnDisable()
        {
            RevokeAllAuthorizedInput();
            LoseTracked(SeatedHandSide.Left, _left);
            LoseTracked(SeatedHandSide.Right, _right);
            _left.Provider = _right.Provider = null;
            _left.ControllerPose = _right.ControllerPose = false;
            _left.LastProductionWriteTick = _right.LastProductionWriteTick = long.MinValue;
            _lastRouteTick = long.MinValue;
        }

        void OnDestroy()
        {
            if (_left.Driver) _left.Driver.ReleaseControlWriter(this);
            if (_right.Driver) _right.Driver.ReleaseControlWriter(this);
        }

        void EnsureDrivers()
        {
            if (_left.Driver || _right.Driver)
                return;
            if (!controllerPair)
                controllerPair = GetComponent<ControllerHandPair>();
            if (controllerPair)
            {
                if (controllerPair.leftHand && controllerPair.rightHand)
                    BindDrivers(controllerPair.leftHand, controllerPair.rightHand);
                return;
            }

            HandRigDriver left = null, right = null;
            foreach (var driver in GetComponentsInChildren<HandRigDriver>(true))
            {
                if (driver.IsMirrored) left = driver;
                else right = driver;
            }
            BindDrivers(left, right);
        }

        bool BindDrivers(HandRigDriver left, HandRigDriver right)
        {
            if (left && (left == right || !left.TryClaimControlWriter(this)))
                return false;
            if (right && !right.TryClaimControlWriter(this))
            {
                if (left) left.ReleaseControlWriter(this);
                return false;
            }
            _left.Driver = left;
            _right.Driver = right;
            return true;
        }

        void Update() => RouteMeasuredInput(Time.deltaTime, Time.frameCount);

        /// <summary>
        /// Routes the current Unity update step. Production callers share
        /// Time.frameCount; the EditMode-only counter preserves legacy tests.
        /// </summary>
        internal void RouteInput(float deltaTime)
        {
            // Explicit caller-driven routing (labs / deterministic fixtures)
            // keeps its own monotone tick in BOTH EditMode and PlayMode.
            // Reusing Time.frameCount here would suppress the lab's route
            // after Unity's Update already consumed that frame, starving the
            // freshly published replay frame and its contact authorization.
            long floor = _lastRouteTick == long.MaxValue
                ? long.MaxValue - 1 : _lastRouteTick;
            _editRouteTick = Math.Max(_editRouteTick + 1, floor + 1);
            RouteMeasuredInput(deltaTime, _editRouteTick);
        }

        /// <summary>
        /// Deterministic route seam for an owning loop. updateTick must be
        /// monotone; older ticks are no-ops and a hand already written at this
        /// tick cannot be written again. A duplicate invocation may consume a
        /// newly admitted sample only for a hand that has not yet written in
        /// that tick. Returns true only when this invocation opened the step.
        /// </summary>
        internal bool RouteInputForTesting(float deltaTime, long updateTick)
            => RouteMeasuredInput(deltaTime, updateTick);

        bool RouteMeasuredInput(float deltaTime, long updateTick)
        {
            if (!isActiveAndEnabled)
                return false;
            if (updateTick < _lastRouteTick)
                return false;
            bool ownsNewTick = updateTick > _lastRouteTick;
            if (ownsNewTick)
                _lastRouteTick = updateTick;
            EnsureDrivers();
            ApplySide(SeatedHandSide.Left, _left, deltaTime, updateTick);
            ApplySide(SeatedHandSide.Right, _right, deltaTime, updateTick);
            return ownsNewTick;
        }

        internal bool TryGetTrackedWrist(SeatedHandSide side, out Pose pose)
        {
            pose = default;
            if (!isActiveAndEnabled)
                return false;
            Side route = side == SeatedHandSide.Left ? _left :
                         side == SeatedHandSide.Right ? _right : null;
            if (route != null && trackedSource)
            {
                // Bootstrap seam. Production hand roots ship disabled and are
                // brought up by the first valid wrist pose; a production write
                // needs an already active rig, so requiring a routed epoch
                // before any wrist pose can render would keep the rig hidden
                // forever. Once the router has written once, only the routed
                // pose counts.
                if (route.Epoch == 0)
                {
                    if (trackedSource.TryGetAcceptedFrame(side, out var bootstrap,
                                                          out _, out _) &&
                        bootstrap.wristPositionValid && bootstrap.wristRotationValid)
                    {
                        pose = new Pose(bootstrap.wristPosition, bootstrap.wristRotation);
                        return true;
                    }
                }
                else if (trackedSource.TryGetAcceptedFrame(side, out var frame,
                                                           out long epoch, out long revision) &&
                         route.Epoch == epoch && route.Revision == revision &&
                         frame.wristPositionValid && frame.wristRotationValid)
                {
                    pose = new Pose(frame.wristPosition, frame.wristRotation);
                    return true;
                }
            }

            if (route == null)
                return false;
            var ingress = route.Ingress;
            if (!ingress.Provider.TryGetWrist(side, out var position, out var rotation))
                return false;
            pose = new Pose(position, rotation);
            return true;
        }

        /// <summary>
        /// True when this side is owned by an admitted software (MANUAL/REPLAY)
        /// lane. The presentation layer uses this to decide whether it may hide
        /// the hand: a lane that already owns the side must stay renderable,
        /// otherwise the pair would re-hide the very rig the router is writing
        /// to and the write target would drop out of the hierarchy every frame.
        /// This is a read-only query; it grants no input authority.
        /// </summary>
        internal bool HasAdmittedSoftwareLane(SeatedHandSide side)
        {
            Side route = side == SeatedHandSide.Left ? _left :
                         side == SeatedHandSide.Right ? _right : null;
            return route != null && route.Ingress.HasAuthorizedSoftware;
        }

        /// <summary>
        /// Read-only: the rig this router actually writes for a side. Callers
        /// must not write through it; it exists so verification code can assert
        /// on the rig that received the write instead of guessing from flags.
        /// </summary>
        internal HandRigDriver DriverFor(SeatedHandSide side)
        {
            Side route = side == SeatedHandSide.Left ? _left :
                         side == SeatedHandSide.Right ? _right : null;
            return route != null ? route.Driver : null;
        }

        internal bool TryGetRoutedFrame(SeatedHandSide side, out HandTrackingFrame frame,
                                        out long epoch, out long revision, out bool measured)
        {
            frame = default;
            epoch = revision = 0;
            measured = false;
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;
            var route = side == SeatedHandSide.Left ? _left : _right;
            if (!isActiveAndEnabled || !route.Driver || !route.Driver.isActiveAndEnabled ||
                !trackedSource || route.Epoch == 0 ||
                (controllerPair && !controllerPair.CanRouteTracked(side)) ||
                !trackedSource.TryGetAcceptedFrame(side, out frame, out epoch, out revision) ||
                route.Epoch != epoch || route.Revision != revision)
                return false;

            measured = trackedSource.IsMeasuredFrame(frame);
            return true;
        }

        internal bool IsFreshRoutedSample(SeatedHandSide side)
        {
            var route = side == SeatedHandSide.Left ? _left : _right;
            return trackedSource && route.WrittenFrame == Time.frameCount &&
                trackedSource.IsTypedPayloadValid(side);
        }

        void ApplySide(SeatedHandSide side, Side route, float dt, long updateTick)
        {
            var driver = route.Driver;
            if (route.LastProductionWriteTick == updateTick)
                return;
            if (driver && driver.isActiveAndEnabled && trackedSource &&
                (!controllerPair || controllerPair.CanRouteTracked(side)) &&
                trackedSource.TryGetAcceptedFrame(side, out var trackedFrame,
                                                  out long epoch, out long revision))
            {
                if (route.Ingress.HasAuthorizedSoftware &&
                    (route.Epoch != epoch || route.Revision != revision))
                {
                    // Preempt a software lane only for a tracked frame that is
                    // actually NEW. The provider keeps handing back the last
                    // accepted frame after it stops publishing; preempting on
                    // that stale repeat revoked every software lane once per
                    // tick, so a held MANUAL pose could never survive a replay
                    // source going quiet.
                    LaneState final = route.Ingress.Lane(
                        AuthorizedHandInputSource.FinalOutput);
                    LaneState output = route.Ingress.Lane(
                        route.Ingress.OutputSource);
                    bool preserveTrackedOutput = final.Active && output != null &&
                        output.Grant == null && route.Epoch == epoch &&
                        route.Revision == revision;
                    LoseAllAuthorizedLanes(route,
                        AuthorizedHandInputRefusal.TrackedSourcePreempted,
                        preserveTrackedOutput);
                }
                if (route.Epoch != epoch)
                    LoseTracked(side, route);
                if (route.Revision != revision &&
                    driver.ApplyRoutedControls(this, trackedSource.GetPose(side)))
                {
                    route.Writes++;
                    route.LastProductionWriteTick = updateTick;
                    route.Revision = revision;
                    route.WrittenFrame = Time.frameCount;
                    route.Provider = trackedSource;
                    route.ControllerPose = false;
                    PublishTrackedOutput(route, trackedFrame, epoch, revision,
                                         trackedSource.GetPose(side));
                    if (route.Epoch == 0)
                    {
                        route.Epoch = epoch;
                        TrackingChanged?.Invoke(side, epoch, true);
                    }
                }
                if (route.Epoch != 0)
                    return;
            }

            LoseTracked(side, route);
            if (!driver)
            {
                if (route.Ingress.HasAuthorizedSoftware)
                    LoseAllAuthorizedLanes(route,
                        AuthorizedHandInputRefusal.DriverUnavailable);
                route.ControllerPose = false;
                return;
            }
            if (!driver.isActiveAndEnabled)
            {
                // The presentation layer hides a production hand root until a
                // tracked wrist arrives, but an admitted software lane already
                // owns this side. Bringing the write target up is part of the
                // write; without it a MANUAL/REPLAY lane would deadlock against
                // a hidden rig. No second writer or contact authority is added.
                if (!route.Ingress.HasAuthorizedSoftware)
                {
                    route.ControllerPose = false;
                    return;
                }
                if (!driver.gameObject.activeSelf)
                    driver.gameObject.SetActive(true);
                if (!driver.isActiveAndEnabled)
                {
                    route.ControllerPose = false;
                    return;
                }
            }

            CaptureIntentLanes(side, route);
            if (ApplyAuthorized(route, dt, updateTick))
                return;

            if (IntentSource != null && (!controllerPair || controllerPair.CanRouteIntent(side)))
            {
                var intent = GetIntentPose(side);
                if (intent != null)
                {
                    bool intentWritten = !SameControls(intent, driver.LastControls) &&
                                         driver.ApplyRoutedControls(this, intent);
                    if (intentWritten)
                    {
                        route.Writes++;
                        route.LastProductionWriteTick = updateTick;
                    }
                    PublishIntentOutput(route, intent);
                    route.LastProductionWriteTick = updateTick;
                    route.Provider = IntentSource;
                    route.ControllerPose = false;
                    return;
                }
            }

            if (controllerPair)
            {
                var controls = controllerPair.GetControlCandidate(side);
                if (controllerPair.IsMirroringTracked(side, out var operating) && trackedSource)
                    controls = trackedSource.GetPose(operating);
                else if (IntentSource != null && controllerPair.IsMirroringController(side, out operating))
                    controls = IntentSource.GetPose(operating) ?? controls;

                if (controls != null)
                {
                    if (!SameControls(controls, driver.LastControls) &&
                        driver.ApplyRoutedControls(this, controls))
                    {
                        route.Writes++;
                        route.LastProductionWriteTick = updateTick;
                    }
                    route.ControllerPose = true;
                    return;
                }
                route.ControllerPose = false;
            }

            for (int i = (providers?.Length ?? 0) - 1; i >= 0; i--)
            {
                var provider = providers[i];
                if (provider == null || provider == trackedSource || !provider.IsActive)
                    continue;
                if (!driver.SmoothRoutedControls(this, provider.GetPose(side), 0.08f, dt))
                    continue;
                route.Provider = provider;
                route.Writes++;
                route.LastProductionWriteTick = updateTick;
                return;
            }
        }

        float[] GetIntentPose(SeatedHandSide side)
        {
            if (IntentSource is IHandIntentInputProvider)
                return GetSide(side)?.Ingress.IntentFinalControls;
            return IntentSource?.GetPose(side);
        }

        bool ApplyAuthorized(Side route, float dt, long updateTick)
        {
            IngressState state = route.Ingress;
            if (!state.HasAuthorizedSoftware)
                return false;

            route.Provider = state.Provider;
            route.ControllerPose = false;
            if (!IsFinite(dt) || dt <= 0f)
            {
                state.LastRefusal = AuthorizedHandInputRefusal.InvalidDeltaTime;
                route.LastProductionWriteTick = updateTick;
                return true;
            }

            List<JointCommandLayer> layers = state.ControlLayers;
            layers.Clear();
            AddDrivableLane(state.Lane(AuthorizedHandInputSource.Manual),
                            layers);
            AddDrivableLane(state.Lane(AuthorizedHandInputSource.Replay),
                            layers);

            LaneState assistance = state.Lane(AuthorizedHandInputSource.Assistance);
            LaneState inference = state.Lane(AuthorizedHandInputSource.Inference);
            LaneState intentCandidate = assistance.Active &&
                                        assistance.SharedControlAuthority > 0f
                ? assistance : inference.Active ? inference : null;
            if (intentCandidate != null &&
                HandRigDriver.IsValidControlArray(state.IntentFinalControls))
            {
                AddDrivableLane(intentCandidate, layers, state.IntentFinalControls);
            }

            JointCommandComposition composition = state.Composer.Compose(layers, dt);
            if (!composition.Valid || composition.Refusals.Count != 0)
            {
                state.LastRefusal = AuthorizedHandInputRefusal.InvalidControls;
                route.LastProductionWriteTick = updateTick;
                return true;
            }

            LaneState selectedControl = SelectHighestControlLane(state);
            if (selectedControl == null)
                return false;
            LaneState selectedWrist = SelectHighestWristLane(state);
            LaneState final = state.Lane(AuthorizedHandInputSource.FinalOutput);
            bool controlIdentityChanged = !final.Active ||
                state.OutputSource != selectedControl.Source ||
                selectedControl.RoutedEpoch != selectedControl.Epoch ||
                selectedControl.RoutedRevision != selectedControl.Revision;
            bool publishedControlsChanged =
                !SameControls(composition.Controls, final.Controls);
            bool controlsWritten = !SameControls(composition.Controls,
                                                 route.Driver.LastControls);
            if (controlsWritten &&
                !route.Driver.ApplyRoutedControls(this, composition.Controls))
            {
                state.LastRefusal = AuthorizedHandInputRefusal.DriverUnavailable;
                route.LastProductionWriteTick = updateTick;
                return true;
            }

            bool wristRouted = selectedWrist != null;
            bool wristIdentityChanged = !final.Active ||
                final.HasWrist != wristRouted ||
                (wristRouted &&
                 (state.WristSource != selectedWrist.Source ||
                  selectedWrist.RoutedEpoch != selectedWrist.Epoch ||
                  selectedWrist.RoutedRevision != selectedWrist.Revision));
            bool publishOutput = controlIdentityChanged ||
                                 publishedControlsChanged || wristIdentityChanged;

            if (controlsWritten)
                route.Writes++;

            MarkRouted(state.Lane(AuthorizedHandInputSource.Manual));
            MarkRouted(state.Lane(AuthorizedHandInputSource.Replay));
            MarkRouted(inference);
            MarkRouted(assistance);
            if (publishOutput)
                PublishFinalLane(state, selectedControl, selectedWrist,
                                 composition.Controls);
            state.LastRefusal = AuthorizedHandInputRefusal.None;
            // Reserve this hand for the measured update tick even when the
            // settled output needed no new publication. A second caller in
            // the same Unity frame cannot advance the composer again.
            route.LastProductionWriteTick = updateTick;
            return true;
        }

        void LoseLane(Side route, LaneState lane,
                      AuthorizedHandInputRefusal reason)
        {
            if (!ClearAuthorizedLane(route.Ingress, lane, reason))
                return;
            ResetComposerFromDisplayed(route);
            InvalidateFinal(route);
        }

        static bool ClearAuthorizedLane(IngressState state, LaneState lane,
                                        AuthorizedHandInputRefusal reason)
        {
            if (lane == null || (!lane.Active && lane.Grant == null))
                return false;
            lane.Active = false;
            lane.Grant = null;
            lane.Controls = null;
            lane.ProducerSourceId = null;
            lane.ProducerCategory = null;
            lane.ProducerVersion = null;
            lane.RoutedEpoch = lane.RoutedRevision = 0;
            lane.HasWrist = false;
            lane.WristPositionM = default;
            lane.WristRotation = Quaternion.identity;
            state.LastRefusal = reason;
            return true;
        }

        void LoseGrantLanes(Side route, AuthorizedHandInputGrant grant,
                            AuthorizedHandInputRefusal reason)
        {
            LaneState lane = grant == null ? null : route.Ingress.Lane(grant.Source);
            if (lane != null && lane.Grant == grant)
                LoseLane(route, lane, reason);
        }

        void LoseAllAuthorizedLanes(Side route,
                                    AuthorizedHandInputRefusal reason,
                                    bool preserveFinal = false)
        {
            IngressState state = route.Ingress;
            bool changed = ClearAuthorizedLane(state,
                state.Lane(AuthorizedHandInputSource.Manual), reason);
            changed |= ClearAuthorizedLane(state,
                state.Lane(AuthorizedHandInputSource.Replay), reason);
            if (!changed)
                return;
            ResetComposerFromDisplayed(route);
            if (!preserveFinal)
                InvalidateFinal(route);
        }

        static void AddDrivableLane(
            LaneState lane, List<JointCommandLayer> layers, float[] values = null)
        {
            values = values ?? lane?.Controls;
            if (lane == null || !lane.Active ||
                !HandRigDriver.IsValidControlArray(values))
                return;
            string name = SourceCategoryOf(lane.Source) + ":" +
                          (lane.SourceId ?? "-") + ":" + lane.Epoch;
            var layer = new JointCommandLayer(
                name, SourceCategoryOf(lane.Source), LayerAuthorityOf(lane.Source),
                FullControlMask, values, SupportedControlDofs);
            layers.Add(layer);
        }

        static LaneState SelectHighestControlLane(IngressState state)
        {
            // A wrist-only MANUAL grant keeps the hand's wrist lane authorized,
            // but it cannot claim provenance for the 20 finger controls.
            LaneState manual = state.Lane(AuthorizedHandInputSource.Manual);
            if (manual.Active && manual.Grant != null &&
                HandRigDriver.IsValidControlArray(manual.Controls))
                return manual;
            LaneState replay = state.Lane(AuthorizedHandInputSource.Replay);
            if (replay.Active && replay.Grant != null &&
                HandRigDriver.IsValidControlArray(replay.Controls))
                return replay;
            LaneState assistance = state.Lane(AuthorizedHandInputSource.Assistance);
            // Assistance controls can be signed; only the validated final pose is drivable.
            if (assistance.Active && assistance.SharedControlAuthority > 0f &&
                IsValidIntentControls(state.IntentFinalControls))
                return assistance;
            LaneState inference = state.Lane(AuthorizedHandInputSource.Inference);
            return inference.Active && IsValidIntentControls(inference.Controls) &&
                   IsValidIntentControls(state.IntentFinalControls)
                ? inference : null;
        }
        static LaneState SelectHighestWristLane(IngressState state)
        {
            LaneState manual = state.Lane(AuthorizedHandInputSource.Manual);
            if (manual.Active && manual.Grant != null && manual.HasWrist)
                return manual;
            LaneState replay = state.Lane(AuthorizedHandInputSource.Replay);
            return replay.Active && replay.Grant != null && replay.HasWrist
                ? replay : null;
        }

        static bool LaneAffectsFinal(IngressState state, LaneState lane)
        {
            LaneState final = state.Lane(AuthorizedHandInputSource.FinalOutput);
            if (!final.Active)
                return SelectHighestControlLane(state) == lane;
            if (state.OutputSource == lane.Source ||
                state.WristSource == lane.Source)
                return true;
            return LayerAuthorityOf(lane.Source) >
                   LayerAuthorityOf(state.OutputSource);
        }

        static long ProductionWrites(IngressState state) =>
            state.Lane(AuthorizedHandInputSource.FinalOutput).Revision;

        static void MarkRouted(LaneState lane)
        {
            if (lane == null || !lane.Active)
                return;
            lane.RoutedEpoch = lane.Epoch;
            lane.RoutedRevision = lane.Revision;
        }

        void PublishFinalLane(IngressState state, LaneState controlsSource,
                              LaneState wristSource, float[] controls)
        {
            LaneState final = state.Lane(AuthorizedHandInputSource.FinalOutput);
            final.Active = true;
            final.SourceId = "hand-input-router";
            final.ProducerSourceId = controlsSource.ProducerSourceId;
            final.ProducerCategory = controlsSource.ProducerCategory;
            final.ProducerVersion = controlsSource.ProducerVersion;
            final.SharedControlAuthority = 0f;
            final.Epoch = _grantGeneration;
            final.Revision++;
            final.RoutedEpoch = final.Epoch;
            final.RoutedRevision = final.Revision;
            final.TimestampS = controlsSource.TimestampS;
            final.Controls = (float[])controls.Clone();
            final.HasWrist = wristSource != null;
            final.WristPositionM = wristSource?.WristPositionM ?? default;
            final.WristRotation = wristSource?.WristRotation ?? Quaternion.identity;
            state.OutputSource = controlsSource.Source;
            state.WristSource = wristSource?.Source ?? default;
        }

        static void ResetComposerFromDisplayed(Side route)
        {
            if (route.Driver && route.Driver.LastControls != null &&
                route.Driver.LastControls.Length == JointCommandComposer.ChannelCount)
                route.Ingress.Composer.Reset(route.Driver.LastControls);
            else
                route.Ingress.Composer.Reset();
        }

        static void InvalidateFinal(Side route)
        {
            IngressState state = route.Ingress;
            state.OutputSource = default;
            state.WristSource = default;
            LaneState final = state.Lane(AuthorizedHandInputSource.FinalOutput);
            final.Active = false;
            final.Controls = null;
            final.ProducerSourceId = null;
            final.ProducerCategory = null;
            final.ProducerVersion = null;
            final.HasWrist = false;
            final.WristPositionM = default;
            final.WristRotation = Quaternion.identity;
            final.RoutedEpoch = final.RoutedRevision = 0;
            if (route.Provider == state.Provider)
                route.Provider = null;
        }

        void CaptureIntentLanes(SeatedHandSide side, Side route)
        {
            IngressState state = route.Ingress;
            LaneState inference = state.Lane(AuthorizedHandInputSource.Inference);
            LaneState assistance = state.Lane(AuthorizedHandInputSource.Assistance);
            if (IntentSource == null ||
                !IntentSource.TryGetSeparatedLanes(side, out var observation) ||
                observation == null)
            {
                bool invalidates = state.OutputSource ==
                    AuthorizedHandInputSource.Inference || state.OutputSource ==
                    AuthorizedHandInputSource.Assistance;
                ClearObservedLane(inference);
                ClearObservedLane(assistance);
                state.IntentFinalControls = null;
                if (invalidates && !state.HasAuthorizedSoftware)
                    InvalidateFinal(route);
                return;
            }

            if (string.IsNullOrWhiteSpace(observation.InferenceSourceId) ||
                string.IsNullOrWhiteSpace(observation.AssistanceSourceId) ||
                string.IsNullOrWhiteSpace(observation.ProducerSourceId) ||
                string.IsNullOrWhiteSpace(observation.ProducerCategory) ||
                string.IsNullOrWhiteSpace(observation.ProducerVersion))
            {
                bool invalidates = state.OutputSource ==
                    AuthorizedHandInputSource.Inference || state.OutputSource ==
                    AuthorizedHandInputSource.Assistance;
                ClearObservedLane(inference);
                ClearObservedLane(assistance);
                state.IntentFinalControls = null;
                if (invalidates && !state.HasAuthorizedSoftware)
                    InvalidateFinal(route);
                return;
            }

            bool hasAssistance = observation.HasAssistance;
            bool changed = !inference.Active || inference.Epoch != observation.Epoch ||
                inference.Revision != observation.Revision ||
                !string.Equals(inference.SourceId, observation.InferenceSourceId,
                    StringComparison.Ordinal) ||
                !string.Equals(inference.ProducerSourceId, observation.ProducerSourceId,
                    StringComparison.Ordinal) ||
                !string.Equals(inference.ProducerCategory, observation.ProducerCategory,
                    StringComparison.Ordinal) ||
                !string.Equals(inference.ProducerVersion, observation.ProducerVersion,
                    StringComparison.Ordinal) ||
                assistance.Active != hasAssistance ||
                (hasAssistance &&
                 (assistance.Epoch != observation.Epoch ||
                  assistance.Revision != observation.Revision ||
                  !string.Equals(assistance.SourceId,
                      observation.AssistanceSourceId, StringComparison.Ordinal) ||
                  !string.Equals(assistance.ProducerSourceId,
                      observation.ProducerSourceId, StringComparison.Ordinal) ||
                  !string.Equals(assistance.ProducerCategory,
                      observation.ProducerCategory, StringComparison.Ordinal) ||
                  !string.Equals(assistance.ProducerVersion,
                      observation.ProducerVersion, StringComparison.Ordinal)));
            if (!changed)
                return;

            float[] inferenceControls = observation.InferenceControlsView;
            float[] assistanceControls = observation.AssistanceControlsView;
            float[] finalControls = observation.FinalControlsView;
            if (inferenceControls == null || finalControls == null ||
                !IsValidIntentControls(inferenceControls) ||
                !IsValidIntentControls(finalControls) ||
                (assistanceControls != null && !IsFiniteIntentVector(assistanceControls)))
            {
                bool invalidates = state.OutputSource ==
                    AuthorizedHandInputSource.Inference || state.OutputSource ==
                    AuthorizedHandInputSource.Assistance;
                ClearObservedLane(inference);
                ClearObservedLane(assistance);
                state.IntentFinalControls = null;
                if (invalidates && !state.HasAuthorizedSoftware)
                    InvalidateFinal(route);
                return;
            }

            SetObservedIntentLane(inference, observation.InferenceSourceId,
                observation.ProducerSourceId, observation.ProducerCategory,
                observation.ProducerVersion, observation.Epoch,
                observation.Revision, observation.TimestampS, inferenceControls,
                observation.Authority);
            if (assistanceControls != null)
                SetObservedIntentLane(assistance, observation.AssistanceSourceId,
                    observation.ProducerSourceId, observation.ProducerCategory,
                    observation.ProducerVersion, observation.Epoch,
                    observation.Revision, observation.TimestampS,
                    assistanceControls, observation.Authority);
            else
                ClearObservedLane(assistance);
            state.IntentFinalControls = CopyControlsToReusable(
                state.IntentFinalControls, finalControls);
            if (!state.HasAuthorizedSoftware &&
                (state.OutputSource == AuthorizedHandInputSource.Inference ||
                 state.OutputSource == AuthorizedHandInputSource.Assistance))
                InvalidateFinal(route);
        }

        static bool IsFiniteIntentVector(float[] values)
        {
            if (values == null || values.Length != HandSynergyBasis.ControlCount)
                return false;
            for (int i = 0; i < values.Length; i++)
                if (!float.IsFinite(values[i]))
                    return false;
            return true;
        }

        static bool IsValidIntentControls(float[] controls)
        {
            if (!IsFiniteIntentVector(controls))
                return false;
            for (int i = 0; i < controls.Length; i++)
                if (controls[i] < 0f || controls[i] > 1f)
                    return false;
            return true;
        }

        static void SetObservedIntentLane(
            LaneState lane, string sourceId, string producerSourceId,
            string producerCategory, string producerVersion,
            long epoch, long revision, double timestampS, float[] controls,
            float sharedAuthority)
        {
            lane.Active = true;
            lane.SourceId = sourceId;
            lane.ProducerSourceId = producerSourceId;
            lane.ProducerCategory = producerCategory;
            lane.ProducerVersion = producerVersion;
            lane.Epoch = epoch;
            lane.Revision = revision;
            lane.RoutedEpoch = lane.RoutedRevision = 0;
            lane.TimestampS = timestampS;
            lane.Controls = CopyControlsToReusable(lane.Controls, controls);
            lane.SharedControlAuthority = sharedAuthority;
            lane.AcceptedFrames++;
        }

        static float[] CopyControlsToReusable(float[] destination, float[] source)
        {
            if (source == null)
                return null;
            if (destination == null || destination.Length != source.Length)
                destination = new float[source.Length];
            Array.Copy(source, destination, source.Length);
            return destination;
        }

        static void ClearObservedLane(LaneState lane)
        {
            lane.Active = false;
            lane.Controls = null;
            lane.ProducerSourceId = null;
            lane.ProducerCategory = null;
            lane.ProducerVersion = null;
            lane.RoutedEpoch = lane.RoutedRevision = 0;
            lane.SharedControlAuthority = 0f;
            lane.HasWrist = false;
            lane.WristPositionM = default;
            lane.WristRotation = Quaternion.identity;
        }

        void PublishIntentOutput(Side route, float[] controls)
        {
            IngressState state = route.Ingress;
            LaneState assistance = state.Lane(AuthorizedHandInputSource.Assistance);
            LaneState inference = state.Lane(AuthorizedHandInputSource.Inference);
            LaneState selected = assistance.Active &&
                                 assistance.SharedControlAuthority > 0f
                ? assistance : inference;
            if (selected == null || !selected.Active)
                return;
            LaneState final = state.Lane(AuthorizedHandInputSource.FinalOutput);
            if (final.Active && state.OutputSource == selected.Source &&
                selected.RoutedEpoch == selected.Epoch &&
                selected.RoutedRevision == selected.Revision &&
                SameControls(final.Controls, controls))
                return;

            MarkRouted(inference);
            MarkRouted(assistance);
            PublishFinalLane(state, selected, null, controls);
        }

        void PublishTrackedOutput(Side route, in HandTrackingFrame frame,
                                  long epoch, long revision, float[] controls)
        {
            IngressState state = route.Ingress;
            bool measured = trackedSource && trackedSource.IsMeasuredFrame(frame);
            AuthorizedHandInputSource source = measured
                ? AuthorizedHandInputSource.Device
                : SourceFromLabel(frame.inputSource);
            LaneState lane = state.Lane(source);
            lane.Active = true;
            lane.Grant = null;
            lane.SourceId = string.IsNullOrWhiteSpace(frame.trackingOriginId)
                ? "tracked-source" : frame.trackingOriginId;
            lane.ProducerSourceId = lane.SourceId;
            lane.ProducerCategory = SourceCategoryOf(source);
            lane.ProducerVersion = string.Empty;
            lane.Epoch = epoch;
            lane.Revision = revision;
            lane.RoutedEpoch = epoch;
            lane.RoutedRevision = revision;
            lane.TimestampS = frame.timestamp;
            lane.Controls = controls == null ? null : (float[])controls.Clone();
            lane.HasWrist = frame.wristPositionValid && frame.wristRotationValid;
            lane.WristPositionM = frame.wristPosition;
            lane.WristRotation = frame.wristRotation;
            lane.AcceptedFrames++;
            PublishFinalLane(state, lane, lane.HasWrist ? lane : null,
                             lane.Controls);
        }

        static AuthorizedHandInputSource SourceFromLabel(string label)
        {
            if (string.Equals(label, "manual", StringComparison.Ordinal))
                return AuthorizedHandInputSource.Manual;
            if (string.Equals(label, "replay", StringComparison.Ordinal))
                return AuthorizedHandInputSource.Replay;
            // A label alone never creates the DEVICE lane. Only the measured
            // attestation checked above may do so; an untrusted device claim
            // remains a non-contact inference/display source.
            if (string.Equals(label, "device", StringComparison.Ordinal))
                return AuthorizedHandInputSource.Inference;
            if (string.Equals(label, "assistance", StringComparison.Ordinal))
                return AuthorizedHandInputSource.Assistance;
            return AuthorizedHandInputSource.Inference;
        }

        static AuthorizedHandInputLaneSnapshot[] BuildLaneSnapshots(
            IngressState state)
        {
            var snapshots = new AuthorizedHandInputLaneSnapshot[6];
            for (int i = 1; i < state.Lanes.Length; i++)
            {
                LaneState lane = state.Lanes[i];
                snapshots[i - 1] = new AuthorizedHandInputLaneSnapshot(
                    lane.Source, lane.SourceId, lane.ProducerSourceId,
                    lane.ProducerCategory, lane.ProducerVersion,
                    LayerAuthorityOf(lane.Source),
                    lane.SharedControlAuthority, lane.Active, lane.Epoch,
                    lane.Revision, lane.RoutedEpoch, lane.RoutedRevision,
                    lane.TimestampS,
                    lane.Source == AuthorizedHandInputSource.FinalOutput
                        ? lane.Revision : lane.AcceptedFrames,
                    lane.RejectedFrames,
                    lane.Controls, lane.HasWrist, lane.WristPositionM,
                    lane.WristRotation);
            }
            return snapshots;
        }

        bool Reject(Side route, in AuthorizedHandInputFrame frame,
                    AuthorizedHandInputRefusal refusal, string detail,
                    out AuthorizedHandInputDecision decision)
        {
            route.Ingress.LastRefusal = refusal;
            LaneState lane = route.Ingress.Lane(frame.Source);
            if (lane != null)
            {
                lane.RejectedFrames++;
            }
            decision = NewDecision(false, refusal, detail);
            return false;
        }

        static AuthorizedHandInputDecision NewDecision(
            bool accepted, AuthorizedHandInputRefusal refusal, string detail)
        {
            return new AuthorizedHandInputDecision(accepted, refusal, detail);
        }

        bool IsIssuedGrant(AuthorizedHandInputGrant grant)
        {
            return grant != null && grant.Owner == this && !grant.Revoked &&
                   grant.Generation == _grantGeneration;
        }

        Side GetSide(SeatedHandSide side)
        {
            return side == SeatedHandSide.Left ? _left : _right;
        }

        static bool IsPermittedSoftwareSource(AuthorizedHandInputSource source)
        {
            return source == AuthorizedHandInputSource.Manual ||
                   source == AuthorizedHandInputSource.Replay;
        }

        static string SourceCategoryOf(AuthorizedHandInputSource source)
        {
            switch (source)
            {
                case AuthorizedHandInputSource.Manual: return JointCommandProvenance.Manual;
                case AuthorizedHandInputSource.Replay: return JointCommandProvenance.Replay;
                case AuthorizedHandInputSource.Device: return JointCommandProvenance.Device;
                case AuthorizedHandInputSource.Inference: return JointCommandProvenance.Inference;
                case AuthorizedHandInputSource.Assistance: return JointCommandProvenance.Assistance;
                case AuthorizedHandInputSource.FinalOutput:
                    return JointCommandComposer.OutputProvenance;
                default: return "unknown";
            }
        }

        static int LayerAuthorityOf(AuthorizedHandInputSource source)
        {
            switch (source)
            {
                case AuthorizedHandInputSource.Device: return DeviceLayerAuthority;
                case AuthorizedHandInputSource.Manual: return ManualLayerAuthority;
                case AuthorizedHandInputSource.Replay: return ReplayLayerAuthority;
                case AuthorizedHandInputSource.Assistance: return AssistanceLayerAuthority;
                case AuthorizedHandInputSource.Inference: return InferenceLayerAuthority;
                default: return 0;
            }
        }

        static bool[] CreateFullControlMask()
        {
            var mask = new bool[JointCommandComposer.ChannelCount];
            for (int i = 0; i < mask.Length; i++)
                mask[i] = true;
            return mask;
        }

        static JointCommandLimits CreateSoftwareIngressLimits()
        {
            int count = JointCommandComposer.ChannelCount;
            var min = new float[count];
            var max = new float[count];
            var velocity = new float[count];
            var acceleration = new float[count];
            var dof = new JointDofKind[count];
            for (int i = 0; i < count; i++)
            {
                min[i] = 0f;
                max[i] = 1f;
                velocity[i] = 8f;
                acceleration[i] = 40f;
                dof[i] = i % 4 == 3 ? JointDofKind.Spread : JointDofKind.Flexion;
            }
            return new JointCommandLimits(min, max, velocity, acceleration, dof);
        }

        static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        static bool IsFinite(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value);

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsNormalizable(Quaternion value)
        {
            if (!IsFinite(value.x) || !IsFinite(value.y) ||
                !IsFinite(value.z) || !IsFinite(value.w))
                return false;
            double sq = (double)value.x * value.x + (double)value.y * value.y +
                        (double)value.z * value.z + (double)value.w * value.w;
            return sq > 1e-12d && IsFinite(sq);
        }

        static Quaternion Normalize(Quaternion value)
        {
            double sq = (double)value.x * value.x + (double)value.y * value.y +
                        (double)value.z * value.z + (double)value.w * value.w;
            float inverseMagnitude = (float)(1d / Math.Sqrt(sq));
            return new Quaternion(value.x * inverseMagnitude, value.y * inverseMagnitude,
                                  value.z * inverseMagnitude, value.w * inverseMagnitude);
        }

        static bool SameControls(float[] first, float[] second)
        {
            if (first == null || second == null || first.Length != second.Length)
                return false;
            for (int i = 0; i < first.Length; i++)
                if (first[i] != second[i])
                    return false;
            return true;
        }

        void LoseTracked(SeatedHandSide side, Side route)
        {
            long epoch = route.Epoch;
            long revision = route.Revision;
            route.Epoch = route.Revision = 0;
            route.WrittenFrame = -1;
            route.Provider = null;
            if (epoch != 0)
            {
                IngressState state = route.Ingress;
                LaneState lane = state.Lane(state.OutputSource);
                if (lane != null && lane.Grant == null &&
                    lane.RoutedEpoch == epoch && lane.RoutedRevision == revision)
                {
                    ClearObservedLane(lane);
                    InvalidateFinal(route);
                }
                TrackingChanged?.Invoke(side, epoch, false);
            }
        }
    }
}
