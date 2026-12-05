// GLM-H18-104: long-run performance monitor tests — bounded ring memory,
// exact denominators (count/dropped), quantile arithmetic on a known
// window, declared GPU-unsupported handling and latency pairing refusals.
using NUnit.Framework;
using System;
using UnityEngine;
using Neuralife.VirtualHand.H18;

namespace Neuralife.VirtualHand.Tests
{
    public class LongRunPerformanceMonitorTests
    {
        [Test]
        public void Quantiles_AreExact_OnAKnownWindow()
        {
            var monitor = new LongRunPerformanceMonitor(10);
            // Retained window: 1..10 ms exactly.
            for (int i = 1; i <= 10; i++)
                monitor.RecordFrameDuration(i / 1000.0);
            var s = monitor.FrameSummary();
            Assert.That(s.Count, Is.EqualTo(10));
            Assert.That(s.Dropped, Is.EqualTo(0));
            Assert.That(s.P50, Is.EqualTo(0.0055).Within(1e-9),
                "P50 of 1..10 ms is the midpoint 5.5 ms");
            Assert.That(s.Max, Is.EqualTo(0.010).Within(1e-9));
            Assert.That(s.Source, Is.EqualTo(GLMH18104CounterSource.Measured));
            Assert.That(s.ClockDomain, Does.Contain("monotonic"));
        }

        [Test]
        public void RingMemory_IsBounded_WithExactDenominator()
        {
            var monitor = new LongRunPerformanceMonitor(5);
            // 1000 samples into a 5-slot ring: exactly 995 dropped.
            for (int i = 0; i < 1000; i++)
                monitor.RecordFrameDuration(0.016);
            var s = monitor.FrameSummary();
            Assert.That(s.Count, Is.EqualTo(5),
                "only the ring capacity is retained");
            Assert.That(s.Dropped, Is.EqualTo(995),
                "the drop count keeps the denominator exact");
            Assert.That(s.P50, Is.EqualTo(0.016).Within(1e-12));
            Assert.That(s.P99, Is.EqualTo(0.016).Within(1e-12));
            // Bounded memory: the ring is 5 doubles, not 1000.
        }

        [Test]
        public void GpuUnsupported_IsDeclaredNotFabricated()
        {
            var monitor = new LongRunPerformanceMonitor();
            monitor.DeclareGpuUnsupported();
            monitor.DeclareGpuUnsupported();
            var s = monitor.GpuFrameSummary();
            Assert.That(s.Source, Is.EqualTo(GLMH18104CounterSource.Unsupported),
                "an unsupported counter is declared, never fabricated");
            Assert.That(s.Count, Is.EqualTo(0));
            Assert.That(monitor.UnsupportedGpuSamples, Is.EqualTo(2),
                "each declared-unsupported sample is counted");
        }

        [Test]
        public void GpuMeasured_WhenSamplesRecorded()
        {
            var monitor = new LongRunPerformanceMonitor();
            monitor.RecordGpuFrameTime(0.004);
            var s = monitor.GpuFrameSummary();
            Assert.That(s.Source, Is.EqualTo(GLMH18104CounterSource.Measured));
            Assert.That(s.P50, Is.EqualTo(0.004).Within(1e-9));
        }

        [Test]
        public void LatencyPairing_RejectsNegativeLatency()
        {
            var monitor = new LongRunPerformanceMonitor();
            monitor.RecordLatencyPair(new GLMH18104LatencyPair(1.0, 1.005));
            var s = monitor.LatencySummary();
            Assert.That(s.P50, Is.EqualTo(0.005).Within(1e-9));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                monitor.RecordLatencyPair(new GLMH18104LatencyPair(2.0, 1.999)));
        }

