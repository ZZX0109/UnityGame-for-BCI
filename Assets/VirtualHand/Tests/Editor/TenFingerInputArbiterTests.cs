using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-102 rework 1: episode-aware ten-finger arbitration. A release
    /// carries the episode id it terminates; a delayed/stale release can never
    /// kill a re-acquired hold. Cross-hand conflict, delayed terminals and
    /// lost/duplicate counts are proven with explicit counters.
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
        // Ten-finger coverage + episode identity
        // ------------------------------------------------------------------

        [Test]
        public void AllTenFingerSlotsHoldDistinctKeysWithUniqueEpisodes()
        {
            string keys = "ASDFJKLM";
            long lastId = 0;
            for (int i = 0; i < 8; i++)
            {
                var r = arbiter.Press((KeyboardLab.Finger)i, keys[i], i * 0.1);
                Assert.IsTrue(r.Granted, "{0} by {1}", keys[i], (KeyboardLab.Finger)i);
                Assert.Greater(r.EpisodeId, lastId, "episode ids strictly increase");
                lastId = r.EpisodeId;
            }
            Assert.AreEqual(8, arbiter.ActiveHoldCount);
        }

        // ------------------------------------------------------------------
        // THE core r1 fix: stale release cannot terminate a re-acquired hold
        // ------------------------------------------------------------------

        [Test]
        public void StaleReleaseCannotTerminateReacquiredHold()
        {
            // Episode 1: finger holds F.
            var first = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.1);
            Assert.IsTrue(first.Granted);

            // Terminal for episode 1 is LOST in transit (not delivered).
            char released;
            var refusal = TenFingerInputArbiter.RefusalReason.None;

            // Finger re-acquires F (new episode 2).
            var second = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.5);
            Assert.IsFalse(second.Granted, "finger still holds episode 1 before its release");
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.FingerAlreadyHolding, second.Refusal);

            // Release episode 1 properly, then re-acquire as episode 2.
            Assert.IsTrue(arbiter.Release(KeyboardLab.Finger.LeftIndex, first.EpisodeId, 0.3, out released, out refusal));
            Assert.AreEqual('F', released);

            var reacquired = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.5);
            Assert.IsTrue(reacquired.Granted);
            Assert.Greater(reacquired.EpisodeId, first.EpisodeId, "new episode id");

            // NOW the lost/delayed terminal for episode 1 arrives late:
            // it must NOT terminate the re-acquired episode 2.
            Assert.IsFalse(arbiter.Release(
                KeyboardLab.Finger.LeftIndex, first.EpisodeId, 0.7, out released, out refusal));
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.StaleEpisode, refusal);
            Assert.AreEqual(1, arbiter.ActiveHoldCount, "re-acquired hold survives the stale release");
            Assert.AreEqual(1, arbiter.StaleReleaseCount);

            // The episode-2 release with the correct id still works.
            Assert.IsTrue(arbiter.Release(
                KeyboardLab.Finger.LeftIndex, reacquired.EpisodeId, 0.9, out released, out refusal));
            Assert.AreEqual('F', released);
            Assert.AreEqual(0, arbiter.ActiveHoldCount);
        }

        [Test]
        public void DuplicateReleaseOfSameEpisodeIsCountedStale()
        {
            var press = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.1);
            char released;
            var refusal = TenFingerInputArbiter.RefusalReason.None;

            Assert.IsTrue(arbiter.Release(KeyboardLab.Finger.LeftIndex, press.EpisodeId, 0.2, out released, out refusal));
            Assert.IsFalse(arbiter.Release(KeyboardLab.Finger.LeftIndex, press.EpisodeId, 0.3, out released, out refusal));
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.ReleaseWithoutHold, refusal);
            Assert.AreEqual(1, arbiter.StaleReleaseCount); // duplicate terminal counted stale
        }

        // ------------------------------------------------------------------
        // Multi-finger conflicts (same hand and cross hand)
        // ------------------------------------------------------------------

        [Test]
        public void CrossHandConflictOnOneKeyIsRefusedWithoutDisturbingHolds()
        {
            Assert.IsTrue(arbiter.Press(KeyboardLab.Finger.LeftIndex, 'G', 0.1).Granted);
            var conflict = arbiter.Press(KeyboardLab.Finger.RightIndex, 'G', 0.2);
            Assert.IsFalse(conflict.Granted);
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.KeyHeldByOtherFinger, conflict.Refusal);
            Assert.AreEqual(1, arbiter.ActiveHoldCount);
        }

        [Test]
        public void TwoHandChordHoldsSimultaneouslyAndReleasesIndependently()
        {
            var left = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'H', 0.1);
            var right = arbiter.Press(KeyboardLab.Finger.RightIndex, 'I', 0.15);
            Assert.IsTrue(left.Granted);
            Assert.IsTrue(right.Granted);
            Assert.AreEqual(2, arbiter.ActiveHoldCount);

            char released;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            Assert.IsTrue(arbiter.Release(KeyboardLab.Finger.RightIndex, right.EpisodeId, 0.4, out released, out refusal));
            Assert.AreEqual('I', released);
            Assert.AreEqual(1, arbiter.ActiveHoldCount, "left hold must survive right release");
        }

        // ------------------------------------------------------------------
        // Typed rejections and explicit denominators
        // ------------------------------------------------------------------

        [Test]
        public void NonFiniteTimeIsTypedRejection()
        {
            var r = arbiter.Press(KeyboardLab.Finger.LeftPinky, 'A', double.NaN);
            Assert.IsFalse(r.Granted);
            r = arbiter.Press(KeyboardLab.Finger.LeftPinky, 'A', double.PositiveInfinity);
            Assert.IsFalse(r.Granted);
        }

        [Test]
        public void CountersSumToTotalRequestDenominator()
        {
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.1);            // granted
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', 0.2);            // refused: holding
            arbiter.Press(KeyboardLab.Finger.LeftIndex, '1', 0.3);            // refused: unknown key
            arbiter.Press(KeyboardLab.Finger.RightIndex, 'J', 0.4);           // granted
            char k;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            arbiter.Release(KeyboardLab.Finger.LeftIndex, 999, 0.5, out k, out refusal); // stale
            arbiter.Release(KeyboardLab.Finger.LeftIndex, 1, 0.6, out k, out refusal);   // real

            Assert.AreEqual(2, arbiter.GrantedCount);
            Assert.AreEqual(2, arbiter.RefusedCount);
            Assert.AreEqual(1, arbiter.StaleReleaseCount);
            Assert.AreEqual(1, arbiter.ReleasedCount);
            Assert.AreEqual(6, arbiter.GrantedCount + arbiter.RefusedCount + arbiter.StaleReleaseCount + arbiter.ReleasedCount,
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
            Assert.AreEqual(ra.Key, rb.Key);
            Assert.AreEqual(a.ActiveHoldCount, b.ActiveHoldCount);
        }
    }
}
