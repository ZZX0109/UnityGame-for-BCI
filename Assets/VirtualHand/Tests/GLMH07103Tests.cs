using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Experiments.Tracking;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H07-103 targeted tests: the TrackingLab driver replays synthetic
    /// fixtures through the EXISTING filter + supervisor entries and the
    /// three acceptance metrics hold: zero cross-talk, valid+refused+missing
    /// == input frames per side, and long-replay recomputability.
    /// </summary>
    public class GLMH07103Tests
    {
        static TrackingLabDriver NewDriver()
        {
            var go = new GameObject("lab");
            return go.AddComponent<TrackingLabDriver>();
        }

        static void AddFrame(TrackingLabDriver d, double t, bool measured, string src,
            Vector3 lPos, Vector3 rPos)
        {
            d.left.Frames.Add(new TrackingLabDriver.ReplayFrame
            {
                TimeSeconds = t, Measured = measured, TruthPosition = lPos,
                InputPosition = lPos, InputRotation = Quaternion.identity,
                Valid = measured, SourceCode = src,
            });
            d.right.Frames.Add(new TrackingLabDriver.ReplayFrame
            {
                TimeSeconds = t, Measured = measured, TruthPosition = rPos,
                InputPosition = rPos, InputRotation = Quaternion.identity,
                Valid = measured, SourceCode = src,
            });
        }

        [Test]
        public void ThreeBucketInvariant_HoldsPerSide()
        {
            var d = NewDriver();
            double t = 0;
            for (int i = 0; i < 50; i++) { AddFrame(d, t, true, "m",
                new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f)); t += 0.0166; }
            for (int i = 0; i < 5; i++) { AddFrame(d, t, false, "l",
                Vector3.zero, Vector3.zero); t += 0.0166; }
            for (int i = 0; i < 10; i++) { AddFrame(d, t, true, "r",
                new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f)); t += 0.0166; }

            d.PlayScenario();

            Assert.AreEqual(65, d.left.Frames.Count);
            Assert.AreEqual(d.left.Frames.Count,
                d.ValidCount(SeatedHandSide.Left) + d.RefusedCount(SeatedHandSide.Left) +
                d.MissingCount(SeatedHandSide.Left),
                "valid + refused + missing == input frames (left)");
            Assert.AreEqual(d.right.Frames.Count,
                d.ValidCount(SeatedHandSide.Right) + d.RefusedCount(SeatedHandSide.Right) +
                d.MissingCount(SeatedHandSide.Right),
                "valid + refused + missing == input frames (right)");
        }

        [Test]
        public void ZeroCrossTalk_SidesStaySeparate()
        {
            var d = NewDriver();
            double t = 0;
            for (int i = 0; i < 30; i++) { AddFrame(d, t, true, "m",
                new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f)); t += 0.0166; }

            d.PlayScenario();

            Assert.AreEqual(0, d.CrossTalkCount);
            foreach (var o in d.Outputs)
            {
                var expected = o.Side == SeatedHandSide.Left
                    ? new Vector3(0.1f, 1f, 0.2f) : new Vector3(-0.1f, 1f, 0.2f);
                Assert.AreEqual(expected.x, o.FilteredPosition.x, 0.05f,
                    "each side's filtered trace stays on its own anchor");
            }
        }

        [Test]
        public void RecoveryTime_IsRecomputableFromRecord()
        {
            var d = NewDriver();
            double t = 0;
            for (int i = 0; i < 20; i++) { AddFrame(d, t, true, "m",
                new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f)); t += 0.0166; }
            double lossStart = t;
            for (int i = 0; i < 10; i++) { AddFrame(d, t, false, "l",
                Vector3.zero, Vector3.zero); t += 0.0166; }
            for (int i = 0; i < 15; i++) { AddFrame(d, t, true, "r",
                new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f)); t += 0.0166; }

            d.PlayScenario();

            double expected = t - 0.0166 * 15 - lossStart; // first admitted after gap
            Assert.AreEqual(expected, d.RecoveryTimeSeconds(SeatedHandSide.Left), 0.02,
                "recovery time recomputes from the record");
            Assert.AreEqual(expected, d.RecoveryTimeSeconds(SeatedHandSide.Right), 0.02);
        }

        [Test]
        public void LongReplay_Over3000Frames_TraceAndErrorRecomputable()
        {
            var d = NewDriver();
            double t = 0;
            for (int i = 0; i < 3000; i++)
            {
                float x = 0.1f + 0.4f * (i / 3000f);
                AddFrame(d, t, true, "m", new Vector3(x, 1f, 0.2f), new Vector3(-x, 1f, 0.2f));
                t += 0.0166;
            }

            d.PlayScenario();

            Assert.GreaterOrEqual(d.Outputs.Count, 3000, "long replay length");
            // Error recomputable from the record: |filtered - truth| stored per frame.
            float maxErr = 0f;
            foreach (var o in d.Outputs)
                maxErr = Mathf.Max(maxErr, o.PositionErrorMeters);
            Assert.LessOrEqual(maxErr, 0.05f,
                "a linear sweep through the accepted filter stays within one key pitch of truth");
        }

        [Test]
        public void ScenarioSummary_IsMachineReadable()
        {
            var d = NewDriver();
            double t = 0;
            for (int i = 0; i < 10; i++) { AddFrame(d, t, true, "m",
                new Vector3(0.1f, 1f, 0.2f), new Vector3(-0.1f, 1f, 0.2f)); t += 0.0166; }
            d.PlayScenario();

            var summary = d.Summary();
            Assert.IsTrue(summary.Contains("\"crossTalk\": 0"));
            Assert.IsTrue(summary.Contains("\"valid\": 10"));
        }
    }
}