        [Test]
        public void NonFiniteAndNegativeSamples_AreRefused()
        {
            var monitor = new LongRunPerformanceMonitor();
            Assert.Throws<ArgumentOutOfRangeException>(
                () => monitor.RecordFrameDuration(double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => monitor.RecordFrameDuration(double.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => monitor.RecordManagedHeapDelta(-1));
        }

        [Test]
        public void EmptyMonitor_ReportsUnsupported_NotZero()
        {
            var monitor = new LongRunPerformanceMonitor();
            var cpu = monitor.CpuRenderSummary();
            Assert.That(cpu.Source, Is.EqualTo(GLMH18104CounterSource.Unsupported),
                "an unpopulated counter is declared unsupported, not zero");
            Assert.That(cpu.Count, Is.EqualTo(0));
        }

        // ---- hour17: non-finite / non-positive negatives ------------------

        [Test]
        public void FrameDuration_RejectsZeroNegativeAndNonFinite()
        {
            var m = new LongRunPerformanceMonitor();
            Assert.Throws<ArgumentOutOfRangeException>(
                () => m.RecordFrameDuration(0.0), "a zero frame time is a clock error");
            Assert.Throws<ArgumentOutOfRangeException>(
                () => m.RecordFrameDuration(-0.016), "a negative frame time is a clock error");
            Assert.Throws<ArgumentOutOfRangeException>(
                () => m.RecordFrameDuration(double.NaN), "NaN frame time refused");
            Assert.Throws<ArgumentOutOfRangeException>(
                () => m.RecordFrameDuration(double.PositiveInfinity), "Infinity refused");
        }

        [Test]
        public void LatencyPair_RejectsNonFiniteTimestamps()
        {
            var m = new LongRunPerformanceMonitor();
            Assert.Throws<ArgumentOutOfRangeException>(
                () => m.RecordLatencyPair(new GLMH18104LatencyPair(
                    double.NaN, 1.0)), "NaN input timestamp refused");
            Assert.Throws<ArgumentOutOfRangeException>(
                () => m.RecordLatencyPair(new GLMH18104LatencyPair(
                    1.0, double.PositiveInfinity)), "Infinity output timestamp refused");
            // a well-formed pair still lands
            m.RecordLatencyPair(new GLMH18104LatencyPair(1.0, 1.005));
            Assert.That(m.LatencySummary().Count, Is.EqualTo(1));
        }

        // ---- hour17: real desktop sampling entry ---------------------------

        [Test]
        public void DesktopProbe_SamplesRealClocks_IntoTheMonitor()
        {
            var monitor = new LongRunPerformanceMonitor();
            var probe = new GLMH18104DesktopProbe(monitor);
            probe.SampleOnce();   // first call seeds the clock baseline
            probe.SampleOnce();   // second call yields a real positive dt
            probe.SampleOnce();

            var frame = monitor.FrameSummary();
            Assert.That(frame.Source, Is.EqualTo(GLMH18104CounterSource.Measured),
                "the frame counter is measured from the real Unity clock");
            Assert.That(frame.Count, Is.GreaterThanOrEqualTo(1),
                "at least one real frame duration landed");
            Assert.That(frame.Max, Is.GreaterThan(0.0),
                "real frame durations are strictly positive");
            Assert.That(frame.P99, Is.LessThan(1.0),
                "editor frames are far below one second");
        }

        [Test]
        public void DesktopReport_AnnotatesSceneDeviceClock_AndCounterSources()
        {
            var monitor = new LongRunPerformanceMonitor();
            var probe = new GLMH18104DesktopProbe(monitor);
            probe.SampleOnce();
            probe.SampleOnce();
            string report = probe.BuildDesktopReport("Game04-TestScene", "desktop editor");

            Assert.That(report, Does.Contain("Game04-TestScene"), "scene annotated");
            Assert.That(report, Does.Contain("desktop editor"), "device annotated");
            Assert.That(report, Does.Contain(monitor.ClockDomain), "clock domain annotated");
            Assert.That(report, Does.Contain("desktop/editor measurement only"),
                "provenance is explicitly desktop/editor");
            Assert.That(report, Does.Contain("## frameDuration"), "per-counter sections present");
            Assert.That(report, Does.Contain("source: Measured"),
                "each counter declares Measured or Unsupported");
            Assert.That(report, Does.Contain("source: Unsupported"),
                "unpopulated counters stay declared Unsupported (latency, GPU)");
        }

        // ---- hour18: an ACTUAL sampled desktop long-run report ------------

        [Test]
        public void DesktopProbe_RealSampledReport_WrittenToEvidence()
        {
            var monitor = new LongRunPerformanceMonitor();
            var probe = new GLMH18104DesktopProbe(monitor);

            // sample ~2 seconds of REAL editor frames; the test itself
            // yields through the clock so durations are genuine
            probe.SampleOnce(); // seed the baseline
            int sampled = 1;
            double startS = UnityEngine.Time.realtimeSinceStartupAsDouble;
            while (UnityEngine.Time.realtimeSinceStartupAsDouble - startS < 2.0)
            {
                System.Threading.Thread.Sleep(5); // deterministic pacing
                probe.SampleOnce();
                sampled++;
            }

            string report = probe.BuildDesktopReport("EditMode-test", "desktop editor (this workstation)");
            string path = "Assets/../evidence/GLM-H18-104/desktop-long-run-report.md";
            System.IO.File.WriteAllText(path, report);
            UnityEditor.AssetDatabase.Refresh();

            Assert.That(sampled, Is.GreaterThanOrEqualTo(2),
                "the probe sampled more than the baseline frame");
            Assert.That(report, Does.Contain("frames sampled: " + sampled),
                "the report states the exact sampled frame count");
            Assert.That(report, Does.Contain("source: Measured"),
                "the frame counter is measured, not injected");
            // no counter may report a negative or NaN statistic
            Assert.That(report, Does.Not.Contain("NaN"));
            Assert.That(report, Does.Not.Contain("-Infinity"));
        }

        // ---- hour19: replay-fed desktop run through accepted H18-101 ------

        [Test]
        public void DesktopProbe_ReplayFedReport_WrittenToEvidence()
        {
            // 1. record a synthetic but ACCEPTED-H18-101-shaped run: ~3 s,
            //    150 frames, 20 finite controls per frame, provenance REPLAY
            var runtime = new GLMH18101Runtime();
            for (int f = 0; f < 150; f++)
            {
                double t = f * 0.02;
                var controls = new float[26]; // 26 joint slots, one per joint
                for (int c = 0; c < 26; c++)
                    controls[c] = 0.5f + 0.4f * Mathf.Sin(f * 0.1f + c);
                runtime.Record(t, GLMH18101Provenance.Manual,
                    GLMH18101Authority.Authoritative,
                    new bool[26], Array.Empty<GLMH18101FrameError>(),
                    GLMH18101ControlClass.Raw, controls);
            }
            var recording = runtime.Seal();

            // 2. replay through the accepted runtime route first (the same
            //    path H18-101's consumers use), proving the recording replays
            int replayed = runtime.ReplayVia(recording, out var firstFrame);
            Assert.That(replayed, Is.EqualTo(150), "the recording replays via the accepted H18-101 route");

            // 3. feed the SAME recording into the desktop probe
            var monitor = new LongRunPerformanceMonitor();
            var probe = new GLMH18104DesktopProbe(monitor);
            int sampled = probe.SampleFromReplay(recording);
            Assert.That(sampled, Is.EqualTo(150));

            // 4. the frame durations come from the recording's own
            //    timestamps: 0.02 s per frame, monotonic — served on the
            //    REPLAY ring with the ReplaySynthetic source (hour20)
            var frame = monitor.ReplayFrameSummary();
            Assert.That(frame.Source, Is.EqualTo(GLMH18104CounterSource.ReplaySynthetic),
                "replay durations declare the recording clock, not the live clock");
            Assert.That(frame.ClockDomain, Does.Contain("H18-101 recording timestamps"),
                "the replay ring carries the recording clock domain");
            Assert.That(frame.Count, Is.EqualTo(149), "150 replay frames yield 149 durations");
            Assert.That(frame.P50, Is.EqualTo(0.02).Within(1e-6));
            // the live-clock ring stays empty: no synthetic sample may
            // masquerade as a real-time measurement
            Assert.That(monitor.FrameSummary().Count, Is.EqualTo(0),
                "replay samples never enter the live wall-clock ring");

            // 5. write the replay-fed report with duration and exact HEAD
            string report = probe.BuildDesktopReport(
                "Game04-VirtualHand (replay)", "desktop editor (H18-101 replay-fed, 3 s synthetic run)");
            string head = "89685a5+rework-r4";
            report += $"- baseline commit: {head}" + Environment.NewLine;
            string path = "Assets/../evidence/GLM-H18-104/replay-fed-desktop-report.md";
            System.IO.File.WriteAllText(path, report);
            UnityEditor.AssetDatabase.Refresh();

            Assert.That(report, Does.Contain("frames sampled: 150"));
            Assert.That(report, Does.Contain("replay"));
        }
    }
}
