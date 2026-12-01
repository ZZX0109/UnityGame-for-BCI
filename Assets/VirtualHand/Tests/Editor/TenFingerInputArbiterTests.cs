using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-102 rework 3: episode-aware arbitration with terminal-time
    /// validation, explicit abort semantics and the canonical positioned
    /// contact bridge. Replay/fabrication-proof text entry; invalid terminal
    /// times never bulk-clear holds.
    /// </summary>
    public class TenFingerInputArbiterTests
    {
        private TenFingerInputArbiter arbiter;

        [SetUp]
        public void SetUp()
        {
            arbiter = new TenFingerInputArbiter();
        }

        private static Vector3 Probe(char key)
        {
            // Probe at the key center derived through the canonical 19 mm seam.
            int row = "QWERTYUIOP".IndexOf(key) >= 0 ? 0
                : "ASDFGHJKL".IndexOf(key) >= 0 ? 1 : 2;
            string rowText = row == 0 ? "QWERTYUIOP" : row == 1 ? "ASDFGHJKL" : "ZXCVBNM";
            int col = rowText.IndexOf(key);
            float x = (VirtualKeyboardGeometry.KeyLeftUM(row, col)
                + VirtualKeyboardGeometry.KeyExtentUM * 0.5f) * 1e-6f;
            float y = (VirtualKeyboardGeometry.KeyBottomUM(row)
                + VirtualKeyboardGeometry.KeyExtentUM * 0.5f) * 1e-6f;
            return new Vector3(x, y, 0f);
        }

        // ------------------------------------------------------------------
        // Episode identity + coverage
        // ------------------------------------------------------------------

        [Test]
        public void EpisodesCarveUniqueIdsAndProbePositions()
        {
            var first = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            var second = arbiter.Press(KeyboardLab.Finger.RightIndex, 'J', Probe('J'), 0.4);
            Assert.IsTrue(first.Granted);
            Assert.IsTrue(second.Granted);
            Assert.Greater(second.EpisodeId, first.EpisodeId);

            var snapshot = arbiter.HoldSnapshot();
            Assert.AreEqual(2, snapshot.Length);
            Assert.AreEqual(Probe('F'), snapshot[0].ProbePositionMeters);
        }

        // ------------------------------------------------------------------
        // Stale release protection (r1/r2 semantics preserved)
        // ------------------------------------------------------------------

        [Test]
        public void StaleReleaseCannotTerminateReacquiredHold()
        {
            var first = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            char released;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            Assert.IsTrue(arbiter.Release(KeyboardLab.Finger.LeftIndex, first.EpisodeId, 0.3, out released, out refusal));

            var reacquired = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.5);
            Assert.IsTrue(reacquired.Granted);

            Assert.IsFalse(arbiter.Release(KeyboardLab.Finger.LeftIndex, first.EpisodeId, 0.7, out released, out refusal));
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.StaleEpisode, refusal);
            Assert.AreEqual(1, arbiter.ActiveHoldCount);
        }

        // ------------------------------------------------------------------
        // Terminal time validation
        // ------------------------------------------------------------------

        [Test]
        public void ReleaseRejectsNonFiniteAndPreAcquisitionTimes()
        {
            var press = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 1.0);
            char released;
            var refusal = TenFingerInputArbiter.RefusalReason.None;

            Assert.IsFalse(arbiter.Release(KeyboardLab.Finger.LeftIndex, press.EpisodeId, double.NaN, out released, out refusal));
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.InvalidTerminalTime, refusal);

            Assert.IsFalse(arbiter.Release(KeyboardLab.Finger.LeftIndex, press.EpisodeId, 0.5, out released, out refusal));
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.InvalidTerminalTime, refusal);

            Assert.AreEqual(1, arbiter.ActiveHoldCount, "invalid terminals leave the hold untouched");
        }

        [Test]
        public void ReleaseAllRejectsInvalidTimeAndAbortsNothing()
        {
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            arbiter.Press(KeyboardLab.Finger.RightIndex, 'J', Probe('J'), 0.2);

            Assert.IsNull(arbiter.ReleaseAll(double.NaN), "NaN time must abort nothing");
            Assert.IsNull(arbiter.ReleaseAll(double.PositiveInfinity), "infinite time must abort nothing");
            Assert.AreEqual(2, arbiter.ActiveHoldCount, "holds survive invalid ReleaseAll");
        }

        [Test]
        public void ReleaseAllConsumesTerminalsAndAbortAllDiscardsThem()
        {
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            arbiter.Press(KeyboardLab.Finger.RightIndex, 'J', Probe('J'), 0.2);

            var terminals = arbiter.ReleaseAll(1.0);
            Assert.AreEqual(2, terminals.Count, "release consumes per-hold terminals");
            Assert.AreEqual(0, arbiter.ActiveHoldCount);

            // Abort semantics: discards holds without consuming terminals.
            arbiter.Press(KeyboardLab.Finger.LeftPinky, 'Q', Probe('Q'), 2.0);
            Assert.AreEqual(1, arbiter.AbortAll());
            Assert.AreEqual(0, arbiter.ActiveHoldCount);
        }

        // ------------------------------------------------------------------
        // Canonical positioned-contact bridge: replay/fabrication-proof
        // ------------------------------------------------------------------

        [Test]
        public void EpisodeReferenceBridgeTypesOnceViaCanonicalClassification()
        {
            var press = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            var buffer = new KeyboardTextBuffer();

            Assert.AreEqual(1, arbiter.TypeGrantedPresses(new List<long> { press.EpisodeId }, buffer));
            Assert.AreEqual("F", buffer.Text);

            // Replay is idempotent.
            Assert.AreEqual(0, arbiter.TypeGrantedPresses(new List<long> { press.EpisodeId }, buffer));
            Assert.AreEqual("F", buffer.Text);
        }

        [Test]
        public void FabricatedEpisodeIdsTypeNothing()
        {
            var buffer = new KeyboardTextBuffer();
            Assert.AreEqual(0, arbiter.TypeGrantedPresses(new List<long> { 1, 2, 3 }, buffer));
            Assert.AreEqual("", buffer.Text);
        }

        [Test]
        public void ReleasedEpisodesRemainBridgableExactlyOnce()
        {
            var press = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            char released;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            Assert.IsTrue(arbiter.Release(KeyboardLab.Finger.LeftIndex, press.EpisodeId, 0.2, out released, out refusal));

            var buffer = new KeyboardTextBuffer();
            Assert.AreEqual(1, arbiter.TypeGrantedPresses(new List<long> { press.EpisodeId }, buffer));
            Assert.AreEqual(0, arbiter.TypeGrantedPresses(new List<long> { press.EpisodeId }, buffer));
            Assert.AreEqual("F", buffer.Text);
        }

        [Test]
        public void TwoHandChordTypesInRequestedOrder()
        {
            var left = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'H', Probe('H'), 0.1);
            var right = arbiter.Press(KeyboardLab.Finger.RightIndex, 'I', Probe('I'), 0.2);
            var buffer = new KeyboardTextBuffer();

            Assert.AreEqual(2, arbiter.TypeGrantedPresses(
                new List<long> { left.EpisodeId, right.EpisodeId }, buffer));
            Assert.AreEqual("HI", buffer.Text);
        }

        // ------------------------------------------------------------------
        // Counters
        // ------------------------------------------------------------------

        [Test]
        public void CountersSumToTotalRequestDenominator()
        {
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.2);   // refused
            arbiter.Press(KeyboardLab.Finger.LeftIndex, '1', Probe('F'), 0.3);   // refused
            arbiter.Press(KeyboardLab.Finger.RightIndex, 'J', Probe('J'), 0.4);  // granted
            char k;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            arbiter.Release(KeyboardLab.Finger.LeftIndex, 999, 0.5, out k, out refusal);   // stale
            arbiter.Release(KeyboardLab.Finger.LeftIndex, double.NaN, out k, out refusal); // invalid time
            arbiter.Release(KeyboardLab.Finger.LeftIndex, 1, 0.6, out k, out refusal);     // released

            Assert.AreEqual(2, arbiter.GrantedCount);
            Assert.AreEqual(3, arbiter.RefusedCount);
            Assert.AreEqual(1, arbiter.StaleReleaseCount);
            Assert.AreEqual(1, arbiter.ReleasedCount);
            Assert.AreEqual(7, arbiter.GrantedCount + arbiter.RefusedCount + arbiter.StaleReleaseCount + arbiter.ReleasedCount,
                "granted + refused + stale + released = total event denominator");
        }

        [Test]
        public void IdenticalSequencesProduceIdenticalOutcomes()
        {
            var a = new TenFingerInputArbiter();
            var b = new TenFingerInputArbiter();

            var ra = a.Press(KeyboardLab.Finger.LeftMiddle, 'D', Probe('D'), 0.1);
            var rb = b.Press(KeyboardLab.Finger.LeftMiddle, 'D', Probe('D'), 0.1);

            Assert.AreEqual(ra.Granted, rb.Granted);
            Assert.AreEqual(ra.EpisodeId, rb.EpisodeId);
            Assert.AreEqual(a.ActiveHoldCount, b.ActiveHoldCount);
        }
    }
}
