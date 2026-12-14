// Rehab glove module r7 acceptance: the assessment-chain closure —
// session classification (autonomous vs assisted) and the before/after
// comparison report. Pure EditMode with constructed tick sequences.
using System;
using NUnit.Framework;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR7Tests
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
        public void Classifier_SplitsSegmentsByAssistFlag()
        {
            var classifier = new GloveSessionClassifier(
                SeatedHandSide.Right);
            // autonomous block: 3 ticks
            classifier.Observe(Frame(0.0, 0f, 0f, 0f, 0f, 0f), false);
            classifier.Observe(Frame(0.1, 0.2f, 0f, 0f, 0f, 0f), false);
            classifier.Observe(Frame(0.2, 0.4f, 0f, 0f, 0f, 0f), false);
            // assisted block: 2 ticks
            classifier.Observe(Frame(0.3, 0.6f, 0f, 0f, 0f, 0f), true);
            classifier.Observe(Frame(0.4, 0.8f, 0f, 0f, 0f, 0f), true);
            // autonomous again: 1 tick
            classifier.Observe(Frame(0.5, 0.6f, 0f, 0f, 0f, 0f), false);

            Assert.AreEqual(3, classifier.Segments.Count,
                "A-A-A-R-R-A forms three segments");
            var first = classifier.Segments[0];
            Assert.IsFalse(first.Assisted);
            Assert.AreEqual(3, first.TickCount);
            Assert.AreEqual(0.0, first.StartS, 1e-9);
            Assert.AreEqual(0.2, first.EndS, 1e-9);
            var second = classifier.Segments[1];
            Assert.IsTrue(second.Assisted);
            Assert.AreEqual(2, second.TickCount);
            Assert.AreEqual(0.2, second.StartS, 1e-9,
                "a new segment starts at the previous tick, bridging");
            Assert.AreEqual(4, classifier.AutonomousTickCount,
                "three ticks in the first block plus the final one");
            Assert.AreEqual(2, classifier.AssistedTickCount);
        }

        [Test]
        public void Classifier_WorkShare_IgnoresIdleTicks()
        {
            var classifier = new GloveSessionClassifier(
                SeatedHandSide.Right);
            // autonomous motion: 0.5 bend on one finger
            classifier.Observe(Frame(0.0, 0f, 0f, 0f, 0f, 0f), false);
            classifier.Observe(Frame(1.0, 0.5f, 0f, 0f, 0f, 0f), false);
            // assisted but motionless: no work, must not skew the share
            classifier.Observe(Frame(2.0, 0.5f, 0f, 0f, 0f, 0f), true);
            classifier.Observe(Frame(3.0, 0.5f, 0f, 0f, 0f, 0f), true);
            Assert.AreEqual(1f, classifier.AutonomousWorkShare(), 1e-5f,
                "all observed work was autonomous");
        }

        [Test]
        public void Classifier_CsvBlock_ListsEverySegment()
        {
            var classifier = new GloveSessionClassifier(
                SeatedHandSide.Right);
            classifier.Observe(Frame(0.0, 0f, 0f, 0f, 0f, 0f), false);
            classifier.Observe(Frame(1.0, 0.5f, 0f, 0f, 0f, 0f), false);
            classifier.Observe(Frame(2.0, 1f, 0f, 0f, 0f, 0f), true);
            var csv = classifier.BuildCsv();
            var lines = csv.TrimEnd().Split('\n');
            Assert.AreEqual(3, lines.Length, "header + 2 segments");
            Assert.IsTrue(lines[0].StartsWith("segment,assisted,",
                StringComparison.Ordinal));
            Assert.IsTrue(lines[1].Contains("autonomous"));
            Assert.IsTrue(lines[2].Contains("assisted"));
        }

        [Test]
        public void Classifier_ErrorPaths()
        {
            var classifier = new GloveSessionClassifier(
                SeatedHandSide.Right);
            Assert.Throws<ArgumentNullException>(() =>
                classifier.Observe(null, false));
            Assert.Throws<ArgumentException>(() =>
                classifier.Observe(
                    new GloveFrame
                    {
                        Hand = SeatedHandSide.Left,
                        Bend = new float[5],
                    }, false));
            classifier.Observe(Frame(1.0, 0f, 0f, 0f, 0f, 0f), false);
            Assert.Throws<ArgumentException>(() =>
                classifier.Observe(Frame(0.5, 0f, 0f, 0f, 0f, 0f), false),
                "ticks must be sequential in time");
        }

        [Test]
        public void ComparisonReport_DeltaTable()
        {
            var before = new GlovePerformanceMetrics
            {
                Rom = new[] { 0.4f, 0.3f, 0.2f, 0.1f, 0f },
                MeanSpeed = new[] { 0.5f, 0.4f, 0.3f, 0.2f, 0.1f },
                Stability = new[] { 0.6f, 0.7f, 0.8f, 0.9f, 1f },
                Individuation = 0.2f,
            };
            var after = new GlovePerformanceMetrics
            {
                Rom = new[] { 0.6f, 0.3f, 0.2f, 0.1f, 0f },
                MeanSpeed = new[] { 0.7f, 0.4f, 0.3f, 0.2f, 0.1f },
                Stability = new[] { 0.8f, 0.7f, 0.8f, 0.9f, 1f },
                Individuation = 0.35f,
            };
            var csv = GloveComparisonReport.BuildCsv(before, after);
            var lines = csv.TrimEnd().Split('\n');
            Assert.AreEqual(7, lines.Length,
                "header + 5 finger rows + 1 individuation summary");
            Assert.IsTrue(lines[0].Contains("rom_delta"));
            // thumb row: rom 0.4->0.6 (+0.2), speed 0.5->0.7 (+0.2),
            // stability 0.6->0.8 (+0.2)
            Assert.IsTrue(lines[1].StartsWith("Thumb,", StringComparison.Ordinal));
            Assert.IsTrue(lines[1].Contains("0.6000"));
            Assert.IsTrue(lines[1].Contains("0.2000"));
            // individuation summary row (last line, after the 5 fingers)
            Assert.IsTrue(lines[6].StartsWith("individuation,",
                StringComparison.Ordinal));
            Assert.IsTrue(lines[6].Contains("0.1500"));
        }

        [Test]
        public void ComparisonReport_RejectsMismatchedInputs()
        {
            Assert.Throws<ArgumentException>(() =>
                GloveComparisonReport.BuildCsv(
                    new GlovePerformanceMetrics(),
                    new GlovePerformanceMetrics
                    {
                        Rom = new float[5],
                        MeanSpeed = new float[5],
                        Stability = new float[5],
                    }),
                "unbuilt metrics are rejected");
            Assert.Throws<ArgumentException>(() =>
                GloveComparisonReport.BuildCsv(
                    new GlovePerformanceMetrics
                    {
                        Rom = new float[5],
                        MeanSpeed = new float[5],
                        Stability = new float[5],
                    },
                    new GlovePerformanceMetrics
                    {
                        Rom = new float[3],
                        MeanSpeed = new float[3],
                        Stability = new float[3],
                    }),
                "finger count mismatch is rejected");
        }
    }
}
