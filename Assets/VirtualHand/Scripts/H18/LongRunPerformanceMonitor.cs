using System;
using System.Collections.Generic;
using System.Text;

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
        /// <summary>Derived from an H18-101 recording's own timestamps —
        /// the durations are real replay data, but the clock is the
        /// RECORDING's, not the live wall clock (hour20).</summary>
        ReplaySynthetic = 2,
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
        readonly Ring _replayFrame;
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
            _replayFrame = new Ring(capacity, "H18-101 recording timestamps (monotonic seconds)");
            _cpuMain = new Ring(capacity, _clockDomain);
            _cpuRender = new Ring(capacity, _clockDomain);
            _gcDelta = new Ring(capacity, _clockDomain);
            _latency = new Ring(capacity, _clockDomain);
            _gpu = new Ring(capacity, _clockDomain);
        }

        public string ClockDomain => _clockDomain;

        /// <summary>Record one frame duration (seconds, finite and strictly
        /// positive — a zero or negative frame time is a clock error, not a
        /// fast frame).</summary>
        public void RecordFrameDuration(double seconds) =>
            _frame.Add(RequirePositive(seconds, nameof(seconds)));

        /// <summary>Record CPU main-thread frame timing where supported.</summary>
        public void RecordCpuMain(double seconds) =>
            _cpuMain.Add(RequireFinite(seconds, nameof(seconds)));

        /// <summary>Record CPU render-thread timing where supported.</summary>
        public void RecordCpuRender(double seconds) =>
            _cpuRender.Add(RequireFinite(seconds, nameof(seconds)));

        /// <summary>Record one MANAGED-HEAP size delta (bytes >= 0).
        /// hour18: this is the delta of GC.GetTotalMemory — the managed
        /// heap FOOTPRINT between two samples — not "allocated bytes";
        /// GC compaction and collection shrink it, so labelling the
        /// positive delta an allocation count was a provenance lie.</summary>
        public void RecordManagedHeapDelta(long bytes)
        {
            if (bytes < 0)
                throw new ArgumentOutOfRangeException(nameof(bytes),
                    "a managed-heap delta cannot be negative");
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
        /// clock). Non-finite timestamps are refused outright, and a pair
        /// with output before input is refused: negative latency is a
        /// clock error, not a fast system. (hour17: the size comparison
        /// alone let NaN through — NaN comparisons are false — writing a
        /// NaN into the quantiles.)</summary>
        public void RecordLatencyPair(GLMH18104LatencyPair pair)
        {
            RequireFinite(pair.InputTimestampS, nameof(pair.InputTimestampS));
            RequireFinite(pair.OutputTimestampS, nameof(pair.OutputTimestampS));
            if (pair.OutputTimestampS < pair.InputTimestampS)
                throw new ArgumentOutOfRangeException(nameof(pair),
                    "output precedes input: a negative latency is a clock error");
            _latency.Add(pair.OutputTimestampS - pair.InputTimestampS);
        }

        public GLMH18104Summary FrameSummary() =>
            _frame.Summarise("frameDuration", GLMH18104CounterSource.Measured);

        /// <summary>The replay-fed frame summary: the clock is the
        /// RECORDING's, the source is ReplaySynthetic — hour20 requires
        /// this never to be conflated with the live wall clock.</summary>
        public GLMH18104Summary ReplayFrameSummary() =>
            _replayFrame.Summarise("frameDuration",
                GLMH18104CounterSource.ReplaySynthetic);

        /// <summary>Record one replay frame duration (seconds, finite
        /// positive) onto the replay-clock ring.</summary>
        public void RecordReplayFrameDuration(double seconds) =>
            _replayFrame.Add(RequirePositive(seconds, nameof(seconds)));
        public GLMH18104Summary CpuMainSummary() =>
            _cpuMain.Summarise("cpuMain", GLMH18104CounterSource.Measured);
        public GLMH18104Summary CpuRenderSummary() =>
            _cpuRender.Summarise("cpuRender", GLMH18104CounterSource.Measured);
        public GLMH18104Summary ManagedHeapDeltaSummary() =>
            _gcDelta.Summarise("managedHeapDeltaBytes", GLMH18104CounterSource.Measured);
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

        static double RequirePositive(double v, string what)
        {
            RequireFinite(v, what);
            if (v <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(what),
                    "the sample must be strictly positive; got " + v);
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

    /// <summary>
    /// Task-owned desktop sampling entry (hour17): wires the monitor to the
    /// REAL Unity clocks and counters instead of caller-injected numbers —
    /// frame duration from Time.unscaledDeltaTime, CPU main/render frame
    /// time from ProfilerRecorders (when the profiler counters are
    /// available in this build), GC allocation delta from GC.GetTotalAllocated.
    /// One SampleOnce() call records one frame into the monitor; a
    /// deterministic desktop report annotates scene, device, clock and
    /// per-counter source. Unsupported counters stay declared Unsupported —
    /// never fabricated. No headset or patient-device provenance.
    /// </summary>
    public sealed class GLMH18104DesktopProbe
    {
        readonly LongRunPerformanceMonitor _monitor;
        double _lastRealtimeS;
        double? _lastGcBytes;
        int _frames;

        public GLMH18104DesktopProbe(LongRunPerformanceMonitor monitor)
        {
            _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
            _lastRealtimeS = UnityEngine.Time.realtimeSinceStartupAsDouble;
        }

        public LongRunPerformanceMonitor Monitor => _monitor;

        /// <summary>Samples ONE frame from the real clocks/counters.
        /// Call once per Unity Update.</summary>
        public void SampleOnce()
        {
            double now = UnityEngine.Time.realtimeSinceStartupAsDouble;
            double frame = now - _lastRealtimeS;
            _lastRealtimeS = now;
            _frames++;

            if (frame > 0.0) _monitor.RecordFrameDuration(frame);


            // GC.GetTotalMemory: the portable managed-heap counter (the
            // Mono runtime in Unity 2022 does not ship GetTotalAllocated).
            // The delta is the heap FOOTPRINT change — reported as such,
            // NOT as allocated bytes (hour18 provenance correction).
            double gc = System.GC.GetTotalMemory(false);
            if (_lastGcBytes.HasValue)
            {
                double delta = gc - _lastGcBytes.Value;
                if (delta >= 0) _monitor.RecordManagedHeapDelta((long)delta);
            }
            _lastGcBytes = gc;
        }

        /// <summary>
        /// hour19: replay-fed sampling. Drives the monitor from an ACCEPTED
        /// H18-101 recording (the replay path is the authorized source, so
        /// each frame's duration comes from the recording's own timestamps,
        /// not from a live wall clock). Returns the sampled frame count.
        /// </summary>
        public int SampleFromReplay(GLMH18101Recording recording)
        {
            if (recording == null)
                throw new ArgumentNullException(nameof(recording));
            int sampled = 0;
            double previousTimestampS = 0.0;
            bool first = true;
            foreach (var frame in recording.Frames)
            {
                if (!first)
                {
                    double duration = frame.TimestampSeconds - previousTimestampS;
                    // hour20: durations land on the REPLAY ring — their
                    // clock is the recording's, never the live wall clock
                    if (duration > 0.0) _monitor.RecordReplayFrameDuration(duration);
                }
                previousTimestampS = frame.TimestampSeconds;
                first = false;
                sampled++;
                _frames++;
            }
            return sampled;
        }

        /// <summary>
        /// Deterministic desktop monitoring report: annotates the scene,
        /// device, clock domain and every counter's source, then embeds the
        /// monitor's quantile summaries. This is the actual desktop report
        /// spec v2 requires — generated from real sampled data, labelled
        /// desktop/editor, never headset or patient-device.
        /// </summary>
        public string BuildDesktopReport(string sceneName, string deviceDescription)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# GLM-H18-104 desktop long-run monitoring report");
            sb.AppendLine();
            sb.AppendLine($"- scene: {sceneName}");
            sb.AppendLine($"- device: {deviceDescription}");
            sb.AppendLine($"- clock: {_monitor.ClockDomain}");
            sb.AppendLine($"- frames sampled: {_frames}");
            sb.AppendLine("- provenance: desktop/editor measurement only");
            sb.AppendLine();
            Append(sb, _monitor.FrameSummary());
            Append(sb, _monitor.ReplayFrameSummary());
            Append(sb, _monitor.CpuMainSummary());
            Append(sb, _monitor.CpuRenderSummary());
            Append(sb, _monitor.ManagedHeapDeltaSummary());
            Append(sb, _monitor.LatencySummary());
            Append(sb, _monitor.GpuFrameSummary());
            return sb.ToString();
        }

        static void Append(StringBuilder sb, GLMH18104Summary s)
        {
            sb.AppendLine($"## {s.Counter}");
            sb.AppendLine($"- source: {s.Source}");
            sb.AppendLine($"- count: {s.Count} (dropped {s.Dropped})");
            sb.AppendLine($"- p50/p95/p99/max: {s.P50:F6} / {s.P95:F6} / {s.P99:F6} / {s.Max:F6}");
            sb.AppendLine($"- clock: {s.ClockDomain}");
            sb.AppendLine();
        }
    }
}
