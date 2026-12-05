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
                () => monitor.RecordGcAllocationDelta(-1));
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
    }
}
