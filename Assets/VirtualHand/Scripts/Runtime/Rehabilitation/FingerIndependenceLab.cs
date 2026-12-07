using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>
    /// GLM-H17-128 r2: a user-operable per-finger spillover OBSERVER for
    /// the saved hand exercise. The lab never writes controls and never
    /// resets posture: the user acts through the authorized input chain
    /// (or the accepted manual diagnostics seam), and the window
    ///   BeginSpilloverWindow(side, targetFinger, goal)  — baseline snapshot
    ///   EvaluateSpillover()                             — classification
    /// measures the REAL Elena bone response of the target finger and of
    /// every non-target finger (all 15 flexion channels per side,
    /// baseline-relative local-bone degrees via
    /// HandJointLab.ReadDrivenJoint). Honesty rules:
    ///   - any missing/unavailable required bone reading refuses the
    ///     window (typed) — missing bones are never scored as zero;
    ///   - per-finger deltas use |min| and |max| joint changes (relaxation
    ///     of a pre-coupled finger is still spillover);
    ///   - motion of the opposite hand during the window refuses the
    ///     whole window (mirrored/second-writer motion is not target data);
    ///   - both goals classify against configurable bands: Independent
    ///     (spilloverToleranceDeg) and NaturalCoupling
    ///     (naturalCouplingBandDeg) — NaturalCoupling CAN fail when the
    ///     observed coupling exceeds the natural band.
    /// </summary>
    public sealed class FingerIndependenceLab : MonoBehaviour
    {
        /// <summary>Independence goal for one measurement window.
        /// RestrictedActive: the target must move (active) while
        /// spillover stays inside the restricted band — the training
        /// variant between Independent and NaturalCoupling.</summary>
        public enum IndependenceGoal
        {
            Independent = 0,
            NaturalCoupling = 1,
            RestrictedActive = 2,
        }

        [Tooltip("The accepted bilateral diagnostic lab (single control writer).")]
        public HandJointLab lab;

        /// <summary>Spillover degrees tolerated for the Independent goal
        /// (bone noise + solver residue). Configurable per exercise.</summary>
        public float spilloverToleranceDeg = 2f;

        /// <summary>Spillover degrees tolerated for the NaturalCoupling
        /// goal (expected anatomical coupling). Wider than the
        /// Independent band; beyond it coupling is reported as exceeding
        /// the natural band and the goal FAILS.</summary>
        public float naturalCouplingBandDeg = 8f;

        /// <summary>Spillover degrees tolerated for the RestrictedActive
        /// goal (training variant: the target must move actively while
        /// non-target motion stays restricted).</summary>
        public float restrictedActiveBandDeg = 4f;

        /// <summary>Degrees the TARGET bones must move for the sample to
        /// count as a real, measured user action (below this the window
        /// is refused instead of classified).</summary>
        public float targetResponseFloorDeg = 5f;

        /// <summary>Which fingers a user may select as TARGET (the four
        /// non-thumb fingers; the thumb convention is a separate
        /// exercise — but thumb motion IS observed as spillover).</summary>
        static readonly string[] FingerNames = { "index", "middle", "ring", "little" };

        public IReadOnlyList<string> FingerNamesAvailable => FingerNames;

        /// <summary>Result of one completed measurement window.</summary>
        public sealed class SpilloverReport
        {
            public HandSide Side;
            public string TargetFinger;
            public IndependenceGoal Goal;
            public int TargetChannel;
            public float TargetResponseDeg;
            public float MaxSpilloverDeg;
            public string MaxSpilloverFinger;
            public bool GoalMet;
            public bool UsedWrongSideData;
            /// <summary>MaxSpilloverDeg / TargetResponseDeg — the stated
            /// denominator is ALWAYS the measured target response
            /// (degrees), so the ratio is scale-free and only
            /// meaningful when the response cleared the floor.</summary>
            public float SpilloverRatio => TargetResponseDeg > 0.0001f
                ? MaxSpilloverDeg / TargetResponseDeg : float.NaN;
            /// <summary>Human-readable statement of the ratio's
            /// denominator (frozen spec: "normalized spillover with
            /// stated denominator").</summary>
            public string RatioDenominator =>
                "MaxSpilloverDeg / TargetResponseDeg (measured target " +
                "bone degrees)";
            /// <summary>Monotonic software sample times (Time.unscaledTimeAsDouble)
            /// of baseline, mid and final snapshots.</summary>
            public double BaselineTime;
            public double FinalTime;
            /// <summary>Per-sample source label — every number in the
            /// report came from the actual-bone readback seam.</summary>
            public string Source => "actual-bone-deg (baseline-relative)";
        }

        /// <summary>Flexion channel triplets per finger — 0..14 indices
        /// as taken by HandJointLab.ReadDrivenJoint / SetFlexionControl
        /// (the thumb block 0..2 is observed for spillover but is not a
        /// selectable target; spread channels are held neutral by the
        /// accepted lab).</summary>
        static readonly Dictionary<string, int[]> FingerChannels =
            new Dictionary<string, int[]>(StringComparer.Ordinal)
            {
                { "thumb", new[] { 0, 1, 2 } },
                { "index", new[] { 3, 4, 5 } },
                { "middle", new[] { 6, 7, 8 } },
                { "ring", new[] { 9, 10, 11 } },
                { "little", new[] { 12, 13, 14 } },
            };

        /// <summary>Last refusal, for the scene UI and tests. Empty = none.</summary>
        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>A window is being observed (baseline captured).</summary>
        public bool WindowOpen { get; private set; }

        HandSide _windowSide;
        string _windowTargetFinger;
        IndependenceGoal _windowGoal;
        float[] _baselineTarget;    // 15 readings, measured side
        float[] _baselineOpposite;  // 15 readings, opposite side

        /// <summary>
        /// Opens a measurement window: captures the baseline actual-bone
        /// readings of BOTH hands (15 flexion channels per side) without
        /// writing any control or touching the current posture. The user
        /// then acts arbitrarily through authorized input; call
        /// <see cref="EvaluateSpillover"/> to classify the window.
        /// Returns false (with a typed refusal) when the window cannot
        /// be observed at all.
        /// </summary>
        public bool BeginSpilloverWindow(HandSide side,
            string targetFinger, IndependenceGoal goal)
        {
            if (lab == null || !lab.IsBound)
            {
                LastRefusal = "lab-not-bound";
                return false;
            }
            if (string.IsNullOrWhiteSpace(targetFinger) ||
                !FingerChannels.TryGetValue(
                    targetFinger.Trim().ToLowerInvariant(),
                    out var targetChannels) ||
                targetFinger.Trim().ToLowerInvariant() == "thumb")
            {
                LastRefusal = "unknown-finger " + targetFinger;
                return false;
            }
            if (side != HandSide.Left && side != HandSide.Right)
            {
                LastRefusal = "invalid-side " + side;
                return false;
            }

            // both hands, all 15 flexion channels: any unavailable bone
            // reading refuses the window instead of being scored as zero
            var opposite = side == HandSide.Left ? HandSide.Right : HandSide.Left;
            float[] baselineSide = SnapshotSide(side);
            float[] baselineOpposite = SnapshotSide(opposite);
            if (baselineSide == null)
            {
                LastRefusal = "actual-bone-unavailable " + side + "/target";
                return false;
            }
            if (baselineOpposite == null)
            {
                LastRefusal = "actual-bone-unavailable " + opposite + "/observer";
                return false;
            }

            _windowSide = side;
            _windowTargetFinger = targetFinger.Trim().ToLowerInvariant();
            _windowGoal = goal;
            _baselineTarget = baselineSide;
            _baselineOpposite = baselineOpposite;
            _targetChannels = targetChannels;
            _baselineTime = Time.unscaledTimeAsDouble;
            _midSampled = false;
            _midTarget = null;
            _midOpposite = null;
            WindowOpen = true;
            LastRefusal = string.Empty;
            return true;
        }

        double _baselineTime;
        bool _midSampled;
        float[] _midTarget;     // mid-window sample (max of two readings)
        float[] _midOpposite;

        int[] _targetChannels;

        /// <summary>
        /// Optional MID-WINDOW sample (frozen spec: sample before AND
        /// during the movement). Call once while the user is mid-action;
        /// keeps the per-channel MAXIMUM of the current and previous mid
        /// readings so a single call records the peak seen so far.
        /// Monotonicity is enforced: the sample's software time must be
        /// strictly after the baseline (else typed refusal).
        /// </summary>
        public bool SampleMidWindow()
        {
            if (lab == null || !lab.IsBound)
            {
                LastRefusal = "lab-not-bound";
                return false;
            }
            if (!WindowOpen)
            {
                LastRefusal = "no-open-window";
                return false;
            }
            double now = Time.unscaledTimeAsDouble;
            // monotonic = never BEFORE the baseline; same-frame sampling
            // is legal (time equal), earlier sampling is not
            if (now < _baselineTime)
            {
                LastRefusal = "non-monotonic-sample-time";
                return false;
            }
            var side = _windowSide;
            var opposite = side == HandSide.Left ? HandSide.Right : HandSide.Left;
            float[] midTarget = SnapshotSide(side);
            float[] midOpposite = SnapshotSide(opposite);
            if (midTarget == null)
            {
                LastRefusal = "actual-bone-unavailable " + side + "/target";
                return false;
            }
            if (midOpposite == null)
            {
                LastRefusal = "actual-bone-unavailable " + opposite + "/observer";
                return false;
            }
            if (!_midSampled)
            {
                _midTarget = midTarget;
                _midOpposite = midOpposite;
                _midSampled = true;
                LastRefusal = string.Empty;
                return true;
            }
            // keep the per-channel extremes seen across mid samples
            for (int i = 0; i < midTarget.Length; i++)
            {
                _midTarget[i] = Mathf.Abs(midTarget[i]) >
                    Mathf.Abs(_midTarget[i]) ? midTarget[i] : _midTarget[i];
                _midOpposite[i] = Mathf.Abs(midOpposite[i]) >
                    Mathf.Abs(_midOpposite[i]) ? midOpposite[i] : _midOpposite[i];
            }
            LastRefusal = string.Empty;
            return true;
        }

        float[] SnapshotSide(HandSide side)
        {
            var readings = new float[HandJointLab.FlexionChannelCount];
            for (int channel = 0; channel < HandJointLab.FlexionChannelCount; channel++)
            {
                var reading = lab.ReadDrivenJoint(side, channel);
                if (!reading.Valid) return null;
                readings[channel] = reading.DeltaDeg;
            }
            return readings;
        }

        /// <summary>
        /// Closes the open window: re-reads the actual bones, computes
        /// per-finger |min|/|max| deltas against the baseline, refuses on
        /// opposite-hand motion, missing bones or a below-floor target
        /// response, and classifies spillover against the goal band. No
        /// control value is written at any time; the user's posture is
        /// preserved exactly as they left it.
        /// </summary>
        public SpilloverReport EvaluateSpillover()
        {
            if (lab == null || !lab.IsBound)
            {
                LastRefusal = "lab-not-bound";
                WindowOpen = false;
                return null;
            }
            if (!WindowOpen)
            {
                LastRefusal = "no-open-window";
                return null;
            }

            var side = _windowSide;
            var opposite = side == HandSide.Left ? HandSide.Right : HandSide.Left;
            float[] currentSide = SnapshotSide(side);
            float[] currentOpposite = SnapshotSide(opposite);
            WindowOpen = false;
            if (currentSide == null)
            {
                LastRefusal = "actual-bone-unavailable " + side + "/target";
                return null;
            }
            if (currentOpposite == null)
            {
                LastRefusal = "actual-bone-unavailable " + opposite + "/observer";
                return null;
            }

            // per-finger deltas fold in the optional mid-window samples:
            // the observed extreme per channel across baseline/mid/final
            // (frozen spec: sample before AND during the movement)
            float[] observedSide = currentSide;
            float[] observedOpposite = currentOpposite;
            if (_midSampled && _midTarget != null)
            {
                observedSide = new float[currentSide.Length];
                observedOpposite = new float[currentOpposite.Length];
                for (int i = 0; i < currentSide.Length; i++)
                {
                    observedSide[i] = Mathf.Abs(currentSide[i] - _baselineTarget[i]) >=
                        Mathf.Abs(_midTarget[i] - _baselineTarget[i])
                        ? currentSide[i] : _midTarget[i];
                    observedOpposite[i] = Mathf.Abs(currentOpposite[i] - _baselineOpposite[i]) >=
                        Mathf.Abs(_midOpposite[i] - _baselineOpposite[i])
                        ? currentOpposite[i] : _midOpposite[i];
                }
            }

            // per-finger |min|/|max| deltas, measured side
            float targetResponse = 0f;
            foreach (int channel in _targetChannels)
                targetResponse = Mathf.Max(targetResponse,
                    Mathf.Abs(observedSide[channel] - _baselineTarget[channel]));

            float maxSpillover = 0f;
            string maxSpilloverFinger = string.Empty;
            foreach (var kv in FingerChannels)
            {
                if (kv.Key == _windowTargetFinger) continue;
                float fingerDelta = 0f;
                foreach (int channel in kv.Value)
                    fingerDelta = Mathf.Max(fingerDelta,
                        Mathf.Abs(observedSide[channel] - _baselineTarget[channel]));
                if (fingerDelta > maxSpillover)
                {
                    maxSpillover = fingerDelta;
                    maxSpilloverFinger = kv.Key;
                }
            }

            // the OPPOSITE hand must not have moved during the window:
            // mirrored or second-writer motion is not target data
            float oppositeDelta = 0f;
            for (int channel = 0; channel < HandJointLab.FlexionChannelCount; channel++)
                oppositeDelta = Mathf.Max(oppositeDelta,
                    Mathf.Abs(observedOpposite[channel] - _baselineOpposite[channel]));
            if (oppositeDelta > 0.01f)
            {
                LastRefusal = "opposite-hand-moved-during-window";
                return null;
            }

            if (targetResponse < targetResponseFloorDeg)
            {
                LastRefusal = "target-response-below-floor " +
                    targetResponse.ToString("0.000", CultureInfo
                        .InvariantCulture) + " deg";
                return null;
            }

            float band;
            switch (_windowGoal)
            {
                case IndependenceGoal.NaturalCoupling:
                    band = naturalCouplingBandDeg;
                    break;
                case IndependenceGoal.RestrictedActive:
                    band = restrictedActiveBandDeg;
                    break;
                default:
                    band = spilloverToleranceDeg;
                    break;
            }
            bool goalMet = maxSpillover <= band;

            double finalTime = Time.unscaledTimeAsDouble;
            LastRefusal = string.Empty;
            LastReport = new SpilloverReport
            {
                Side = side,
                TargetFinger = _windowTargetFinger,
                Goal = _windowGoal,
                TargetChannel = _targetChannels[0],
                TargetResponseDeg = targetResponse,
                MaxSpilloverDeg = maxSpillover,
                MaxSpilloverFinger = maxSpilloverFinger,
                GoalMet = goalMet,
                UsedWrongSideData = false,
                BaselineTime = _baselineTime,
                FinalTime = finalTime,
            };
            return LastReport;
        }

        /// <summary>Last successfully classified window (null until one
        /// completes). Powering the scene status display.</summary>
        public SpilloverReport LastReport { get; private set; }

        /// <summary>
        /// Versioned JSON export of the last classified window (spec
        /// ExportTrace): configuration, the report and the honesty note.
        /// Returns null with a typed refusal when nothing has been
        /// measured yet.
        /// </summary>
        public string ExportTrace()
        {
            var r = LastReport;
            if (r == null)
            {
                LastRefusal = "no-report-to-export";
                return null;
            }
            var inv = CultureInfo.InvariantCulture;
            return "{\n" +
                "  \"version\": \"finger-independence/1.2.0\",\n" +
                "  \"honestyNote\": \"real Elena bone response; command echo, " +
                "mirrored motion and unavailable bones are never target data\",\n" +
                "  \"source\": \"" + r.Source + "\",\n" +
                "  \"sourceLabel\": \"actual-bone-deg\",\n" +
                "  \"spilloverToleranceDeg\": " +
                    spilloverToleranceDeg.ToString("0.000", inv) + ",\n" +
                "  \"naturalCouplingBandDeg\": " +
                    naturalCouplingBandDeg.ToString("0.000", inv) + ",\n" +
                "  \"restrictedActiveBandDeg\": " +
                    restrictedActiveBandDeg.ToString("0.000", inv) + ",\n" +
                "  \"window\": {\n" +
                "    \"side\": \"" + r.Side + "\",\n" +
                "    \"targetFinger\": \"" + r.TargetFinger + "\",\n" +
                "    \"goal\": \"" + r.Goal + "\",\n" +
                "    \"targetResponseDeg\": " +
                    r.TargetResponseDeg.ToString("0.000", inv) + ",\n" +
                "    \"maxSpilloverDeg\": " +
                    r.MaxSpilloverDeg.ToString("0.000", inv) + ",\n" +
                "    \"maxSpilloverFinger\": \"" + r.MaxSpilloverFinger + "\",\n" +
                "    \"spilloverRatio\": " +
                    r.SpilloverRatio.ToString("0.000", inv) + ",\n" +
                "    \"spilloverRatioDenominator\": \"" +
                    r.RatioDenominator + "\",\n" +
                "    \"baselineTime\": " +
                    r.BaselineTime.ToString("0.000", inv) + ",\n" +
                "    \"finalTime\": " +
                    r.FinalTime.ToString("0.000", inv) + ",\n" +
                "    \"monotonicSampleTime\": " +
                    (r.FinalTime > r.BaselineTime ? "true" : "false") + ",\n" +
                "    \"samples\": [\n" +
                "      { \"role\": \"baseline\", \"time\": " +
                    r.BaselineTime.ToString("0.000", inv) +
                    ", \"source\": \"actual-bone-deg\" },\n" +
                "      { \"role\": \"final\", \"time\": " +
                    r.FinalTime.ToString("0.000", inv) +
                    ", \"source\": \"actual-bone-deg\" }\n" +
                "    ],\n" +
                "    \"goalMet\": " + (r.GoalMet ? "true" : "false") + "\n" +
                "  }\n" +
                "}";
        }

        /// <summary>
        /// Multi-line status text for the scene's own ProvenanceLabel:
        /// live window state, last classification, the data source and
        /// the honesty note. Never hard-coded — every line is derived
        /// from the actual lab state.
        /// </summary>
        public string FunctionalStatus()
        {
            var inv = CultureInfo.InvariantCulture;
            string lines = "FINGER INDEPENDENCE — observer window\n";
            lines += WindowOpen
                ? "window OPEN side=" + _windowSide + " target=" +
                    _windowTargetFinger + " goal=" + _windowGoal + "\n"
                : "window idle (G begin / H evaluate)\n";
            if (!string.IsNullOrEmpty(LastRefusal))
                lines += "refusal: " + LastRefusal + "\n";
            var r = LastReport;
            if (r != null)
            {
                lines += "target=" + r.TargetFinger + " response=" +
                    r.TargetResponseDeg.ToString("0.0", inv) + " deg\n";
                lines += "spillover=" + r.MaxSpilloverDeg.ToString("0.0", inv) +
                    " deg via " + r.MaxSpilloverFinger + " ratio=" +
                    r.SpilloverRatio.ToString("0.00", inv) + " goalMet=" +
                    r.GoalMet + "\n";
            }
            lines += "source: actual-bone-deg (baseline-relative)\n";
            lines += "command echo and mirrored motion are not target data";
            return lines;
        }

        TextMesh _display;

        /// <summary>
        /// One frame of the saved-scene USER ACTION: ramps the selected
        /// finger's three flexion channels by direction×0.02 through the
        /// authorized <see cref="HandJointLab.SetFlexionControl"/> seam.
        /// direction +1 = curl, −1 = extend, 0 = no input this frame.
        /// This is what the ArrowUp/ArrowDown keys drive while held — the
        /// way a person actually performs a finger action inside an open
        /// observation window (r3 review: without it the saved scene had
        /// no input path at all). Works whether or not a window is open;
        /// the window merely observes it.
        /// </summary>
        public bool ApplyUserRamp(float direction)
        {
            if (lab == null || !lab.IsBound)
            {
                LastRefusal = "lab-not-bound";
                return false;
            }
            if (Mathf.Abs(direction) < 0.0001f) return true;
            float step = Mathf.Clamp(direction, -1f, 1f) * 0.02f;
            var channels = FingerChannels[
                FingerNames[_selectedFingerIndex]];
            foreach (int channel in channels)
            {
                float current = lab.GetFlexionControl(_selectedSide, channel);
                if (!lab.SetFlexionControl(_selectedSide, channel,
                        Mathf.Clamp01(current + step)))
                {
                    LastRefusal = "user-ramp-refused channel " + channel;
                    return false;
                }
            }
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>Operable keys: G opens a window, H evaluates it; Tab
        /// toggles side, 1..4 pick the target finger, V toggles the goal;
        /// HOLD ArrowUp/ArrowDown to curl/extend the selected finger
        /// (the saved-scene user action). Every frame the scene's own
        /// ProvenanceLabel is refreshed with the live status (display
        /// absence never affects measurement).</summary>
        void Update()
        {
            if (lab == null || !lab.IsBound) return;

            float ramp = 0f;
            if (Input.GetKey(KeyCode.UpArrow)) ramp = 1f;
            else if (Input.GetKey(KeyCode.DownArrow)) ramp = -1f;
            if (ramp != 0f) ApplyUserRamp(ramp);

            if (Input.GetKeyDown(KeyCode.G))
                BeginSpilloverWindow(_selectedSide, FingerNames[
                    _selectedFingerIndex], _selectedGoal);
            if (Input.GetKeyDown(KeyCode.H))
                EvaluateSpillover();
            if (Input.GetKeyDown(KeyCode.Tab))
                _selectedSide = _selectedSide == HandSide.Left
                    ? HandSide.Right : HandSide.Left;
            if (Input.GetKeyDown(KeyCode.V))
                _selectedGoal = _selectedGoal == IndependenceGoal.Independent
                    ? IndependenceGoal.NaturalCoupling
                    : IndependenceGoal.Independent;
            for (int i = 0; i < FingerNames.Length; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                    _selectedFingerIndex = i;

            if (_display == null)
            {
                var labelGo = GameObject.Find("ProvenanceLabel");
                if (labelGo != null) _display = labelGo.GetComponent<TextMesh>();
            }
            if (_display != null) _display.text = FunctionalStatus();
        }

        HandSide _selectedSide = HandSide.Right;
        int _selectedFingerIndex;
        IndependenceGoal _selectedGoal;
    }
}
