using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H07-022: bounded reorder/resample/dropout/reacquisition buffer
    /// over canonical frames. Spec matrix: 60/90/120 Hz variable rate,
    /// duplicate timestamps, time reversal, dropout, segment reset; metrics:
    /// predicted frames never labelled measured, bounded latency documented,
    /// fixed traces reproduce exactly.
    /// </summary>
    public class GLM_H07_022Tests
    {
        static bool Push(CanonicalFrameBuffer b, double t, ulong seq, float x = 0.1f, bool measured = true,
            string provenance = "device")
        {
            return b.Push(new Pose(new Vector3(x, 0, 0), Quaternion.identity), t, provenance, seq, measured);
        }

        [Test]
        public void VariableRates_60_90_120Hz_AllBuffered()
        {
            var b = new CanonicalFrameBuffer();
            double[] periods = { 1.0 / 60, 1.0 / 90, 1.0 / 120 };
            double t = 0;
            ulong seq = 1;
            for (int i = 0; i < 30; i++)
            {
                t += periods[i % 3];
                Assert.IsTrue(Push(b, t, seq++), "mixed-rate frame {0} accepted", i);
            }
            Assert.AreEqual(30, b.Count, "all frames buffered within capacity");
        }

        [Test]
        public void DuplicateTimestamp_LaterSequenceReplaces()
        {
            var b = new CanonicalFrameBuffer();
            Assert.IsTrue(Push(b, 1.0, 1, x: 0.1f));
            Assert.IsTrue(Push(b, 1.0, 2, x: 0.5f), "same timestamp, later sequence = source correction");

            var s = b.Sample(1.0);
            Assert.AreEqual(CanonicalFrameBuffer.Labels.Exact, s.Label);
            Assert.AreEqual(0.5f, s.Pose.position.x, 1e-6f, "the corrected frame wins the slot");
            Assert.AreEqual(2ul, s.AnchorSequence);
        }

        [Test]
        public void TimeReversal_Refused_BufferUntouched()
        {
            var b = new CanonicalFrameBuffer();
            Assert.IsTrue(Push(b, 1.0, 1));
            Assert.IsTrue(Push(b, 2.0, 2));
            Assert.IsFalse(Push(b, 1.5, 3), "time reversal inside a segment is refused");
            Assert.AreEqual(2, b.Count, "the buffer is untouched after the refusal");
            var s = b.Sample(2.0);
            Assert.AreEqual(CanonicalFrameBuffer.Labels.Exact, s.Label);
        }

        [Test]
        public void Dropout_SampleBeyondNewest_IsHeldAndNeverMeasured()
        {
            var b = new CanonicalFrameBuffer();
            b.Push(new Pose(new Vector3(0.1f, 0, 0), Quaternion.identity), 1.0, "device", 1, measured: true);

            var held = b.Sample(5.0);
            Assert.AreEqual(CanonicalFrameBuffer.Labels.Held, held.Label);
            Assert.AreEqual(0.1f, held.Pose.position.x, 1e-6f, "held replays the newest frame");
            Assert.IsFalse(held.Measured, "METRIC: predicted/held frames are never labelled measured");
            Assert.AreEqual(1ul, held.AnchorSequence, "bounded latency anchors at the newest real frame");
        }

        [Test]
        public void Interpolation_BetweenFrames_LabelledNotMeasured()
        {
            var b = new CanonicalFrameBuffer();
            b.Push(new Pose(new Vector3(0, 0, 0), Quaternion.identity), 1.0, "device", 1, measured: true);
            b.Push(new Pose(new Vector3(1, 0, 0), Quaternion.identity), 2.0, "device", 2, measured: true);

            var mid = b.Sample(1.5);
            Assert.AreEqual(CanonicalFrameBuffer.Labels.Interpolated, mid.Label);
            Assert.AreEqual(0.5f, mid.Pose.position.x, 1e-5f, "interpolated halfway between the anchors");
            Assert.IsFalse(mid.Measured, "METRIC: interpolated frames are never labelled measured");
            Assert.AreEqual(0.5, mid.Alpha, 1e-9);

            // an exact frame keeps its own measured flag
            var exact = b.Sample(1.0);
            Assert.AreEqual(CanonicalFrameBuffer.Labels.Exact, exact.Label);
            Assert.IsTrue(exact.Measured, "an exact measured frame stays measured");
        }

        [Test]
        public void SegmentReset_ClearsWindow_NewSourceStartsFresh()
        {
            var b = new CanonicalFrameBuffer();
            b.Push(new Pose(new Vector3(0.1f, 0, 0), Quaternion.identity), 10.0, "device-a", 1, true);
            b.Push(new Pose(new Vector3(0.1f, 0, 0), Quaternion.identity), 10.1, "device-a", 2, true);

            b.Reset();
            Assert.AreEqual(1, b.Segment);
            Assert.AreEqual(0, b.Count, "the window is cleared for reacquisition");

            // the new source starts at its OWN (earlier) timestamps
            Assert.IsTrue(Push(b, 1.0, 3, x: 0.9f), "the new source's own clock is accepted after reset");
            var s = b.Sample(1.0);
            Assert.AreEqual(CanonicalFrameBuffer.Labels.Exact, s.Label);
            Assert.AreEqual(0.9f, s.Pose.position.x, 1e-6f);
        }

        [Test]
        public void BoundedCapacity_OldestEvicted_LatencyDocumented()
        {
            var b = new CanonicalFrameBuffer(capacity: 4);
            for (int i = 0; i < 10; i++)
                Assert.IsTrue(Push(b, 1.0 + i * 0.1, (ulong)(i + 1)));
            Assert.AreEqual(4, b.Count, "the buffer stays bounded at capacity");

            // before the oldest buffered frame: None (evicted history is gone)
            var evicted = b.Sample(1.05);
            Assert.AreEqual(CanonicalFrameBuffer.Labels.None, evicted.Label,
                "history beyond capacity is gone: documented bounded latency");
            // the newest is still exact
            var newest = b.Sample(1.9);
            Assert.AreEqual(CanonicalFrameBuffer.Labels.Exact, newest.Label);
        }

        [Test]
        public void Determinism_FixedTrace_ReproducesExactly()
        {
            var a = new CanonicalFrameBuffer();
            var b = new CanonicalFrameBuffer();
            foreach (var buf in new[] { a, b })
            {
                buf.Push(new Pose(new Vector3(0, 0, 0), Quaternion.identity), 1.0, "device", 1, true);
                buf.Push(new Pose(new Vector3(1, 0, 0), Quaternion.identity), 2.0, "device", 2, true);
                buf.Push(new Pose(new Vector3(2, 0, 0), Quaternion.identity), 3.0, "device", 3, true);
            }

            double[] probes = { 1.0, 1.25, 1.75, 2.5, 3.5 };
            foreach (var t in probes)
            {
                var sa = a.Sample(t);
                var sb = b.Sample(t);
                Assert.AreEqual(sa.Label, sb.Label, "label identical at t={0}", t);
                Assert.AreEqual(sa.Pose.position.x, sb.Pose.position.x, 1e-6f);
                Assert.AreEqual(sa.Measured, sb.Measured);
                Assert.AreEqual(sa.AnchorSequence, sb.AnchorSequence);
            }
        }

        [Test]
        public void NonFiniteTimestamp_Refused()
        {
            var b = new CanonicalFrameBuffer();
            Assert.IsFalse(b.Push(new Pose(), double.NaN, "device", 1, true));
            Assert.IsFalse(b.Push(new Pose(), double.PositiveInfinity, "device", 2, true));
        }
    }
}
