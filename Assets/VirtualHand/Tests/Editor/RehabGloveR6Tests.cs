// Rehab glove module r6 acceptance: active-participation analysis.
// Pure EditMode — constructed tick sequences with known work splits.
// The participation index is a descriptive software number; tests
// verify the accounting, the lane-neutral motion input, the optional
// EMG co-statistics seam and the error paths.
using System;
using NUnit.Framework;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR6Tests
    {
        static GloveFrame Frame(double timeS, params float[] bend)
        {
            return new GloveFrame
            {
                Hand = SeatedHandSide.Right,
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
        public void Participation_SplitsWorkByAssistFlag()
        {
            var analyzer = new GloveParticipationAnalyzer(
                SeatedHandSide.Right);
            // 0..1s: player moves all five fingers 0.5 (work 2.5/s)
            analyzer.Observe(Frame(0.0, 0f, 0f, 0f, 0f, 0f), false);
            analyzer.Observe(Frame(1.0, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f),
                false);
            // 1..2s: device drives the same motion
            analyzer.Observe(Frame(2.0, 1f, 1f, 1f, 1f, 1f), true);
            var m = analyzer.Build();
            Assert.AreEqual(2.5, m.ActiveWork, 1e-9);
            Assert.AreEqual(2.5, m.AssistedWork, 1e-9);
            Assert.AreEqual(0.5f, m.ParticipationIndex, 1e-5f,
                "half of the observed work was active");
            Assert.AreEqual(0.5f, m.AssistTimeRatio, 1e-5f,
                "the device assisted for half of the session");
            Assert.AreEqual(2.0, m.DurationS, 1e-9);
        }

        [Test]
        public void Participation_TimeWeighting_FavorsLongTicks()
        {
            var analyzer = new GloveParticipationAnalyzer(
                SeatedHandSide.Right);
            // same |dbend| per tick, but the assisted stretch lasts 9x
            analyzer.Observe(Frame(0.0, 0f, 0f, 0f, 0f, 0f), false);
            analyzer.Observe(Frame(1.0, 0.2f, 0f, 0f, 0f, 0f), false);
            analyzer.Observe(Frame(10.0, 0.4f, 0f, 0f, 0f, 0f), true);
            var m = analyzer.Build();
            Assert.AreEqual(0.2, m.ActiveWork, 1e-6,
                "float bends carry ~3e-9 quantization");
            Assert.AreEqual(1.8, m.AssistedWork, 1e-6,
                "work is duration-weighted: 0.2 bend over 9s");
            Assert.AreEqual(0.2f / 2.0f, m.ParticipationIndex, 1e-5f);
        }

        [Test]
        public void Participation_AllActive_AndAllAssisted()
        {
            var solo = new GloveParticipationAnalyzer(
                SeatedHandSide.Right);
            solo.Observe(Frame(0.0, 0f, 0f, 0f, 0f, 0f), false);
            solo.Observe(Frame(1.0, 1f, 1f, 1f, 1f, 1f), false);
            Assert.AreEqual(1f, solo.Build().ParticipationIndex, 1e-6f,
                "motion without any assistance is fully active");

            var driven = new GloveParticipationAnalyzer(
                SeatedHandSide.Right);
            driven.Observe(Frame(0.0, 0f, 0f, 0f, 0f, 0f), true);
            driven.Observe(Frame(1.0, 1f, 1f, 1f, 1f, 1f), true);
            Assert.AreEqual(0f, driven.Build().ParticipationIndex, 1e-6f,
                "fully device-driven motion has no active share");
        }

        [Test]
        public void EmgProxy_CoStatisticsOnly_NeverIntoIndex()
        {
            var withEmg = new GloveParticipationAnalyzer(
                SeatedHandSide.Right);
            withEmg.Observe(Frame(0.0, 0f, 0f, 0f, 0f, 0f), false,
                0.2);
            withEmg.Observe(Frame(1.0, 0.5f, 0f, 0f, 0f, 0f), false,
                0.8);
            var m = withEmg.Build();
            Assert.AreEqual(0.5, m.MeanEmgActivation, 1e-9,
                "the EMG seam averages the provided proxy values");
            Assert.AreEqual(2, m.EmgSampleCount);

            var withoutEmg = new GloveParticipationAnalyzer(
                SeatedHandSide.Right);
            withoutEmg.Observe(Frame(0.0, 0f, 0f, 0f, 0f, 0f), false);
            withoutEmg.Observe(Frame(1.0, 0.5f, 0f, 0f, 0f, 0f), false);
            Assert.AreEqual(-1.0, withoutEmg.Build().MeanEmgActivation,
                "absent EMG input is reported as -1, never as zero");

            // same motion, same index with or without the proxy
            Assert.AreEqual(withEmg.Build().ParticipationIndex,
                withoutEmg.Build().ParticipationIndex, 1e-6f,
                "EMG co-statistics must not alter the index until the " +
                "P2 fusion algorithm exists");
        }

        [Test]
        public void ErrorPaths_HandMismatch_Rewind_BadEmg_Null()
        {
            var analyzer = new GloveParticipationAnalyzer(
                SeatedHandSide.Right);
            Assert.Throws<ArgumentNullException>(() =>
                analyzer.Observe(null, false));
            Assert.Throws<ArgumentException>(() =>
                analyzer.Observe(
                    new GloveFrame
                    {
                        Hand = SeatedHandSide.Left,
                        Bend = new float[5],
                    },
                    false),
                "a right-hand analyzer rejects left-hand ticks");
            analyzer.Observe(Frame(1.0, 0f, 0f, 0f, 0f, 0f), false);
            Assert.Throws<ArgumentException>(() =>
                analyzer.Observe(Frame(0.5, 0f, 0f, 0f, 0f, 0f), false),
                "ticks must be sequential in time");
            Assert.Throws<ArgumentException>(() =>
                analyzer.Observe(Frame(2.0, 0f, 0f, 0f, 0f, 0f), false,
                    1.5),
                "an EMG proxy outside 0..1 is rejected");
        }
    }
}
