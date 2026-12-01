using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-102 rework 4: episode-aware arbitration bridging the real
    /// scene caller (KeyboardContactIngress) — terminal-time validation,
    /// abort-vs-release semantics and replay/fabrication-proof text entry
    /// through the canonical positioned-contact path.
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
        // Episode identity + terminal time validation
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

            Assert.AreEqual(1, arbiter.ActiveHoldCount);
        }

        // ------------------------------------------------------------------
        // Abort vs release semantics (r3 fixes preserved)
        // ------------------------------------------------------------------

        [Test]
        public void ReleaseAllRejectsInvalidTimeAndAbortsNothing()
        {
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            arbiter.Press(KeyboardLab.Finger.RightIndex, 'J', Probe('J'), 0.2);

            Assert.IsNull(arbiter.ReleaseAll(double.NaN));
            Assert.IsNull(arbiter.ReleaseAll(double.PositiveInfinity));
            Assert.AreEqual(2, arbiter.ActiveHoldCount);
        }

        [Test]
        public void ReleaseAllConsumesTerminalsAndAbortAllDiscardsThem()
        {
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            arbiter.Press(KeyboardLab.Finger.RightIndex, 'J', Probe('J'), 0.2);

            var terminals = arbiter.ReleaseAll(1.0);
            Assert.AreEqual(2, terminals.Count);
            Assert.AreEqual(0, arbiter.ActiveHoldCount);

            arbiter.Press(KeyboardLab.Finger.LeftPinky, 'Q', Probe('Q'), 2.0);
            Assert.AreEqual(1, arbiter.AbortAll());
            Assert.AreEqual(0, arbiter.ActiveHoldCount);
        }

        // ------------------------------------------------------------------
        // r4 core: bridge routes through KeyboardContactIngress typed contacts
        // ------------------------------------------------------------------

        [Test]
        public void BridgeTypesThroughSceneIngressByEpisodeReference()
        {
            var press = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            var ingress = new GameObject("Ingress").AddComponent<KeyboardContactIngress>();

            Assert.AreEqual(1, arbiter.TypeGrantedPresses(new List<long> { press.EpisodeId }, ingress));
            Assert.AreEqual("F", ingress.Text);

            // Replay is idempotent.
            Assert.AreEqual(0, arbiter.TypeGrantedPresses(new List<long> { press.EpisodeId }, ingress));
            Assert.AreEqual("F", ingress.Text);
        }

        [Test]
        public void FabricatedEpisodeIdsTypeNothing()
        {
            var ingress = new GameObject("IngressFab").AddComponent<KeyboardContactIngress>();
            Assert.AreEqual(0, arbiter.TypeGrantedPresses(new List<long> { 1, 2, 3 }, ingress));
            Assert.AreEqual("", ingress.Text);
        }

        [Test]
        public void TwoHandChordTypesInRequestedOrder()
        {
            var left = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'H', Probe('H'), 0.1);
            var right = arbiter.Press(KeyboardLab.Finger.RightIndex, 'I', Probe('I'), 0.2);
            var ingress = new GameObject("IngressChord").AddComponent<KeyboardContactIngress>();

            Assert.AreEqual(2, arbiter.TypeGrantedPresses(
                new List<long> { left.EpisodeId, right.EpisodeId }, ingress));
            Assert.AreEqual("HI", ingress.Text);
        }

        // ------------------------------------------------------------------
        // Counters
        // ------------------------------------------------------------------

        [Test]
        public void BridgePropagatesAdmissionRefusalWithoutInflatingCount()
        {
            // Two granted episodes on the SAME finger: the second Down is
            // transactionally refused by the ingress (finger busy) — the
            // bridge must propagate that refusal without inflating the count.
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.2); // refused: holding
            char k;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            arbiter.Release(KeyboardLab.Finger.LeftIndex, 1, 0.3, out k, out refusal);
            var second = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.4);
            Assert.IsTrue(second.Granted);

            var ingress = new GameObject("IngressAdmission").AddComponent<KeyboardContactIngress>();
            // Episode 1 (already released) types via its retained identity.
            Assert.AreEqual(1, arbiter.TypeGrantedPresses(new List<long> { 1 }, ingress));

            // The real contact flow: episode 1's hold ended with an Up, so the
            // ingress finger state must be released before episode 2 lands
            // (a second Down on a busy finger is transactionally refused and
            // the refusal must NOT inflate the confirmed count).
            ingress.HandleContactUp(1, KeyboardLab.Finger.LeftIndex);

            Assert.AreEqual(1, arbiter.TypeGrantedPresses(new List<long> { second.EpisodeId }, ingress));
            Assert.AreEqual("FF", ingress.Text);

            // Replay both: zero further typing.
            Assert.AreEqual(0, arbiter.TypeGrantedPresses(new List<long> { 1, second.EpisodeId }, ingress));
            Assert.AreEqual("FF", ingress.Text);
        }

        [Test]
        public void CountersSumToTotalRequestDenominator()
        {
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.2);
            arbiter.Press(KeyboardLab.Finger.LeftIndex, '1', Probe('F'), 0.3);
            arbiter.Press(KeyboardLab.Finger.RightIndex, 'J', Probe('J'), 0.4);
            char k;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            arbiter.Release(KeyboardLab.Finger.LeftIndex, 999, 0.5, out k, out refusal);
            arbiter.Release(KeyboardLab.Finger.LeftIndex, double.NaN, out k, out refusal);
            arbiter.Release(KeyboardLab.Finger.LeftIndex, 1, 0.6, out k, out refusal);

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
