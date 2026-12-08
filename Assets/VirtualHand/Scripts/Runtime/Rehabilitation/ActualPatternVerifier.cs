// GLM-H17-134: full-hand actual-pattern verifier. The accepted H17-123
// gesture library defines target command vectors per phase; this lab reads
// the selected pattern WITHOUT submitting it, samples the ACTUAL Elena
// driven-bone rotations of all 15 flexion joints from a captured neutral,
// and scores a continuous hold only when every required joint's actual
// bone angle stays inside the independently frozen expected band. A
// command echo, one frozen joint, a stale/missing read or an uncalibrated
// range can never achieve success. All values are virtual-hand software
// geometry — never patient ROM or a clinical claim.
using System;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class ActualPatternVerifier : MonoBehaviour
    {
        public const int FlexionJointCount = HandJointLab.FlexionChannelCount;

        /// <summary>Tolerance band (degrees) around the expected per-joint
        /// angle for a joint to count as "holding the target".</summary>
        public const float DefaultHoldBandDeg = 8f;

        /// <summary>Minimum continuous hold seconds for a valid hold.</summary>
        public const float DefaultMinHoldSeconds = 0.5f;

        [SerializeField] HandJointLab jointLab;

        /// <summary>Wiring point for the builder and tests.</summary>
        public HandJointLab JointLab
        {
            get => jointLab;
            set => jointLab = value;
        }

        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>Calibration: the neutral actual angle (deg) per
        /// flexion channel, captured from the actual bones before any
        /// command. Degenerate calibration is rejected.</summary>
        public float[] NeutralDeg { get; private set; }

        /// <summary>Calibration: the actual full-flexion angle (deg) per
        /// flexion channel, captured with the channel commanded to 1.
        /// Zero-range (degenerate) channels are flagged by a NaN.</summary>
        public float[] FullFlexionDeg { get; private set; }

        public bool IsCalibrated => NeutralDeg != null;

        HandExercisePattern _pattern;
        /// <summary>Per pattern-channel-index flexion channel (0..14) or
        /// -1 when the pattern's control index is not a flexion control.
        /// pattern.Channels stores CONTROL indices; every lab read/write
        /// works in FLEXION channels, so the translation happens once
        /// at arm time.</summary>
        int[] _patternFlexChannels;
        HandSide _side = HandSide.Right;
        float _targetPhase;
        float _holdBandDeg = DefaultHoldBandDeg;
        float _minHoldSeconds = DefaultMinHoldSeconds;
        float _holdSeconds;
        bool _holding;
        /// <summary>Stopwatch-based wall-clock seconds of the last
        /// evaluation; batchmode frame deltas are far too small for
        /// Time.unscaledDeltaTime to measure a hold window.</summary>
        double _lastEvalTime;
        bool[] _requiredJoints;

        public HandSide ActiveSide => _side;
        public int SpreadControl => -1;
        public bool IsArmed { get; private set; }
        public float HoldSeconds => _holdSeconds;
        public bool Scored { get; private set; }

        /// <summary>Per-joint actual angle (deg from neutral) at the last
        /// sample, indexed by flexion channel 0..14.</summary>
        public float[] LastActualDeg { get; private set; }

        /// <summary>Per-joint expected angle (deg from neutral) derived
        /// from the pattern target and the calibration.</summary>
        public float[] LastExpectedDeg { get; private set; }

        /// <summary>Per-joint |error| (deg) at the last evaluation.</summary>
        public float[] LastErrorDeg { get; private set; }

        /// <summary>Maximum per-joint error (deg) at the last evaluation.</summary>
        public float MaxErrorDeg { get; private set; }

        /// <summary>(Spec function: SelectPatternAndSide.) Reads the
        /// selected gesture target WITHOUT submitting it: the pattern and
        /// its phase define the expected vector, the lab never drives the
        /// controls. Typed refusals for invalid input.</summary>
        public bool SelectPatternAndSide(HandExercisePattern pattern,
            HandSide side, float targetPhase)
        {
            IsArmed = false;
            Scored = false;
            if (pattern == null)
            {
                LastRefusal = "pattern-missing";
                return false;
            }
            if (side != HandSide.Left && side != HandSide.Right)
            {
                LastRefusal = "invalid-side";
                return false;
            }
            if (jointLab == null)
            {
                LastRefusal = "joint-lab-missing";
                return false;
            }
            if (!jointLab.IsBound)
            {
                LastRefusal = "joint-lab-unbound";
                return false;
            }
            if (float.IsNaN(targetPhase) || float.IsInfinity(targetPhase))
            {
                LastRefusal = "invalid-phase";
                return false;
            }
            _pattern = pattern;
            _patternFlexChannels = new int[pattern.Channels.Count];
            for (int i = 0; i < pattern.Channels.Count; i++)
                _patternFlexChannels[i] =
                    HandJointLab.TryGetFlexionChannel(pattern.Channels[i], out int fc)
                        ? fc : -1;
            _side = side;
            _targetPhase = Mathf.Clamp01(targetPhase);
            IsArmed = true;
            _holding = false;
            _holdSeconds = 0f;
            _lastEvalTime = 0;
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: CaptureActualNeutral.) Calibrates the
        /// verifier from ACTUAL geometry: the controls are swept through
        /// the accepted manual route (neutral then full flexion, one
        /// channel at a time) while the actual bone rotations are
        /// recorded. Zero-range (degenerate) channels are flagged NaN and
        /// are excluded from hold scoring. Missing bones refuse.</summary>
        public bool CaptureActualNeutral()
        {
            if (jointLab == null)
            {
                LastRefusal = "joint-lab-missing";
                return false;
            }
            if (!jointLab.IsBound)
            {
                LastRefusal = "joint-lab-unbound";
                return false;
            }
            NeutralDeg = new float[FlexionJointCount];
            FullFlexionDeg = new float[FlexionJointCount];
            // neutral: drive all channels to 0, read all bones
            for (int ch = 0; ch < FlexionJointCount; ch++)
                jointLab.SetFlexionControl(_side, ch, 0f);
            for (int ch = 0; ch < FlexionJointCount; ch++)
            {
                var r = jointLab.ReadDrivenJoint(_side, ch);
                if (!r.Valid)
                {
                    LastRefusal = "bone-missing-channel-" + ch;
                    NeutralDeg = null;
                    return false;
                }
                NeutralDeg[ch] = r.DeltaDeg; // ~0 by construction
            }
            // full flexion: drive each channel to 1 alone and read it
            for (int ch = 0; ch < FlexionJointCount; ch++)
            {
                jointLab.ResetControls(_side);
                if (!jointLab.SetFlexionControl(_side, ch, 1f))
                {
                    LastRefusal = "degenerate-calibration-channel-" + ch;
                    NeutralDeg = null;
                    return false;
                }
                var r = jointLab.ReadDrivenJoint(_side, ch);
                if (!r.Valid)
                {
                    LastRefusal = "bone-missing-channel-" + ch;
                    NeutralDeg = null;
                    return false;
                }
                FullFlexionDeg[ch] = r.DeltaDeg;
            }
            jointLab.ResetControls(_side);
            // degenerate channels (no range) are excluded via NaN
            for (int ch = 0; ch < FlexionJointCount; ch++)
                if (FullFlexionDeg[ch] - NeutralDeg[ch] < 1e-3f)
                    FullFlexionDeg[ch] = float.NaN;
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: SampleAllFifteenBones.) Reads all 15
        /// actual bones (deg from neutral), derives the expected vector
        /// from the pattern target through the documented calibration,
        /// and fills the per-joint error arrays. Stale or nonfinite reads
        /// refuse with typed reasons.</summary>
        public bool SampleAllFifteenBones()
        {
            if (!IsArmed)
            {
                LastRefusal = "not-armed";
                return false;
            }
            if (!IsCalibrated)
            {
                LastRefusal = "not-calibrated";
                return false;
            }
            var target = _pattern.TargetAt(_targetPhase);
            LastActualDeg = new float[FlexionJointCount];
            LastExpectedDeg = new float[FlexionJointCount];
            LastErrorDeg = new float[FlexionJointCount];
            for (int ch = 0; ch < FlexionJointCount; ch++)
            {
                var r = jointLab.ReadDrivenJoint(_side, ch);
                if (!r.Valid)
                {
                    LastRefusal = "stale-or-missing-joint-" + ch;
                    return false;
                }
                float actual = r.DeltaDeg - (NeutralDeg?[ch] ?? 0f);
                if (float.IsNaN(actual) || float.IsInfinity(actual))
                {
                    LastRefusal = "nonfinite-joint-" + ch;
                    return false;
                }
                LastActualDeg[ch] = actual;
                // expected: map the command target (0..1) through the
                // documented calibration to an expected actual angle
                float expected = 0f;
                if (IndexInPattern(ch) < 0)
                {
                    // not part of the pattern: expected at neutral
                    LastExpectedDeg[ch] = 0f;
                    LastErrorDeg[ch] = Math.Abs(actual);
                    continue;
                }
                if (FullFlexionDeg != null && !float.IsNaN(FullFlexionDeg[ch]))
                    expected = (FullFlexionDeg[ch] - (NeutralDeg?[ch] ?? 0f))
                        * target[IndexInPattern(ch)];
                else
                {
                    // r2 (review hour0745): the fabricated
                    // expected=target*90 fallback is GONE — a pattern
                    // channel without a valid calibration refuses the
                    // sample (fail closed), it never invents geometry
                    LastRefusal = "uncalibrated-pattern-joint-" + ch;
                    return false;
                }
                LastExpectedDeg[ch] = expected;
                LastErrorDeg[ch] = Math.Abs(actual - expected);
            }
            MaxErrorDeg = 0f;
            foreach (var e in LastErrorDeg)
                MaxErrorDeg = Mathf.Max(MaxErrorDeg, e);
            LastRefusal = "none";
            return true;
        }

        int IndexInPattern(int channel)
        {
            if (_patternFlexChannels == null) return -1;
            for (int i = 0; i < _patternFlexChannels.Length; i++)
                if (_patternFlexChannels[i] == channel) return i;
            return -1;
        }

        /// <summary>(Spec function: EvaluateHold.) The continuous-hold
        /// scorer: every required joint (all pattern channels with a
        /// non-degenerate calibration) must be inside its target band on
        /// THIS sample and continuously since the hold started. A fresh
        /// hold accumulates time; a broken hold resets it. Scoring needs
        /// minHoldSeconds of continuous hold.</summary>
        public bool EvaluateHold()
        {
            if (!IsArmed)
            {
                LastRefusal = "not-armed";
                return false;
            }
            if (!SampleAllFifteenBones())
                return false; // typed refusal from the sampler

            // r2 (review hour0745 FAIL-CLOSED): every REQUIRED pattern
            // joint must have a valid non-degenerate calibration. A
            // commanded required finger with zero/invalid actual range
            // REFUSES the whole hold verdict — silent omission (the r1
            // exclusion) would let a broken calibration score.
            _requiredJoints = new bool[FlexionJointCount];
            for (int ch = 0; ch < FlexionJointCount; ch++)
            {
                bool inPattern = IndexInPattern(ch) >= 0;
                bool degenerate = FullFlexionDeg == null ||
                                  float.IsNaN(FullFlexionDeg[ch]);
                if (inPattern && degenerate)
                {
                    _holding = false;
                    _holdSeconds = 0f;
                    _lastEvalTime = 0;
                    LastRefusal = "refused: required joint channel-" + ch +
                        " has zero/invalid actual calibration";
                    return false;
                }
                _requiredJoints[ch] = inPattern;
            }

            bool allInBand = true;
            for (int ch = 0; ch < FlexionJointCount; ch++)
            {
                if (!_requiredJoints[ch]) continue;
                if (LastErrorDeg[ch] > _holdBandDeg)
                {
                    allInBand = false;
                    break;
                }
            }
            if (!allInBand)
            {
                _holding = false;
                _holdSeconds = 0f;
                _lastEvalTime = 0;
                LastRefusal = "hold-broken-joint-out-of-band";
                return false;
            }
            if (!_holding)
            {
                _holding = true;
                _holdSeconds = 0f;
            }
            // wall-clock accumulate: the elapsed REAL time since the last
            // in-band evaluation; a gap longer than the min hold means the
            // pose was unobserved, so continuity cannot be claimed
            double now = (double)System.Diagnostics.Stopwatch.GetTimestamp()
                / System.Diagnostics.Stopwatch.Frequency;
            float delta = _lastEvalTime > 0
                ? (float)(now - _lastEvalTime) : 0f;
            _lastEvalTime = now;
            if (delta > _minHoldSeconds)
            {
                _holding = false;
                _holdSeconds = 0f;
                LastRefusal = "hold-gap-too-long-unobserved";
                return false;
            }
            _holdSeconds += delta;
            if (_holdSeconds < _minHoldSeconds)
            {
                LastRefusal = "holding " +
                    _holdSeconds.ToString("0.00",
                        System.Globalization.CultureInfo.InvariantCulture) +
                    " s (min " + _minHoldSeconds.ToString("0.00",
                        System.Globalization.CultureInfo.InvariantCulture) + " s)";
                return false;
            }
            Scored = true;
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: Reset.) Deterministic reset.</summary>
        public void Reset()
        {
            IsArmed = false;
            Scored = false;
            _holding = false;
            _holdSeconds = 0f;
            _lastEvalTime = 0;
            LastRefusal = "none";
        }

        // ---- r2 (review hour0745): the task-owned OPERATOR LAYER — the
        // saved scene's own keyboard route for side/pattern selection,
        // manual joint drive and hold evaluation, all through the
        // accepted HandJointLab seams. The scene is operable as
        // committed; tests drive the SAME public seams (no test-only
        // SetFlexionControl). ----

        /// <summary>r11-style manual ramp step per key press.</summary>
        const float OperatorRampStep = 0.05f;

        /// <summary>r2: the operator's manual ramp on ONE flexion channel
        /// of the ACTIVE side through the accepted SetFlexionControl
        /// seam (ArrowUp/ArrowDown while held in Update). The channel is
        /// the LAST pattern channel (the verifier's own exercise
        /// target-phase driver stays authoritative for the pattern
        /// sweep).</summary>
        public bool RampOperatorChannel(int channel, float delta)
        {
            if (jointLab == null || !jointLab.IsBound)
            {
                LastRefusal = "joint-lab-unbound";
                return false;
            }
            float current = jointLab.GetFlexionControl(_side, channel);
            float next = Mathf.Clamp01(current + delta);
            if (!jointLab.SetFlexionControl(_side, channel, next))
            {
                LastRefusal = "operator-ramp-refused-channel-" + channel;
                return false;
            }
            LastRefusal = "none";
            return true;
        }

        /// <summary>r2: keyboard route — 1..4 select the named pattern
        /// (flat/hook/full-fist/table) at the armed phase 0.5, Tab
        /// toggles the side, C captures the actual-bone calibration, H
        /// evaluates the hold once, ArrowUp/ArrowDown ramp the FIRST
        /// pattern channel of the active side (the operator's own
        /// movement). A status refresh is the caller's display concern;
        /// scoring never depends on it.</summary>
        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Alpha1))
                SelectPatternAndSide(HandExercisePattern.FlatHand(),
                    _side, 0.5f);
            if (Input.GetKeyDown(KeyCode.Alpha2))
                SelectPatternAndSide(HandExercisePattern.HookFist(),
                    _side, 0.5f);
            if (Input.GetKeyDown(KeyCode.Alpha3))
                SelectPatternAndSide(HandExercisePattern.FullFist(),
                    _side, 0.5f);
            if (Input.GetKeyDown(KeyCode.Alpha4))
                SelectPatternAndSide(HandExercisePattern.TableHand(),
                    _side, 0.5f);
            if (Input.GetKeyDown(KeyCode.Tab))
                _side = _side == HandSide.Left
                    ? HandSide.Right : HandSide.Left;
            if (Input.GetKeyDown(KeyCode.C))
                CaptureActualNeutral();
            if (Input.GetKeyDown(KeyCode.H))
                EvaluateHold();
            float ramp = 0f;
            if (Input.GetKeyDown(KeyCode.UpArrow)) ramp = OperatorRampStep;
            else if (Input.GetKeyDown(KeyCode.DownArrow))
                ramp = -OperatorRampStep;
            if (ramp != 0f && _patternFlexChannels != null &&
                _patternFlexChannels.Length > 0 &&
                _patternFlexChannels[0] >= 0)
                RampOperatorChannel(_patternFlexChannels[0], ramp);

            // the scene's own StatusScreen carries the live operator
            // status every frame (display absence never affects scoring)
            if (_display == null)
            {
                var t = transform.Find("StatusScreen");
                _display = t != null ? t.GetComponent<TextMesh>() : null;
            }
            if (_display != null) _display.text = FunctionalStatus();
        }

        TextMesh _display;

        /// <summary>r2: multi-line status for the scene's own
        /// StatusScreen — side, pattern, calibration summary, hold
        /// state, per-joint verdict and the typed refusal. Derived from
        /// the actual verifier state, never hard-coded.</summary>
        public string FunctionalStatus()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string s = "ACTUAL PATTERN VERIFIER - operator";
            s += "\nside=" + _side + " pattern=" +
                (_pattern != null ? _pattern.PatternId : "none") +
                " phase=" + _targetPhase.ToString("0.00", inv);
            s += "\narmed=" + (IsArmed ? "yes" : "no") +
                 " calibrated=" + (IsCalibrated ? "yes" : "no");
            if (IsCalibrated)
            {
                int valid = 0;
                for (int ch = 0; ch < FlexionJointCount; ch++)
                    if (FullFlexionDeg != null &&
                        !float.IsNaN(FullFlexionDeg[ch])) valid++;
                s += " valid-channels=" + valid + "/" + FlexionJointCount;
            }
            s += "\nhold=" + (_holding ? "HOLDING " : "") +
                 _holdSeconds.ToString("0.00", inv) + " s scored=" +
                 (Scored ? "YES" : "not yet");
            if (!string.IsNullOrEmpty(LastRefusal) && LastRefusal != "none")
                s += "\nrefusal: " + LastRefusal;
            s += "\nkeys: 1-4 pattern, Tab side, C calibrate, " +
                 "H hold, arrows ramp";
            s += "\nsoftware output only - no human ROM measured";
            return s;
        }

        /// <summary>Machine-readable record with the provenance banner.</summary>
        public string ExportTrace()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"side\": \"").Append(_side).Append('"');
            sb.Append(", \"pattern\": \"")
                .Append(_pattern != null ? _pattern.PatternId : "none").Append('"');
            sb.Append(", \"targetPhase\": ")
                .Append(_targetPhase.ToString("0.000", inv));
            sb.Append(", \"scored\": ").Append(Scored ? "true" : "false");
            sb.Append(", \"holdSeconds\": ")
                .Append(_holdSeconds.ToString("0.00", inv));
            sb.Append(", \"maxErrorDeg\": ")
                .Append(MaxErrorDeg.ToString("0.0", inv));
            // r2 (review hour0745): the COMMITTED per-joint trace — all
            // 15 actual/expected/error values in one record
            if (LastActualDeg != null)
            {
                sb.Append(", \"joints\": [");
                for (int ch = 0; ch < FlexionJointCount; ch++)
                {
                    if (ch > 0) sb.Append(", ");
                    sb.Append("{\"j").Append(ch).Append("\": {\"actualDeg\": ")
                        .Append(LastActualDeg != null &&
                                ch < LastActualDeg.Length
                            ? LastActualDeg[ch].ToString("0.0", inv)
                            : "null");
                    sb.Append(", \"expectedDeg\": ")
                        .Append(LastExpectedDeg != null &&
                                ch < LastExpectedDeg.Length
                            ? LastExpectedDeg[ch].ToString("0.0", inv)
                            : "null");
                    sb.Append(", \"errorDeg\": ")
                        .Append(LastErrorDeg != null && ch < LastErrorDeg.Length
                            ? LastErrorDeg[ch].ToString("0.0", inv)
                            : "null");
                    sb.Append("}}");
                }
                sb.Append(']');
            }
            sb.Append(", \"refusal\": \"").Append(LastRefusal).Append('"');
            sb.Append(", \"softwareOutput\": \"virtual-hand simulation\"");
            sb.Append(", \"patientMeasurement\": \"none - no human ROM " +
                      "is measured or claimed\"}");
            return sb.ToString();
        }
    }
}
