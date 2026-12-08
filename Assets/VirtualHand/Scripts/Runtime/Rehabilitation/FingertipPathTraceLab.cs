// GLM-H17-141: operator-defined continuous fingertip PATH tracing on
// the accepted actual-Elena-tip readback seam. The operator defines a
// path of 2-3 waypoints (positioning the movable marker per segment
// with the documented keyboard route), then traces it with the
// selected fingertip. The lab scores per-SEGMENT completion (touch ->
// sustained dwell), the DEVIATION from the segment corridor (endpoint-
// only success hides a wrong route) and SUSTAINED TRACKING (every
// scored sample consumes a fresh routed authorized frame — stable
// epoch, strictly advancing routed revision, the frame the router
// wrote onto the claimed rig). Causal chain identical to the accepted
// H17-138 r7: the scored Elena drivers are claimed by the router
// through the production ControllerHandPair wiring at the first
// admitted frame, and claimed drivers refuse HandJointLab's own
// writes. Observer only — no control write, no second bone writer.
// Software simulation only; no patient measurement.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;

namespace Neuralife.VirtualHand.Rehabilitation
{
    [DefaultExecutionOrder(-20)]
    public class FingertipPathTraceLab : MonoBehaviour
    {
        void Update()
        {
            // r2: the documented marker keys map 1:1 onto HandleKey -
            // the tested path IS the human key path
            foreach (var k in new[]
                     {
                         KeyCode.UpArrow, KeyCode.DownArrow,
                         KeyCode.LeftArrow, KeyCode.RightArrow,
                         KeyCode.J, KeyCode.K,
                         KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3,
                         KeyCode.Backspace, KeyCode.Return,
                         KeyCode.LeftBracket, KeyCode.RightBracket,
                         KeyCode.T, KeyCode.Space, KeyCode.Escape,
                     })
                if (Input.GetKeyDown(k)) HandleKey(k);

            // r3 (review 2026-12-08-2150): the trial tick — while the
            // operator runs a trial the lab itself admits the
            // authorized intent frame and observes the actual tip EVERY
            // frame, at the DEFAULT sample-gap freshness. A saved scene
            // alone therefore runs a complete tracing trial from
            // ordinary input; no test-side driver is needed.
            // Observe BEFORE admit (the accepted H17-138 r8 order): the
            // frame admitted this frame is routed by the router's own
            // Update (-5, after this -20 tick) and is consumed by the
            // NEXT frame's observation — observing after the admit
            // would only ever see the just-admitted, not-yet-routed
            // revision and refuse forever.
            if (_trialRunning)
            {
                ObserveActual(Time.realtimeSinceStartupAsDouble);
                AdmitOperatorFrame(host);
                AppendTipTracePoint();
            }
            UpdatePathLine();
            if (statusText != null)
            {
                statusText.text =
                    "FINGERTIP PATH" +
                    (_trialRunning ? " - TRIAL RUNNING" : "") +
                    "\n" +
                    "[/] side  T finger  1/2/3 commit  Backspace clear" +
                    "\nReturn arm  Space start/stop  Esc reset" +
                    (_trialRunning
                        ? "\ndrive: Up/Down MCP  Left/Right PIP  J/K DIP"
                        : "\nmarker: arrows/J/K move") +
                    "\n" +
                    "side=" + _side + " finger=" + _finger +
                    " trace=" + _tipTrace.Count + "\n" +
                    "marker=(" +
                    MarkerPosition.x.ToString("0.000", CultureInfo.InvariantCulture) + "," +
                    MarkerPosition.y.ToString("0.000", CultureInfo.InvariantCulture) + "," +
                    MarkerPosition.z.ToString("0.000", CultureInfo.InvariantCulture) + ")" +
                    " committed=" + _committed.Count +
                    "  seg=" + CurrentSegment + "/" +
                    (_waypoints.Count - 1) + "\n" +
                    "completed=" + CompletedSegments +
                    " dwell=" + SegmentDwellSeconds.ToString("0.00", CultureInfo.InvariantCulture) +
                    " maxDev=" + MaxDeviationM.ToString("0.000", CultureInfo.InvariantCulture) +
                    " meanDev=" + MeanDeviationM.ToString("0.000", CultureInfo.InvariantCulture) +
                    "\nsource=" +
                    (string.IsNullOrEmpty(_shortSource) ? "-" : _shortSource) +
                    "\n" +
                    (string.IsNullOrEmpty(LastRefusal)
                        ? (PathAchieved ? "PATH ACHIEVED" : "-")
                        : LastRefusal);
            }
        }

