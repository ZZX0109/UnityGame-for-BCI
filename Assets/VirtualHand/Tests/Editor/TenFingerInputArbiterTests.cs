using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-102 rework 2: episode-aware ten-finger arbitration with
    /// terminal-time validation and episode-reference text bridging. Stale
    /// and causally-impossible terminals never consume a hold; text bridging
    /// is replay-proof and fabrication-proof.
    /// </summary>
    public class TenFingerInputArbiterTests
    {
        private TenFingerInputArbiter arbiter;

        [SetUp]
        public void SetUp()
        {
            arbiter = new TenFingerInputArbiter();
        }

        // ------------------------------------------------------------------
        // Episode identity + coverage (r1 semantics preserved)
        // ------------------------------------------------------------------

        [Test]
        public void EpisodesHaveUniqueIdsAndInjectedTimes()
        {
            var first = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.1);
            var second = arbiter.Press(KeyboardLab.Finger.RightIndex, 'J', 0.4);
            Assert.IsTrue(first.Granted);
            Assert.IsTrue(second.Granted);
            Assert.Greater(second.EpisodeId, first.EpisodeId);

            var snapshot = arbiter.HoldSnapshot();
            Assert.AreEqual(2, snapshot.Length);
            Assert.AreEqual(0.1, snapshot[0].AcquiredTimeSeconds, 1e-6f);
        }

        [Test]
        public void StaleReleaseCannotTerminateReacquiredHold()
        {
            var first = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.1);
            char released;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            Assert.IsTrue(arbiter.Release(KeyboardLab.Finger.LeftIndex, first.EpisodeId, 0.3, out released, out refusal));

            var reacquired = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.5);
            Assert.IsTrue(reacquired.Granted);

            // The late duplicate of episode 1's terminal arrives:
            Assert.IsFalse(arbiter.Release(KeyboardLab.Finger.LeftIndex, first.EpisodeId, 0.7, out released, out refusal));
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.StaleEpisode, refusal);
            Assert.AreEqual(1, arbiter.ActiveHoldCount, "re-acquired hold survives");

            Assert.IsTrue(arbiter.Release(KeyboardLab.Finger.LeftIndex, reacquired.EpisodeId, 0.9, out released, out refusal));
        }

        // ------------------------------------------------------------------
        // r2 core: terminal time validation
        // ------------------------------------------------------------------

        [Test]
        public void ReleaseRejectsNonFiniteTime()
        {
            var press = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.1);
            char released;
            var refusal = TenFingerInputArbiter.RefusalReason.None;

            Assert.IsFalse(arbiter.Release(KeyboardLab.Finger.LeftIndex, press.EpisodeId, double.NaN, out released, out refusal));
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.InvalidTerminalTime, refusal);

            Assert.IsFalse(arbiter.Release(KeyboardLab.Finger.LeftIndex, press.EpisodeId, double.PositiveInfinity, out released, out refusal));
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.InvalidTerminalTime, refusal);

            Assert.AreEqual(1, arbiter.ActiveHoldCount, "invalid terminals leave the hold untouched");
        }

        [Test]
        public void ReleaseRejectsTimeBeforeAcquisition()
        {
            var press = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 1.0);
            char released;
            var refusal = TenFingerInputArbiter.RefusalReason.None;

            // Terminal pre-dates acquisition: causally impossible.
            Assert.IsFalse(arbiter.Release(KeyboardLab.Finger.LeftIndex, press.EpisodeId, 0.5, out released, out refusal));
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.InvalidTerminalTime, refusal);
            Assert.AreEqual(1, arbiter.ActiveHoldCount);

            // A causally valid terminal still works afterwards.
            Assert.IsTrue(arbiter.Release(KeyboardLab.Finger.LeftIndex, press.EpisodeId, 1.5, out released, out refusal));
            Assert.AreEqual('F', released);
        }

        // ------------------------------------------------------------------
        // r2 core: replay-proof / fabrication-proof text bridging
        // ------------------------------------------------------------------

        [Test]
        public void EpisodeReferenceBridgeTypesEachEpisodeOnce()
        {
            var press = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.1);
            var buffer = new KeyboardTextBuffer();

            int typed = arbiter.TypeGrantedPresses(new List<long> { press.EpisodeId }, buffer);
            Assert.AreEqual(1, typed);
            Assert.AreEqual("F", buffer.Text);

            // Replaying the same episode id types nothing more.
            typed = arbiter.TypeGrantedPresses(new List<long> { press.EpisodeId }, buffer);
            Assert.AreEqual(0, typed);
            Assert.AreEqual("F", buffer.Text, "replayed grant must not double-type");
        }

        [Test]
        public void FabricatedEpisodeIdsTypeNothing()
        {
            var buffer = new KeyboardTextBuffer();
            // Caller never pressed anything: fabricated ids must not type.
            int typed = arbiter.TypeGrantedPresses(new List<long> { 1, 2, 3 }, buffer);
            Assert.AreEqual(0, typed);
            Assert.AreEqual("", buffer.Text);
        }

        [Test]
        public void ReleasedEpisodesRemainBridgableExactlyOnce()
        {
            var press = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.1);
            char released;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            Assert.IsTrue(arbiter.Release(KeyboardLab.Finger.LeftIndex, press.EpisodeId, 0.2, out released, out refusal));

            var buffer = new KeyboardTextBuffer();
            Assert.AreEqual(1, arbiter.TypeGrantedPresses(new List<long> { press.EpisodeId }, buffer));
            Assert.AreEqual(0, arbiter.TypeGrantedPresses(new List<long> { press.EpisodeId }, buffer));
            Assert.AreEqual("F", buffer.Text);
        }

        // ------------------------------------------------------------------
        // Counters (r1 semantics, extended denominator)
        // ------------------------------------------------------------------

        [Test]
        public void CountersSumToTotalRequestDenominator()
        {
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.1);
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.2);   // refused: holding
            arbiter.Press(KeyboardLab.Finger.LeftIndex, '1', 0.3);   // refused: unknown key
            arbiter.Press(KeyboardLab.Finger.RightIndex, 'J', 0.4);
            char k;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            arbiter.Release(KeyboardLab.Finger.LeftIndex, 999, 0.5, out k, out refusal); // stale
            arbiter.Release(KeyboardLab.Finger.LeftIndex, double.NaN, out k, out refusal); // invalid time
            arbiter.Release(KeyboardLab.Finger.LeftIndex, 1, 0.6, out k, out refusal);   // real

            Assert.AreEqual(2, arbiter.GrantedCount);
            Assert.AreEqual(3, arbiter.RefusedCount);
            Assert.AreEqual(1, arbiter.StaleReleaseCount);
            Assert.AreEqual(1, arbiter.ReleasedCount);
            Assert.AreEqual(7, arbiter.GrantedCount + arbiter.RefusedCount + arbiter.StaleReleaseCount + arbiter.ReleasedCount,
                "granted + refused + stale + released = total event denominator");
        }

        // ------------------------------------------------------------------
        // Determinism
        // ------------------------------------------------------------------

        [Test]
        public void IdenticalSequencesProduceIdenticalOutcomes()
        {
            var a = new TenFingerInputArbiter();
            var b = new TenFingerInputArbiter();

            var ra = a.Press(KeyboardLab.Finger.LeftMiddle, 'D', 0.1);
            var rb = b.Press(KeyboardLab.Finger.LeftMiddle, 'D', 0.1);

            Assert.AreEqual(ra.Granted, rb.Granted);
            Assert.AreEqual(ra.EpisodeId, rb.EpisodeId);
            Assert.AreEqual(a.ActiveHoldCount, b.ActiveHoldCount);
        }
    }
}
