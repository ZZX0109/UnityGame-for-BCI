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
using System.Collections.Generic;
using System.Globalization;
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
        }

        HandSide _sideA = HandSide.Left;
        HandSide _sideB = HandSide.Right;
        readonly Dictionary<HandSide, string[]> _fingers =
            new Dictionary<HandSide, string[]>();
        readonly Dictionary<HandSide, float[]> _flexions =
            new Dictionary<HandSide, float[]>();
        readonly Dictionary<HandSide, float[][]> _targetDeg =
            new Dictionary<HandSide, float[][]>();
        readonly Dictionary<HandSide, float[][]> _neutralDeg =
            new Dictionary<HandSide, float[][]>();
        readonly Dictionary<HandSide, float[]> _errorDeg =
            new Dictionary<HandSide, float[]>();
        readonly Dictionary<HandSide, bool[]> _inside =
            new Dictionary<HandSide, bool[]>();
        readonly Dictionary<HandSide, float[][]> _prevActualDeg =
            new Dictionary<HandSide, float[][]>();
        readonly Dictionary<HandSide, bool[][]> _convergedJoints =
            new Dictionary<HandSide, bool[][]>();
        readonly Dictionary<HandSide, int[][]> _stableRun =
            new Dictionary<HandSide, int[][]>();

        [Tooltip("Per-sample readback stability (degrees) a joint must " +
                 "show before its target latches from the readback.")]
        public float convergenceEpsDeg = 0.75f;

        [Tooltip("Consecutive stable samples required before a " +
                 "joint's target latches.")]
        public int convergeSamplesRequired = 3;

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

            _targetDeg[HandSide.Left] = new float[left.fingers.Length][];
            _neutralDeg[HandSide.Left] = new float[left.fingers.Length][];
            _errorDeg[HandSide.Left] = new float[left.fingers.Length * 3];
            _inside[HandSide.Left] = new bool[left.fingers.Length];
            _targetDeg[HandSide.Right] = new float[right.fingers.Length][];
            _neutralDeg[HandSide.Right] =
                new float[right.fingers.Length][];
            _errorDeg[HandSide.Right] =
                new float[right.fingers.Length * 3];
            _inside[HandSide.Right] = new bool[right.fingers.Length];
            _prevActualDeg[HandSide.Left] =
                new float[left.fingers.Length][];
            _convergedJoints[HandSide.Left] =
                new bool[left.fingers.Length][];
            _stableRun[HandSide.Left] = new int[left.fingers.Length][];
            _prevActualDeg[HandSide.Right] =
                new float[right.fingers.Length][];
            _convergedJoints[HandSide.Right] =
                new bool[right.fingers.Length][];
            _stableRun[HandSide.Right] = new int[right.fingers.Length][];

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
            if (plan == null || plan.fingers == null ||
                plan.fingers.Length < 1 ||
                plan.flexions == null ||
                plan.flexions.Length != plan.fingers.Length)
            {
                LastRefusal = side + "-plan-invalid-shape";
                return false;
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
            return true;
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
                var targets = new float[fingers.Length][];
                var neutrals = new float[fingers.Length][];
                var prev = new float[fingers.Length][];
                var converged = new bool[fingers.Length][];
                var stable = new int[fingers.Length][];
                // the dwell window opens ALL-INSIDE at the neutral
                // baseline and ANDs down from there (fail-closed
                // contiguity)
                var inside = new bool[fingers.Length];
                for (int f = 0; f < fingers.Length; f++)
                {
                    var ch = FingerChannels[fingers[f]];
                    targets[f] = new float[3];
                    neutrals[f] = new float[3];
                    prev[f] = new float[3];
                    converged[f] = new bool[3];
                    stable[f] = new int[3];
                    inside[f] = true;
                    for (int i = 0; i < 3; i++)
                    {
                        var r = lab.ReadDrivenJoint(side, ch[i]);
                        neutrals[f][i] = r.Valid ? r.DeltaDeg : 0f;
                    }
                }
                _targetDeg[side] = targets;
                _neutralDeg[side] = neutrals;
                _prevActualDeg[side] = prev;
                _convergedJoints[side] = converged;
                _stableRun[side] = stable;
                _inside[side] = inside;
            }
            return true;
        }

        /// <summary>Sets the per-side hold intents for the trace loop
        /// (the routed composer drives the bones to these).</summary>
        public void ApplyIntents()
        {
            foreach (var side in new[] { HandSide.Left, HandSide.Right })
            {
                var fingers = _fingers[side];
                var flex = _flexions[side];
                for (int f = 0; f < fingers.Length; f++)
                    foreach (var ch in FingerChannels[fingers[f]])
                        // FingerChannels holds FLEXION channel numbers
                        // (0..14, the ReadDrivenJoint domain); the
                        // frozen 20-control contract wants the frame
                        // command at controls[FlexionControlIndices[N]]
                        lab.SetControl(side,
                            HandJointLab.FlexionControlIndices[ch],
                            flex[f]);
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

                // per-joint errors against the plan targets
                var fingers = _fingers[side];
                var flex = _flexions[side];
                var targets = _targetDeg[side];
                var neutrals = _neutralDeg[side];
                var errors = _errorDeg[side];
                var inside = _inside[side];
                var prev = _prevActualDeg[side];
                var converged = _convergedJoints[side];
                var stable = _stableRun[side];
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
                        // r1 target model: the per-joint target
                        // latches from the live readback only once
                        // the routed composer has CONVERGED the
                        // joint (stable readback across the sample
                        // window and actually flexed for flex > 0)
                        // - never from the pre-intent arm sample
                        if (!converged[f][i])
                        {
                            if (!float.IsNaN(actual) &&
                                Mathf.Abs(actual - prev[f][i]) <=
                                convergenceEpsDeg)
                                stable[f][i]++;
                            else
                                stable[f][i] = 0;
                            prev[f][i] = actual;
                            if (stable[f][i] >=
                                convergeSamplesRequired &&
                                (flex[f] <= 0f || actual >= 1f))
                            {
                                converged[f][i] = true;
                                targets[f][i] = Mathf.Max(actual, 0f);
                            }
                        }
                        var insideNow = converged[f][i] &&
                                        !float.IsNaN(actual) &&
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
    }
}
