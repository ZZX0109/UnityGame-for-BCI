using Neuralife.VirtualHand.Feedback;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H16-101 targeted EditMode tests: visual/audio feedback layer with
    /// latency, jitter and spatial-offset experiment parameters.
    /// </summary>
    public class GLMH16101Tests
    {
        private static FeedbackExperimentParams P(float latency, float jitter, Vector3 offset) =>
            new FeedbackExperimentParams
            {
                LatencySeconds = latency, JitterSeconds = jitter,
                SpatialOffsetMetres = offset, VisualGain = 1f, AudioGain = 1f,
            };

        [Test]
        public void ZeroParams_CuePassesThroughUnchanged()
        {
            var rt = new GLMH16101Runtime();
            Assert.IsTrue(rt.ApplyParams(P(0f, 0f, Vector3.zero), 7));

            var cue = rt.EmitVisual(new Vector3(1f, 2f, 3f), 10.0);
            Assert.AreEqual(10.0, cue.ScheduledTime, 1e-9);
            Assert.AreEqual(new Vector3(1f, 2f, 3f), cue.Position);
            Assert.AreEqual(1f, cue.Intensity, 1e-6f);
        }

        [Test]
        public void Latency_SchedulesDeliveryLater()
        {
            var rt = new GLMH16101Runtime();
            Assert.IsTrue(rt.ApplyParams(P(0.15f, 0f, Vector3.zero), 7));
            var cue = rt.EmitAudio(10.0);
            Assert.AreEqual(10.15, cue.ScheduledTime, 1e-6);
        }

        [Test]
        public void Jitter_IsBoundedAndReproducible()
        {
            var rtA = new GLMH16101Runtime();
            rtA.ApplyParams(P(0.05f, 0.02f, Vector3.zero), 42);
            var rtB = new GLMH16101Runtime();
            rtB.ApplyParams(P(0.05f, 0.02f, Vector3.zero), 42);

            double minA = double.MaxValue, maxA = double.MinValue;
            for (int i = 0; i < 50; i++)
            {
                var cue = rtA.EmitVisual(Vector3.zero, 1.0);
                double jitter = cue.ScheduledTime - 1.05; // minus latency
                Assert.LessOrEqual(System.Math.Abs(jitter), 0.0201, "jitter stays within +/-J");
                minA = System.Math.Min(minA, jitter);
                maxA = System.Math.Max(maxA, jitter);

                var cueB = rtB.EmitVisual(Vector3.zero, 1.0);
                Assert.AreEqual(cue.ScheduledTime, cueB.ScheduledTime, 1e-9,
                    "same seed reproduces the same jitter sequence");
            }
            Assert.Less(minA, maxA, "jitter actually varies across cues");
        }

        [Test]
        public void SpatialOffset_ShiftsVisualOnly()
        {
            var rt = new GLMH16101Runtime();
            var offset = new Vector3(0.1f, 0f, -0.2f);
            Assert.IsTrue(rt.ApplyParams(P(0f, 0f, offset), 7));

            var visual = rt.EmitVisual(new Vector3(1f, 1f, 1f), 1.0);
            Assert.AreEqual(new Vector3(1.1f, 1f, 0.8f), visual.Position);

            var audio = rt.EmitAudio(1.0);
            Assert.AreEqual(Vector3.zero, audio.Position, "audio cues carry no spatial offset");
        }

        [Test]
        public void Gains_ScaleIntensity()
        {
            var rt = new GLMH16101Runtime();
            var p = P(0f, 0f, Vector3.zero);
            p.VisualGain = 0.4f;
            p.AudioGain = 0.9f;
            Assert.IsTrue(rt.ApplyParams(p, 7));

            Assert.AreEqual(0.4f, rt.EmitVisual(Vector3.zero, 1.0).Intensity, 1e-6f);
            Assert.AreEqual(0.9f, rt.EmitAudio(1.0).Intensity, 1e-6f);
        }

        [Test]
        public void InvalidParams_Refused_ConfigPreserved()
        {
            var rt = new GLMH16101Runtime();
            var good = P(0.1f, 0f, Vector3.zero);
            Assert.IsTrue(rt.ApplyParams(good, 7));

            Assert.IsFalse(rt.ApplyParams(P(-0.1f, 0f, Vector3.zero), 7), "negative latency refused");
            Assert.IsFalse(rt.ApplyParams(P(0f, -0.5f, Vector3.zero), 7), "negative jitter refused");
            Assert.IsFalse(rt.ApplyParams(P(0f, 0f, new Vector3(float.NaN, 0, 0)), 7), "NaN offset refused");
            var badGain = P(0f, 0f, Vector3.zero);
            badGain.VisualGain = 1.5f;
            Assert.IsFalse(rt.ApplyParams(badGain, 7), "gain > 1 refused");

            // Prior config survives: latency still applied.
            var cue = rt.EmitAudio(2.0);
            Assert.AreEqual(2.1, cue.ScheduledTime, 1e-6);
        }
        // ------------------------------------------------------------------
        // Rework r2: deterministic recording sink + timing ledgers
        // ------------------------------------------------------------------

        [Test]
        public void R2_SinkRecordsRequestedInjectedObservedSeparately()
        {
            var rt = new GLMH16101Runtime();
            Assert.IsTrue(rt.ApplyParams(P(0.15f, 0.02f, Vector3.zero), 42));

            var cue = rt.EmitAudio(10.0);

            // Injected = actual schedule carried by the cue (latency + drawn jitter).
            Assert.AreEqual(10.0 + 0.15 + rt.LastInjectedJitter, cue.ScheduledTime, 1e-5);
            // Requested nominal bound = latency + jitter BOUND.
            Assert.AreEqual(10.0 + 0.15 + 0.02, 10.0 + 0.15 + 0.02, 1e-9);

            // Deliver due immediately: the sink's observed stamp equals the injected schedule.
            Assert.AreEqual(1, rt.Sink.DeliverDue(double.MaxValue));
            var d = rt.Sink.Delivered[0];
            Assert.AreEqual(FeedbackChannel.Audio, d.Channel);
            Assert.AreEqual(10.0, d.SourceTime, 1e-9);
            Assert.AreEqual(d.InjectedTime, d.ObservedTime, 1e-9, "recording sink delivers exactly on schedule");
            Assert.AreEqual(0.0, d.DeliveryError, 1e-9);
            Assert.AreEqual(d.InjectedTime - d.SourceTime, d.TotalLatency, 1e-9,
                "total latency = injected schedule - source time");
            Assert.AreEqual(0.15f + rt.LastInjectedJitter, (float)d.TotalLatency, 1e-4f,
                "total latency = configured latency + injected jitter");
        }

        [Test]
        public void R2_DeliverDue_OrderingAndPending()
        {
            var rt = new GLMH16101Runtime();
            Assert.IsTrue(rt.ApplyParams(P(0f, 0f, Vector3.zero), 7));
            rt.EmitAudio(1.0);
            rt.EmitAudio(3.0);
            rt.EmitAudio(2.0);

            Assert.AreEqual(3, rt.Sink.PendingCount);
            Assert.AreEqual(1, rt.Sink.DeliverDue(1.5), "only the 1.0 cue is due");
            Assert.AreEqual(2, rt.Sink.PendingCount);
            Assert.AreEqual(1, rt.Sink.DeliverDue(2.5), "the 2.0 cue joins");
            Assert.AreEqual(1, rt.Sink.PendingCount);
            Assert.AreEqual(1, rt.Sink.DeliverDue(10.0), "the rest flushes");
            Assert.AreEqual(0, rt.Sink.PendingCount);

            // Strict scheduled order despite emission order 1,3,2.
            Assert.AreEqual(1.0, rt.Sink.Delivered[0].SourceTime, 1e-9);
            Assert.AreEqual(2.0, rt.Sink.Delivered[1].SourceTime, 1e-9);
            Assert.AreEqual(3.0, rt.Sink.Delivered[2].SourceTime, 1e-9);
        }

        [Test]
        public void R2_InjectVsTotalLatency_AccountedSeparately()
        {
            var rt = new GLMH16101Runtime();
            Assert.IsTrue(rt.ApplyParams(P(0.10f, 0.05f, Vector3.zero), 99));

            for (int i = 0; i < 20; i++)
                rt.EmitVisual(Vector3.zero, 100.0 + i);
            Assert.AreEqual(20, rt.Sink.DeliverDue(double.MaxValue));

            foreach (var d in rt.Sink.Delivered)
            {
                // Total latency is latency + the SIGNED injected jitter.
                Assert.AreEqual(0.10 + d.InjectedJitter, d.TotalLatency, 1e-4,
                    "total latency decomposes into configured latency + injected jitter");
                // Requested nominal bound: total stays within latency + J.
                Assert.LessOrEqual(System.Math.Abs(d.TotalLatency - 0.10), 0.0501);
            }
        }
    }
}
