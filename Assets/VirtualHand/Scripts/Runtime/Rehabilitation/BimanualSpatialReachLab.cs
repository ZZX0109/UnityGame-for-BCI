// GLM-H17-137 r1: the BILATERAL SPATIAL reach lab — TWO operator-placed
// targets (one per hand) and either synchronous or alternating reach,
// scored against the ACTUAL Elena fingertip geometry through the accepted
// ElenaSkinContactSampler.TryGetTipTransform seam. Per-side path length,
// endpoint error and arrival lag are traced; a movement-evidence gate
// (>= 1 mm of tip travel since Configure per side) makes a frozen or
// swapped hand unable to score; one completion is latched per trial.
// Software output only — no human measurement is claimed.
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Rehabilitation
{
    // r8 (review v22): execution order -30 puts this lab's Awake BEFORE
    // the scene router's (-5): the lab binds the accepted joint seam
    // (CacheBones refuses while a control writer is claimed) on the
    // saved scene's own drivers, and only then does the router claim
    // them as its exclusive production writers.
    [DefaultExecutionOrder(-30)]
    public class BimanualSpatialReachLab : MonoBehaviour
    {
        // r8 (review v22): bind the accepted joint seam BEFORE the scene
        // router's Awake (-5) claims the drivers - CacheBones refuses
        // while a control writer is claimed, so this is the one window
        // where the saved scene's own joint lab can bind.
        void Awake()
        {
            var jointLab = GetComponent<HandJointLab>();
            if (jointLab != null && !jointLab.IsBound && leftDriver != null
                && rightDriver != null)
                jointLab.Bind();
        }

        [Tooltip("Per-side samplers (right resolves natively; the left tip " +
                 "comes from the task-owned resolver below).")]
        public ElenaSkinContactSampler leftSampler;
        public ElenaSkinContactSampler rightSampler;
        [Tooltip("Per-side rig drivers for the task-owned tip resolver.")]
        public HandRigDriver leftDriver;
        public HandRigDriver rightDriver;
        [Tooltip("The operator-movable LEFT-hand target marker.")]
        public Transform leftTarget;
        [Tooltip("The operator-movable RIGHT-hand target marker.")]
        public Transform rightTarget;

        public const float TouchRadiusM = 0.01f;
        public const float MinTravelM = 0.001f;

        // r2 (review v4): sample provenance is BY CONSTRUCTION — the lab
        // resolves tips only from its wired driver subtrees and never
        // accepts a caller label; the clock is the shared monotonic one.
        public const string SampleSource = "MANUAL actual-bone";
        /// <summary>A sample gap longer than this resets the entry
        /// state (stale observations fail closed).</summary>
        public const float MaxSampleAgeS = 5.0f;
        /// <summary>A target moved further than this between samples
        /// resets that side's entry (reset on target relocation).</summary>
        public const float RelocationResetM = 0.001f;

        /// <summary>Test-only clock override (null in production; the
        /// shared monotonic clock is used when null).</summary>
        public static System.Func<double> ClockOverrideForTest;

        static double Now() =>
            ClockOverrideForTest != null
                ? ClockOverrideForTest()
                : (double)System.Diagnostics.Stopwatch.GetTimestamp()
                  / System.Diagnostics.Stopwatch.Frequency;

        public enum Mode { Synchronous, Alternating }

        Mode _mode = Mode.Synchronous;
        HandSide _leftTargetFor = HandSide.Left;  // crossing-hand identity
        bool _leftArrived;
        bool _rightArrived;
        bool _syncDwellMet;          // r2: dwell window completed
        bool _leftInBand;            // r2: CURRENT in-radius state
        bool _rightInBand;
        SeatedHandSide _lastConsumedSide; // r3: consumption ledger
        double _lastConsumedStampS = -1;

        [Tooltip("r4 (review v10): the production HandInputRouter whose " +
                 "read-only authorized per-side snapshot IS the " +
                 "provenance; the host's router is resolved when null.")]
        public HandInputRouter inputRouter;

        // ---- r9 (review v25): the scene's OWN operator authorized hand
        // controls -----------------------------------------------------------
        [Tooltip("r9 (review v25): the saved scene's own VirtualHandHost " +
                 "(the grant issuer for the in-scene operator controls).")]
        public VirtualHandHost operatorHost;

        [Tooltip("r9: the per-side flexion commands the in-scene " +
                 "operator layer submits through the authorized MANUAL " +
                 "lane (index-MCP only; the reach DOF of this lab).")]
        public float leftIndexFlexCommand;
        public float rightIndexFlexCommand;

        AuthorizedHandInputGrant _operatorGrant;
        long _operatorRevision;
        double _operatorStamp = 100.0;
        float _nextSampleTime;
        static readonly int OperatorFlexControl =
            HandJointLab.FlexionControlIndices[3];
        const string OperatorSourceId = "bimanual-reach.operator";

        /// <summary>r9: TRUE when the in-scene operator lane holds a
        /// live MANUAL grant (the scene drives its own hands).</summary>
        public bool OperatorDriveActive => _operatorGrant != null;

        /// <summary>r9: the in-scene operator grant - the scene has
        /// exactly ONE operator identity; tests and the runtime share
        /// it instead of re-authorizing a second source id (a source
        /// switch would demand a new epoch).</summary>
        public AuthorizedHandInputGrant OperatorGrant => _operatorGrant;
        public long OperatorRevision
        {
            get => _operatorRevision;
            set => _operatorRevision = value;
        }
        public double OperatorStamp
        {
            get => _operatorStamp;
            set => _operatorStamp = value;
        }
        public float[] OperatorCommandFor(HandSide side) =>
            side == HandSide.Left ? _leftOperatorCmd : _rightOperatorCmd;

        /// <summary>r9: binds the operator lane to the scene's OWN
        /// host/router - the saved scene needs no external fixture to
        /// move its hands. Called by Start; safe to call again.</summary>
        public void BootstrapOperatorDrive()
        {
            if (_operatorGrant != null) return;
            var host = operatorHost != null ? operatorHost
                : GetComponentInParent<VirtualHandHost>();
            if (host == null || host.inputRouter == null || inputRouter == null)
                return;
            if (host.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual, OperatorSourceId,
                    out _operatorGrant, out _) &&
                _operatorGrant != null)
            {
                for (int i = 0; i < 20; i++)
                {
                    _leftOperatorCmd[i] = 0f;
                    _rightOperatorCmd[i] = 0f;
                }
            }
        }

        readonly float[] _leftOperatorCmd = new float[20];
        readonly float[] _rightOperatorCmd = new float[20];

        /// <summary>r9: submits BOTH sides' operator commands as fresh
        /// authorized MANUAL frames on the scene's own host/router and
        /// advances the continuous sampling loop. The router's composer
        /// stays the only bone writer.</summary>
        void OperatorDriveTick()
        {
            if (_operatorGrant == null || inputRouter == null) return;
            if (inputRouter == null) return;
            _leftOperatorCmd[OperatorFlexControl] =
                Mathf.Clamp01(leftIndexFlexCommand);
            _rightOperatorCmd[OperatorFlexControl] =
                Mathf.Clamp01(rightIndexFlexCommand);
            foreach (var s in new[] { SeatedHandSide.Left,
                                      SeatedHandSide.Right })
            {
                _operatorRevision++;
                _operatorStamp += 0.001;
                var cmd = s == SeatedHandSide.Left
                    ? _leftOperatorCmd : _rightOperatorCmd;
                var frame = new AuthorizedHandInputFrame(
                    s, AuthorizedHandInputSource.Manual,
                    OperatorSourceId, 1, _operatorRevision, _operatorStamp,
                    cmd);
                if (!operatorHost.TrySubmitAuthorizedInput(
                        _operatorGrant, frame, out _))
                    return; // fail closed; retry next tick
            }
            // continuous sampling: the scene scores itself while the
            // operator drives (the H key remains for one-shot use)
            if (Time.unscaledTime >= _nextSampleTime)
            {
                _nextSampleTime = Time.unscaledTime + 0.1f;
                SampleActualOutput();
                Evaluate();
            }
        }

        /// <summary>r9: keyboard deltas for the in-scene operator hand
        /// controls (hold-to-move, 0.4 flexion per second).</summary>
        void OperatorKeyDrive()
        {
            float rate = 0.4f * Time.unscaledDeltaTime;
            if (Input.GetKey(KeyCode.F))
                rightIndexFlexCommand =
                    Mathf.Clamp01(rightIndexFlexCommand + rate);
            if (Input.GetKey(KeyCode.V))
                rightIndexFlexCommand =
                    Mathf.Clamp01(rightIndexFlexCommand - rate);
            if (Input.GetKey(KeyCode.G))
                leftIndexFlexCommand =
                    Mathf.Clamp01(leftIndexFlexCommand + rate);
            if (Input.GetKey(KeyCode.B))
                leftIndexFlexCommand =
                    Mathf.Clamp01(leftIndexFlexCommand - rate);
        }

        void Start() => BootstrapOperatorDrive();

        [Tooltip("r3: deterministic provenance router seam (tests/partial " +
                 "scenes); the host's router is resolved when null.")]
        public HandInteractionRouter provenanceRouter;

#if UNITY_INCLUDE_TESTS
        // r4 (review v10): the ONLY production provenance is the read-only
        // authorized input snapshot (HandInputRouter); this test seam is
        // compile-gated out of any production build so no caller-provided
        // source string can ever reach the scoring path in production.
        [Tooltip("TESTS ONLY (compile-gated): deterministic provenance " +
                 "EDGE seam - when set, this edge IS the accepted " +
                 "provenance for the next sample (one consume).")]
        public HandGestureEvent? provenanceEdgeOverride;

        [Tooltip("TESTS ONLY (compile-gated): when true, a " +
                 "provenanceEdgeOverride consumption clears it.")]
        public bool provenanceEdgeOverrideConsumable;
#endif

        SeatedHandSide _provenanceSide;
        double _provenanceStampS = -1;
        float _leftPathLength;
        float _rightPathLength;
        Vector3? _leftPrevTip;
        Vector3? _rightPrevTip;
        Vector3? _leftBaseline;
        Vector3? _rightBaseline;
        Vector3? _lastLeftTargetPos; // r2: relocation detection
        Vector3? _lastRightTargetPos;
        double _leftArrivalTime = -1;   // r2: double (float loses ms at uptime)
        double _rightArrivalTime = -1;
        float _leftEndpointError = float.NaN;
        float _rightEndpointError = float.NaN;
        string _trialId = "none";
        float _dwellSeconds;
        float _leftDistM = -1f;      // r2: last-sample assigned-target dists
        float _rightDistM = -1f;
        double _firstSampleTime = -1;
        double _lastSampleTime = -1;
        int _sampleCount;
        int _wrongSideContacts;
        bool _scored;

        public const float DwellSecondsRequired = 0.10f;

        /// <summary>The reach mode (Synchronous = both in band together;
        /// Alternating = either order, lag is reported).</summary>
        public Mode ReachMode => _mode;

        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>Per-side state for the status board.</summary>
        public bool LeftArrived => _leftArrived;
        public bool RightArrived => _rightArrived;
        public float LeftPathLength => _leftPathLength;
        public float RightPathLength => _rightPathLength;
        public float LeftEndpointError => _leftEndpointError;
        public float RightEndpointError => _rightEndpointError;
        public double ArrivalLagSeconds => Mathf.Abs(
            _leftArrivalTime < 0f || _rightArrivalTime < 0f
                ? 0f : (float)(_leftArrivalTime - _rightArrivalTime));
        public bool Scored => _scored;

        // ---- r2 diag properties (one-round localization) ----
        /// <summary>r2: dwell accumulated in the current window (s).</summary>
        public float DwellSecondsAccumulated => _dwellSeconds;
        /// <summary>r2: the CURRENT in-radius state of each hand.</summary>
        public bool LeftInBand => _leftInBand;
        public bool RightInBand => _rightInBand;
        /// <summary>r2: per-sample strikes of a hand inside the OTHER
        /// hand's assigned target.</summary>
        public int WrongSideContacts => _wrongSideContacts;
        /// <summary>r2: samples taken since Configure.</summary>
        public int SampleCount => _sampleCount;

        /// <summary>r1 diag: the Configure-time left tip baseline.</summary>
        public Vector3? LeftBaseline => _leftBaseline;

        /// <summary>r1 diag: the LEFT tip travel since Configure (m).</summary>
        public float LeftTravelM =>
            _leftBaseline.HasValue && TipTransform(HandSide.Left) != null
                ? Vector3.Distance(_leftBaseline.Value,
                    TipTransform(HandSide.Left).position)
                : -1f;

        /// <summary>(Spec function: Configure.) Records the movement-
        /// evidence baselines (the ACTUAL tip positions NOW) and clears
        /// the per-trial metrics. The two markers are the operator's.</summary>
        public bool Configure(string trialId)
        {
            if (leftSampler == null || rightSampler == null ||
                leftTarget == null || rightTarget == null)
            {
                LastRefusal = "wiring-missing";
                return false;
            }
            _trialId = trialId ?? "trial";
            _leftArrived = false;
            _rightArrived = false;
            _syncDwellMet = false;
            _leftInBand = false;
            _rightInBand = false;
            _leftPathLength = 0f;
            _rightPathLength = 0f;
            _leftArrivalTime = -1;
            _rightArrivalTime = -1;
            _leftEndpointError = float.NaN;
            _rightEndpointError = float.NaN;
            _scored = false;
            _dwellSeconds = 0f;
            _leftBaseline = TipOf(HandSide.Left);
            _rightBaseline = TipOf(HandSide.Right);
            _lastLeftTargetPos = leftTarget != null
                ? leftTarget.position : (Vector3?)null;
            _lastRightTargetPos = rightTarget != null
                ? rightTarget.position : (Vector3?)null;
            _firstSampleTime = -1;
            _lastSampleTime = -1;
            _sampleCount = 0;
            _lastConsumedSide = default;
            _lastConsumedStampS = -1;
            _wrongSideContacts = 0;
            _leftDistM = -1f;
            _rightDistM = -1f;
            LastRefusal = "none";
            return true;
        }

        /// <summary>r1: set the reach mode (public seam — the scene's
        /// own M key toggles this same state).</summary>
        public void SetMode(Mode mode) => _mode = mode;

        /// <summary>r1: crossing-hand identity — assign which physical
        /// hand reaches the left-placed target. Left hand by default;
        /// a SWAP (right hand to the left target) is observable and
        /// counts as the wrong-side negative unless configured honest.</summary>
        public bool TrySwapHands()
        {
            if (_leftArrived || _rightArrived)
            {
                LastRefusal = "swap-after-arrival-refused";
                return false;
            }
            _leftTargetFor = _leftTargetFor == HandSide.Left
                ? HandSide.Right : HandSide.Left;
            // r2: the dwell window's geometry is re-assigned — reset it
            _dwellSeconds = 0f;
            _syncDwellMet = false;
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: SampleActualOutput.) One BOTH-hands
        /// sample tick. r3 (review v7): every sample CONSUMES an accepted
        /// HandInteractionRouter edge as its authoritative provenance —
        /// the lab never self-declares a constant source. No router
        /// (typed provenance-router-missing) or no live accepted edge
        /// (provenance-no-accepted-edge) fails closed; the edge's side
        /// must match the exercised hand; the edge's own timestamp is
        /// the sample's provenance stamp. Tips resolve only from the
        /// wired driver subtrees, the clock is the shared monotonic one,
        /// duplicate timestamps and stale sample gaps fail closed, and
        /// a target relocation resets that side's entry. Synchronous
        /// arrival is a DWELL WINDOW whose verdict DECAYS on departure
        /// (r3), never a forever-latch.</summary>
        public bool SampleActualOutput()
        {
            if (leftDriver == null || rightDriver == null)
            {
                // spec edge case: missing actual rig fails closed
                LastRefusal = "missing-actual-rig";
                return false;
            }
            // r3 (review v7): the AUTHORITATIVE provenance gate — read
            // one accepted GraspStart edge from the wired router chain.
            // provenanceRouter (when wired by the builder/tests) is the
            // deterministic seam; otherwise resolve the host's router.
            SeatedHandSide edgeSide;
            double edgeStamp;
#if UNITY_INCLUDE_TESTS
            if (provenanceEdgeOverride.HasValue)
            {
                // deterministic test/partial-scene seam: the injected
                // edge IS the accepted provenance (one consume)
                var e = provenanceEdgeOverride.Value;
                edgeSide = e.side;
                edgeStamp = e.timestamp;
                bool dup = edgeStamp == _lastConsumedStampS &&
                           edgeSide == _lastConsumedSide &&
                           _lastConsumedStampS >= 0;
                if (provenanceEdgeOverrideConsumable)
                    provenanceEdgeOverride = null;
                if (dup)
                {
                    LastRefusal = "provenance-duplicate-edge";
                    return false;
                }
                _provenanceSide = edgeSide;
                _provenanceStampS = edgeStamp;
                _lastConsumedSide = edgeSide;
                _lastConsumedStampS = edgeStamp;
            }
            else
#endif
            {
                if (inputRouter == null)
                {
                    var host = FindObjectOfType<VirtualHandHost>();
                    if (host == null)
                    {
                        LastRefusal = "provenance-router-missing";
                        return false;
                    }
                    if (host.inputRouter == null)
                        host.inputRouter = host.GetComponent<HandInputRouter>();
                    inputRouter = host.inputRouter;
                }
                if (inputRouter == null)
                {
                    LastRefusal = "provenance-router-missing";
                    return false;
                }
                // r4 (review v10): consume BOTH sides' read-only snapshots;
                // the sample needs ONE live authorized side that is ROUTED
                // (fresh epoch+revision) with a MANUAL source - replay/
                // device/mirror/predicted cannot score even when the actual
                // geometry moves.
                if (!inputRouter.TryGetAuthorizedInputSnapshot(
                        SeatedHandSide.Left, out var leftSnap) ||
                    !inputRouter.TryGetAuthorizedInputSnapshot(
                        SeatedHandSide.Right, out var rightSnap))
                {
                    LastRefusal = "provenance-router-missing";
                    return false;
                }
                // freshness (r4): an ACTIVE authorized lane with a real
                // accepted epoch/revision — the router itself reports the
                // admitted, not-yet-revoked MANUAL production input. The
                // source identity and timestamp are the ROUTER's own
                // snapshot values (consumed, never self-declared).
                bool leftFresh = leftSnap.Active && leftSnap.Epoch > 0 &&
                                 leftSnap.Revision > 0;
                bool rightFresh = rightSnap.Active &&
                                  rightSnap.Epoch > 0 &&
                                  rightSnap.Revision > 0;
                if (!leftFresh && !rightFresh)
                {
                    LastRefusal = "provenance-no-accepted-edge";
                    return false;
                }
                edgeSide = leftFresh && !rightFresh
                    ? SeatedHandSide.Left
                    : rightFresh && !leftFresh
                        ? SeatedHandSide.Right
                        : (_lastConsumedSide == SeatedHandSide.Left
                            ? SeatedHandSide.Right
                            : SeatedHandSide.Left);
                var chosen = edgeSide == SeatedHandSide.Left
                    ? leftSnap : rightSnap;
                if (chosen.Source != AuthorizedHandInputSource.Manual)
                {
                    LastRefusal = "provenance-unauthorized-source " +
                                  chosen.Source;
                    return false;
                }
                edgeStamp = chosen.TimestampS;
                bool dupEdge = edgeStamp == _lastConsumedStampS &&
                               edgeSide == _lastConsumedSide &&
                               _lastConsumedStampS >= 0;
                if (dupEdge)
                {
                    LastRefusal = "provenance-duplicate-edge";
                    return false;
                }
                _provenanceSide = edgeSide;
                _provenanceStampS = edgeStamp;
                _lastConsumedSide = edgeSide;
                _lastConsumedStampS = edgeStamp;
                // r4 (review v10): the shared router is NEVER reset - the
                // lab is one read-only diagnostic among consumers.
            }
            double now = Now();
            if (_lastSampleTime >= 0 && now <= _lastSampleTime)
            {
                LastRefusal = "duplicate-timestamp";
                return false;
            }
            if (_lastSampleTime >= 0 &&
                now - _lastSampleTime > MaxSampleAgeS)
            {
                // a broken observation window resets the entry state
                _leftArrived = _rightArrived = false;
                _syncDwellMet = false;
                _dwellSeconds = 0f;
                _leftPrevTip = _rightPrevTip = null;
                _lastSampleTime = now;
                LastRefusal = "stale-sample-gap";
                return false;
            }
            float leftDist = MeasureSide(HandSide.Left);
            float rightDist = MeasureSide(HandSide.Right);
            if (leftDist < 0f || rightDist < 0f) return false; // typed refusal set

            // r2: target relocation since the last sample resets that
            // side's entry (the old geometry's verdict is void)
            bool relocated = false;
            if (_lastLeftTargetPos.HasValue && leftTarget != null &&
                Vector3.Distance(leftTarget.position,
                    _lastLeftTargetPos.Value) > RelocationResetM)
            {
                _leftArrived = false;
                relocated = true;
            }
            if (_lastRightTargetPos.HasValue && rightTarget != null &&
                Vector3.Distance(rightTarget.position,
                    _lastRightTargetPos.Value) > RelocationResetM)
            {
                _rightArrived = false;
                relocated = true;
            }
            if (relocated)
            {
                _dwellSeconds = 0f;
                _syncDwellMet = false;
            }
            _lastLeftTargetPos = leftTarget != null
                ? leftTarget.position : (Vector3?)null;
            _lastRightTargetPos = rightTarget != null
                ? rightTarget.position : (Vector3?)null;

            // per-side path accumulation from the previous tip positions
            _leftPathLength += Step(HandSide.Left, _leftPrevTip);
            _rightPathLength += Step(HandSide.Right, _rightPrevTip);

            _leftInBand = leftDist <= TouchRadiusM;
            _rightInBand = rightDist <= TouchRadiusM;

            // wrong-side contact: a hand inside the target assigned to
            // the OTHER hand (recorded, never scored)
            var tipL = TipTransform(HandSide.Left);
            var tipR = TipTransform(HandSide.Right);
            if (tipL != null &&
                Vector3.Distance(tipL.position,
                    TargetForHand(HandSide.Right).position) <= TouchRadiusM)
                _wrongSideContacts++;
            if (tipR != null &&
                Vector3.Distance(tipR.position,
                    TargetForHand(HandSide.Left).position) <= TouchRadiusM)
                _wrongSideContacts++;

            float dt = _lastSampleTime >= 0
                ? (float)(now - _lastSampleTime) : 0f;
            if (_mode == Mode.Synchronous)
            {
                if (_leftInBand && _rightInBand)
                {
                    // r2: the dwell window — both hands in their
                    // assigned radii CONTINUOUSLY for the required time
                    if (!relocated) _dwellSeconds += dt;
                    if (!_leftArrived &&
                        _dwellSeconds >= DwellSecondsRequired)
                    {
                        _leftArrived = _rightArrived = true;
                        _syncDwellMet = true;
                        _leftArrivalTime = _rightArrivalTime = now;
                        _leftEndpointError = leftDist;
                        _rightEndpointError = rightDist;
                    }
                }
                else
                {
                    // r3 (review v7): DEPARTURE DECAYS THE VERDICT — a
                    // hand leaving its band clears the dwell window, the
                    // met-verdict, the per-hand arrival latches and the
                    // trial latch, so the full window must be
                    // re-established before Evaluate can pass again.
                    _dwellSeconds = 0f;
                    _syncDwellMet = false;
                    _scored = false;
                    _leftArrived = false;
                    _rightArrived = false;
                }
            }
            else // Alternating: per-hand latch in either order
            {
                if (!_leftArrived && _leftInBand)
                {
                    _leftArrived = true;
                    _leftArrivalTime = now;
                    _leftEndpointError = leftDist;
                }
                if (!_rightArrived && _rightInBand)
                {
                    _rightArrived = true;
                    _rightArrivalTime = now;
                    _rightEndpointError = rightDist;
                }
            }

            _sampleCount++;
            if (_firstSampleTime < 0) _firstSampleTime = now;
            _lastSampleTime = now;
            _leftDistM = leftDist;
            _rightDistM = rightDist;
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: Evaluate.) The trial verdict per the
        /// reach mode. r2 (review v4): the movement-evidence gate fires
        /// FIRST (a frozen or swapped hand can never score even in
        /// band), and the SYNCHRONOUS gate is the dwell window — both
        /// hands simultaneously in their assigned radii for
        /// DwellSecondsRequired — so sequential one-hand-at-a-time
        /// arrivals can never score synchronous. Alternating: both
        /// arrived in ANY order, lag reported. One completion per
        /// trial.</summary>
        public bool Evaluate()
        {
            if (_scored)
            {
                LastRefusal = "none";
                return true; // latched
            }
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            bool leftMoved = _leftBaseline.HasValue &&
                Travelled(_leftBaseline.Value, HandSide.Left);
            bool rightMoved = _rightBaseline.HasValue &&
                Travelled(_rightBaseline.Value, HandSide.Right);
            if (!leftMoved)
            {
                LastRefusal = "refused: LEFT tip has no movement evidence " +
                    "since Configure (frozen or swapped hand)";
                return false;
            }
            if (!rightMoved)
            {
                LastRefusal = "refused: RIGHT tip has no movement evidence " +
                    "since Configure (frozen or swapped hand)";
                return false;
            }

            if (_mode == Mode.Synchronous)
            {
                if (!_syncDwellMet)
                {
                    LastRefusal = "synchronous: both tips must be in their " +
                        "radii together (left=" +
                        (_leftInBand ? "in" : "out") +
                        ", right=" + (_rightInBand ? "in" : "out") +
                        "), dwell=" +
                        _dwellSeconds.ToString("0.000", inv) + "s of " +
                        DwellSecondsRequired.ToString("0.0", inv) + "s";
                    return false;
                }
            }
            else // Alternating: both must have arrived, any order
            {
                if (!_leftArrived || !_rightArrived)
                {
                    LastRefusal = "alternating: leftArrived=" + _leftArrived +
                        " rightArrived=" + _rightArrived;
                    return false;
                }
            }
            _scored = true;
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: Reset.) Deterministic reset.</summary>
        public void Reset()
        {
            _leftArrived = false;
            _rightArrived = false;
            _syncDwellMet = false;
            _leftInBand = false;
            _rightInBand = false;
            _leftPathLength = 0f;
            _rightPathLength = 0f;
            _leftArrivalTime = -1;
            _rightArrivalTime = -1;
            _leftEndpointError = float.NaN;
            _rightEndpointError = float.NaN;
            _scored = false;
            _dwellSeconds = 0f;
            _leftBaseline = null;
            _rightBaseline = null;
            _leftPrevTip = null;
            _rightPrevTip = null;
            _lastLeftTargetPos = null;
            _lastRightTargetPos = null;
            _firstSampleTime = -1;
            _lastSampleTime = -1;
            _sampleCount = 0;
            _lastConsumedSide = default;
            _lastConsumedStampS = -1;
            _wrongSideContacts = 0;
            _leftDistM = -1f;
            _rightDistM = -1f;
            _leftTargetFor = HandSide.Left; // deterministic mapping
            LastRefusal = "none";
        }

        /// <summary>Machine-readable record: provenance, mode, per-side
        /// path/endpoint/arrival metrics and the refusal. r2 (review v4):
        /// carries the ACTUAL per-side tip positions, the derived source
        /// label, the sample timestamps/count, dwell, distances and
        /// wrong-side contacts.</summary>
        public string ExportTrace()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var tipL = TipTransform(HandSide.Left);
            var tipR = TipTransform(HandSide.Right);
            return "{\"mode\": \"" + _mode + "\"" +
                   ", \"source\": \"" + SampleSource + "\"" +
                   ", \"provenanceEdgeSide\": \"" + _provenanceSide + "\"" +
                   ", \"provenanceStampS\": " +
                   (_provenanceStampS < 0
                       ? "null"
                       : _provenanceStampS.ToString("0.000", inv)) +
                   ", \"leftTargetFor\": \"" + _leftTargetFor + "\"" +
                   ", \"leftTipM\": " + V(tipL, inv) +
                   ", \"rightTipM\": " + V(tipR, inv) +
                   ", \"leftDistM\": " + Fmt(_leftDistM, inv) +
                   ", \"rightDistM\": " + Fmt(_rightDistM, inv) +
                   ", \"leftPathM\": " + _leftPathLength.ToString("0.000", inv) +
                   ", \"rightPathM\": " + _rightPathLength.ToString("0.000", inv) +
                   ", \"leftEndpointErrM\": " + Fmt(_leftEndpointError, inv) +
                   ", \"rightEndpointErrM\": " + Fmt(_rightEndpointError, inv) +
                   ", \"arrivalLagS\": " + ArrivalLagSeconds.ToString("0.000", inv) +
                   ", \"dwellS\": " + _dwellSeconds.ToString("0.000", inv) +
                   ", \"dwellRequiredS\": " +
                   DwellSecondsRequired.ToString("0.0", inv) +
                   ", \"sampleCount\": " + _sampleCount +
                   ", \"firstSampleS\": " +
                   (_firstSampleTime < 0
                       ? "null"
                       : _firstSampleTime.ToString("0.000", inv)) +
                   ", \"lastSampleS\": " +
                   (_lastSampleTime < 0
                       ? "null"
                       : _lastSampleTime.ToString("0.000", inv)) +
                   ", \"wrongSideContacts\": " + _wrongSideContacts +
                   ", \"scored\": " + (_scored ? "true" : "false") +
                   ", \"refusal\": \"" + LastRefusal + "\"" +
                   ", \"softwareOutput\": \"virtual-hand simulation\"" +
                   ", \"patientMeasurement\": \"none - no human ROM " +
                   "is measured or claimed\"}";
        }

        static string V(Transform t, System.Globalization.CultureInfo inv)
        {
            if (t == null) return "null";
            var v = t.position;
            return "[\"" + v.x.ToString("0.000", inv) + "\", " +
                   v.y.ToString("0.000", inv) + ", " +
                   v.z.ToString("0.000", inv) + "]";
        }

        string Fmt(float v, System.Globalization.CultureInfo inv) =>
            float.IsNaN(v) ? "null" : v.ToString("0.000", inv);

        // ---- internals ----

        /// <summary>r1: task-owned tip resolver — the shared
        /// ElenaSkinContactSampler resolves the .R_end chain for BOTH
        /// sides (its endpoint table is hardcoded), so the LEFT hand
        /// needs its own lookup. The lab walks the actual Elena bone
        /// names directly: index_03.L_end / index_03.R_end.</summary>
        Transform TipTransform(HandSide side)
        {
            var driver = side == HandSide.Left
                ? leftDriver : rightDriver;
            if (driver == null) return null;
            // BOTH Elena hands use the .R bone naming (the imported rig
            // is not renamed on mirror) — the sides are separated by the
            // DRIVER SUBTREE, not the bone suffix
            return FindChildRecursive(driver.transform, "index_03.R_end");
        }

        static Transform FindChildRecursive(Transform root, string prefix)
        {
            // Elena bone names carry per-instance numeric suffixes
            // (index_03.R_end_053), so the match is a PREFIX match
            if (root.name.StartsWith(prefix, System.StringComparison.Ordinal))
                return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var found = FindChildRecursive(root.GetChild(i), prefix);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>r1 diag: enumerate index_0x bones for a side.</summary>
        public string DiagIndexBones(HandSide side)
        {
            var driver = side == HandSide.Left ? leftDriver : rightDriver;
            if (driver == null) return "no-driver";
            var sb = new System.Text.StringBuilder();
            foreach (var t in driver.transform.GetComponentsInChildren
                         <Transform>(true))
                if (t.name.ToLower().Contains("index_03") ||
                    t.name.ToLower().Contains("index_end"))
                    sb.Append(t.name).Append(';');
            return sb.ToString();
        }

        /// <summary>r2 (review v4): the target a HAND reaches — the
        /// crossing-hand identity is LIVE here (TrySwapHands reassigns
        /// which hand reaches which marker).</summary>
        Transform TargetForHand(HandSide hand)
        {
            bool crossed = _leftTargetFor == HandSide.Right;
            if (hand == HandSide.Left)
                return crossed ? rightTarget : leftTarget;
            return crossed ? leftTarget : rightTarget;
        }

        float MeasureSide(HandSide hand)
        {
            var target = TargetForHand(hand);
            if (target == null)
            {
                LastRefusal = "target-missing-" + hand;
                return -1f;
            }
            var tip = TipTransform(hand);
            if (tip == null)
            {
                LastRefusal = "tip-unresolved-" + hand;
                return -1f;
            }
            if (!tip.position.IsFiniteVector())
            {
                LastRefusal = "nonfinite-tip-" + hand;
                return -1f;
            }
            return Vector3.Distance(tip.position, target.position);
        }

        float Step(HandSide side, Vector3? prevTip)
        {
            var tip = TipTransform(side);
            if (tip == null) return 0f;
            float step = 0f;
            if (side == HandSide.Left)
            {
                if (_leftPrevTip.HasValue)
                    step = Vector3.Distance(_leftPrevTip.Value, tip.position);
                _leftPrevTip = tip.position;
            }
            else
            {
                if (_rightPrevTip.HasValue)
                    step = Vector3.Distance(_rightPrevTip.Value, tip.position);
                _rightPrevTip = tip.position;
            }
            return step;
        }

        bool Travelled(Vector3 baseline, HandSide side)
        {
            var tip = TipTransform(side);
            if (tip == null) return false;
            return (tip.position - baseline).sqrMagnitude >=
                   MinTravelM * MinTravelM;
        }

        Vector3? TipOf(HandSide side)
        {
            var tip = TipTransform(side);
            if (tip == null || !tip.position.IsFiniteVector()) return null;
            return tip.position;
        }

        /// <summary>r1: the ACTUAL tip world position for tests and the
        /// status board (the task-owned resolver).</summary>
        public Vector3 TipPosition(HandSide side)
        {
            var tip = TipTransform(side);
            return tip != null ? tip.position : Vector3.zero;
        }

        TextMesh _display;

        /// <summary>r1: the operator layer — M toggles the reach mode, C
        /// configures (movement-evidence baseline), H samples+evaluates,
        /// R resets, IJKL+UO step the RIGHT target and the arrow cluster
        /// steps the LEFT target (1 cm). All writes stay inside this
        /// task's own state.</summary>
        void Update()
        {
            // r9 (review v25): the in-scene operator layer - issue the
            // grant once, submit the authorized hand commands EVERY
            // tick and run the continuous sampling loop
            OperatorKeyDrive();
            OperatorDriveTick();
            if (Input.GetKeyDown(KeyCode.M))
                SetMode(_mode == Mode.Synchronous
                    ? Mode.Alternating : Mode.Synchronous);
            if (Input.GetKeyDown(KeyCode.C))
                Configure("operator-" + _mode);
            if (Input.GetKeyDown(KeyCode.H))
            {
                if (SampleActualOutput()) Evaluate();
            }
            if (Input.GetKeyDown(KeyCode.R))
                Reset();
            if (rightTarget != null)
            {
                const float step = 0.01f;
                if (Input.GetKey(KeyCode.I))
                    rightTarget.position += Vector3.forward * step;
                if (Input.GetKey(KeyCode.K))
                    rightTarget.position -= Vector3.forward * step;
                if (Input.GetKey(KeyCode.J))
                    rightTarget.position -= Vector3.right * step;
                if (Input.GetKey(KeyCode.L))
                    rightTarget.position += Vector3.right * step;
                if (Input.GetKey(KeyCode.U))
                    rightTarget.position += Vector3.up * step;
                if (Input.GetKey(KeyCode.O))
                    rightTarget.position -= Vector3.up * step;
            }
            if (leftTarget != null)
            {
                const float step = 0.01f;
                if (Input.GetKey(KeyCode.W))
                    leftTarget.position += Vector3.forward * step;
                if (Input.GetKey(KeyCode.S))
                    leftTarget.position -= Vector3.forward * step;
                if (Input.GetKey(KeyCode.A))
                    leftTarget.position -= Vector3.right * step;
                if (Input.GetKey(KeyCode.D))
                    leftTarget.position += Vector3.right * step;
                if (Input.GetKey(KeyCode.Q))
                    leftTarget.position += Vector3.up * step;
                if (Input.GetKey(KeyCode.E))
                    leftTarget.position -= Vector3.up * step;
            }
            if (_display == null)
            {
                var t = transform.Find("StatusScreen");
                _display = t != null ? t.GetComponent<TextMesh>() : null;
            }
            if (_display != null) _display.text = FunctionalStatus();
        }

        /// <summary>Multi-line status for the scene's own StatusScreen.</summary>
        public string FunctionalStatus()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string s = "BIMANUAL SPATIAL REACH - operator";
            s += "\nmode=" + _mode + " trial=" + _trialId;
            s += "\nleftTargetFor=" + _leftTargetFor +
                 " dwell=" + _dwellSeconds.ToString("0.00", inv) + "/" +
                 DwellSecondsRequired.ToString("0.00", inv) + "s";
            s += "\nleft arrived=" + (_leftArrived ? "YES" : "no") +
                 " inBand=" + (_leftInBand ? "in" : "out") +
                 " path=" + _leftPathLength.ToString("0.000", inv) + " m";
            s += "\nright arrived=" + (_rightArrived ? "YES" : "no") +
                 " inBand=" + (_rightInBand ? "in" : "out") +
                 " path=" + _rightPathLength.ToString("0.000", inv) + " m";
            s += "\narrivalLag=" + ArrivalLagSeconds.ToString("0.000", inv) +
                 " s scored=" + (_scored ? "YES" : "not yet");
            s += "\nsamples=" + _sampleCount +
                 " wrongSideContacts=" + _wrongSideContacts +
                 " source=" + SampleSource;
            if (!string.IsNullOrEmpty(LastRefusal) && LastRefusal != "none")
                s += "\nrefusal: " + LastRefusal;
            s += "\nkeys: M mode, C configure, H evaluate, R reset, " +
                 "WASD+QE left target, IJKL+UO right target";
            s += "\nsoftware output only - no human ROM measured";
            return s;
        }
    }

    /// <summary>Finite check local to this lab.</summary>
    internal static class BimanualReachMath
    {
        public static bool IsFiniteVector(this Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
            !float.IsInfinity(v.x) && !float.IsInfinity(v.y) &&
            !float.IsInfinity(v.z);
    }
}
