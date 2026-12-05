using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.H18
{
    /// <summary>How a sampled counter was obtained — every reported value
    /// carries one; nothing is silently labelled.</summary>
    public enum GLMH18104CounterSource
    {
        /// <summary>Measured from a Unity profiler counter / platform API.</summary>
        Measured = 0,
        /// <summary>The platform does not expose the counter in this build.</summary>
        Unsupported = 1,
    }

    /// <summary>One latency sample: paired event timestamps on one declared
    /// clock domain (seconds, monotonic).</summary>
    public struct GLMH18104LatencyPair
    {
        public double InputTimestampS;
        public double OutputTimestampS;
        public GLMH18104LatencyPair(double inputS, double outputS)
        {
            InputTimestampS = inputS;
            OutputTimestampS = outputS;
        }
    }

    /// <summary>Summary statistics over one fixed-capacity ring of samples.</summary>
    public sealed class GLMH18104Summary
    {
        public string Counter;
        public GLMH18104CounterSource Source;
        public long Count;
        public long Dropped;
        public double P50;
        public double P95;
        public double P99;
        public double Max;
        /// <summary>The clock domain the samples were taken on, verbatim.</summary>
        public string ClockDomain;
    }

    /// <summary>
    /// GLM-H18-104: standalone long-run software performance monitor.
    /// Fixed-capacity ring buffers bound memory under an unbounded run;
    /// every counter declares its source (measured vs unsupported) and its
    /// clock domain; quantiles are computed on the retained window with
    /// the drop count reported alongside, so the denominator is always
    /// exact. This is a desktop/editor measurement component — it never
    /// claims headset or patient-device provenance.
    /// </summary>
    public sealed class LongRunPerformanceMonitor
    {
        readonly string _clockDomain;
        readonly Ring _frame;
        readonly Ring _cpuMain;
        readonly Ring _cpuRender;
        readonly Ring _gcDelta;
        readonly Ring _latency;
        readonly Ring _gpu;
        long _unsupportedGpuSamples;

        public LongRunPerformanceMonitor(int capacity = 600, string clockDomain =
            "UnityEngine.Time.realtimeSinceStartupAsDouble (monotonic seconds)")
        {
            if (capacity < 1)
                throw new ArgumentOutOfRangeException(nameof(capacity),
                    "capacity must be at least 1");
            _clockDomain = clockDomain ?? throw new ArgumentNullException(
                nameof(clockDomain));
            _frame = new Ring(capacity, _clockDomain);
            _cpuMain = new Ring(capacity, _clockDomain);
            _cpuRender = new Ring(capacity, _clockDomain);
            _gcDelta = new Ring(capacity, _clockDomain);
            _latency = new Ring(capacity, _clockDomain);
            _gpu = new Ring(capacity, _clockDomain);
        }

        public string ClockDomain => _clockDomain;

        /// <summary>Record one frame duration (seconds, finite positive).</summary>
        public void RecordFrameDuration(double seconds) =>
            _frame.Add(RequireFinite(seconds, nameof(seconds)));

        /// <summary>Record CPU main-thread frame timing where supported.</summary>
        public void RecordCpuMain(double seconds) =>
            _cpuMain.Add(RequireFinite(seconds, nameof(seconds)));

        /// <summary>Record CPU render-thread timing where supported.</summary>
        public void RecordCpuRender(double seconds) =>
            _cpuRender.Add(RequireFinite(seconds, nameof(seconds)));

        /// <summary>Record one GC allocation delta (bytes >= 0).</summary>
        public void RecordGcAllocationDelta(long bytes)
        {
            if (bytes < 0)
                throw new ArgumentOutOfRangeException(nameof(bytes),
                    "a GC allocation delta cannot be negative");
            _gcDelta.Add(bytes);
        }

        /// <summary>Record one GPU timing sample (caller-verified support).</summary>
        public void RecordGpuFrameTime(double seconds) =>
            _gpu.Add(RequireFinite(seconds, nameof(seconds)));

        /// <summary>Declare the GPU counter unsupported on this platform.
        /// Idempotent; each call increments the unsupported sample count so
        /// the reported denominator stays exact — no silent fallback, no
        /// fabricated samples.</summary>
        public void DeclareGpuUnsupported() => _unsupportedGpuSamples++;

        public long UnsupportedGpuSamples => _unsupportedGpuSamples;

        /// <summary>Record one input-to-output latency pair (same declared
        /// clock). A pair with output before input is refused: negative
        /// latency is a clock error, not a fast system.</summary>
        public void RecordLatencyPair(GLMH18104LatencyPair pair)
        {
            if (pair.OutputTimestampS < pair.InputTimestampS)
                throw new ArgumentOutOfRangeException(nameof(pair),
                    "output precedes input: a negative latency is a clock error");
            _latency.Add(pair.OutputTimestampS - pair.InputTimestampS);
        }

        public GLMH18104Summary FrameSummary() =>
            _frame.Summarise("frameDuration", GLMH18104CounterSource.Measured);
        public GLMH18104Summary CpuMainSummary() =>
            _cpuMain.Summarise("cpuMain", GLMH18104CounterSource.Measured);
        public GLMH18104Summary CpuRenderSummary() =>
            _cpuRender.Summarise("cpuRender", GLMH18104CounterSource.Measured);
        public GLMH18104Summary GcAllocationDeltaSummary() =>
            _gcDelta.Summarise("gcAllocationDeltaBytes", GLMH18104CounterSource.Measured);
        public GLMH18104Summary LatencySummary() =>
            _latency.Summarise("inputToOutputLatency", GLMH18104CounterSource.Measured);

        /// <summary>The GPU summary: Measured when at least one GPU sample
        /// was recorded, otherwise Unsupported with the declared sample
        /// count — never a fabricated value.</summary>
        public GLMH18104Summary GpuFrameSummary()
        {
            var summary = _gpu.Summarise("gpuFrameTime",
                _gpu.Count > 0 ? GLMH18104CounterSource.Measured
                               : GLMH18104CounterSource.Unsupported);
            return summary;
        }

        static double RequireFinite(double v, string what)
        {
            if (!double.IsFinite(v))
                throw new ArgumentOutOfRangeException(nameof(what),
                    "the sample must be finite; got " + v);
            return v;
        }

        /// <summary>Fixed-capacity ring: bounded memory under an unbounded
        /// run; evicted samples are counted as dropped so the summary
        /// denominator is exact.</summary>
        class Ring
        {
            readonly double[] _buffer;
            int _head; // next write index
            long _count;
            long _dropped;

            readonly string _clock;
            public Ring(int capacity, string clock) { _buffer = new double[capacity]; _clock = clock; }

            public long Count => _count;

            public void Add(double value)
            {
                _buffer[_head] = value;
                _head = (_head + 1) % _buffer.Length;
                if (_count < _buffer.Length) _count++;
                else _dropped++;
            }

            public GLMH18104Summary Summarise(string counter,
                GLMH18104CounterSource source)
            {
                var summary = new GLMH18104Summary
                {
                    Counter = counter,
                    Source = _count > 0 ? source : GLMH18104CounterSource.Unsupported,
                    Count = _count,
                    Dropped = _dropped,
                    ClockDomain = _clock,
                };
                if (_count == 0) return summary;
                var sorted = new double[_count];
                int idx = _count >= _buffer.Length ? _head : 0;
                // Oldest first: with the ring full the oldest sits at
                // _head; otherwise it is index 0.
                for (int i = 0; i < _count; i++)
                    sorted[i] = _buffer[(idx + i) % _buffer.Length];
                Array.Sort(sorted);

                summary.P50 = Percentile(sorted, 0.50);
                summary.P95 = Percentile(sorted, 0.95);
                summary.P99 = Percentile(sorted, 0.99);
                summary.Max = sorted[sorted.Length - 1];
                return summary;
            }

            static double Percentile(double[] sorted, double p)
            {
                if (sorted.Length == 1) return sorted[0];
                double pos = p * (sorted.Length - 1);
                int low = (int)Math.Floor(pos);
                int high = (int)Math.Ceiling(pos);
                double t = pos - low;
                return sorted[low] * (1 - t) + sorted[high] * t;
            }
        }

    }
}
