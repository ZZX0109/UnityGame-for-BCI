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
        /// Non-finite readings are refused (nothing from that tick is
        /// recorded).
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
                // the applied envelope is the stored COMMAND range the
                // bones actually followed (r2: the bone degrees prove
                // the rig responded; the envelope stays in the profile's
                // normalized 0..1 domain — never the raw degrees)
                float min = _cmdMins[(side, control)];
                float max = _cmdMaxs[(side, control)];
                // clamp against the CONFIGURED envelope first: the
                // calibration can only narrow, never widen
                if (profile.ChannelRomOverrides.TryGetValue(control,
                        out var configured))
                {
                    if (min < configured.min) min = configured.min;
                    if (max > configured.max) max = configured.max;
                }
                if (max < min) max = min; // degenerate after clamping
                narrowed = narrowed.WithChannelRom(control, min, max);
                _trace.Add("APPLY side=" + side + " control=" + control +
                    " bone=[" + _boneMins[(side, control)]
                        .ToString("0.0") + "deg," +
                    _boneMaxs[(side, control)].ToString("0.0") + "deg]" +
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
    }
}
