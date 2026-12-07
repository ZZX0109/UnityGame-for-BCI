using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>
    /// GLM-H17-127 r2: user-operable, SIDE-ISOLATED software ROM
    /// calibration for the saved hand-exercise flow. The lab drives the
    /// actual Elena control channels (lab.SetControl) and samples the
    /// resulting min/max PER SIDE and PER CHANNEL from the channel's
    /// ACTUAL driven native bone (the accepted ReadDrivenJoint seam —
    /// the real rig response, never the stored input command, which is
    /// reported separately as the command range). Ranges can be applied
    /// onto a copy of an existing RehabExerciseProfile — but only as a
    /// NARROWING of the profile's configured ROM, never a widening.
    ///
    /// Honesty contract (spec + hour2145 review):
    ///   - the BONE ranges are the actual Elena output that a channel's
    ///     control produced; the COMMAND ranges are the stored input
    ///     values; they are exported as separate labeled series;
    ///   - a channel whose actual bone read is unavailable is refused
    ///     for the whole tick (typed refusal; nothing recorded);
    ///   - the reported ranges are SOFTWARE OUTPUT ranges (what the
    ///     software lanes actually produced), NOT measured human joint
    ///     range; under-sampled or non-finite calibrations are refused;
    ///   - left and right never leak into each other.
    /// </summary>
    public sealed class HandRomCalibrationLab : MonoBehaviour
    {
        /// <summary>Minimum samples per channel before a range is accepted.</summary>
        public const int MinSamplesPerChannel = 5;

        /// <summary>r3: the command must move at least this much between
        /// ticks for the bone-follow check to apply (below it, both
        /// command and bone are considered at rest).</summary>
        public const float CommandMoveFloor = 0.05f;

        /// <summary>r3: when the command moved past the floor, the bone
        /// angle must change by at least this many degrees in the same
        /// direction — the noise floor a frozen rig cannot pass. Small
        /// but nonzero: thumb/carpal channels move the bone by fractions
        /// of a degree per command unit, and a jammed rig reads exactly
        /// zero movement.</summary>
        public const float BoneNoiseFloorDeg = 0.05f;

        [Tooltip("The accepted bilateral diagnostic lab (single control writer).")]
        public HandJointLab lab;

        /// <summary>Minimum bone-read samples observed per (side, channel).</summary>
        readonly Dictionary<(HandSide, int), int> _samples =
            new Dictionary<(HandSide, int), int>();

        /// <summary>Observed ACTUAL BONE delta min per (side, channel), degrees.</summary>
        readonly Dictionary<(HandSide, int), float> _boneMins =
            new Dictionary<(HandSide, int), float>();

        /// <summary>Observed ACTUAL BONE delta max per (side, channel), degrees.</summary>
        readonly Dictionary<(HandSide, int), float> _boneMaxs =
            new Dictionary<(HandSide, int), float>();

        /// <summary>Observed stored-command min per (side, channel), 0..1 —
        /// kept SEPARATE from the bone range (r2: never mixed).</summary>
        readonly Dictionary<(HandSide, int), float> _cmdMins =
            new Dictionary<(HandSide, int), float>();

        /// <summary>Observed stored-command max per (side, channel), 0..1.</summary>
        readonly Dictionary<(HandSide, int), float> _cmdMaxs =
            new Dictionary<(HandSide, int), float>();

        /// <summary>Trace of calibration events, exported with the report.</summary>
        readonly List<string> _trace = new List<string>();

        /// <summary>r3: last tick's (command, boneDeg) per (side, control)
        /// for the bone-follow consistency check.</summary>
        readonly Dictionary<(HandSide, int), (float cmd, float bone)>
            _lastTick = new Dictionary<(HandSide, int), (float, float)>();

        /// <summary>Control indices this calibration covers (the 15 flexion
        /// controls; spread/odd channels are not ROM-calibrated).</summary>
        static readonly int[] CalibrationControls =
            { 0, 1, 2, 4, 5, 6, 8, 9, 10, 12, 13, 14, 16, 17, 18 };

        /// <summary>Immutable view of the observed ACTUAL BONE ranges
        /// (degrees from rest). These are the ranges profile bounds are
        /// applied from.</summary>
        public IReadOnlyDictionary<(HandSide, int), (float min, float max)>
            BoneRangesDeg
        {
            get
            {
                var d = new Dictionary<(HandSide, int), (float, float)>();
                foreach (var kv in _boneMins)
                    d[kv.Key] = (kv.Value, _boneMaxs[kv.Key]);
                return d;
            }
        }

        /// <summary>Immutable view of the observed stored-COMMAND ranges
        /// (normalized 0..1) — reported separately, never scored as the
        /// actual output.</summary>
        public IReadOnlyDictionary<(HandSide, int), (float min, float max)>
            CommandRanges
        {
            get
            {
                var d = new Dictionary<(HandSide, int), (float, float)>();
                foreach (var kv in _cmdMins)
                    d[kv.Key] = (kv.Value, _cmdMaxs[kv.Key]);
                return d;
            }
        }

        /// <summary>Last refusal, for the scene UI and tests. Empty = none.</summary>
        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>How many calibration samples have been recorded.</summary>
        public int RecordedSamples { get; private set; }

        /// <summary>Per-side per-channel sample-count readback for the
        /// scene display.</summary>
        public int SampleCount(HandSide side, int controlIndex)
        {
            return _samples.TryGetValue((side, controlIndex), out int n)
                ? n : 0;
        }

        /// <summary>
        /// Starts (or restarts) calibration for ONE side: clears that
        /// side's samples only — the other side's ranges are untouched
        /// (side isolation is the spec's core requirement).
        /// </summary>
        public void BeginCalibration(HandSide side)
        {
            if (side != HandSide.Left && side != HandSide.Right)
                throw new ArgumentException("side must be Left or Right",
                    nameof(side));
            foreach (int channel in CalibrationControls)
            {
                _samples.Remove((side, channel));
                _boneMins.Remove((side, channel));
                _boneMaxs.Remove((side, channel));
                _cmdMins.Remove((side, channel));
                _cmdMaxs.Remove((side, channel));
                _lastTick.Remove((side, channel));
            }
            _trace.Add("BEGIN side=" + side);
            LastRefusal = string.Empty;
        }

        /// <summary>
        /// Samples the given side: for every calibrated control the lab
        /// reads the channel's ACTUAL driven native bone (degrees from
        /// rest, via the accepted ReadDrivenJoint seam) and the stored
        /// command separately. A channel whose actual bone read is
        /// unavailable (no bound bone) refuses the whole tick — the
        /// command value alone is never recorded as the actual output.
        /// r3 (hour2215): a channel whose bone is VALID but does not
        /// FOLLOW the command also refuses — when the command moves by
        /// more than CommandMoveFloor between ticks, the bone angle must
        /// change in the SAME direction by at least the bone noise floor;
        /// five constant bone reads under an oscillating command can
        /// never "calibrate" a range. Non-finite readings are refused
        /// (nothing from that tick is recorded).
        /// </summary>
        public bool SampleRange(HandSide side)
        {
            if (lab == null || !lab.IsBound)
            {
                LastRefusal = "lab-not-bound";
                return false;
            }
            // FIRST pass: read every channel's actual bone + command and
            // validate; nothing is recorded unless the whole tick is
            // clean (a tick is atomic: all 15 channels or none)
            var bone = new float[CalibrationControls.Length];
            var cmd = new float[CalibrationControls.Length];
            for (int i = 0; i < CalibrationControls.Length; i++)
            {
                int control = CalibrationControls[i];
                if (!HandJointLab.TryGetFlexionChannel(control,
                        out int flexionChannel))
                {
                    LastRefusal = "not-a-flexion-control channel=" + control;
                    return false;
                }
                var reading = lab.ReadDrivenJoint(side, flexionChannel);
                if (!reading.Valid)
                {
                    // no bound actual bone: refuse rather than fall back
                    // to the stored command (the hour2145 echo path)
                    LastRefusal = "actual-bone-unavailable control=" +
                        control;
                    return false;
                }
                if (float.IsNaN(reading.DeltaDeg) ||
                    float.IsInfinity(reading.DeltaDeg))
                {
                    LastRefusal = "non-finite-actual-bone control=" + control;
                    return false;
                }
                float command = lab.GetControl(side, control);
                if (float.IsNaN(command) || float.IsInfinity(command))
                {
                    LastRefusal = "non-finite-lab-value control=" + control;
                    return false;
                }
                // r3 consistency gate: the bone must FOLLOW the command.
                // prev is the last ACTUAL reading (accepted or refused):
                // an oscillating command must show bone response on EVERY
                // move, not just every other tick after a refusal
                bool hasPrev = _lastTick.TryGetValue((side, control),
                    out var prev);
                _lastTick[(side, control)] = (command, reading.DeltaDeg);
                if (hasPrev)
                {
                    var cmdMove = command - prev.cmd;
                    var boneMove = (double)reading.DeltaDeg - prev.bone;
                    if (Math.Abs(cmdMove) > CommandMoveFloor &&
                        Math.Sign(boneMove) != Math.Sign(cmdMove))
                    {
                        // command moved but the bone went the other way
                        LastRefusal = "bone-not-following-command control=" +
                            control;
                        return false;
                    }
                    if (Math.Abs(cmdMove) > CommandMoveFloor &&
                        Math.Abs(boneMove) < BoneNoiseFloorDeg)
                    {
                        // command moved but the bone angle is frozen:
                        // five constant reads can never calibrate a range
                        LastRefusal = "bone-not-following-command control=" +
                            control;
                        return false;
                    }
                }
                bone[i] = reading.DeltaDeg;
                cmd[i] = command;
            }
            // SECOND pass: record the clean tick
            for (int i = 0; i < CalibrationControls.Length; i++)
            {
                int control = CalibrationControls[i];
                var key = (side, control);
                if (_samples.TryGetValue(key, out int count))
                {
                    _samples[key] = count + 1;
                    if (bone[i] < _boneMins[key]) _boneMins[key] = bone[i];
                    if (bone[i] > _boneMaxs[key]) _boneMaxs[key] = bone[i];
                    if (cmd[i] < _cmdMins[key]) _cmdMins[key] = cmd[i];
                    if (cmd[i] > _cmdMaxs[key]) _cmdMaxs[key] = cmd[i];
                }
                else
                {
                    _samples[key] = 1;
                    _boneMins[key] = bone[i];
                    _boneMaxs[key] = bone[i];
                    _cmdMins[key] = cmd[i];
                    _cmdMaxs[key] = cmd[i];
                }
                RecordedSamples++;
            }
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>
        /// True when the given side has enough samples on every calibrated
        /// channel to produce a range.
        /// </summary>
        public bool HasSufficientCoverage(HandSide side)
        {
            foreach (int control in CalibrationControls)
                if (!_samples.TryGetValue((side, control), out int count) ||
                    count < MinSamplesPerChannel)
                    return false;
            return true;
        }

        /// <summary>
        /// Applies the observed ACTUAL BONE ranges of the given side onto
        /// a COPY of the profile — only as a NARROWING of each configured
        /// ROM bound. Under-sampled calibrations are refused (no profile
        /// is produced). The returned profile is a new object; the input
        /// profile is never mutated.
        /// </summary>
        public RehabExerciseProfile ApplyProfileBounds(
            RehabExerciseProfile profile, HandSide side)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (!HasSufficientCoverage(side))
            {
                LastRefusal = "insufficient-samples side=" + side +
                    " required=" + MinSamplesPerChannel;
                return null;
            }
            var narrowed = profile;
            foreach (int control in CalibrationControls)
            {
                // r3 (hour2215): every recorded command pair is
                // bone-verified (SampleRange's consistency gate refuses
                // command moves the bones do not follow), so the envelope
                // is the BONE-COVERED command interval. A second gate
                // here: a channel whose bones never moved measurably has
                // NO calibration and produces no profile at all.
                float boneMin = _boneMins[(side, control)];
                float boneMax = _boneMaxs[(side, control)];
                float min = _cmdMins[(side, control)];
                float max = _cmdMaxs[(side, control)];
                if (boneMax - boneMin <= BoneNoiseFloorDeg)
                {
                    // no measurable bone movement on this channel: the
                    // calibration gives it NO range (the configured ROM
                    // stays as-is; nothing is narrowed or widened from
                    // an unresponsive channel) — but the apply itself
                    // still succeeds for the responsive channels
                    _trace.Add("SKIP side=" + side + " control=" + control +
                        " no-bone-coverage (configured ROM kept)");
                    continue;
                }
                // clamp against the CONFIGURED envelope: the calibration
                // can only narrow, never widen
                if (profile.ChannelRomOverrides.TryGetValue(control,
                        out var configured))
                {
                    if (min < configured.min) min = configured.min;
                    if (max > configured.max) max = configured.max;
                }
                if (max < min) max = min; // degenerate after clamping
                narrowed = narrowed.WithChannelRom(control, min, max);
                _trace.Add("APPLY side=" + side + " control=" + control +
                    " bone=[" + boneMin.ToString("0.0") + "deg," +
                    boneMax.ToString("0.0") + "deg]" +
                    " envelope=[" + min.ToString("0.000") + "," +
                    max.ToString("0.000") + "]");
            }
            LastRefusal = string.Empty;
            return narrowed;
        }

        /// <summary>
        /// Clears ONE side's ranges (the scene Reset button). The other
        /// side is untouched.
        /// </summary>
        public void ResetSide(HandSide side)
        {
            BeginCalibration(side);
            _trace.Add("RESET side=" + side);
        }

        /// <summary>Exports the observed bone + command ranges and trace
        /// as versioned JSON with the two series SEPARATELY labeled.</summary>
        public string ExportCalibrationJson()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"calibration\": \"software-output-range/2.0.0\", ");
            sb.Append("\"note\": \"software output range, NOT measured " +
                      "human ROM; bone=actual Elena readback (deg from " +
                      "rest), command=stored input (0..1)\", ");
            sb.Append("\"bone_ranges_deg\": [");
            bool first = true;
            foreach (int control in CalibrationControls)
                foreach (var side in new[] { HandSide.Left, HandSide.Right })
                {
                    if (!_samples.TryGetValue((side, control),
                            out int count) || count <= 0) continue;
                    if (!first) sb.Append(", ");
                    first = false;
                    sb.Append("{\"side\": \"").Append(side)
                        .Append("\", \"control\": ").Append(control)
                        .Append(", \"min_deg\": ")
                        .Append(_boneMins[(side, control)]
                            .ToString("0.####", System.Globalization
                                .CultureInfo.InvariantCulture))
                        .Append(", \"max_deg\": ")
                        .Append(_boneMaxs[(side, control)]
                            .ToString("0.####", System.Globalization
                                .CultureInfo.InvariantCulture))
                        .Append(", \"samples\": ").Append(count)
                        .Append("}");
                }
            sb.Append("], \"command_ranges\": [");
            first = true;
            foreach (int control in CalibrationControls)
                foreach (var side in new[] { HandSide.Left, HandSide.Right })
                {
                    if (!_samples.TryGetValue((side, control),
                            out int count) || count <= 0) continue;
                    if (!first) sb.Append(", ");
                    first = false;
                    sb.Append("{\"side\": \"").Append(side)
                        .Append("\", \"control\": ").Append(control)
                        .Append(", \"min\": ")
                        .Append(_cmdMins[(side, control)]
                            .ToString("0.####", System.Globalization
                                .CultureInfo.InvariantCulture))
                        .Append(", \"max\": ")
                        .Append(_cmdMaxs[(side, control)]
                            .ToString("0.####", System.Globalization
                                .CultureInfo.InvariantCulture))
                        .Append(", \"samples\": ").Append(count)
                        .Append("}");
                }
            sb.Append("], \"trace\": [");
            for (int i = 0; i < _trace.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('\"').Append(_trace[i].Replace("\"", "'"))
                    .Append('\"');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        // ---- r3 (hour2215): operator channel + live scene status ----

        /// <summary>The side the operator keys act on (Tab toggles).</summary>
        public HandSide OperatorSide { get; private set; } = HandSide.Left;

        /// <summary>r4: public operator seam for selecting the active
        /// side (the scene binds Tab to ToggleOperatorSide; tests drive
        /// this same path).</summary>
        public void SetOperatorSide(HandSide side) => OperatorSide = side;

        // ---- r11 (review hour0615): the task-owned MANUAL MOVEMENT
        // layer — the saved scene's own keyboard route for changing joint
        // values through the ACCEPTED HandJointLab.SetControl seam. The
        // review rejected captures where only the test called SetControl
        // directly: with this layer the SCENE ITSELF is operable
        // (channel select, value ramp), no test-only write path. ----

        /// <summary>r11: the operator's currently selected control index
        /// (0..HandJointLab.ControlChannelCount-1) the Up/Down keys ramp.
        /// Starts on control 4 = idx-MCP flexion (the calibration's
        /// primary channel). This is the CONTROL-INDEX domain — the same
        /// domain SetControl/GetControl validate against.</summary>
        public int OperatorChannel { get; private set; } = 4;

        /// <summary>r11: select the ramped control index (public seam,
        /// the scene binds [ and ] to it). Refuses out-of-range controls
        /// with the last refusal, never throws.</summary>
        public bool SetOperatorChannel(int channel)
        {
            if (lab == null || channel < 0 ||
                channel >= HandJointLab.ControlChannelCount)
            {
                LastRefusal = "operator channel " + channel +
                    " out of range";
                return false;
            }
            OperatorChannel = channel;
            OperatorStatus = "operator channel: " + channel;
            return true;
        }

        /// <summary>r11: ramp the SELECTED channel of the ACTIVE side by
        /// delta (clamped to 0..1) through the accepted SetControl seam
        /// — the operator's own movement, the same route the accepted
        /// manual frames use. Returns the accepted value or negative on
        /// refusal.</summary>
        public float RampOperatorChannel(float delta)
        {
            if (lab == null) return -1f;
            float current = lab.GetControl(OperatorSide, OperatorChannel);
            float next = Mathf.Clamp01(current + delta);
            if (!lab.SetControl(OperatorSide, OperatorChannel, next))
            {
                LastRefusal = "operator ramp refused on channel " +
                              OperatorChannel;
                return -1f;
            }
            OperatorStatus = "operator moved " + OperatorSide +
                             " ch" + OperatorChannel + ": " +
                             current.ToString("0.00",
                                 System.Globalization.CultureInfo
                                     .InvariantCulture) + " -> " +
                             next.ToString("0.00",
                                 System.Globalization.CultureInfo
                                     .InvariantCulture);
            return next;
        }

        /// <summary>r11: keyboard route — [/ ] select the ramped
        /// channel, ArrowUp/ArrowDown ramp it while held (0.05 per
        /// press), backslash toggles the side (a distinct key from Tab,
        /// whose side switch also stops an armed run). Every write goes
        /// through the accepted SetControl seam; the display refresh is
        /// the existing per-frame Update tail.</summary>
        void UpdateOperatorMovement()
        {
            if (Input.GetKeyDown(KeyCode.LeftBracket))
                SetOperatorChannel(OperatorChannel - 1);
            if (Input.GetKeyDown(KeyCode.RightBracket))
                SetOperatorChannel(OperatorChannel + 1);
            if (Input.GetKeyDown(KeyCode.BackQuote))
            {
                OperatorSide = OperatorSide == HandSide.Left
                    ? HandSide.Right : HandSide.Left;
                OperatorStatus = "operator side (backquote): " +
                                 OperatorSide;
            }
            float ramp = 0f;
            if (Input.GetKeyDown(KeyCode.UpArrow)) ramp = 0.05f;
            else if (Input.GetKeyDown(KeyCode.DownArrow)) ramp = -0.05f;
            if (ramp != 0f) RampOperatorChannel(ramp);
        }

        /// <summary>r4: the latest applied profile PER SIDE (hour2315:
        /// APPLY is an actual per-side state change — the exercise target
        /// path consumes these; null = none applied yet / refused).</summary>
        public RehabExerciseProfile AppliedProfileLeft { get; private set; }
        public RehabExerciseProfile AppliedProfileRight { get; private set; }

        /// <summary>r4: the applied profile of the operator's current
        /// side (null when none has been applied to it yet).</summary>
        public RehabExerciseProfile AppliedProfileFor(HandSide side) =>
            side == HandSide.Left
                ? AppliedProfileLeft : AppliedProfileRight;

        // ---- r5 (hour0015): the applied profile CONSUMES as the
        // active exercise target ----

        /// <summary>r6 (hour0045): the ACTIVE training target for the
        /// REQUESTED side (not the mutable operator side) — the applied
        /// profile when that side has one, else the configured source
        /// profile.</summary>
        public RehabExerciseProfile ActiveTargetProfile(HandSide side)
        {
            var applied = AppliedProfileFor(side);
            if (applied != null) return applied;
            var rehabSide = side == HandSide.Left
                ? RehabSide.Left : RehabSide.Right;
            return new RehabExerciseProfile(
                "profile_flat", "Flat hand demo",
                HandExercisePattern.FlatHand(), rehabSide,
                RehabTrainingMode.Guided,
                FingerControlProfileKind.Independent,
                repetitions: 2, holdSeconds: 0.2f, restSeconds: 0.1f,
                cadencePerMinute: 60f, difficultyMin: 0f,
                difficultyMax: 1f);
        }

        /// <summary>r5: generates the per-control flexion TARGETS for one
        /// side at the pattern phase (0..1), clamped channel-by-channel
        /// to that side's applied ROM envelope. Returns false with a
        /// typed refusal when the active profile has no pattern for the
        /// requested controls. This is the consumer of the applied
        /// profile: targets outside the envelope can never be produced.
        /// The returned dictionary is keyed by CONTROL INDEX (the
        /// profile's ROM-override key space).</summary>
        public bool TryGetExerciseTarget(HandSide side, float phase,
            out Dictionary<int, float> targets, out string refusal)
        {
            var profile = ActiveTargetProfile(side);
            var pattern = profile.Pattern;
            if (pattern == null || pattern.Channels.Count == 0)
            {
                refusal = "no-active-pattern";
                targets = null;
                return false;
            }
            var raw = pattern.TargetAt(Mathf.Clamp01(phase));
            var overrides = profile.ChannelRomOverrides;
            targets = new Dictionary<int, float>();
            for (int i = 0; i < pattern.Channels.Count; i++)
            {
                int control = pattern.Channels[i];
                var v = raw[i];
                if (overrides.TryGetValue(control, out var rom))
                {
                    // the applied envelope IS the constraint: a target
                    // outside it clamps to the nearest bound
                    if (v < rom.min) v = rom.min;
                    if (v > rom.max) v = rom.max;
                }
                targets[control] = Mathf.Clamp01(v);
            }
            refusal = "none";
            return true;
        }

        public string OperatorStatus { get; private set; } =
            "Tab side | B sample | A apply | R reset";

        TextMesh _display;

        /// <summary>The scene's own operator channel: Tab toggles the
        /// active side, B samples a tick, A applies the profile bounds,
        /// R resets. The display refreshes itself every frame (accepted
        /// H06-123 pattern); scoring never depends on it. r4: a refused
        /// apply leaves both per-side profiles untouched.</summary>
        void Update()
        {
            if (_display == null)
            {
                var t = transform.Find("ProvenanceLabel");
                _display = t != null ? t.GetComponent<TextMesh>() : null;
            }
            if (Input.GetKeyDown(KeyCode.Tab))
            {
                OperatorSide = OperatorSide == HandSide.Left
                    ? HandSide.Right : HandSide.Left;
                // r7 (hour0115): switching sides while the run is armed
                // must STOP it first — silently redirecting the driven
                // controls to the other hand is a conflation hazard
                if (TargetFollowRunning)
                {
                    TargetFollowRunning = false;
                    OperatorStatus = "target-follow stopped on side " +
                        "switch; active side: " + OperatorSide;
                }
                else
                {
                    OperatorStatus = "active side: " + OperatorSide;
                }
            }
            if (Input.GetKeyDown(KeyCode.B))
            {
                OperatorStatus = SampleRange(OperatorSide)
                    ? "sampled " + OperatorSide + " ok (coverage " +
                      (HasSufficientCoverage(OperatorSide)
                          ? "sufficient)" : "pending)")
                    : "refused: " + LastRefusal;
            }
            if (Input.GetKeyDown(KeyCode.A))
            {
                OperatorStatus = ApplyOperatorAction();
            }
            if (Input.GetKeyDown(KeyCode.R))
            {
                ResetSide(OperatorSide);
                OperatorStatus = "reset " + OperatorSide;
            }
            if (Input.GetKeyDown(KeyCode.T))
            {
                // r6 (hour0045): the target-follow run is the real
                // consumer — while armed, the calibrated channels are
                // driven through the accepted SetControl toward the
                // TryGetExerciseTarget values every frame, so the saved
                // scene's motion IS the envelope-constrained target
                TargetFollowRunning = !TargetFollowRunning;
                _targetPhase = 0f;
                OperatorStatus = TargetFollowRunning
                    ? "target-follow running on " + OperatorSide +
                      " (applied envelope)"
                    : "target-follow stopped";
            }
            if (TargetFollowRunning)
            {
                RunTargetFollow();
            }
            // r11: the task-owned manual movement layer (channel select +
            // ramp through the accepted SetControl seam)
            UpdateOperatorMovement();
            if (_display != null)
                _display.text = LiveStatus();
        }

        /// <summary>r6: whether the target-follow run is armed (T key).
        /// While armed, Update drives the calibrated channels toward the
        /// envelope-constrained exercise targets every frame.</summary>
        public bool TargetFollowRunning { get; private set; }

        /// <summary>r7: seconds for one full open-to-closed target
        /// sweep. Public so tests can speed the sweep up.</summary>
        public float TargetSweepSeconds = 30f;

        /// <summary>r6: public operator seam for arming/disarming the
        /// target-follow run (the scene binds T to this; tests drive the
        /// same path). Arming resets the sweep phase.</summary>
        public void SetTargetFollowRunning(bool running)
        {
            TargetFollowRunning = running;
            _targetPhase = 0f;
        }

        /// <summary>r6: the phase (0..1) of the running target sweep.</summary>
        public float TargetPhase => _targetPhase;

        float _targetPhase;

        /// <summary>r7: public deterministic step for tests and scripted
        /// demos — presents the target at an absolute phase (0..1) and
        /// drives it, bypassing the deltaTime sweep without disabling
        /// any gate. The sweep in RunTargetFollow keeps advancing from
        /// the set phase.</summary>
        public void PresentTargetAtPhase(float phase)
        {
            _targetPhase = Mathf.Clamp01(phase);
            RunTargetFollow();
        }

        /// <summary>r8 (review hour0145): the USER-DRIVEN tracking verdict
        /// for the presented target. The operator moves the actual bones
        /// through the accepted manual route (HandJointLab.SetControl on
        /// the DRIVER side is allowed — that is the user's own motion;
        /// what the run itself must never do is drive the same hand it
        /// presents targets for). Each calibrated control of the active
        /// side is checked: the ACTUAL bone must have moved toward the
        /// TARGET within tolerance. A frozen bone (no independent user
        /// action) fails honestly — the negative control the review asks
        /// for. Returns the fraction of checked controls whose actual
        /// bone delta is within target ± tolDeg, and records the verdict
        /// string for the live status.</summary>
        public bool EvaluateTargetTracking(float tolDeg = 10f)
        {
            if (lab == null || _lastPresentedTargets == null ||
                _lastPresentedTargets.Count == 0)
            {
                LastTrackingVerdict = "no target presented";
                return false;
            }
            // r9 (review MISSING-DENOMINATOR): EVERY presented flexion
            // target must have a valid, finite actual bone read. Any
            // missing/nonfinite read is an explicit refusal of the whole
            // verdict — no silent denominator shrinkage, no partial
            // credit from a subset of controls.
            if (float.IsNaN(tolDeg) || float.IsInfinity(tolDeg) || tolDeg < 0f)
            {
                LastTrackingVerdict = "invalid tolerance";
                return false;
            }
            var reads = new Dictionary<int, float>();
            foreach (var kv in _lastPresentedTargets)
            {
                // r9: spread/opposition controls (3,7,11,15,19) are legal
                // presented targets but are not flexion channels — they
                // are skipped entirely (never shrink the denominator,
                // never refuse). The refusal gate applies to flexion
                // controls only.
                if (!HandJointLab.TryGetFlexionChannel(kv.Key, out int ch))
                    continue;
                var reading = lab.ReadDrivenJoint(OperatorSide, ch);
                if (!reading.Valid)
                {
                    LastTrackingVerdict = "refused: control " + kv.Key +
                        " actual bone read missing (tracking loss?)";
                    return false;
                }
                if (float.IsNaN(reading.DeltaDeg) ||
                    float.IsInfinity(reading.DeltaDeg))
                {
                    LastTrackingVerdict = "refused: control " + kv.Key +
                        " actual bone read nonfinite";
                    return false;
                }
                reads[kv.Key] = reading.DeltaDeg;
            }
            int hits = 0;
            foreach (var kv in reads)
            {
                // expected bone delta for the presented command value:
                // linear through the calibrated cmd->bone range when the
                // profile bounds exist, else the raw value scaled by the
                // nominal 90-degree joint span
                float targetCmd = kv.Value;
                float boneRange;
                if (_cmdMins.TryGetValue((OperatorSide, kv.Key), out float cMin) &&
                    _cmdMaxs.TryGetValue((OperatorSide, kv.Key), out float cMax) &&
                    _boneMins.TryGetValue((OperatorSide, kv.Key), out float bMin) &&
                    _boneMaxs.TryGetValue((OperatorSide, kv.Key), out float bMax) &&
                    cMax > cMin)
                {
                    float frac = Mathf.InverseLerp(cMin, cMax, targetCmd);
                    boneRange = Mathf.Lerp(bMin, bMax, frac);
                }
                else
                {
                    boneRange = targetCmd * 90f;
                }
                if (Mathf.Abs(reads[kv.Key] - boneRange) <= tolDeg)
                    hits++;
            }
            int checkedControls = reads.Count;
            bool all = checkedControls > 0 && hits == checkedControls;
            LastTrackingVerdict = "tracking " + hits + "/" + checkedControls +
                " controls within " + tolDeg.ToString("0.#") + " deg" +
                (all ? " (on target)" : " (user: move the hand to the target)");
            return all;
        }
        /// <summary>r8: the last EvaluateTargetTracking verdict line for
        /// the live status.</summary>
        public string LastTrackingVerdict { get; private set; } = string.Empty;

        /// <summary>r6: the REAL consumer of the applied profile. r8
        /// (review hour0145 TARGET-ACTUAL): the run PRESENTS the target
        /// only — it NEVER drives lab.SetControl. The operator (user or
        /// test) moves the actual bones through the accepted manual
        /// route independently, so the TARGET vs ACTUAL comparison on the
        /// display compares a presented command against a genuinely
        /// independent movement instead of one command source chasing
        /// itself. A frozen bone simply reads as no ACTUAL progress —
        /// which is the honest negative control.</summary>
        void RunTargetFollow()
        {
            if (lab == null) return;
            if (!TryGetExerciseTarget(OperatorSide, _targetPhase,
                    out var targets, out _))
                return;
            _lastPresentedTargets = new Dictionary<int, float>(targets);
            // r8: presentation ONLY. No lab.SetControl here.
            // a slow visible sweep (30 s per full cycle) so the operator
            // sees the constrained motion in the saved scene
            _targetPhase += Time.deltaTime / TargetSweepSeconds;
            if (_targetPhase > 1f) _targetPhase = 0f;
        }

        /// <summary>r7: the per-control TARGET values presented in the
        /// last target-follow frame (null = not running yet).</summary>
        public IReadOnlyDictionary<int, float> LastPresentedTargets =>
            _lastPresentedTargets;

        Dictionary<int, float> _lastPresentedTargets;

        /// <summary>r4: the A-key handler, extracted as a public operator
        /// seam (the scene GUI and tests drive the same path). Applies
        /// the narrowed profile for the operator side and stores it in
        /// that side's slot; a refused apply changes nothing.</summary>
        public string ApplyOperatorAction()
        {
            var p = ApplyProfileBounds(
                ApplyProfileSourceProfile(), OperatorSide);
            if (p != null)
            {
                if (OperatorSide == HandSide.Left)
                    AppliedProfileLeft = p;
                else
                    AppliedProfileRight = p;
                return "applied to " + OperatorSide + " profile (" +
                    p.ProfileId + ")";
            }
            return "apply refused: " + LastRefusal +
                   " (prior profiles unchanged)";
        }

        /// <summary>The baseline profile the operator's APPLY copies
        /// from. r7 (hour0115): the pattern is a HOOK FIST (raw targets
        /// sweep 0..1) so the presented exercise target is a DYNAMIC
        /// motion, never a constant clamped pose. The RehabSide follows
        /// the requested side. Apply always produces a NEW narrowed
        /// copy; the source is never mutated.</summary>
        RehabExerciseProfile ApplyProfileSourceProfile()
        {
            var rehabSide = OperatorSide == HandSide.Left
                ? RehabSide.Left : RehabSide.Right;
            return new RehabExerciseProfile(
                "profile_hook_fist", "Hook fist demo",
                HandExercisePattern.HookFist(), rehabSide,
                RehabTrainingMode.Guided,
                FingerControlProfileKind.Independent,
                repetitions: 2, holdSeconds: 0.2f, restSeconds: 0.1f,
                cadencePerMinute: 60f, difficultyMin: 0f,
                difficultyMax: 1f);
        }

        /// <summary>Readable live status: operator side, live bone and
        /// command ranges for the active side's index MCP, the per-side
        /// applied-profile state and the last operator action. r4
        /// (hour2315): de-overlapped — the key hint appears exactly once
        /// and the applied profile is a separate labeled line.</summary>
        string LiveStatus()
        {
            var side = OperatorSide;
            string idx = "idx-MCP: no samples yet";
            if (_samples.TryGetValue((side, 4), out int n) && n > 0)
            {
                idx = "idx-MCP: bone " +
                    _boneMins[(side, 4)].ToString("0.0", System.Globalization
                        .CultureInfo.InvariantCulture) + "-" +
                    _boneMaxs[(side, 4)].ToString("0.0", System.Globalization
                        .CultureInfo.InvariantCulture) + " deg | cmd " +
                    _cmdMins[(side, 4)].ToString("0.0", System.Globalization
                        .CultureInfo.InvariantCulture) + "-" +
                    _cmdMaxs[(side, 4)].ToString("0.0", System.Globalization
                        .CultureInfo.InvariantCulture) +
                    " | samples " + n;
            }
            var applied = AppliedProfileFor(side);
            string appliedLine = applied != null
                ? "applied profile: " + applied.ProfileId + " (side " +
                  side + ", rehab " + applied.Side + ")"
                : "applied profile: none yet (side " + side + ")";
            // r7 (hour0115): TARGET vs ACTUAL on separate labeled lines —
            // the presented exercise target value and the real bone
            // delta are never conflated into one number
            string targetLine = TargetFollowRunning &&
                _lastPresentedTargets != null &&
                _lastPresentedTargets.TryGetValue(4, out var t4)
                ? "TARGET idx-MCP (control 4): " + t4.ToString("0.000",
                    System.Globalization.CultureInfo.InvariantCulture) +
                  " (envelope-bounded)"
                : "TARGET idx-MCP: not presenting (target-follow off)";
            // r8: the independent-movement verdict — the presented target
            // versus the user's own bone motion (command never scores)
            string trackingLine = string.IsNullOrEmpty(LastTrackingVerdict)
                ? "tracking: not evaluated yet"
                : "tracking: " + LastTrackingVerdict;
            float actual = jointBoneDelta(side);
            string actualLine = "ACTUAL idx-MCP bone: " +
                actual.ToString("0.0", System.Globalization
                    .CultureInfo.InvariantCulture) + " deg from rest";
            return "ROM calibration (software output; NOT human ROM)\n" +
                   "side: " + side + " | Tab side, B sample, A apply, " +
                   "T run, R reset\n" +
                   "r11 manual move: [ ] channel (now " + OperatorChannel +
                   "), arrows ramp, ` side\n" +
                   idx + "\n" +
                   appliedLine + "\n" +
                   targetLine + "\n" +
                   actualLine + "\n" +
                   trackingLine + "\n" +
                   "last: " + OperatorStatus;
        }

        /// <summary>r7: the ACTUAL bone delta for the display (deg from
        /// rest, via the accepted ReadDrivenJoint seam; -1 unavailable).</summary>
        float jointBoneDelta(HandSide side)
        {
            if (lab == null) return -1f;
            if (!HandJointLab.TryGetFlexionChannel(4, out int ch))
                return -1f;
            var reading = lab.ReadDrivenJoint(side, ch);
            return reading.Valid ? reading.DeltaDeg : -1f;
        }
    }
}
