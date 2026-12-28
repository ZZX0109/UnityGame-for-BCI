// Rehab glove module r3: time-sync analysis (work-order algorithm 6).
// GloveLatencyMonitor pairs a source frame timestamp with the consumer
// tick that processed it and keeps a rolling window of latencies. This
// is the measurement primitive for "real motion vs machine assist vs
// virtual display" delay analysis: with the simulated source the
// difference is ~0 (no transport), a real adapter stamps Measured
// frames from the device clock and the monitor immediately quantifies
// the pipeline's end-to-end delay. Stats are plain descriptive
// numbers — no clinical claim.
using System;

namespace Neuralife.VirtualHand.RehabGlove
{
    public struct GloveLatencyStats
    {
        public int Count;
        public double MeanS;
        public double StdDevS;
        public double MinS;
        public double MaxS;
    }

    public sealed class GloveLatencyMonitor
    {
        public const int WindowSize = 256;
        /// <summary>A latency outside [0, 60s] is a clock mismatch, not
        /// a measurement; it is rejected rather than skewing stats.</summary>
        public const double MaxPlausibleS = 60.0;

        readonly double[] _latencies = new double[WindowSize];
        readonly bool[] _filled = new bool[WindowSize];
        int _next;

        /// <summary>Records one source->consumer pair. Returns false
        /// when the pair is rejected (out-of-order clocks or an
        /// implausible delay).</summary>
        public bool Observe(double sourceTimeS, double consumerTimeS)
        {
            var latency = consumerTimeS - sourceTimeS;
            if (latency < 0.0 || latency > MaxPlausibleS) return false;
            _latencies[_next] = latency;
            _filled[_next] = true;
            _next = (_next + 1) % WindowSize;
            return true;
        }

        public GloveLatencyStats Stats()
        {
            var stats = new GloveLatencyStats();
            double sum = 0, sumSq = 0, min = double.MaxValue,
                max = double.MinValue;
            for (var i = 0; i < WindowSize; i++)
            {
                if (!_filled[i]) continue;
                var v = _latencies[i];
                stats.Count++;
                sum += v;
                sumSq += v * v;
                if (v < min) min = v;
                if (v > max) max = v;
            }
            if (stats.Count == 0) return stats;
            stats.MeanS = sum / stats.Count;
            stats.MinS = min;
            stats.MaxS = max;
            var variance = sumSq / stats.Count - stats.MeanS * stats.MeanS;
            stats.StdDevS = variance > 0.0 ? Math.Sqrt(variance) : 0.0;
            return stats;
        }

        public void Reset()
        {
            for (var i = 0; i < WindowSize; i++) _filled[i] = false;
            _next = 0;
        }
    }
}
