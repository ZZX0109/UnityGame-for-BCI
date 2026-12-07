using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>
    /// GLM-H17-127: user-operable, SIDE-ISOLATED software ROM calibration
    /// for the saved hand-exercise flow. The lab drives the actual Elena
    /// control channels (lab.SetControl), samples the resulting min/max
    /// PER SIDE and PER CHANNEL from the lab's own readback, and can apply
    /// those ranges onto a copy of an existing RehabExerciseProfile —
    /// but only as a NARROWING of the profile's configured ROM, never a
    /// widening.
    ///
    /// Honesty contract (spec): the reported ranges are SOFTWARE OUTPUT
    /// ranges (what the software lanes actually produced), NOT measured
    /// human joint range; under-sampled or non-finite calibrations are
    /// refused; left and right never leak into each other.
    /// </summary>
    public sealed class HandRomCalibrationLab : MonoBehaviour
    {
        /// <summary>Minimum samples per channel before a range is accepted.</summary>
        public const int MinSamplesPerChannel = 5;

        [Tooltip("The accepted bilateral diagnostic lab (single control writer).")]
        public HandJointLab lab;

        /// <summary>Minimum samples observed per (side, channel).</summary>
        readonly Dictionary<(HandSide, int), int> _samples =
            new Dictionary<(HandSide, int), int>();

        /// <summary>Observed min per (side, channel).</summary>
        readonly Dictionary<(HandSide, int), float> _mins =
            new Dictionary<(HandSide, int), float>();

        /// <summary>Observed max per (side, channel).</summary>
        readonly Dictionary<(HandSide, int), float> _maxs =
            new Dictionary<(HandSide, int), float>();

        /// <summary>Trace of calibration events, exported with the report.</summary>
        readonly List<string> _trace = new List<string>();

        /// <summary>Channels this calibration covers (the 15 flexion
        /// channels; spread/odd channels are not ROM-calibrated).</summary>
        static readonly int[] CalibrationChannels =
            { 0, 1, 2, 4, 5, 6, 8, 9, 10, 12, 13, 14, 16, 17, 18 };

        /// <summary>Immutable view of the observed ranges.</summary>
        public IReadOnlyDictionary<(HandSide, int), (float min, float max)> Ranges
        {
            get
            {
                var d = new Dictionary<(HandSide, int), (float, float)>();
                foreach (var kv in _mins)
                    d[kv.Key] = (kv.Value, _maxs[kv.Key]);
                return d;
            }
        }

        /// <summary>Last refusal, for the scene UI and tests. Empty = none.</summary>
        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>How many calibration events have been recorded.</summary>
        public int RecordedSamples { get; private set; }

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
            foreach (int channel in CalibrationChannels)
                _samples.Remove((side, channel));
            _trace.Add("BEGIN side=" + side);
            LastRefusal = string.Empty;
        }

        /// <summary>
        /// Samples the CURRENT lab control values of the given side into
        /// the per-channel min/max ranges. Non-finite lab values are
        /// refused (nothing from that tick is recorded).
        /// </summary>
        public bool SampleRange(HandSide side)
        {
            if (lab == null || !lab.IsBound)
            {
                LastRefusal = "lab-not-bound";
                return false;
            }
            foreach (int channel in CalibrationChannels)
            {
                float value = lab.GetControl(side, channel);
                if (float.IsNaN(value) || float.IsInfinity(value))
                {
                    LastRefusal = "non-finite-lab-value channel=" + channel;
                    return false;
                }
                var key = (side, channel);
                if (_samples.TryGetValue(key, out int count))
                {
                    _samples[key] = count + 1;
                    if (value < _mins[key]) _mins[key] = value;
                    if (value > _maxs[key]) _maxs[key] = value;
                }
                else
                {
                    _samples[key] = 1;
                    _mins[key] = value;
                    _maxs[key] = value;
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
            foreach (int channel in CalibrationChannels)
                if (!_samples.TryGetValue((side, channel), out int count) ||
                    count < MinSamplesPerChannel)
                    return false;
            return true;
        }

        /// <summary>
        /// Applies the observed ranges of the given side onto a COPY of the
        /// profile — only as a NARROWING of each configured ROM bound.
        /// Under-sampled calibrations are refused (no profile is produced).
        /// The returned profile is a new object; the input profile is
        /// never mutated.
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
            foreach (int channel in CalibrationChannels)
            {
                float min = _mins[(side, channel)];
                float max = _maxs[(side, channel)];
                // clamp against the CONFIGURED envelope first: the
                // calibration can only narrow, never widen
                if (profile.ChannelRomOverrides.TryGetValue(channel,
                        out var configured))
                {
                    if (min < configured.min) min = configured.min;
                    if (max > configured.max) max = configured.max;
                }
                if (max < min) max = min; // degenerate after clamping
                narrowed = narrowed.WithChannelRom(channel, min, max);
                _trace.Add("APPLY side=" + side + " channel=" + channel +
                    " range=[" + min.ToString("0.000") + "," +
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

        /// <summary>Exports the observed ranges + trace as versioned JSON.</summary>
        public string ExportCalibrationJson()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"calibration\": \"software-output-range/1.0.0\", ");
            sb.Append("\"note\": \"software output range, NOT measured human ROM\", ");
            sb.Append("\"ranges\": [");
            bool first = true;
            foreach (int channel in CalibrationChannels)
                foreach (var side in new[] { HandSide.Left, HandSide.Right })
                {
                    if (!_samples.TryGetValue((side, channel),
                            out int count) || count <= 0) continue;
                    if (!first) sb.Append(", ");
                    first = false;
                    sb.Append("{\"side\": \"").Append(side)
                        .Append("\", \"channel\": ").Append(channel)
                        .Append(", \"min\": ").Append(_mins[(side, channel)]
                            .ToString("0.####", System.Globalization
                                .CultureInfo.InvariantCulture))
                        .Append(", \"max\": ").Append(_maxs[(side, channel)]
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
