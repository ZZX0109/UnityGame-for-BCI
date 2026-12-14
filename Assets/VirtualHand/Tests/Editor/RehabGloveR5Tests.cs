// Rehab glove module r5 acceptance: motion-performance analysis.
// Pure EditMode — constructed frame sequences with known metric
// values. Lane discipline: one session, one lane, one hand.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR5Tests
    {
        static GloveFrame Frame(SeatedHandSide hand, double timeS,
            GloveProvenance lane, params float[] bend)
        {
            return new GloveFrame
            {
                Hand = hand,
                TimeS = timeS,
                Provenance = lane,
                SourceId = "test",
                Bend = new[]
                {
                    bend[0], bend[1], bend[2], bend[3], bend[4],
                },
            };
        }

        [Test]
        public void Rom_TracksPerFingerRange()
        {
            var analyzer = new GlovePerformanceAnalyzer(
                SeatedHandSide.Right, GloveProvenance.Preset);
            analyzer.Observe(Frame(SeatedHandSide.Right, 0.0,
                GloveProvenance.Preset, 0.2f, 0f, 0.5f, 0f, 0f));
            analyzer.Observe(Frame(SeatedHandSide.Right, 0.1,
                GloveProvenance.Preset, 0.7f, 0f, 0.5f, 0.1f, 0f));
            analyzer.Observe(Frame(SeatedHandSide.Right, 0.2,
                GloveProvenance.Preset, 0.5f, 0.3f, 0.5f, 0f, 0f));
            var m = analyzer.Build();
            Assert.AreEqual(3, m.FrameCount);
            Assert.AreEqual(0.2, m.DurationS, 1e-9);
            Assert.AreEqual(0.5f, m.Rom[0], 1e-5f, "thumb 0.2..0.7");
            Assert.AreEqual(0.3f, m.Rom[1], 1e-5f, "index 0..0.3");
            Assert.AreEqual(0f, m.Rom[2], 1e-5f, "middle held at 0.5");
            Assert.AreEqual(0.1f, m.Rom[3], 1e-5f, "ring 0..0.1");
            Assert.AreEqual(GloveProvenance.Preset, m.Provenance,
                "the metrics describe the session's lane");
        }

        [Test]
        public void Speed_ConstantRamp_MatchesSlopeWithStableScore()
        {
            var analyzer = new GlovePerformanceAnalyzer(
                SeatedHandSide.Right, GloveProvenance.Preset);
            for (var i = 0; i <= 10; i++)
                analyzer.Observe(Frame(SeatedHandSide.Right, i * 1.0,
                    GloveProvenance.Preset, i * 0.1f, i * 0.1f,
                    i * 0.1f, i * 0.1f, i * 0.1f));
            var m = analyzer.Build();
            Assert.AreEqual(0.1f, m.MeanSpeed[0], 1e-4f,
                "0.1 bend/s ramp");
            Assert.AreEqual(1f, m.Stability[0], 1e-4f,
                "a constant-speed ramp is perfectly stable");
        }

        [Test]
        public void Individuation_FistNearZero_IndependentFingersHigh()
        {
            // synergistic fist: every finger the same trace
            var fist = new GlovePerformanceAnalyzer(
                SeatedHandSide.Left, GloveProvenance.Preset);
            for (var i = 0; i <= 20; i++)
            {
                var b = Mathf.SmoothStep(0f, 1f, i / 20f);
                fist.Observe(Frame(SeatedHandSide.Left, i * 0.1,
                    GloveProvenance.Preset, b, b, b, b, b));
            }
            var fistMetrics = fist.Build();
            Assert.LessOrEqual(fistMetrics.Individuation, 0.05f,
                "all-together motion is not individuated");

            // orthogonal sinusoids over integer periods: uncorrelated
            var spread = new GlovePerformanceAnalyzer(
                SeatedHandSide.Left, GloveProvenance.Preset);
            const int n = 200;
            for (var i = 0; i < n; i++)
            {
                var t = i * 0.05;
                spread.Observe(Frame(SeatedHandSide.Left, t,
                    GloveProvenance.Preset,
                    0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 1f * (i / (float)n)),
                    0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 2f * (i / (float)n)),
                    0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 3f * (i / (float)n)),
                    0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 4f * (i / (float)n)),
                    0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 5f * (i / (float)n))));
            }
            var spreadMetrics = spread.Build();
            Assert.GreaterOrEqual(spreadMetrics.Individuation, 0.6f,
                "distinct-frequency fingers individuate");
        }

        [Test]
        public void LaneMismatch_AndHandMismatch_Throw()
        {
            var analyzer = new GlovePerformanceAnalyzer(
                SeatedHandSide.Right, GloveProvenance.Measured);
            Assert.Throws<ArgumentException>(() => analyzer.Observe(
                Frame(SeatedHandSide.Right, 0.0, GloveProvenance.Preset,
                    0f, 0f, 0f, 0f, 0f)),
                "a MEASURED session rejects PRESET frames");
            Assert.Throws<ArgumentException>(() => analyzer.Observe(
                Frame(SeatedHandSide.Left, 0.0, GloveProvenance.Measured,
                    0f, 0f, 0f, 0f, 0f)),
                "a right-hand session rejects left-hand frames");
            Assert.Throws<ArgumentException>(() =>
            {
                analyzer.Observe(Frame(SeatedHandSide.Right, 1.0,
                    GloveProvenance.Measured, 0f, 0f, 0f, 0f, 0f));
                analyzer.Observe(Frame(SeatedHandSide.Right, 0.5,
                    GloveProvenance.Measured, 0f, 0f, 0f, 0f, 0f));
            }, "frames must be sequential in time");
            Assert.Throws<ArgumentNullException>(
                () => analyzer.Observe(null));
        }

        [Test]
        public void EmptySession_BuildsZeroedMetrics()
        {
            var analyzer = new GlovePerformanceAnalyzer(
                SeatedHandSide.Left, GloveProvenance.Assisted);
            var m = analyzer.Build();
            Assert.AreEqual(0, m.FrameCount);
            Assert.AreEqual(0.0, m.DurationS, 1e-9);
            foreach (var v in m.Rom) Assert.AreEqual(0f, v);
            Assert.AreEqual(0f, m.Individuation);
            Assert.AreEqual(GloveProvenance.Assisted, m.Provenance);
        }

        [Test]
        public void AssistedLane_SessionProducesAssistedMetrics()
        {
            // the passive/ASSISTED mode analysis path: device-driven
            // frames keep their own lane, never relabelled
            var analyzer = new GlovePerformanceAnalyzer(
                SeatedHandSide.Right, GloveProvenance.Assisted);
            for (var i = 0; i <= 10; i++)
                analyzer.Observe(Frame(SeatedHandSide.Right, i * 0.5,
                    GloveProvenance.Assisted, i * 0.1f, i * 0.1f,
                    i * 0.1f, i * 0.1f, i * 0.1f));
            var m = analyzer.Build();
            Assert.AreEqual(GloveProvenance.Assisted, m.Provenance,
                "ASSISTED in, ASSISTED out — no silent relabelling");
            Assert.AreEqual(0.2f, m.MeanSpeed[0], 1e-4f);
        }
    }
}
