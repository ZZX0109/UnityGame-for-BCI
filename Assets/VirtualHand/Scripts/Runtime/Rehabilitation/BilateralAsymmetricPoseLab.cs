// GLM-H17-142: bilateral ASYMMETRIC finger-pose training on the
// accepted actual-Elena-bone readback seam. The operator picks an
// INDEPENDENT target finger set and partial-angle vector for EACH hand
// (no mirroring), the routed authorized composer drives both rigs, and
// the lab scores per-side per-joint angular errors against a
// simultaneous bilateral dwell - one-sided poses, mirrored-derived
// poses, stale samples and missing ingress all fail closed. Observer
// only - no control write, no second bone writer (the causal chain is
// identical to the accepted H17-138/H17-139: the router claims the
// scored drivers through the production ControllerHandPair wiring at
// the first admitted frame). Software simulation only; no patient
// measurement.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class BilateralAsymmetricPoseLab : MonoBehaviour
    {
        [Tooltip("The accepted manual joint lab (actual-bone readback).")]
        public HandJointLab lab;

        [Tooltip("The authorized input host (grant seam).")]
        public VirtualHandHost host;

        [Tooltip("The authorized router (claim + routing seam).")]
        public HandInputRouter authorizedRouter;

        [Tooltip("The production pair wiring used to hand the scored " +
                 "drivers to the router at the first admitted frame.")]
        public ControllerHandPair pair;

        [Tooltip("World-space readout for the live bilateral results.")]
        public TextMesh statusText;

        [Tooltip("r5 (review R5): screen-space readout panel (pixel-" +
                 "sized glyphs, always legible). Takes priority over " +
                 "the legacy world-space TextMesh.")]
        public UnityEngine.UI.Text statusLabel;

        [Tooltip("r5 (review R5): screen-space provenance line.")]
        public UnityEngine.UI.Text provenanceLabel;

        [Tooltip("r3: the authorized host used by the runtime " +
                 "operator loop (scene wiring).")]
        public VirtualHandHost authorizationHost;

        [Tooltip("Per-joint angular tolerance (degrees).")]
        public float toleranceDeg = 8f;

        [Tooltip("Simultaneous bilateral dwell required (seconds).")]
        public float dwellSecondsRequired = 0.3f;

        [Tooltip("Maximum authorized-sample gap (seconds) a contiguous " +
                 "dwell may jump; beyond it the interval is unobserved.")]
        public float maxSampleGapSeconds = 0.5f;

        public const string TraceFileName = "trace.json";

        /// <summary>One side's pose plan: per-finger flexion targets.
        /// </summary>
        [Serializable]
        public class SidePlan
        {
            public string[] fingers;
            public float[] flexions; // 0..1 command per finger
            // r2 (review v8): EXPLICIT per-joint MCP/PIP/DIP angle
            // targets in degrees, frozen BEFORE any motion; 3 entries
            // per finger, flattened fingers*3. The acceptance compares
            // the actual readback to these frozen angles - the
            // measured actual can never become its own target.
            public float[] jointDeg;
            // r3 (review R2): OPTIONAL per-channel command override,
            // flattened fingers*3 (0..1); null = flexions[f] drives all
            // three joints of finger f. The runtime operator uses this
            // to hit INDEPENDENT per-joint degree targets.
            public float[] channelFlex;
        }

        HandSide _sideA = HandSide.Left;
        HandSide _sideB = HandSide.Right;
        readonly Dictionary<HandSide, string[]> _fingers =
            new Dictionary<HandSide, string[]>();
        readonly Dictionary<HandSide, float[]> _flexions =
            new Dictionary<HandSide, float[]>();
        readonly Dictionary<HandSide, float[]> _channelFlex =
            new Dictionary<HandSide, float[]>();
        readonly Dictionary<HandSide, float[][]> _targetDeg =
            new Dictionary<HandSide, float[][]>();
        readonly Dictionary<HandSide, float[][]> _neutralDeg =
            new Dictionary<HandSide, float[][]>();
        readonly Dictionary<HandSide, float[]> _errorDeg =
            new Dictionary<HandSide, float[]>();
        readonly Dictionary<HandSide, bool[]> _inside =
            new Dictionary<HandSide, bool[]>();

        float _bilateralDwell;
        float _overlapSeconds;
        long _lastConsumedRevision = -1;
        long _lastEpoch = -1;
        double _lastAuthorizedTime;
        double _lastCallerTime;
        AuthorizedHandInputGrant _grant;
        long _revision;
        readonly List<TraceSample> _trace = new List<TraceSample>();

        public string LastRefusal { get; private set; } = string.Empty;
        public string LastTraceSource { get; private set; } =
            string.Empty;

        /// <summary>Bilateral overlap dwell accumulated so far.</summary>
        public float BilateralDwellSeconds => _bilateralDwell;

        /// <summary>True when the bilateral dwell requirement is met.
        /// </summary>
        public bool BilateralAchieved { get; private set; }

        /// <summary>Per-side per-joint angular errors (deg).</summary>
        public float[] ErrorsFor(HandSide side)
        {
            return _errorDeg.TryGetValue(side, out var e)
                ? (float[])e.Clone() : null;
        }

        /// <summary>Per-side finger list of the armed plan.</summary>
        public string[] FingersFor(HandSide side)
        {
            return _fingers.TryGetValue(side, out var f)
                ? (string[])f.Clone() : null;
        }

        /// <summary>Number of fingers the operator picked on a side
        /// (runtime keyboard selection).</summary>
        public int PickedCount(HandSide side) => _picked[side].Count;

        /// <summary>The fingers the operator picked on a side.</summary>
        public string[] PickedFingers(HandSide side) =>
            _picked[side].ToArray();

        static readonly Dictionary<string, int[]> FingerChannels =
            new Dictionary<string, int[]>
            {
                { "thumb", new[] { 0, 1, 2 } },
                { "index", new[] { 3, 4, 5 } },
                { "middle", new[] { 6, 7, 8 } },
                { "ring", new[] { 9, 10, 11 } },
                { "little", new[] { 12, 13, 14 } },
            };

        static readonly string[] FingerNames =
            { "thumb", "index", "middle", "ring", "little" };

        /// <summary>Arms INDEPENDENT per-side pose plans. Each side
        /// needs 1+ fingers with a legal flexion vector; identical
        /// plans are refused as mirror-derived (the whole point is
        /// asymmetry).</summary>
        public bool ConfigureIndependentTargets(
            SidePlan left, SidePlan right)
        {
            var leftOk = ValidatePlan(HandSide.Left, left);
            var rightOk = ValidatePlan(HandSide.Right, right);
            if (!leftOk || !rightOk) return false;

            // r1: mirrored plans defeat the exercise purpose
            if (SamePlan(left, right))
            {
                LastRefusal = "mirror-derived-plans-identical";
                return false;
            }

            _fingers[HandSide.Left] = (string[])left.fingers.Clone();
            _fingers[HandSide.Right] = (string[])right.fingers.Clone();
            _flexions[HandSide.Left] = (float[])left.flexions.Clone();
            _flexions[HandSide.Right] = (float[])right.flexions.Clone();
            // r3: per-channel command override (null = flexions[f] for
            // every joint of finger f)
            _channelFlex[HandSide.Left] =
                left.channelFlex != null
                    ? (float[])left.channelFlex.Clone()
                    : null;
            _channelFlex[HandSide.Right] =
                right.channelFlex != null
                    ? (float[])right.channelFlex.Clone()
                    : null;
            // r2 (review v8): FREEZE the explicit per-joint angle
            // targets at configure time - they never move again
            _targetDeg[HandSide.Left] = UnpackTargets(left);
            _targetDeg[HandSide.Right] = UnpackTargets(right);

            _neutralDeg[HandSide.Left] = new float[left.fingers.Length][];
            _errorDeg[HandSide.Left] = new float[left.fingers.Length * 3];
            _inside[HandSide.Left] = new bool[left.fingers.Length];
            _neutralDeg[HandSide.Right] =
                new float[right.fingers.Length][];
            _errorDeg[HandSide.Right] =
                new float[right.fingers.Length * 3];
            _inside[HandSide.Right] = new bool[right.fingers.Length];

            _bilateralDwell = 0f;
            _overlapSeconds = 0f;
            BilateralAchieved = false;
            _lastConsumedRevision = -1;
            _lastEpoch = -1;
            _lastAuthorizedTime = 0;
            _lastCallerTime = 0;
            _trace.Clear();
            LastTraceSource = string.Empty;
            LastRefusal = string.Empty;
            return true;
        }

        bool ValidatePlan(HandSide side, SidePlan plan)
        {
            // r2 (review v8): the spec needs TWO OR MORE fingers per
            // side - a single-finger plan is a different exercise
            if (plan == null || plan.fingers == null ||
                plan.fingers.Length < 2 ||
                plan.flexions == null ||
                plan.flexions.Length != plan.fingers.Length)
            {
                LastRefusal = side + "-plan-invalid-shape";
                return false;
            }
            // the explicit per-joint angle targets are MANDATORY: 3
            // degrees per finger, every value finite and legal
            if (plan.jointDeg == null ||
                plan.jointDeg.Length != plan.fingers.Length * 3)
            {
                LastRefusal = side + "-joint-targets-missing";
                return false;
            }
            foreach (var d in plan.jointDeg)
            {
                if (float.IsNaN(d) || float.IsInfinity(d) || d < 0f ||
                    d > 150f)
                {
                    LastRefusal = side + "-joint-target-out-of-range " +
                        d.ToString("0.###",
                            CultureInfo.InvariantCulture);
                    return false;
                }
            }
            foreach (var f in plan.fingers)
            {
                var name = (f ?? "").Trim().ToLowerInvariant();
                if (!FingerChannels.ContainsKey(name))
                {
                    LastRefusal = side + "-unknown-finger " +
                                 (f ?? "null");
                    return false;
                }
            }
            foreach (var x in plan.flexions)
            {
                if (float.IsNaN(x) || x < 0f || x > 1f)
                {
                    LastRefusal = side + "-flexion-out-of-range " +
                        x.ToString("0.###", CultureInfo.InvariantCulture);
                    return false;
                }
            }
            // r3: optional per-channel command override
            if (plan.channelFlex != null)
            {
                if (plan.channelFlex.Length != plan.fingers.Length * 3)
                {
                    LastRefusal = side + "-channel-flex-shape";
                    return false;
                }
                foreach (var c in plan.channelFlex)
                {
                    if (float.IsNaN(c) || c < 0f || c > 1f)
                    {
                        LastRefusal = side +
                            "-channel-flex-out-of-range " +
                            c.ToString("0.###",
                                CultureInfo.InvariantCulture);
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>r2: unpacks the flat per-finger target triplets into
        /// the per-finger [3] array the observer scores against.</summary>
        static float[][] UnpackTargets(SidePlan plan)
        {
            var outList = new float[plan.fingers.Length][];
            for (int f = 0; f < plan.fingers.Length; f++)
                outList[f] = new[]
                {
                    plan.jointDeg[f * 3],
                    plan.jointDeg[f * 3 + 1],
                    plan.jointDeg[f * 3 + 2],
                };
            return outList;
        }

        static bool SamePlan(SidePlan a, SidePlan b)
        {
            if (a.fingers.Length != b.fingers.Length) return false;
            for (int i = 0; i < a.fingers.Length; i++)
            {
                if (!string.Equals(a.fingers[i].Trim().ToLowerInvariant(),
                    b.fingers[i].Trim().ToLowerInvariant(),
                    StringComparison.Ordinal)) return false;
                if (Mathf.Abs(a.flexions[i] - b.flexions[i]) > 1e-4f)
                    return false;
            }
            // r2 (review v8): identical ANGLE targets are equally
            // mirror-derived - the fingers must aim at different poses
            for (int i = 0; i < a.jointDeg.Length; i++)
                if (Mathf.Abs(a.jointDeg[i] - b.jointDeg[i]) > 1e-4f)
                    return false;
            return true;
        }

        /// <summary>Admits ONE operator frame carrying both hands'
        /// stored intents and measures the neutral baseline for the
        /// armed plan (call once after arming, with the hands at rest).
        /// </summary>
        public bool ArmNeutralBaseline(VirtualHandHost hostIn)
        {
            // r1: activate the shipped-disabled ingress BEFORE the
            // first admit (the lab bound at Awake(-20) already holds
            // the bone cache; the router Awake claims the drivers now,
            // exactly like the accepted H17-140 r8 pattern)
            var ingress = authorizedRouter != null
                ? authorizedRouter.transform.gameObject : null;
            if (ingress != null && !ingress.activeSelf)
                ingress.SetActive(true);
            if (!AdmitBoth(hostIn)) return false;
            foreach (var side in new[] { HandSide.Left, HandSide.Right })
            {
                var fingers = _fingers[side];
                // r2 (review v8): the angle targets were ALREADY FROZEN
                // by ConfigureIndependentTargets - arming only records
                // the neutral baseline and opens the dwell window
                var neutrals = new float[fingers.Length][];
                // the dwell window opens ALL-INSIDE at the neutral
                // baseline and ANDs down from there (fail-closed
                // contiguity)
                var inside = new bool[fingers.Length];
                for (int f = 0; f < fingers.Length; f++)
                {
                    var ch = FingerChannels[fingers[f]];
                    neutrals[f] = new float[3];
                    inside[f] = true;
                    for (int i = 0; i < 3; i++)
                    {
                        var r = lab.ReadDrivenJoint(side, ch[i]);
                        neutrals[f][i] = r.Valid ? r.DeltaDeg : 0f;
                    }
                }
                _neutralDeg[side] = neutrals;
                _inside[side] = inside;
            }
            return true;
        }

        /// <summary>Sets the per-side hold intents for the trace loop
        /// (the routed composer drives the bones to these). r3: a
        /// per-channel override drives each joint independently, so
        /// the frozen per-joint degree targets are actually
        /// reachable.</summary>
        public void ApplyIntents()
        {
            foreach (var side in new[] { HandSide.Left, HandSide.Right })
            {
                var fingers = _fingers[side];
                var flex = _flexions[side];
                _channelFlex.TryGetValue(side, out var chans);
                for (int f = 0; f < fingers.Length; f++)
                {
                    var joints = FingerChannels[fingers[f]];
                    for (int j = 0; j < 3; j++)
                    {
                        // FingerChannels holds FLEXION channel numbers
                        // (0..14, the ReadDrivenJoint domain); the
                        // frozen 20-control contract wants the frame
                        // command at controls[FlexionControlIndices[N]]
                        var cmd = chans != null ? chans[f * 3 + j] : flex[f];
                        lab.SetControl(side,
                            HandJointLab.FlexionControlIndices[joints[j]],
                            cmd);
                    }
                }
            }
        }

        /// <summary>Admits ONE operator frame for a single side (the
        /// one-sided negative path).</summary>
        public bool AdmitSide(HandSide side, VirtualHandHost hostIn)
        {
            if (hostIn == null || authorizedRouter == null)
            {
                LastRefusal = "authorized-ingress-not-wired";
                return false;
            }
            if (_grant == null &&
                !hostIn.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual,
                    "bilateral-pose.operator", out _grant, out _))
            {
                LastRefusal = "operator-grant-refused";
                return false;
            }
            _revision++;
            var controls = new float[HandJointLab.ControlChannelCount];
            for (int c = 0; c < controls.Length; c++)
                controls[c] = lab.GetControl(side, c);
            var seat = side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var frame = new AuthorizedHandInputFrame(
                seat, AuthorizedHandInputSource.Manual,
                _grant.SourceId, 1L, _revision,
                Time.realtimeSinceStartupAsDouble, controls);
            if (!hostIn.TrySubmitAuthorizedInput(_grant, in frame,
                    out var d) || !d.Accepted)
            {
                LastRefusal = "refused: " + side +
                              " frame submit rejected";
                return false;
            }
            return true;
        }

        /// <summary>Admits frames for BOTH hands (one per side).</summary>
        public bool AdmitBoth(VirtualHandHost hostIn)
        {
            if (!AdmitSide(HandSide.Left, hostIn)) return false;
            return AdmitSide(HandSide.Right, hostIn);
        }

        /// <summary>Observes ONE bilateral sample gated on the
        /// authorized snapshots (both sides MANUAL, stable epoch,
        /// strictly advancing routed revision), scored with the lab's
        /// own receipt clock.</summary>
        public bool ObserveActualBones(double callerTimestamp)
        {
            if (!_fingers.ContainsKey(HandSide.Left) ||
                !_fingers.ContainsKey(HandSide.Right))
            {
                LastRefusal = "path-not-armed";
                return false;
            }
            if (_targetDeg[HandSide.Left] == null ||
                _targetDeg[HandSide.Left][0] == null ||
                _targetDeg[HandSide.Right] == null ||
                _targetDeg[HandSide.Right][0] == null)
            {
                LastRefusal = "path-not-armed";
                return false;
            }
            if (double.IsNaN(callerTimestamp) ||
                double.IsInfinity(callerTimestamp) ||
                (_lastCallerTime > 0 &&
                 callerTimestamp < _lastCallerTime))
            {
                LastRefusal = "non-monotonic-timestamp";
                return false;
            }
            if (authorizedRouter == null)
            {
                LastRefusal = "authorized-router-missing";
                return false;
            }

            var receipt = Time.realtimeSinceStartupAsDouble;
            bool allSidesValid = true;
            bool anyConsumed = false;
            foreach (var side in new[] { HandSide.Left, HandSide.Right })
            {
                var seatedSide = side == HandSide.Left
                    ? SeatedHandSide.Left : SeatedHandSide.Right;
                if (!authorizedRouter.TryGetAuthorizedInputSnapshot(
                        seatedSide, out var snap) || !snap.Active)
                {
                    LastRefusal = "refused: no active authorized " +
                                  "ingress on " + side;
                    return false;
                }
                if (snap.Source != AuthorizedHandInputSource.Manual)
                {
                    LastRefusal = "refused: " + side +
                                  " authorized source is " + snap.Source +
                                  ", not MANUAL";
                    return false;
                }
                if (snap.Epoch != _lastEpoch)
                {
                    // an epoch change restarts the temporal ledger
                    _bilateralDwell = 0f;
                    _lastEpoch = snap.Epoch;
                    _lastConsumedRevision = -1;
                }
                if (snap.RoutedEpoch != snap.Epoch ||
                    snap.RoutedRevision != snap.Revision)
                {
                    LastRefusal = "refused: " + side + " admitted " +
                                  "revision " + snap.Revision +
                                  " is not the frame routed onto the " +
                                  "claimed rig (routed: " +
                                  snap.RoutedRevision + ")";
                    return false;
                }
                if (snap.Revision <= _lastConsumedRevision)
                {
                    LastRefusal = "refused: " + side +
                                  " authorized revision " +
                                  snap.Revision + " did not advance " +
                                  "within epoch " + snap.Epoch;
                    return false;
                }
                _lastConsumedRevision = snap.Revision;
                anyConsumed = true;

                // per-joint errors against the FROZEN plan targets -
                // r2 (review v8): the targets were frozen at configure
                // time; the measured actual can never become its own
                // target, so unseen-angle accuracy is genuinely tested
                var fingers = _fingers[side];
                var targets = _targetDeg[side];
                var neutrals = _neutralDeg[side];
                var errors = _errorDeg[side];
                var inside = _inside[side];
                var errorIdx = 0;
                for (int f = 0; f < fingers.Length; f++)
                {
                    var ch = FingerChannels[fingers[f]];
                    for (int i = 0; i < 3; i++, errorIdx++)
                    {
                        var r = lab.ReadDrivenJoint(side, ch[i]);
                        var actual = r.Valid
                            ? r.DeltaDeg - neutrals[f][i]
                            : float.NaN;
                        var insideNow = !float.IsNaN(actual) &&
                                        Mathf.Abs(actual -
                                            targets[f][i]) <=
                                        toleranceDeg;
                        inside[f] = inside[f] && insideNow;
                        errors[errorIdx] = float.IsNaN(actual)
                            ? 999f
                            : Mathf.Abs(actual - targets[f][i]);
                        if (!insideNow) allSidesValid = false;
                    }
                }
            }
            if (!anyConsumed) return false;

            // bilateral overlap dwell: both sides all-joint inside
            var gap = receipt - _lastAuthorizedTime;
            if (_lastAuthorizedTime > 0 &&
                gap > maxSampleGapSeconds)
            {
                LastRefusal = "refused: authorized-sample gap " +
                              gap.ToString("0.###",
                                  CultureInfo.InvariantCulture) +
                              "s exceeds cap";
                _bilateralDwell = 0f;
                _lastAuthorizedTime = receipt;
                return false;
            }
            // the FIRST scored sample credits no dwell (there is no
            // prior authorized sample to overlap with)
            var dt = _lastAuthorizedTime > 0
                ? Mathf.Min(maxSampleGapSeconds, (float)gap)
                : 0f;
            _lastAuthorizedTime = receipt;
            _lastCallerTime = callerTimestamp;
            _lastSource = "Manual";
            if (allSidesValid)
            {
                _bilateralDwell += dt;
                if (_bilateralDwell >= dwellSecondsRequired)
                    BilateralAchieved = true;
                LastRefusal = string.Empty;
            }
            else
            {
                _bilateralDwell = 0f;
                LastRefusal = "bilateral-overlap-broken";
            }
            RecordSample();
            return true;
        }

        string _lastSource = string.Empty;

        /// <summary>One machine-readable trace row.</summary>
        [Serializable]
        public sealed class TraceSample
        {
            public double receiptS;
            public long epoch;
            public long revision;
            public string source;
            public float bilateralDwellS;
            public bool achieved;
            public float leftMaxErrorDeg;
            public float rightMaxErrorDeg;
        }

        public IReadOnlyList<TraceSample> Trace => _trace;

        void RecordSample()
        {
            var sample = new TraceSample
            {
                receiptS = Time.realtimeSinceStartupAsDouble,
                epoch = _lastEpoch,
                revision = _lastConsumedRevision,
                source = "authorized:Manual",
                bilateralDwellS = _bilateralDwell,
                achieved = BilateralAchieved,
                leftMaxErrorDeg = MaxError(HandSide.Left),
                rightMaxErrorDeg = MaxError(HandSide.Right),
            };
            _trace.Add(sample);
        }

        float MaxError(HandSide side)
        {
            var e = _errorDeg[side];
            var m = 0f;
            foreach (var x in e) m = Mathf.Max(m, Mathf.Abs(x));
            return m;
        }

        /// <summary>Writes the trace next to the evidence.</summary>
        public string WriteTrace()
        {
            if (_trace.Count == 0) return string.Empty;
            var path = System.IO.Path.Combine(
                Application.dataPath, "..", "evidence", "GLM-H17-142",
                TraceFileName);
            var dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) &&
                !System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            var wrapper = new TraceWrapper
                { samples = _trace.ToArray() };
            System.IO.File.WriteAllText(path,
                JsonUtility.ToJson(wrapper, true));
            return path;
        }

        [Serializable]
        sealed class TraceWrapper
        {
            public TraceSample[] samples;
        }

        /// <summary>Clears the score (the plan stays armed).</summary>
        public void Reset()
        {
            _bilateralDwell = 0f;
            BilateralAchieved = false;
            _lastConsumedRevision = -1;
            _lastEpoch = -1;
            _lastAuthorizedTime = 0;
            _trace.Clear();
            LastRefusal = "reset";
        }

        // ---- r3 (review R2): RUNTIME OPERATOR - the saved scene is
        // operable WITHOUT any test driving the scoring API.
        // r4 (review R3): ARBITRARY per-side finger sets - a fixed
        // prefix picker cannot express every asymmetric choice.
        // Keys:
        //   B       toggle the ACTIVE side (LEFT <-> RIGHT)
        //   1..5    toggle pick/unpick thumb..little on the ACTIVE
        //           side (2+ fingers per side required to arm)
        //   Tab     move the EDIT CURSOR across the active side's
        //           picked fingers
        //   G/H/J   cycle the edit-cursor finger's MCP/PIP/DIP
        //           command by +0.25 (0 -> 0.25 -> 0.5 -> 0.75 -> 0)
        //   Space   arm (calibrate + freeze targets) + start
        //   Esc     cancel
        // The frozen DEGREE targets are COMPUTED from the live
        // full-curl calibration at arm time (operator commands, real
        // bones, no circularity: the targets come from the commanded
        // fractions of the measured per-joint arc, before motion).

        public enum OperatorState
        {
            Idle, Picking, Running, Achieved, Failed
        }

        public OperatorState State { get; private set; } =
            OperatorState.Idle;

        /// <summary>The side the picker keys act on.</summary>
        public HandSide ActiveSide { get; private set; } =
            HandSide.Left;

        /// <summary>Index into the active side's picked list that the
        /// G/H/J command keys edit (-1 = none).</summary>
        public int EditCursor { get; private set; } = -1;

        /// <summary>Display readout of the operator state. r5 (review
        /// R4): COMPACT two-column layout - one line per picked
        /// finger with tgt/act degree triplets - so BOTH hands and
        /// every LEFT/RIGHT target, actual, source, dwell and result
        /// fit inside a normal Game view without clipping.</summary>
        public string StatusText
        {
            get
            {
                var s = "BILATERAL ASYMMETRIC POSE - " + State +
                        "  (active: " + ActiveSide + ")";
                if (_picked[HandSide.Left].Count > 0 ||
                    _picked[HandSide.Right].Count > 0)
                {
                    s += "\nLEFT: " +
                        (_picked[HandSide.Left].Count > 0
                            ? string.Join("+",
                                _picked[HandSide.Left].ToArray())
                            : "-") +
                        "  RIGHT: " +
                        (_picked[HandSide.Right].Count > 0
                            ? string.Join("+",
                                _picked[HandSide.Right].ToArray())
                            : "-");
                }
                // r5: live COMPACT per-finger readout while scoring -
                // one line per finger carries the MCP/PIP/DIP triplet
                // of BOTH target and actual, plus the source tag
                if (State == OperatorState.Running ||
                    State == OperatorState.Achieved ||
                    State == OperatorState.Failed)
                {
                    s += "\nsrc=" + _lastSource +
                         " (MANUAL software only)";
                    foreach (var side in new[]
                             { HandSide.Left, HandSide.Right })
                    {
                        if (!_fingers.TryGetValue(side, out var fs))
                            continue;
                        for (int f = 0; f < fs.Length; f++)
                        {
                            var ch = FingerChannels[fs[f]];
                            var tgt = new string[3];
                            var act = new string[3];
                            for (int j = 0; j < 3; j++)
                            {
                                tgt[j] = _targetDeg[side][f][j]
                                    .ToString("0", CultureInfo
                                        .InvariantCulture);
                                var r = lab.ReadDrivenJoint(side,
                                    ch[j]);
                                act[j] = (r.Valid
                                    ? r.DeltaDeg -
                                      _neutralDeg[side][f][j]
                                    : float.NaN).ToString("0",
                                    CultureInfo.InvariantCulture);
                            }
                            s += "\n" + side + " " + fs[f] +
                                 " tgt=[" + string.Join("/", tgt) +
                                 "] act=[" + string.Join("/", act) +
                                 "]";
                        }
                    }
                    s += "\ndwell " +
                        _bilateralDwell.ToString("0.00",
                            CultureInfo.InvariantCulture) + "/" +
                        dwellSecondsRequired + "s " +
                        (BilateralAchieved ? "RESULT=ACHIEVED"
                            : "RESULT=holding");
                }
                if (!string.IsNullOrEmpty(LastRefusal))
                    s += "\n" + LastRefusal;
                return s;
            }
        }

        readonly Dictionary<HandSide, List<string>> _picked =
            new Dictionary<HandSide, List<string>>
            {
                { HandSide.Left, new List<string>() },
                { HandSide.Right, new List<string>() },
            };
        readonly Dictionary<HandSide, Dictionary<string, float[]>>
            _opCommands =
                new Dictionary<HandSide, Dictionary<string, float[]>>
                {
                    { HandSide.Left,
                        new Dictionary<string, float[]>() },
                    { HandSide.Right,
                        new Dictionary<string, float[]>() },
                };
        VirtualHandHost _opHost;
        float _opNextSample;

        static readonly string[] _fingerPool =
            { "thumb", "index", "middle", "ring", "little" };

        /// <summary>Feeds ONE operator key event (the runtime Update
        /// feeds KeyCode from Input; tests feed keys directly). Public
        /// for the saved-scene keyboard test.</summary>
        public void HandleKey(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.B:
                    if (State == OperatorState.Idle ||
                        State == OperatorState.Picking)
                    {
                        ActiveSide = ActiveSide == HandSide.Left
                            ? HandSide.Right : HandSide.Left;
                        EditCursor = -1;
                        if (State == OperatorState.Idle)
                            State = OperatorState.Picking;
                    }
                    break;
                case KeyCode.Alpha1:
                case KeyCode.Alpha2:
                case KeyCode.Alpha3:
                case KeyCode.Alpha4:
                case KeyCode.Alpha5:
                    if (State == OperatorState.Idle ||
                        State == OperatorState.Picking)
                    {
                        State = OperatorState.Picking;
                        TogglePick(DigitFinger(key));
                    }
                    break;
                case KeyCode.Tab:
                    if (State == OperatorState.Picking &&
                        _picked[ActiveSide].Count > 0)
                        EditCursor = (EditCursor + 1) %
                                     _picked[ActiveSide].Count;
                    break;
                case KeyCode.G:
                case KeyCode.H:
                case KeyCode.J:
                    if (State == OperatorState.Picking)
                        CycleCommand(key == KeyCode.G ? 0
                            : key == KeyCode.H ? 1 : 2);
                    break;
                case KeyCode.Space:
                    if (State == OperatorState.Picking)
                        StartTrial();
                    break;
                case KeyCode.Escape:
                    CancelTrial();
                    break;
            }
        }

        /// <summary>1..5 -> thumb..little (explicit map: KeyCode has
        /// no subtraction operator).</summary>
        string DigitFinger(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.Alpha1: return _fingerPool[0];
                case KeyCode.Alpha2: return _fingerPool[1];
                case KeyCode.Alpha3: return _fingerPool[2];
                case KeyCode.Alpha4: return _fingerPool[3];
                default: return _fingerPool[4];
            }
        }

        /// <summary>Toggles one finger on the ACTIVE side: picking
        /// gives it a fresh neutral command triplet and moves the
        /// edit cursor to it; unpicking clears the cursor.</summary>
        void TogglePick(string finger)
        {
            var picked = _picked[ActiveSide];
            if (picked.Contains(finger))
            {
                picked.Remove(finger);
                _opCommands[ActiveSide].Remove(finger);
                EditCursor = -1;
            }
            else
            {
                picked.Add(finger);
                _opCommands[ActiveSide][finger] = new float[3];
                EditCursor = picked.Count - 1;
            }
        }

        /// <summary>Cycles one joint's command of the EDIT CURSOR
        /// finger on the ACTIVE side by +0.25 through 0..1 (MCP, PIP,
        /// DIP in order) - each finger's joints are independent.</summary>
        void CycleCommand(int joint)
        {
            var picked = _picked[ActiveSide];
            if (EditCursor < 0 || EditCursor >= picked.Count) return;
            var name = picked[EditCursor];
            var cmds = _opCommands[ActiveSide];
            if (!cmds.TryGetValue(name, out var c))
            {
                c = new float[3];
                cmds[name] = c;
            }
            c[joint] = Mathf.Repeat(c[joint] + 0.25f, 1.25f);
            if (c[joint] > 1f) c[joint] = 0f;
        }

        /// <summary>Arms the operator plan: the frozen per-joint
        /// DEGREE targets come from the measured per-joint full-curl
        /// arc (calibrated through the routed authorized lane BEFORE
        /// any hold motion) scaled by the operator's command
        /// fractions - accuracy against them is genuine.</summary>
        void StartTrial()
        {
            foreach (var side in new[] { HandSide.Left, HandSide.Right })
            {
                if (_picked[side].Count < 2)
                {
                    LastRefusal = side + "-needs-two-fingers";
                    return;
                }
            }
            // mirrored picks refuse: IDENTICAL sets at IDENTICAL
            // counts are mirror-derived; different counts are already
            // asymmetric by construction
            var lp = _picked[HandSide.Left];
            var rp = _picked[HandSide.Right];
            if (lp.Count == rp.Count && lp.All(rp.Contains))
            {
                LastRefusal = "mirror-derived-plans-identical";
                return;
            }
            _opHost = authorizationHost;
            if (_opHost == null)
            {
                LastRefusal = "authorized-ingress-not-wired";
                return;
            }

            // build the plans: commands -> per-CHANNEL flexions, the
            // degree targets freeze from a routed full-curl
            // calibration
            foreach (var side in new[] { HandSide.Left, HandSide.Right })
            {
                var fingers = _picked[side].ToArray();
                var flexions = new float[fingers.Length];
                var channelFlex = new float[fingers.Length * 3];
                for (int f = 0; f < fingers.Length; f++)
                {
                    var c = _opCommands[side][fingers[f]];
                    for (int j = 0; j < 3; j++)
                    {
                        channelFlex[f * 3 + j] = c[j];
                        if (j == 0) flexions[f] = c[j];
                    }
                }
                var plan = new SidePlan
                {
                    fingers = fingers,
                    flexions = flexions,
                    channelFlex = channelFlex,
                    // jointDeg filled after the calibration below
                    jointDeg = new float[fingers.Length * 3],
                };
                if (side == HandSide.Left) _opLeft = plan;
                else _opRight = plan;
            }

            // CALIBRATE: full-curl each picked (side, finger) through
            // the routed lane, record its per-joint arc, restore
            StartCoroutine(CalibrateThenRun());
        }

        IEnumerator CalibrateThenRun()
        {
            var ingress = authorizedRouter != null
                ? authorizedRouter.transform.gameObject : null;
            if (ingress != null && !ingress.activeSelf)
                ingress.SetActive(true);
            if (!AdmitBoth(authorizationHost))
            {
                State = OperatorState.Failed;
                yield break;
            }
            foreach (var side in new[] { HandSide.Left, HandSide.Right })
            {
                var plan = side == HandSide.Left ? _opLeft : _opRight;
                var fingers = plan.fingers;
                for (int f = 0; f < fingers.Length; f++)
                {
                    var ch = FingerChannels[fingers[f]];
                    // full curl: every joint of the finger to 1.0
                    for (int j = 0; j < 3; j++)
                        lab.SetControl(side,
                            HandJointLab.FlexionControlIndices[ch[j]],
                            1f);
                    AdmitBoth(authorizationHost);
                    // real seconds: the composer integrates ~8 deg/s
                    yield return WaitForReal(2.2f);
                    for (int j = 0; j < 3; j++)
                    {
                        var r = lab.ReadDrivenJoint(side, ch[j]);
                        // freeze: full-curl arc * operator fraction
                        var arc = r.Valid ? r.DeltaDeg : 0f;
                        _opLeftRightJointArc[
                            sideKey(side, f, j)] = arc;
                        plan.jointDeg[f * 3 + j] =
                            arc * (side == HandSide.Left
                                ? _opLeft.channelFlex[f * 3 + j]
                                : _opRight.channelFlex[f * 3 + j]);
                    }
                    // back to neutral
                    for (int j = 0; j < 3; j++)
                        lab.SetControl(side,
                            HandJointLab.FlexionControlIndices[ch[j]],
                            0f);
                    AdmitBoth(authorizationHost);
                    yield return WaitForReal(1.5f);
                }
            }
            if (!ConfigureIndependentTargets(_opLeft, _opRight))
            {
                State = OperatorState.Failed;
                yield break;
            }
            if (!ArmNeutralBaseline(authorizationHost))
            {
                State = OperatorState.Failed;
                yield break;
            }
            State = OperatorState.Running;
            _opNextSample = 0f;
        }

        string sideKey(HandSide s, int f, int j) =>
            ((int)s) + ":" + f + ":" + j;

        readonly Dictionary<string, float> _opLeftRightJointArc =
            new Dictionary<string, float>();

        static IEnumerator WaitForReal(float seconds)
        {
            var end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end)
                yield return null;
        }

        SidePlan _opLeft, _opRight;

        void CancelTrial()
        {
            if (State == OperatorState.Running ||
                State == OperatorState.Picking)
            {
                Reset();
                State = OperatorState.Idle;
                ActiveSide = HandSide.Left;
                EditCursor = -1;
                _picked[HandSide.Left].Clear();
                _picked[HandSide.Right].Clear();
                _opCommands[HandSide.Left].Clear();
                _opCommands[HandSide.Right].Clear();
            }
        }

        void Update()
        {
            // keyboard intake (batchmode tests feed HandleKey directly;
            // a real operator uses the physical keyboard)
            if (Input.anyKeyDown)
            {
                foreach (var k in _keys)
                    if (Input.GetKeyDown(k)) HandleKey(k);
            }
            // r5: the screen-space panel is the primary readout; the
            // legacy world-space TextMesh (if wired) is kept in sync
            if (statusLabel != null)
            {
                statusLabel.text = StatusText;
                if (provenanceLabel != null)
                {
                    // the provenance line shows the LATEST refusal
                    // under the readout so nothing hides behind hands
                    provenanceLabel.text = string.IsNullOrEmpty(LastRefusal)
                        ? "authorized MANUAL actual-bone " +
                          "(CONFIGURED_SOFTWARE_PROFILE, no patient " +
                          "measurement)"
                        : LastRefusal;
                }
            }
            if (statusText != null) statusText.text = StatusText;
            if (State != OperatorState.Running) return;
            // PRODUCTION sampling loop: admit+observe on a real-time
            // cadence (H17-140 r12 accepted pattern), never from the
            // test
            if (Time.unscaledTime >= _opNextSample)
            {
                _opNextSample = Time.unscaledTime + 0.1f;
                ApplyIntents();
                ObserveActualBones(Time.realtimeSinceStartupAsDouble);
                AdmitBoth(authorizationHost);
                if (BilateralAchieved) State = OperatorState.Achieved;
            }
        }

        static readonly KeyCode[] _keys =
        {
            KeyCode.B, KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3,
            KeyCode.Alpha4, KeyCode.Alpha5, KeyCode.Tab, KeyCode.G,
            KeyCode.H, KeyCode.J, KeyCode.Space, KeyCode.Escape,
        };
    }
}
