// Rehab glove module r3 acceptance: kinematic rate limiting and the
// time-sync latency primitive, plus runtime wiring of both. Pure
// EditMode — no scene. The limiter must never emit values outside the
// driver's 0..1 contract and must relabel Measured/Preset input as
// ESTIMATED, like the smoother.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR3Tests
    {
        static GloveFrame Frame(SeatedHandSide hand, double timeS,
            params float[] bend)
        {
            return new GloveFrame
            {
                Hand = hand,
                TimeS = timeS,
                Provenance = GloveProvenance.Preset,
                SourceId = "test",
                Bend = new[]
                {
                    bend[0], bend[1], bend[2], bend[3], bend[4],
                },
            };
        }

        [Test]
        public void Limiter_SplitsAJumpAcrossTicks()
        {
            var lim = new GloveKinematicLimiter(2f); // full sweep in 0.5s
            var first = lim.Apply(Frame(SeatedHandSide.Right, 0.0,
                0f, 0f, 0f, 0f, 0f));
            Assert.AreEqual(0f, first.Bend[0], 1e-6f, "starts at zero");
            var stepped = lim.Apply(Frame(SeatedHandSide.Right, 0.1,
                1f, 1f, 1f, 1f, 1f));
            Assert.AreEqual(0.2f, stepped.Bend[0], 1e-4f,
                "2 bend/s over a 0.1s tick is 0.2");
            var done = lim.Apply(Frame(SeatedHandSide.Right, 0.5,
                1f, 1f, 1f, 1f, 1f));
            Assert.AreEqual(1f, done.Bend[0], 1e-4f,
                "the target is reached after enough ticks");
        }

        [Test]
        public void Limiter_SmallDeltasPassThroughUnchanged()
        {
            var lim = new GloveKinematicLimiter(2f);
            lim.Apply(Frame(SeatedHandSide.Right, 0.0,
                0.4f, 0.4f, 0.4f, 0.4f, 0.4f));
            var within = lim.Apply(Frame(SeatedHandSide.Right, 0.1,
                0.5f, 0.5f, 0.5f, 0.5f, 0.5f));
            Assert.AreEqual(0.5f, within.Bend[0], 1e-4f,
                "a 0.1 change at 2/s over 0.1s is within the bound");
        }

        [Test]
        public void Limiter_FirstFrameAdoptsTarget_NoWakeUpSnap()
        {
            var lim = new GloveKinematicLimiter(1f);
            var first = lim.Apply(Frame(SeatedHandSide.Left, 5.0,
                0.8f, 0.8f, 0.8f, 0.8f, 0.8f));
            Assert.AreEqual(0.8f, first.Bend[0], 1e-6f,
                "the first frame initializes instead of ramping from 0");
        }

        [Test]
        public void Limiter_RangeAndLaneContract()
        {
            var lim = new GloveKinematicLimiter(10f);
            var raw = Frame(SeatedHandSide.Right, 0.0,
                0.9f, 0.9f, 0.9f, 0.9f, 0.9f);
            raw.Provenance = GloveProvenance.Measured;
            var out1 = lim.Apply(raw);
            Assert.AreEqual(GloveProvenance.Estimated, out1.Provenance,
                "constrained values are an algorithm estimate");
            var out2 = lim.Apply(Frame(SeatedHandSide.Right, 1.0,
                1f, 1f, 1f, 1f, 1f));
            foreach (var b in out2.Bend)
            {
                Assert.IsTrue(float.IsFinite(b));
                Assert.GreaterOrEqual(b, 0f);
                Assert.LessOrEqual(b, 1f);
            }
            Assert.Throws<ArgumentNullException>(() => lim.Apply(null));
            Assert.Throws<ArgumentException>(
                () => new GloveKinematicLimiter(0f));
        }

        [Test]
        public void Limiter_ResetRestoresFirstFrameBehavior()
        {
            var lim = new GloveKinematicLimiter(1f);
            lim.Apply(Frame(SeatedHandSide.Right, 0.0,
                1f, 1f, 1f, 1f, 1f));
            lim.Reset();
            var after = lim.Apply(Frame(SeatedHandSide.Right, 10.0,
                0.3f, 0.3f, 0.3f, 0.3f, 0.3f));
            Assert.AreEqual(0.3f, after.Bend[0], 1e-6f,
                "after a reset the next frame re-initializes");
        }

        [Test]
        public void LatencyMonitor_StatsOnKnownOffsets()
        {
            var mon = new GloveLatencyMonitor();
            Assert.AreEqual(0, mon.Stats().Count, "empty before any pair");
            mon.Observe(1.00, 1.01);
            mon.Observe(2.00, 2.03);
            mon.Observe(3.00, 3.06);
            var s = mon.Stats();
            Assert.AreEqual(3, s.Count);
            Assert.AreEqual(0.01, s.MinS, 1e-9);
            Assert.AreEqual(0.06, s.MaxS, 1e-9);
            Assert.AreEqual((0.01 + 0.03 + 0.06) / 3, s.MeanS, 1e-9);
        }

        [Test]
        public void LatencyMonitor_RejectsImpossiblePairs()
        {
            var mon = new GloveLatencyMonitor();
            Assert.IsFalse(mon.Observe(2.0, 1.9),
                "consumer before source is a clock mismatch");
            Assert.IsFalse(mon.Observe(0.0, 61.0),
                "delays beyond the plausibility bound are rejected");
            Assert.IsTrue(mon.Observe(0.0, 0.02));
            Assert.AreEqual(1, mon.Stats().Count,
                "only the valid pair is counted");
        }

        [Test]
        public void LatencyMonitor_WindowEvictsOldest()
        {
            var mon = new GloveLatencyMonitor();
            for (var i = 0; i < GloveLatencyMonitor.WindowSize + 10; i++)
                Assert.IsTrue(mon.Observe(i, i + 0.01));
            var s = mon.Stats();
            Assert.AreEqual(GloveLatencyMonitor.WindowSize, s.Count,
                "the rolling window caps the sample count");
            Assert.AreEqual(0.01, s.MeanS, 1e-9,
                "evicted samples no longer contribute");
        }

        GameObject _runtimeGo;

        [TearDown]
        public void TearDown()
        {
            if (_runtimeGo != null)
                UnityEngine.Object.DestroyImmediate(_runtimeGo);
            _runtimeGo = null;
        }

        [Test]
        public void Runtime_RateLimitPathAndLatencyWired()
        {
            _runtimeGo = new GameObject("glove-runtime");
            var rt = _runtimeGo.AddComponent<GloveRehabRuntime>();
            rt.rateLimitPerSec = 2f;
            rt.SetMode(SimulatedGloveSource.Mode.TriggerFist);

            rt.Tick(0.0); // adopts the ramp start
            for (var i = 1; i <= 10; i++)
                rt.Tick(i * 0.1); // the fist ramps at 0.5 bend/s raw
            Assert.IsTrue(rt.TryGetBends(SeatedHandSide.Right, out var bends));
            Assert.AreEqual(GloveProvenance.Estimated,
                rt.GetLastProvenance(SeatedHandSide.Right),
                "the constrained pipeline frame is ESTIMATED");
            foreach (var b in bends)
            {
                Assert.GreaterOrEqual(b, 0f);
                Assert.LessOrEqual(b, 1f);
            }
            var latency = rt.LatencyStats(SeatedHandSide.Right);
            Assert.AreEqual(11, latency.Count,
                "every connected tick observed a source->consumer pair");
            Assert.AreEqual(0.0, latency.MeanS, 1e-6,
                "the simulated source stamps consumer-time frames, so " +
                "the pipeline delay is ~0 — an honest measurement");
            Assert.AreEqual(11, rt.LatencyStats(SeatedHandSide.Left).Count,
                "the other hand is tracked separately");
        }
    }
}
