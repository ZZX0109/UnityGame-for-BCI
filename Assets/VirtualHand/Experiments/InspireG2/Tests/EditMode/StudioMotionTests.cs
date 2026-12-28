using NUnit.Framework;

namespace Neuralife.G2.Tests
{
    // Pure local SDK simulation. No scene, devices, external files or signal process.
    public sealed class StudioMotionTests
    {
        static SignalRow Input(int sequence, string command) => new SignalRow
        {
            session = "synthetic", epoch = 3, seq = sequence, command = command, fs = 250
        };

        [Test]
        public void AcceptedIntentClosesReversesAndStops()
        {
            using var sim = new StudioMotion(1, 0, 1, null, "synthetic", 3);
            float start = sim.q[0];
            Assert.AreEqual("Received", sim.Accept(Input(1, "CLOSE"), StudioMotion.Now).result);
            sim.Tick(.025f);
            float closed = sim.q[0];
            Assert.Greater(closed, start);
            Assert.AreEqual("Received", sim.Accept(Input(2, "OPEN"), StudioMotion.Now).result);
            sim.Tick(.025f);
            Assert.Less(sim.q[0], closed);
            sim.Accept(Input(3, "REST"), StudioMotion.Now);
            var paused = (float[])sim.q.Clone();
            sim.Tick(.025f);
            CollectionAssert.AreEqual(paused, sim.q);
        }

        [TestCase("reject")]
        [TestCase("mute")]
        [TestCase("expired")]
        [TestCase("future")]
        [TestCase("epoch")]
        [TestCase("session")]
        [TestCase("duplicate")]
        [TestCase("clock")]
        public void FaultCancelsPreviousIntent(string fault)
        {
            using var sim = new StudioMotion(1, 0, 1, null, "synthetic", 3);
            Assert.AreEqual("Received", sim.Accept(Input(1, "CLOSE"), StudioMotion.Now).result);
            sim.Tick(.025f);
            var held = (float[])sim.q.Clone();
            var row = Input(fault == "duplicate" ? 1 : 2, "CLOSE");
            if (fault == "epoch") row.epoch++;
            if (fault == "session") row.session = "other";
            double due = StudioMotion.Now;
            if (fault == "expired") due -= .4;
            if (fault == "future") due += .4;
            if (fault == "clock") due = double.NaN;
            var ack = sim.Accept(row, due, fault == "reject", fault == "mute");
            Assert.AreNotEqual("Received", ack.result);
            sim.Tick(.025f);
            CollectionAssert.AreEqual(held, sim.q);
        }

        [Test]
        public void LockedArmDoesNotAdvanceOnAcceptedIntent()
        {
            using var sim = new StudioMotion(2, 2, 1, null, "synthetic", 3);
            sim.setup.armLocks = 127;
            var q = (float[])sim.drive.actual.Clone();
            Assert.AreEqual("Received", sim.Accept(Input(1, "CLOSE"), StudioMotion.Now).result);
            sim.Tick(.025f);
            CollectionAssert.AreEqual(q, sim.drive.actual);
            Assert.AreEqual("all locked", sim.arm.stop);
        }
    }
}
