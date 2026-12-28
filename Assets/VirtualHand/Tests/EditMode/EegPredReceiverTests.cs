using System;
using System.Net;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using NUnit.Framework;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class EegPredReceiverTests
    {
        const string First = "{\"v\":1,\"session\":\"fixture-A\",\"trial\":\"009-003\"," +
            "\"device\":\"ofner-gdf\",\"build\":\"b05-v1\",\"side\":\"right\",\"clock\":\"gdf_samples\"," +
            "\"sample\":5120,\"hz\":512,\"mono_ns\":10000000000,\"seq\":1,\"unit\":\"score01\"," +
            "\"quality\":\"ok\",\"origin\":\"historical\",\"nature\":\"inferred\",\"assist\":\"none\"," +
            "\"source\":\"PRED\",\"mode\":\"cued\",\"command\":\"CLOSE\",\"score\":0.60}";
        static string Second => First.Replace("009-003", "009-004").Replace("\"seq\":1", "\"seq\":2")
            .Replace("5120", "40960").Replace("10000000000", "80000000000");
        static long At(double seconds) => (long)(seconds * EegPredClock.Frequency);

        [TestCase(true)]
        [TestCase(false)]
        public void LocalClockRollbackInvalidatesIntentAndRejectsUntilCaughtUp(bool shared)
        {
            var stream = new EegPredStream(shared);
            Assert.True(stream.Receive(First, At(10)).accepted);
            stream.Tick(At(11.5));
            stream.Tick(At(10.5));
            Assert.IsNull(stream.Current);
            string next = Second.Replace("80000000000", "11000000000");
            var early = stream.Receive(next, At(11));
            Assert.False(early.accepted);
            Assert.AreEqual("clock_regression", early.reason);
            Assert.IsNull(stream.Current);
            Assert.True(stream.Receive(next, At(11.6)).accepted);
        }

        [Test]
        public void ValidPacketExpiresWithoutRebasingOrLosingNextTrial()
        {
            var stream = new EegPredStream();
            var ack = stream.Receive(First, At(10.5));
            Assert.IsTrue(ack.accepted);
            Assert.AreEqual(5120, ack.sample);
            Assert.AreEqual(10000000000, ack.mono_ns);
            Assert.AreEqual(At(10.5), ack.rx_ticks);
            Assert.AreEqual("CLOSE", stream.Current);
            stream.Tick(At(12));
            Assert.IsNull(stream.Current);
            Assert.IsTrue(stream.Receive(Second, At(80)).accepted);
        }

        [TestCase("CLOSE", "REST", "0.60")]
        [TestCase("CLOSE", "REJECT", "0.59")]
        public void NeutralAndAbstentionCancelExistingIntent(string from, string to, string score)
        {
            var stream = new EegPredStream();
            stream.Receive(First, At(10));
            string next = Second.Replace("80000000000", "11000000000").Replace(from, to).Replace("0.60", score);
            Assert.IsTrue(stream.Receive(next, At(11)).accepted);
            Assert.IsNull(stream.Current);
        }

        [TestCase("\"v\":1", "\"v\":2")]
        [TestCase("\"v\":1", "\"v\":1,\"v\":1")]
        [TestCase("\"v\":1", "\"v\":1,\"truth\":\"OPEN\"")]
        [TestCase("\"v\":1", "\"v\":1,\"eeg\":[1,2,3]")]
        [TestCase("PRED", "CUE")]
        [TestCase("historical", "live")]
        [TestCase("ok", "dropped")]
        [TestCase("right", "left")]
        [TestCase("ofner-gdf", "other")]
        [TestCase("0.60", "0.599")]
        [TestCase("0.60", "1.01")]
        [TestCase("0.60", "\"0.60\"")]
        [TestCase("0.60", "NaN")]
        [TestCase("0.60", "1e999")]
        [TestCase("CLOSE", "REJECT")]
        [TestCase("CLOSE", "MOVE")]
        [TestCase("10000000000", "8000000000")]
        [TestCase("10000000000", "11000000000")]
        public void MalformedOrStaleDataCannotStartMotion(string from, string to)
        {
            var stream = new EegPredStream();
            Assert.IsFalse(stream.Receive(First.Replace(from, to), At(10)).accepted);
            Assert.IsNull(stream.Current);
            Assert.IsTrue(stream.Receive(First, At(10)).accepted);
        }

        [TestCase("009-004", "009-003")]
        [TestCase("fixture-A", "fixture-B")]
        [TestCase("cued", "async")]
        [TestCase("40960", "5120")]
        [TestCase("40960", "5119")]
        [TestCase("\"seq\":2", "\"seq\":1")]
        [TestCase("\"seq\":2", "\"seq\":3")]
        public void RejectReorderedOrMixedStream(string from, string to)
        {
            var stream = new EegPredStream();
            Assert.IsTrue(stream.Receive(First, At(10)).accepted);
            Assert.IsFalse(stream.Receive(Second.Replace(from, to), At(80)).accepted);
            Assert.IsNull(stream.Current);
            Assert.IsTrue(stream.Receive(Second, At(80)).accepted);
        }

        static EegPredStream AtDwell(bool shared = true)
        {
            var stream = new EegPredStream(shared);
            for (int i = 0; i <= 9; i++) Assert.IsFalse(stream.Gaze.Observe(1, 9 + i * .1));
            Assert.IsTrue(stream.Receive(First, At(10)).accepted);
            return stream;
        }

        [Test]
        public void DwellAndFreshnessMustBothHoldAtConfirmation()
        {
            var g=new EegPredGaze();
            for(int i=0;i<=16;i++)Assert.False(g.Observe(7,1+i*.05));
            g.Bind(true,1.82,1.83);
            Assert.True(g.Observe(7,1.90));
            Assert.AreEqual(7,g.ConfirmedTarget);
            g.Expire(2.06);
            Assert.Zero(g.ConfirmedTarget);
            for(int i=0;i<20;i++)Assert.False(g.Observe(7,3+i*.05));
            g.Bind(true,3.81,3.95);
            Assert.False(g.Observe(7,4.02)); // receipt fresh, CLOSE itself stale
            g.Bind(true,4.03,4.04);
            Assert.False(g.Observe(7,4.02)); // duplicate sample
            Assert.Zero(g.ConfirmedTarget);
            g.Bind(true,double.NaN,4.04);
            Assert.False(g.Observe(7,4.06));
        }

        [Test]
        public void HistoricalCloseWithoutOpenXrOrAClockCannotArmAnything()
        {
            var g=new EegPredGaze();
            g.Bind(true,1.0,1.01);
            for(int i=0;i<26;i++)Assert.False(g.Observe(3,1.02+i*.05));
            g.Bind(false,2.32,2.33);
            Assert.False(g.Observe(3,2.34));
            Assert.Zero(g.ConfirmedTarget);
        }

        [Test]
        public void OneConfirmationPerUninterruptedFixation()
        {
            var stream = AtDwell();
            Assert.IsTrue(stream.Gaze.Observe(1, 10.01));
            Assert.AreEqual(1, stream.Gaze.ConfirmedTarget);
            stream.Gaze.Bind(true, 10.02, 10.03);
            Assert.IsFalse(stream.Gaze.Observe(1, 10.04));
        }

        [TestCase(0, 10.01)]
        [TestCase(2, 10.01)]
        [TestCase(1, 10.20)]
        [TestCase(1, 9.8)]
        public void LossSwitchGapOrReplayCancelsEvenIfTargetReturns(int hit, double now)
        {
            var stream = AtDwell();
            Assert.IsFalse(stream.Gaze.Observe(hit, now));
            for (int i = 1; i <= 12; i++) Assert.IsFalse(stream.Gaze.Observe(1, now + i * .1));
            Assert.AreEqual(0, stream.Gaze.ConfirmedTarget);
        }

        [Test]
        public void NoDwellUncalibratedClockOrDuplicateCannotConfirm()
        {
            var stream = new EegPredStream();
            stream.Gaze.Observe(1, 9.99);
            Assert.IsTrue(stream.Receive(First, At(10)).accepted);
            for (int i = 1; i <= 10; i++) Assert.IsFalse(stream.Gaze.Observe(1, 10 + i * .1));
            Assert.IsFalse(AtDwell(false).Gaze.Observe(1, 10.01));
            stream = AtDwell();
            Assert.IsFalse(stream.Receive(First, At(10.01)).accepted);
            Assert.IsNull(stream.Current);
            Assert.IsFalse(stream.Gaze.Observe(1, 10.02));
        }

        [Test]
        public void CannotBindWildcardOrMixLoopbackWithNetwork()
        {
            Assert.Throws<ArgumentException>(() => new EegPredReceiver(51205, IPAddress.Any));
            Assert.Throws<ArgumentException>(() => new EegPredReceiver(51205, IPAddress.Parse("192.0.2.1")));
        }
    }
}
