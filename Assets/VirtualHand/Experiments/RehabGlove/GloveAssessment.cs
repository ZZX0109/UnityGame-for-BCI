// Rehab glove module r7: assessment-chain closure (module 5).
//
// GloveSessionClassifier — streaming session log that classifies every
// motion tick as autonomous or device-assisted (from the caller's
// assist flag) and splits the session into labeled segments. The
// classifier answers "which shares of the session were voluntary vs
// assisted movement" from the recorded lane tags, not heuristics.
//
// GloveComparisonReport — compares two GlovePerformanceMetrics
// snapshots (e.g. before vs after a training block) into a
// per-finger delta table. Descriptive software numbers only; no
// patient data, no clinical claim, no therapy effect.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    /// <summary>One classified stretch of motion: consecutive ticks
    /// with the same assist state.</summary>
    public struct GloveSessionSegment
    {
        public bool Assisted;
        public int TickCount;
        public double StartS;
        public double EndS;
        public double DurationS => EndS - StartS;
    }

    public sealed class GloveSessionClassifier
    {
        readonly SeatedHandSide _hand;
        readonly List<GloveSessionSegment> _segments =
            new List<GloveSessionSegment>();
        double _firstTimeS = double.NaN, _lastTimeS;
        float[] _previousBend;
        int _ticks, _autonomousTicks, _assistedTicks;
        // per-tick |dbend| totals, split by class
        double _autonomousWork, _assistedWork;

        public GloveSessionClassifier(SeatedHandSide hand)
        {
            _hand = hand;
        }

        public SeatedHandSide Hand => _hand;
        public int TickCount => _ticks;
        public IReadOnlyList<GloveSessionSegment> Segments => _segments;

        public void Observe(GloveFrame frame, bool assisted)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            if (frame.Hand != _hand)
                throw new ArgumentException(
                    $"classifier is for {_hand}, got {frame.Hand}");
            if (_previousBend != null && frame.TimeS < _lastTimeS)
                throw new ArgumentException(
                    "ticks must be sequential in time");

            var bends = new float[GloveFingers.Count];
            double work = 0;
            for (var f = 0; f < GloveFingers.Count; f++)
            {
                bends[f] = Mathf.Clamp01(frame.Bend[f]);
                if (_previousBend != null)
                    work += Math.Abs(bends[f] - _previousBend[f]);
            }

            var split = _segments.Count > 0 &&
                        _segments[_segments.Count - 1].Assisted == assisted;
            if (_previousBend == null)
            {
                _segments.Add(new GloveSessionSegment
                {
                    Assisted = assisted,
                    TickCount = 1,
                    StartS = frame.TimeS,
                    EndS = frame.TimeS,
                });
                _firstTimeS = frame.TimeS;
            }
            else if (split)
            {
                var last = _segments[_segments.Count - 1];
                last.TickCount++;
                last.EndS = frame.TimeS;
                _segments[_segments.Count - 1] = last;
            }
            else
            {
                _segments.Add(new GloveSessionSegment
                {
                    Assisted = assisted,
                    TickCount = 1,
                    StartS = _lastTimeS,
                    EndS = frame.TimeS,
                });
            }

            if (_previousBend != null)
            {
                if (assisted) _assistedWork += work;
                else _autonomousWork += work;
            }
            if (assisted) _assistedTicks++;
            else _autonomousTicks++;
            _previousBend = bends;
            _lastTimeS = frame.TimeS;
            _ticks++;
        }

        /// <summary>Autonomous share of motion work (0..1; 0 when no
        /// motion was observed).</summary>
        public float AutonomousWorkShare()
        {
            var total = _autonomousWork + _assistedWork;
            return total > 1e-9
                ? Mathf.Clamp01((float)(_autonomousWork / total))
                : 0f;
        }

        public int AutonomousTickCount => _autonomousTicks;
        public int AssistedTickCount => _assistedTicks;

        /// <summary>The session log as a CSV block: one row per segment
        /// with its class, span and tick count (lane-neutral: the class
        /// IS the record; the frames that fed it keep their own lanes).</summary>
        public string BuildCsv()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("segment,assisted,start_s,end_s,duration_s,ticks");
            for (var i = 0; i < _segments.Count; i++)
            {
                var s = _segments[i];
                sb.Append(i).Append(',')
                    .Append(s.Assisted ? "assisted" : "autonomous")
                    .Append(',')
                    .Append(s.StartS.ToString("F3",
                        System.Globalization.CultureInfo.InvariantCulture))
                    .Append(',')
                    .Append(s.EndS.ToString("F3",
                        System.Globalization.CultureInfo.InvariantCulture))
                    .Append(',')
                    .Append(s.DurationS.ToString("F3",
                        System.Globalization.CultureInfo.InvariantCulture))
                    .Append(',')
                    .Append(s.TickCount).Append('\n');
            }
            return sb.ToString();
        }
    }

    public static class GloveComparisonReport
    {
        /// <summary>Builds per-finger deltas (after - before) for the
        /// three comparable performance dimensions. Individuation is a
        /// hand summary; its delta sits in Rom[0] slot's report only as
        /// a separate field, not per finger.</summary>
        public static string BuildCsv(GlovePerformanceMetrics before,
            GlovePerformanceMetrics after)
        {
            if (before.Rom == null || after.Rom == null)
                throw new ArgumentException("metrics not built");
            if (before.Rom.Length != after.Rom.Length)
                throw new ArgumentException("finger count mismatch");
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(
                "finger,rom_before,rom_after,rom_delta," +
                "speed_before,speed_after,speed_delta," +
                "stability_before,stability_after,stability_delta");
            for (var f = 0; f < before.Rom.Length; f++)
            {
                sb.Append(GloveFingers.Names[f]).Append(',')
                    .Append(before.Rom[f].ToString("F4", culture))
                    .Append(',')
                    .Append(after.Rom[f].ToString("F4", culture))
                    .Append(',')
                    .Append((after.Rom[f] - before.Rom[f])
                        .ToString("F4", culture))
                    .Append(',')
                    .Append(before.MeanSpeed[f].ToString("F4", culture))
                    .Append(',')
                    .Append(after.MeanSpeed[f].ToString("F4", culture))
                    .Append(',')
                    .Append((after.MeanSpeed[f] - before.MeanSpeed[f])
                        .ToString("F4", culture))
                    .Append(',')
                    .Append(before.Stability[f].ToString("F4", culture))
                    .Append(',')
                    .Append(after.Stability[f].ToString("F4", culture))
                    .Append(',')
                    .Append((after.Stability[f] - before.Stability[f])
                        .ToString("F4", culture))
                    .Append('\n');
            }
            sb.Append("individuation,")
                .Append(before.Individuation.ToString("F4", culture))
                .Append(',')
                .Append(after.Individuation.ToString("F4", culture))
                .Append(',')
                .Append((after.Individuation - before.Individuation)
                    .ToString("F4", culture))
                .Append('\n');
            return sb.ToString();
        }
    }
}