        void Awake()
        {
            // r-acceptance: with the pair wiring SERIALIZED in the
            // scene, the router's Awake (-5) would claim the scored
            // drivers before any explicit Bind — the lab must calibrate
            // first (the CacheBones public gate refuses claimed
            // writers), so the bind runs at -20, ahead of the claim.
            if (lab != null && !lab.IsBound) lab.Bind();
        }

        [Tooltip("Per-side samplers resolving the ACTUAL Elena tip bones.")]
        public ElenaSkinContactSampler leftSampler;
        public ElenaSkinContactSampler rightSampler;

        [Tooltip("The accepted manual joint lab (actual-bone readback).")]
        public HandJointLab lab;

        [Tooltip("The approved authorized input ingress — its read-only " +
                 "snapshot is the ONLY accepted sample provenance.")]
        public HandInputRouter authorizedRouter;

        [Tooltip("r3: the authorized ingress host the trial tick admits " +
                 "operator frames through (serialized by the builder).")]
        public VirtualHandHost host;

        [Tooltip("r3: polyline rendering the ARMED target path.")]
        public LineRenderer pathLine;

        [Tooltip("r3: polyline rendering the ACTUAL traced tip trail.")]
        public LineRenderer tipLine;

        [Tooltip("The production pair wiring used to hand the scored " +
                 "drivers to the router at the first admitted frame.")]
        public ControllerHandPair pair;

        [Tooltip("The movable waypoint marker the operator positions.")]
        public Transform targetMarker;

        [Tooltip("World-space readout for the live segment results.")]
        public TextMesh statusText;

        [Tooltip("Segment corridor half-width (metres).")]
        public float corridorRadiusM = 0.03f;

        [Tooltip("Dwell seconds required at each waypoint.")]
        public float dwellSecondsRequired = 0.2f;

        [Tooltip("Maximum authorized-sample gap (seconds) a contiguous " +
                 "trace may jump; beyond it the interval is unobserved.")]
        public float maxSampleGapSeconds = 0.5f;

        public const int MaxWaypoints = 3;

        HandSide _side = HandSide.Right;
        FingerContactFinger _finger = FingerContactFinger.Index;
        readonly List<Vector3> _waypoints = new List<Vector3>();
        int _currentSegment;
        bool _segmentInside;
        float _dwellSeconds;
        float _maxDeviationM;
        float _deviationSum;
        int _deviationSamples;
        long _lastConsumedRevision = -1;
        long _lastEpoch = -1;
        double _lastAuthorizedTime;
        double _lastCallerTime;
        string _lastSource = string.Empty;

        public string LastRefusal { get; private set; } = string.Empty;
        public string LastTraceSource { get; private set; } = string.Empty;

        /// <summary>r4: the LAST frozen-tip receipt this lab issued
        /// (the speed gate fires and clears its window in one frame;
        /// later lateral-escape lines would otherwise overwrite the
        /// transient refusal before a slow caller can read it).</summary>
        public string FrozenRefusal { get; private set; } =
            string.Empty;

        /// <summary>r3: the LAST skip/reverse receipt this lab issued
        /// (never overwritten by later refusals — a test that stops the
        /// trial on the gate's fire must still be able to assert the
        /// gate's own words).</summary>
        public string ShortcutRefusal { get; private set; } =
            string.Empty;

        // ---- r3 (review 2026-12-08-2150): OPERATOR TRIAL STATE ----
        /// <summary>True while a tracing trial is running (the Update
        /// tick admits frames and observes every frame).</summary>
        public bool TrialRunning => _trialRunning;

        /// <summary>The side the operator picked (readout/test seam).</summary>
        public HandSide SelectedSide => _side;

        /// <summary>The finger the operator picked (readout seam).</summary>
        public FingerContactFinger SelectedFinger => _finger;

        /// <summary>Actual-tip points recorded this trial (the trace
        /// polyline source; oldest first).</summary>
        public IReadOnlyList<Vector3> TipTrace => _tipTrace;

        /// <summary>Flexion step one drive-key press applies.</summary>
        public const float DriveStepFlexion = 0.1f;

        bool _trialRunning;
        readonly List<Vector3> _tipTrace = new List<Vector3>();

        // flexion channel base of each selectable finger in the frozen
        // 20-control contract (MCP = base, PIP = base+1, DIP = base+2)
        static int FingerBase(FingerContactFinger finger)
        {
            switch (finger)
            {
                case FingerContactFinger.Thumb: return 0;
                case FingerContactFinger.Index: return 3;
                case FingerContactFinger.Middle: return 6;
                case FingerContactFinger.Ring: return 9;
                case FingerContactFinger.Little: return 12;
                default: return 3;
            }
        }

        /// <summary>Waypoints of the armed path (world space).</summary>
        public IReadOnlyList<Vector3> Waypoints => _waypoints;

        /// <summary>Zero-based index of the segment being traced.</summary>
        public int CurrentSegment => _currentSegment;

        /// <summary>Segments completed since arm.</summary>
        public int CompletedSegments { get; private set; }

        /// <summary>True when every armed segment completed.</summary>
        public bool PathAchieved { get; private set; }

        /// <summary>Worst lateral deviation from the corridor so far.</summary>
        public float MaxDeviationM => _maxDeviationM;

        /// <summary>Mean lateral deviation over the traced samples.</summary>
        public float MeanDeviationM =>
            _deviationSamples > 0 ? _deviationSum / _deviationSamples : 0f;

        /// <summary>Sustained-tracking dwell accumulated this segment.
        /// </summary>
        public float SegmentDwellSeconds => _dwellSeconds;

        ElenaSkinContactSampler Sampler =>
            _side == HandSide.Left ? leftSampler : rightSampler;

        /// <summary>Arms a path of 3+ finite DISTINCT world-space
        /// waypoints (typed refusal for any illegal shape) — r2 review:
        /// two points are a single segment (endpoint-only reach, the
        /// H17-135 capability this lab extends), so the floor is three.
        /// </summary>
        public bool ConfigurePath(IReadOnlyList<Vector3> waypoints)
        {
            // shape first (the purest typed contract), wiring second
            if (waypoints == null || waypoints.Count < 3 ||
                waypoints.Count > MaxWaypoints)
            {
                LastRefusal = waypoints != null && waypoints.Count < 3
                    ? "path-needs-at-least-3-waypoints"
                    : "path-needs-3-or-fewer-waypoints";
                return false;
            }
            for (int i = 0; i < waypoints.Count; i++)
            {
                var wp = waypoints[i];
                if (!wp.IsFinite() || wp.sqrMagnitude > 1e6f)
                {
                    LastRefusal = "waypoint-not-finite index " + i;
                    return false;
                }
                for (int j = 0; j < i; j++)
                {
                    if (Vector3.Distance(wp, waypoints[j]) < 1e-4f)
                    {
                        LastRefusal = "duplicate-waypoint " + j + "-" + i;
                        return false;
                    }
                }
            }
            if (leftSampler == null || rightSampler == null)
            {
                LastRefusal = "sampler-missing";
                return false;
            }
            _waypoints.Clear();
            foreach (var wp in waypoints) _waypoints.Add(wp);
            _currentSegment = 0;
            CompletedSegments = 0;
            PathAchieved = false;
            _segmentInside = false;
            _dwellSeconds = 0f;
            _maxDeviationM = 0f;
            _deviationSum = 0f;
            _deviationSamples = 0;
            _lastConsumedRevision = -1;
            _lastEpoch = -1;
            _lastAuthorizedTime = 0;
            _lastCallerTime = 0;
            _lastTipPos = null;
            _transitTrail.Clear();
            LastTraceSource = string.Empty;
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>Selects the tracing hand (typed refusal on a bad
        /// side). Resets the traced progress — a side switch invalidates
        /// the measured path.</summary>
        public bool SelectSide(HandSide side)
        {
            if (side != HandSide.Left && side != HandSide.Right)
            {
                LastRefusal = "invalid-side " + side;
                return false;
            }
            if (_side != side)
            {
                _side = side;
                ResetProgress();
            }
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>Selects the tracing finger.</summary>
        public bool SelectFinger(FingerContactFinger finger)
        {
            if (_finger != finger)
            {
                _finger = finger;
                ResetProgress();
            }
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>Clears the traced progress (the path itself stays).
        /// </summary>
        public void ResetProgress()
        {
            _currentSegment = 0;
            CompletedSegments = 0;
            PathAchieved = false;
            _segmentInside = false;
            _dwellSeconds = 0f;
            _maxDeviationM = 0f;
            _deviationSum = 0f;
            _deviationSamples = 0;
            _lastConsumedRevision = -1;
            _lastEpoch = -1;
            _lastAuthorizedTime = 0;
            // r2: _lastTipPos/_transitTrail intentionally SURVIVE the
            // reset — a tip held still across a reset must keep counting
            // toward the staleness gate, or a frozen rig would restart
            // its count forever and never refuse
            LastRefusal = "reset";
        }

        /// <summary>Observes ONE actual-tip sample gated on the
        /// authorized snapshot (typed MANUAL, stable epoch, strictly
        /// advancing routed revision) and stamped by the lab's own
        /// receipt clock. Scores corridor deviation, per-segment
        /// completion and the sustained-tracking dwell.</summary>
        public bool ObserveActual(double callerTimestamp)
        {
            if (_waypoints.Count < 2)
            {
                LastRefusal = "path-not-armed";
                return false;
            }
            if (double.IsNaN(callerTimestamp) ||
                double.IsInfinity(callerTimestamp) ||
                (_lastCallerTime > 0 && callerTimestamp < _lastCallerTime))
            {
                LastRefusal = "non-monotonic-timestamp";
                return false;
            }
            if (authorizedRouter == null)
            {
                LastRefusal = "authorized-router-missing";
                return false;
            }
            var seatedSide = _side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!authorizedRouter.TryGetAuthorizedInputSnapshot(
                    seatedSide, out var snap) || !snap.Active)
            {
                ResetProgress();
                // r2: the typed reason AFTER the reset (ResetProgress
                // writes its own reset refusal)
                LastRefusal = "refused: no active authorized ingress";
                return false;
            }
            if (snap.Source != AuthorizedHandInputSource.Manual)
            {
                LastRefusal = "refused: authorized source is " +
                              snap.Source + ", not MANUAL";
                ResetProgress();
                return false;
            }
            if (snap.Epoch != _lastEpoch)
            {
                // an epoch change resets the temporal state (lane
                // recovery); the router enforces strict advance at admit
                ResetProgress();
                _lastEpoch = snap.Epoch;
                _lastConsumedRevision = -1;
            }
            if (snap.RoutedEpoch != snap.Epoch ||
                snap.RoutedRevision != snap.Revision)
            {
                LastRefusal = "refused: admitted revision " +
                              snap.Revision +
                              " is not the frame routed onto the " +
                              "claimed rig (routed: " +
                              snap.RoutedRevision + ")";
                return false;
            }
            if (snap.Revision <= _lastConsumedRevision)
            {
                LastRefusal = "refused: authorized revision " +
                              snap.Revision +
                              " did not advance within epoch " +
                              snap.Epoch;
                return false;
            }
            _lastConsumedRevision = snap.Revision;
            // r2 (review): the dwell delta comes from the PRIOR observed
            // receipt BEFORE this sample overwrites it - the r1 math
            // read receipt-_lastAuthorizedTime after the assignment,
            // which is always zero plus a fragile carry
            double priorReceipt = _lastAuthorizedTime;
            var receipt = Time.realtimeSinceStartupAsDouble;
            if (priorReceipt > 0 &&
                receipt - priorReceipt > maxSampleGapSeconds)
            {
                ResetProgress();
                // r2: the typed reason AFTER the reset (ResetProgress
                // writes its own 'reset' refusal)
                LastRefusal = "refused: authorized-sample gap " +
                              (receipt - priorReceipt)
                              .ToString("0.###",
                                  CultureInfo.InvariantCulture) +
                              "s exceeds cap";
                _lastAuthorizedTime = receipt;
                return false;
            }
            _lastAuthorizedTime = receipt;
            _lastCallerTime = callerTimestamp;
            _lastSource = snap.Source.ToString();

            // the ACTUAL tip read (the sampler resolves the Elena bone)
            var sampler = Sampler;
            if (sampler == null ||
                !sampler.TryGetTipTransform(_finger, out var tip,
                    out var tipPath))
            {
                LastRefusal = "actual-tip-unavailable " + _finger;
                return false;
            }
            LastTraceSource = "authorized:" + _lastSource + "@epoch=" +
                              snap.Epoch + "/rev=" + snap.Revision +
                              "/" + tipPath;
            // r2: the on-screen readout shows only the tail of the bone
            // path so the StatusDisplay never clips the frame
            _shortSource = "authorized:" + _lastSource +
                           "@epoch=" + snap.Epoch +
                           "/rev=" + snap.Revision +
                           "/..." + tipPath.Substring(
                               Math.Max(0, tipPath.Length - 24));

            // r2 (review): a STALE/FROZEN actual tip cannot trace a
            // path - the fingertip must actually move between samples
            // while the routed frames advance (a frozen bone with live
            // frames is exactly the failure the causal gates miss)
            var pos = tip.position;
            // r3 (review 2026-12-08-2150): the staleness gate counts ONLY
            // in transit — outside the current waypoint's radius. A held
            // pose INSIDE the waypoint radius is the sustained dwell the
            // lab asks for, not a frozen rig; a frozen rig still cannot
            // TRACE because every segment transition requires real
            // in-corridor motion.
            // r4 (review 2026-12-08-2255): the gate is SPEED-BASED — the
            // average tip speed over the sliding window must stay above
            // frozenTipSpeedMps for at most frozenTipSeconds before the
            // typed refusal fires. Frame-rate independent: batchmode at
            // ~1 kHz and a 60 fps editor now see identical semantics
            // with the UNCHANGED saved-scene defaults.
            var holdWaypoint = _waypoints[Mathf.Min(
                _currentSegment + 1, _waypoints.Count - 1)];
            var inTransit = Vector3.Distance(pos, holdWaypoint) >
                            corridorRadiusM;
            var now = receipt;
            if (_lastTipPos.HasValue && inTransit)
            {
                _transitTrail.Add((now, pos));
                // trim the window
                while (_transitTrail.Count > 1 &&
                       now - _transitTrail[0].t > frozenTipSeconds)
                    _transitTrail.RemoveAt(0);
                var span = now - _transitTrail[0].t;
                var travel = Vector3.Distance(
                    pos, _transitTrail[0].pos);
                var speed = span > 1e-4 ? travel / span : float.MaxValue;
                if (span >= frozenTipSeconds * 0.5f &&
                    speed < frozenTipSpeedMps)
                {
                    ResetProgress();
                    _transitTrail.Clear();
                    // r2: the typed reason AFTER the reset
                    // (ResetProgress writes its own reset refusal)
                    LastRefusal = "refused: actual-tip frozen " +
                                  (speed * 1000f).ToString("0.#",
                                      CultureInfo.InvariantCulture) +
                                  " mm/s < " +
                                  (frozenTipSpeedMps * 1000f)
                                      .ToString("0.#",
                                          CultureInfo.InvariantCulture) +
                                  " mm/s over " +
                                  span.ToString("0.##",
                                      CultureInfo.InvariantCulture) + " s";
                    FrozenRefusal = LastRefusal;
                    return false;
                }
            }
            else if (inTransit)
            {
                _transitTrail.Add((now, pos));
            }
            else
            {
                _transitTrail.Clear();
            }
            _lastTipPos = pos;

            // corridor deviation from the CURRENT segment (start -> end)
            var segStart = _waypoints[_currentSegment];
            var segEnd = _waypoints[_currentSegment + 1];
            var seg = segEnd - segStart;
            var segLen2 = Vector3.Dot(seg, seg);
            float t = segLen2 > 1e-8f
                ? Mathf.Clamp01(Vector3.Dot(pos - segStart, seg) / segLen2)
                : 0f;
            var projection = segStart + seg * t;
            var deviation = Vector3.Distance(pos, projection);
            _maxDeviationM = Mathf.Max(_maxDeviationM, deviation);
            _deviationSum += deviation;
            _deviationSamples++;

            // r2 (review): a LATERAL ESCAPE - the tip outside the
            // corridor while the segment is in progress - cannot
            // score; the segment dwell restarts (monotonic progress
            // preserved: completed segments stay completed)
            if (deviation > corridorRadiusM && !_segmentInside &&
                _deviationSamples > 1)
            {
                _dwellSeconds = 0f;
                LastRefusal = "refused: lateral escape " +
                              deviation.ToString("0.###",
                                  CultureInfo.InvariantCulture) +
                              " m exceeds corridor " +
                              corridorRadiusM.ToString("0.###",
                                  CultureInfo.InvariantCulture) + " m";
                return true;
            }

            // r2 (review): a REVERSE/SKIP jump - the tip appears at a
            // LATER waypoint while the current segment is incomplete -
            // cannot score; the reversal would let endpoint-only
            // success hide the route
            for (int w = _currentSegment + 2; w < _waypoints.Count; w++)
            {
                if (Vector3.Distance(pos, _waypoints[w]) <=
                    corridorRadiusM)
                {
                    ResetProgress();
                    // r2: the typed reason AFTER the reset
                    LastRefusal = "refused: skip/reverse to waypoint " +
                                  w + " while segment " +
                                  _currentSegment + " is incomplete";
                    ShortcutRefusal = LastRefusal;
                    return true;
                }
            }

            // waypoint proximity for the segment-endpoint dwell
            var waypoint = _waypoints[_currentSegment + 1];
            var inside = Vector3.Distance(pos, waypoint) <=
                         corridorRadiusM;
            if (inside)
            {
                if (!_segmentInside)
                {
                    _segmentInside = true;
                    _dwellSeconds = 0f;
                }
                // r2: dwell accrues from the PRIOR receipt delta (the
                // interval the sample actually covers), capped by the
                // sample-gap contract
                _dwellSeconds += Mathf.Min(
                    maxSampleGapSeconds,
                    priorReceipt > 0 ? (float)(receipt - priorReceipt)
                                     : 0f);
                if (_dwellSeconds >= dwellSecondsRequired)
                {
                    CompletedSegments++;
                    _currentSegment++;
                    _segmentInside = false;
                    _dwellSeconds = 0f;
                    if (_currentSegment >= _waypoints.Count - 1)
                    {
                        PathAchieved = true;
                    }
                }
                LastRefusal = string.Empty;
            }
            else
            {
                // out of the waypoint radius: the dwell window restarts
                // (continuous tracking, not endpoint-only sampling)
                _segmentInside = false;
                _dwellSeconds = 0f;
                LastRefusal = "outside-waypoint-radius " +
                    deviation.ToString("0.###",
                        CultureInfo.InvariantCulture) + " m";
            }
            return true;
        }

        [Tooltip("r4 (review 2026-12-08-2255): a tip moving slower " +
                 "than this (metres/second) in transit counts as " +
                 "frozen — a SPEED gate, frame-rate independent.")]
        public float frozenTipSpeedMps = 0.01f;

        [Tooltip("r4: the sliding window (seconds) over which the " +
                 "transit tip speed is averaged before the " +
                 "frozen-tip refusal fires.")]
        public float frozenTipSeconds = 1f;
        Vector3? _lastTipPos;
        List<(double t, Vector3 pos)> _transitTrail =
            new List<(double, Vector3)>();
        string _shortSource = string.Empty;
        double gapCarry;

        /// <summary>Admits ONE operator frame carrying the lab's current
        /// intent — the routed composer output is what moves the scored
        /// fingertip (claimed drivers refuse the lab's direct writes).
        /// </summary>
        public bool AdmitOperatorFrame(VirtualHandHost host)
        {
            if (host == null || authorizedRouter == null)
            {
                LastRefusal = "authorized-ingress-not-wired";
                return false;
            }
            if (_operatorGrant == null &&
                !host.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual,
                    "fingertip-path.operator", out _operatorGrant, out _))
            {
                LastRefusal = "operator-grant-refused";
                return false;
            }
            _operatorRevision++;
            var controls = new float[HandJointLab.ControlChannelCount];
            for (int c = 0; c < controls.Length; c++)
                controls[c] = lab.GetControl(_side, c);
            var seat = _side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var frame = new AuthorizedHandInputFrame(
                seat, AuthorizedHandInputSource.Manual,
                _operatorGrant.SourceId, 1L, _operatorRevision,
                Time.realtimeSinceStartupAsDouble, controls);
            return host.TrySubmitAuthorizedInput(_operatorGrant, in frame,
                out var d) && d.Accepted;
        }

        AuthorizedHandInputGrant _operatorGrant;
        long _operatorRevision;

        // ---- r2 (review 2026-12-08-2115): OPERATOR MARKER CONTROLS —
        // the operator positions the movable waypoint marker along the
        // documented keyboard route (J/K/L move the marker on X/Y/Z,
        // arrows on the complementary axes, 1/2/3 commit waypoints,
        // ENTER arms the path). The unseen left/right paths are typed
        // in through the SAME public key path the PlayMode tests drive
        // (batchmode has no native input stack).
        //
        //   ArrowUp/Down ... marker +Y / -Y
        //   ArrowLeft/Right  marker -X / +X
        //   J / K ........... marker -Z / +Z
        //   1 / 2 / 3 ....... commit waypoint 1/2/3 at the marker
        //   Backspace ....... clear the pick
        //   Return .......... arm the committed path
        //   Lft/Rgt hand .... [ / ] keys

        [Tooltip("World-space positions committed with keys 1/2/3.")]
        public Vector3[] CommittedWaypoints => _committed.ToArray();

        readonly List<Vector3> _committed = new List<Vector3>();

        /// <summary>Current marker position (readout/test seam).</summary>
        public Vector3 MarkerPosition =>
            targetMarker != null ? targetMarker.position : Vector3.zero;

        /// <summary>Processes one key press through the documented
        /// marker control scheme (Update maps Input.GetKeyDown 1:1).
        /// MARKER_STEP is coarse enough to reach an Elena-scale
        /// waypoint in a few presses.</summary>
        public const float MarkerStepM = 0.025f;

        public void HandleKey(KeyCode key)
        {
            // ---- trial-level keys work in EVERY mode ----
            switch (key)
            {
                case KeyCode.LeftBracket:
                    SelectSide(HandSide.Left);
                    return;
                case KeyCode.RightBracket:
                    SelectSide(HandSide.Right);
                    return;
                case KeyCode.T:
                    SelectFinger((FingerContactFinger)
                        (((int)_finger + 1) % 5));
                    return;
                case KeyCode.Space:
                    if (_trialRunning) StopTrial("trial-stopped");
                    else StartTrial();
                    return;
                case KeyCode.Escape:
                    StopTrial("trial-stopped");
                    ResetProgress();
                    return;
            }
            if (_trialRunning)
            {
                // ---- DRIVE mode: the arrow/J/K keys flex the picked
                // finger's MCP/PIP/DIP one bounded step per press — the
                // routed composer output moves the ACTUAL tip along its
                // curl arc while the trial tick observes
                DriveChannel(key, 0, KeyCode.UpArrow, KeyCode.DownArrow);
                DriveChannel(key, 1, KeyCode.RightArrow,
                    KeyCode.LeftArrow);
                DriveChannel(key, 2, KeyCode.K, KeyCode.J);
                return;
            }
            // ---- MARKER mode (path not armed or trial stopped) ----
            if (targetMarker == null) return;
            var p = targetMarker.position;
            switch (key)
            {
                case KeyCode.UpArrow: p.y += MarkerStepM; break;
                case KeyCode.DownArrow: p.y -= MarkerStepM; break;
                case KeyCode.RightArrow: p.x += MarkerStepM; break;
                case KeyCode.LeftArrow: p.x -= MarkerStepM; break;
                case KeyCode.K: p.z += MarkerStepM; break;
                case KeyCode.J: p.z -= MarkerStepM; break;
                case KeyCode.Alpha1:
                case KeyCode.Alpha2:
                case KeyCode.Alpha3:
                    _committed.Add(p);
                    LastRefusal = "waypoint-committed " +
                                  _committed.Count;
                    break;
                case KeyCode.Backspace:
                    _committed.Clear();
                    LastRefusal = "waypoints-cleared";
                    break;
                case KeyCode.Return:
                    if (_committed.Count >= 3 &&
                        ConfigurePath(_committed))
                    {
                        _committed.Clear();
                    }
                    break;
            }
            targetMarker.position = p;
        }

        /// <summary>Starts the trial tick (typed refusal when no path
        /// is armed — the trial traces an armed path). r3: a NEW trial
        /// opens a FRESH staleness observation window — the frozen
        /// counter accumulated by a previous trial (probing, settling,
        /// measuring) does not carry into this one; within a trial the
        /// gate keeps its full accepted semantics (a held rig cannot
        /// outrun it by resetting progress).</summary>
        public bool StartTrial()
        {
            if (_waypoints.Count < 3)
            {
                LastRefusal = "trial-needs-armed-path";
                return false;
            }
            _trialRunning = true;
            _tipTrace.Clear();
            _transitTrail.Clear();
            LastRefusal = "trial-started";
            return true;
        }

        /// <summary>Stops the trial tick (the armed path and traced
        /// progress stay; Escape additionally resets the progress).</summary>
        public void StopTrial()
        {
            StopTrial("trial-stopped");
        }

        void StopTrial(string reason)
        {
            _trialRunning = false;
            LastRefusal = reason;
        }

        void DriveChannel(KeyCode key, int jointOffset,
            KeyCode plus, KeyCode minus)
        {
            if (key != plus && key != minus) return;
            if (lab == null) return;
            var channel = FingerBase(_finger) + jointOffset;
            var flex = lab.GetFlexionControl(_side, channel);
            flex += key == plus ? DriveStepFlexion : -DriveStepFlexion;
            lab.SetFlexionControl(_side, channel, flex);
        }

        void AppendTipTracePoint()
        {
            var sampler = Sampler;
            if (sampler == null ||
                !sampler.TryGetTipTransform(_finger, out var tip, out _))
                return;
            // cap the trail so a long trial cannot grow without bound
            if (_tipTrace.Count == 0 ||
                Vector3.Distance(_tipTrace[_tipTrace.Count - 1],
                    tip.position) > 0.001f)
            {
                _tipTrace.Add(tip.position);
                if (_tipTrace.Count > 512) _tipTrace.RemoveAt(0);
            }
        }

        void UpdatePathLine()
        {
            if (pathLine != null)
            {
                if (_waypoints.Count >= 3)
                {
                    pathLine.positionCount = _waypoints.Count;
                    for (int i = 0; i < _waypoints.Count; i++)
                        pathLine.SetPosition(i, _waypoints[i]);
                }
                else
                {
                    pathLine.positionCount = 0;
                }
            }
            if (tipLine != null)
            {
                tipLine.positionCount = _tipTrace.Count;
                for (int i = 0; i < _tipTrace.Count; i++)
                    tipLine.SetPosition(i, _tipTrace[i]);
            }
        }
    }
}
