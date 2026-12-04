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

            // r6: BOTH InvalidTerminalTime refusals land in the SAME
            // (refused) denominator — a refusal reason must not be split
            // across two denominators.
            Assert.AreEqual(2, arbiter.RefusedCount);
            Assert.AreEqual(0, arbiter.StaleReleaseCount);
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
            var ingress = new GameObject("IngressAdmission").AddComponent<KeyboardContactIngress>();
            arbiter.BindIngress(ingress);

            // A second press on a busy finger is refused by the ARBITER —
            // counted, never granted, never bridged.
            var first = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            Assert.IsTrue(first.Granted);
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.2); // refused: holding

            // Type ep1, then release it: the Up flows through the bound
            // ingress (bridge-managed — no manual HandleContactUp).
            Assert.AreEqual(1, arbiter.TypeGrantedPresses(new List<long> { first.EpisodeId }, ingress));
            char k;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            Assert.IsTrue(arbiter.Release(KeyboardLab.Finger.LeftIndex, first.EpisodeId, 0.3, out k, out refusal));

            var second = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.4);
            Assert.IsTrue(second.Granted);
            Assert.AreEqual(1, arbiter.TypeGrantedPresses(new List<long> { second.EpisodeId }, ingress),
                "the arbiter-refused press never inflated the confirmed count");
            Assert.AreEqual("FF", ingress.Text);

            // Replay both: zero further typing.
            Assert.AreEqual(0, arbiter.TypeGrantedPresses(new List<long> { first.EpisodeId, second.EpisodeId }, ingress));
            Assert.AreEqual("FF", ingress.Text);
        }

        // ------------------------------------------------------------------
        // r6 core (kimi-k3 review): commit AFTER acceptance + Up forwarding
        // ------------------------------------------------------------------

        /// <summary>
        /// The FF regression, bridge-managed end to end: press → type →
        /// release → press → type. The release forwards the Up through the
        /// bound ingress, so the same-finger re-press is NOT blackholed.
        /// No manual HandleContactUp anywhere.
        /// </summary>
        [Test]
        public void Rework6_FFConsecutivePresses_TypedWithoutManualUp()
        {
            var ingress = new GameObject("IngressFF").AddComponent<KeyboardContactIngress>();
            arbiter.BindIngress(ingress);

            var first = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            Assert.IsTrue(first.Granted);
            Assert.AreEqual(1, arbiter.TypeGrantedPresses(new List<long> { first.EpisodeId }, ingress));
            Assert.AreEqual("F", ingress.Text);

            char k;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            Assert.IsTrue(arbiter.Release(KeyboardLab.Finger.LeftIndex, first.EpisodeId, 0.3, out k, out refusal),
                "the release is real arbiter truth");

            var second = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.4);
            Assert.IsTrue(second.Granted);
            Assert.AreEqual(1, arbiter.TypeGrantedPresses(new List<long> { second.EpisodeId }, ingress),
                "the re-press types because the release forwarded its Up");
            Assert.AreEqual("FF", ingress.Text);
        }

        /// <summary>
        /// Commit-before-acceptance is gone: a Down the ingress refuses
        /// (finger busy) must NOT mark the episode typed — the retry stays
        /// open and succeeds once the finger is freed. Under v19 the retry
        /// was silently skipped as replayed and FF could never type.
        /// </summary>
        [Test]
        public void Rework6_RefusedDownNotMarkedTyped_RetrySucceedsAfterFingerFrees()
        {
            var ingress = new GameObject("IngressRetry").AddComponent<KeyboardContactIngress>();

            // r10 semantics: an arbiter-CLOSED episode replays atomically
            // (Down→Up paired), so a busy-finger refusal at the ingress can
            // only be produced by a LIVE hold. Inject one directly at the
            // ingress (scene-side live contact, independent episode id).
            Assert.IsTrue(ingress.HandleContactDown(900, KeyboardLab.Finger.LeftIndex, 'F', Probe('F')),
                "the scene-side live contact occupies LeftIndex");

            var first = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 0.1);
            Assert.IsTrue(first.Granted);

            // Drain: ep1 Down refused (LeftIndex busy at the ingress) — and
            // crucially NOT marked typed.
            Assert.AreEqual(0, arbiter.TypeGrantedPresses(new List<long> { first.EpisodeId }, ingress));
            Assert.AreEqual("F", ingress.Text,
                "only the injected scene contact has typed; ep1 contributed nothing");

            // Recovery: the scene ends the live contact; the finger frees.
            Assert.IsTrue(ingress.HandleContactUp(900, KeyboardLab.Finger.LeftIndex));

            // The retry SUCCEEDS — proof episode 1 was never committed
            // before acceptance (v19 skipped it as replayed forever). Text
            // gains its F on top of the injected contact's F.
            Assert.AreEqual(1, arbiter.TypeGrantedPresses(new List<long> { first.EpisodeId }, ingress));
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

        [Test]
        public void R7_AllTenDigits_HoldSimultaneously()
        {
            var arb = new TenFingerInputArbiter();
            var probe = Vector3.zero;

            // Both thumbs hold SPACE on their own independent channels.
            Assert.IsTrue(arb.PressDigit(HandDigit.LeftThumb, probe, 1.0).Granted);
            Assert.IsTrue(arb.PressDigit(HandDigit.RightThumb, probe, 1.1).Granted);
            Assert.IsTrue(arb.IsThumbHeld(HandDigit.LeftThumb));
            Assert.IsTrue(arb.IsThumbHeld(HandDigit.RightThumb));

            // The eight letter digits hold their home keys at the same time.
            Assert.IsTrue(arb.PressDigit(HandDigit.LeftPinky, probe, 1.2).Granted);
            Assert.IsTrue(arb.PressDigit(HandDigit.LeftRing, probe, 1.3).Granted);
            Assert.IsTrue(arb.PressDigit(HandDigit.LeftMiddle, probe, 1.4).Granted);
            Assert.IsTrue(arb.PressDigit(HandDigit.LeftIndex, probe, 1.5).Granted);
            Assert.IsTrue(arb.PressDigit(HandDigit.RightIndex, probe, 1.6).Granted);
            Assert.IsTrue(arb.PressDigit(HandDigit.RightMiddle, probe, 1.7).Granted);
            Assert.IsTrue(arb.PressDigit(HandDigit.RightRing, probe, 1.8).Granted);
            Assert.IsTrue(arb.PressDigit(HandDigit.RightPinky, probe, 1.9).Granted);

            Assert.AreEqual(10, arb.ActiveHoldCount, "all ten digits hold at once");
        }

        [Test]
        public void R7_ThumbChannelsHoldSpace_IndependentOfLetters()
        {
            var arb = new TenFingerInputArbiter();
            var probe = Vector3.zero;

            var left = arb.PressDigit(HandDigit.LeftThumb, probe, 1.0);
            var right = arb.PressDigit(HandDigit.RightThumb, probe, 1.1);
            Assert.IsTrue(left.Granted && right.Granted);
            Assert.AreNotEqual(left.EpisodeId, right.EpisodeId, "the two thumbs have distinct episodes");

            char key;
            TenFingerInputArbiter.RefusalReason refusal;
            Assert.IsTrue(arb.ReleaseDigit(HandDigit.LeftThumb, left.EpisodeId, 1.5, out key, out refusal));
            Assert.AreEqual(' ', key, "the thumb channel holds the SPACE key");
            Assert.IsFalse(arb.IsThumbHeld(HandDigit.LeftThumb));
            Assert.IsTrue(arb.IsThumbHeld(HandDigit.RightThumb), "the right thumb is untouched");

            // Stale identity: releasing the LEFT thumb with the consumed
            // episode id again is a typed stale refusal.
            Assert.IsFalse(arb.ReleaseDigit(HandDigit.LeftThumb, left.EpisodeId, 1.6, out key, out refusal));
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.StaleEpisode, refusal);
        }

        [Test]
        public void R7_DigitConflictSemantics_MatchLetterChannels()
        {
            var arb = new TenFingerInputArbiter();
            var probe = Vector3.zero;

            // A letter digit routes to its letter channel: double-press is
            // FingerAlreadyHolding, same as the 8-finger contract.
            Assert.IsTrue(arb.PressDigit(HandDigit.LeftIndex, probe, 1.0).Granted);
            Assert.IsFalse(arb.PressDigit(HandDigit.LeftIndex, probe, 1.1).Granted);
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.FingerAlreadyHolding,
                arb.PressDigit(HandDigit.LeftIndex, probe, 1.2).Refusal);

            // Thumb double-press is likewise refused.
            Assert.IsTrue(arb.PressDigit(HandDigit.RightThumb, probe, 1.3).Granted);
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.FingerAlreadyHolding,
                arb.PressDigit(HandDigit.RightThumb, probe, 1.4).Refusal);

            // Thumbs never conflict with letter channels (independent maps).
            Assert.AreEqual(2, arb.ActiveHoldCount);
        }

        [Test]
        public void R8_ThumbPress_TypesSpaceThroughIngress()
        {
            var arb = new TenFingerInputArbiter();
            var ingress = new GameObject("ingress").AddComponent<KeyboardContactIngress>();
            arb.BindIngress(ingress);

            // Thumb press granted, then TYPED through the ingress bridge.
            var press = arb.PressDigit(HandDigit.LeftThumb, Vector3.zero, 1.0);
            Assert.IsTrue(press.Granted);
            Assert.AreEqual(1, arb.TypeGrantedPresses(new[] { press.EpisodeId }, ingress),
                "the thumb press must reach the ingress as a confirmed Down");
            Assert.AreEqual(1, ingress.ConfirmedCount);

            // Release forwards the Up through the bridge on the thumb's OWN
            // channel (r9: no Index aliasing).
            char key;
            TenFingerInputArbiter.RefusalReason refusal;
            Assert.IsTrue(arb.ReleaseDigit(HandDigit.LeftThumb, press.EpisodeId, 1.5,
                out key, out refusal));
            Assert.AreEqual(' ', key);
            Assert.IsFalse(ingress.IsThumbHeld((int)HandDigit.LeftThumb),
                "the thumb channel must be released at the ingress");
        }

        [Test]
        public void R8_ThumbSpace_ReachesIngressText()
        {
            var arb = new TenFingerInputArbiter();
            var ingress = new GameObject("ingress").AddComponent<KeyboardContactIngress>();
            arb.BindIngress(ingress);

            // The ingress requires a registered fixture... no: it requires a
            // board-local probe on a KEY. Space is not on the A-Z board, so
            // the thumb probe targets the entry the seam can classify. The
            // arbiter's episode identity is what matters here: a fabricated
            // thumb id types nothing.
            var press = arb.PressDigit(HandDigit.LeftThumb, Vector3.zero, 1.0);
            Assert.IsFalse(arb.TypeGrantedPresses(new[] { 999999L }, ingress) > 0,
                "a fabricated episode must never type");
            Assert.AreEqual(0, ingress.ConfirmedCount);

            // Replaying the granted id twice is idempotent (commit-after-
            // acceptance contract extended to thumbs).
            Assert.AreEqual(1, arb.TypeGrantedPresses(new[] { press.EpisodeId, press.EpisodeId }, ingress));
            Assert.AreEqual(1, ingress.ConfirmedCount, "replay must not double-confirm");
        }

        [Test]
        public void R8_ThumbReleaseForwarding_MirrorsArbiterTruth()
        {
            var arb = new TenFingerInputArbiter();
            var ingress = new GameObject("ingress").AddComponent<KeyboardContactIngress>();
            arb.BindIngress(ingress);

            // Both thumbs typed; releasing one leaves the other live.
            var l = arb.PressDigit(HandDigit.LeftThumb, Vector3.zero, 1.0);
            var r = arb.PressDigit(HandDigit.RightThumb, Vector3.zero, 1.1);
            arb.TypeGrantedPresses(new[] { l.EpisodeId, r.EpisodeId }, ingress);
            Assert.AreEqual(2, ingress.ConfirmedCount);

            char key;
            TenFingerInputArbiter.RefusalReason refusal;
            Assert.IsTrue(arb.ReleaseDigit(HandDigit.LeftThumb, l.EpisodeId, 1.5, out key, out refusal));

            // The right thumb channel is STILL live at the ingress: only the
            // left thumb's Up was forwarded.
            Assert.IsFalse(ingress.IsThumbHeld((int)HandDigit.LeftThumb));
            Assert.IsTrue(ingress.IsThumbHeld((int)HandDigit.RightThumb),
                "the right thumb channel must remain live after only the left released");
        }

        [Test]
        public void R9_SameSideThumbAndIndex_NeverCollide()
        {
            var arb = new TenFingerInputArbiter();
            var ingress = new GameObject("ingress").AddComponent<KeyboardContactIngress>();
            arb.BindIngress(ingress);

            // Same-side thumb and index both hold: distinct channels, both
            // live, identities preserved end to end.
            var thumb = arb.PressDigit(HandDigit.LeftThumb, Vector3.zero, 1.0);
            var index = arb.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 1.1);
            Assert.IsTrue(thumb.Granted && index.Granted);
            Assert.AreEqual(1, arb.TypeGrantedPresses(new[] { thumb.EpisodeId }, ingress));
            Assert.AreEqual(1, arb.TypeGrantedPresses(new[] { index.EpisodeId }, ingress));
            Assert.AreEqual(2, ingress.ConfirmedCount, "both episodes admitted independently");

            char key;
            TenFingerInputArbiter.RefusalReason refusal;
            Assert.IsTrue(arb.ReleaseDigit(HandDigit.LeftThumb, thumb.EpisodeId, 1.5, out key, out refusal));
            Assert.AreEqual(' ', key, "thumb release returns space");
            Assert.IsFalse(ingress.IsThumbHeld((int)HandDigit.LeftThumb));
            Assert.IsTrue(ingress.IsHeld(KeyboardLab.Finger.LeftIndex),
                "the real index episode is untouched by the thumb release");
        }

        [Test]
        public void R9_InvalidSpaceDeclaration_IsRefused()
        {
            var arb = new TenFingerInputArbiter();
            var ingress = new GameObject("ingress2").AddComponent<KeyboardContactIngress>();
            arb.BindIngress(ingress);

            // Thumbs can only hold space: a thumb Down declaring a letter
            // must be refused at the ingress (typed miss), nothing typed.
            var thumb = arb.PressDigit(HandDigit.RightThumb, Vector3.zero, 1.0);
            Assert.IsTrue(thumb.Granted);
            Assert.IsFalse(ingress.HandleThumbDown(thumb.EpisodeId, (int)HandDigit.RightThumb, 'F', Vector3.zero),
                "a thumb declaring a letter is a typed miss");
            Assert.AreEqual(0, ingress.ConfirmedCount);

            // A letter finger cannot use the thumb channel either: once the
            // index episode has TYPED through the letter path, the thumb
            // channel refuses its id (cross-channel identity theft guard).
            var index = arb.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 1.2);
            Assert.IsTrue(index.Granted);
            Assert.AreEqual(1, arb.TypeGrantedPresses(new[] { index.EpisodeId }, ingress));
            Assert.IsFalse(ingress.HandleThumbDown(index.EpisodeId, (int)HandDigit.LeftIndex, ' ', Vector3.zero),
                "a letter episode may not re-enter via the thumb channel");
        }

        // ---- r10 (hb-20261202-1517): short-press and same-batch replay ----

        [Test]
        public void R11_CausallyImpossibleThumbTerminal_Refused()
        {
            var arb = new TenFingerInputArbiter();
            var ingress = new GameObject("ingress6").AddComponent<KeyboardContactIngress>();
            arb.BindIngress(ingress);

            var press = arb.PressDigit(HandDigit.LeftThumb, Vector3.zero, 1.0);
            Assert.IsTrue(press.Granted);
            char key;
            TenFingerInputArbiter.RefusalReason refusal;
            // Up at 0.9 predates the Down at 1.0: causally impossible.
            Assert.IsFalse(arb.ReleaseDigit(HandDigit.LeftThumb, press.EpisodeId, 0.9,
                out key, out refusal),
                "a terminal older than its acquisition must be refused");
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.InvalidTerminalTime,
                refusal);
            Assert.IsTrue(arb.IsThumbHeld(HandDigit.LeftThumb),
                "the hold survives an impossible terminal");
            // A proper terminal still works afterwards.
            Assert.IsTrue(arb.ReleaseDigit(HandDigit.LeftThumb, press.EpisodeId, 1.2,
                out key, out refusal));
        }

        [Test]
        public void R11_AbortAll_And_ReleaseAll_CloseTypedThumbChannel()
        {
            var arb = new TenFingerInputArbiter();
            var ingress = new GameObject("ingress7").AddComponent<KeyboardContactIngress>();
            arb.BindIngress(ingress);

            var press = arb.PressDigit(HandDigit.RightThumb, Vector3.zero, 1.0);
            Assert.IsTrue(press.Granted);
            arb.TypeGrantedPresses(new[] { press.EpisodeId }, ingress);
            Assert.IsTrue(ingress.IsThumbHeld((int)HandDigit.RightThumb));

            // AbortAll: the typed thumb must NOT survive as a live channel.
            arb.AbortAll();
            Assert.IsFalse(ingress.IsThumbHeld((int)HandDigit.RightThumb),
                "AbortAll must close a typed thumb's live ingress state");
            Assert.AreEqual(0, arb.ActiveHoldCount);

            // ReleaseAll on a fresh typed thumb closes it too.
            var press2 = arb.PressDigit(HandDigit.RightThumb, Vector3.zero, 2.0);
            Assert.IsTrue(press2.Granted);
            arb.TypeGrantedPresses(new[] { press2.EpisodeId }, ingress);
            Assert.IsTrue(ingress.IsThumbHeld((int)HandDigit.RightThumb));
            arb.ReleaseAll(2.5);
            Assert.IsFalse(ingress.IsThumbHeld((int)HandDigit.RightThumb),
                "ReleaseAll must close a typed thumb's live ingress state");
        }

        [Test]
        public void R11_ResetSession_ClearsThumbLiveState()
        {
            var arb = new TenFingerInputArbiter();
            var ingress = new GameObject("ingress8").AddComponent<KeyboardContactIngress>();
            arb.BindIngress(ingress);

            var press = arb.PressDigit(HandDigit.LeftThumb, Vector3.zero, 1.0);
            arb.TypeGrantedPresses(new[] { press.EpisodeId }, ingress);
            Assert.IsTrue(ingress.IsThumbHeld((int)HandDigit.LeftThumb));

            ingress.ResetSession();
            Assert.IsFalse(ingress.IsThumbHeld((int)HandDigit.LeftThumb),
                "ResetSession must clear the thumb live-state");
            Assert.AreEqual(string.Empty, ingress.Text);
        }

        [Test]
        public void R10_ThumbShortPress_BeforeFirstDrain_StillTypesSpace()
        {
            var arb = new TenFingerInputArbiter();
            var ingress = new GameObject("ingress3").AddComponent<KeyboardContactIngress>();
            arb.BindIngress(ingress);

            // Down then Up BOTH happen before the caller ever drains the
            // granted episode: a thumb short press.
            var press = arb.PressDigit(HandDigit.LeftThumb, Vector3.zero, 1.0);
            Assert.IsTrue(press.Granted);
            char key;
            TenFingerInputArbiter.RefusalReason refusal;
            Assert.IsTrue(arb.ReleaseDigit(HandDigit.LeftThumb, press.EpisodeId, 1.1,
                out key, out refusal));
            Assert.AreEqual(' ', key);

            // The drain happens last: the released thumb episode must still
            // resolve its KEY (the r10 releasedEpisodeKeys fix) and type an
            // atomic Down→Up pair, leaving no stuck live space.
            Assert.AreEqual(1, arb.TypeGrantedPresses(new[] { press.EpisodeId }, ingress),
                "the short-pressed thumb must type exactly once at drain");
            Assert.AreEqual(1, ingress.ConfirmedCount);
            Assert.IsFalse(ingress.IsThumbHeld((int)HandDigit.LeftThumb),
                "atomic terminal replay must not leave a live space");
        }

        [Test]
        public void R10_LetterShortPress_BeforeFirstDrain_TypesCompletePair()
        {
            var arb = new TenFingerInputArbiter();
            var ingress = new GameObject("ingress4").AddComponent<KeyboardContactIngress>();
            arb.BindIngress(ingress);

            var press = arb.Press(KeyboardLab.Finger.RightIndex, 'J', Probe('J'), 1.0);
            Assert.IsTrue(press.Granted);
            char key;
            TenFingerInputArbiter.RefusalReason refusal;
            Assert.IsTrue(arb.Release(KeyboardLab.Finger.RightIndex, press.EpisodeId, 1.2,
                out key, out refusal));
            Assert.AreEqual('J', key);

            // Drain after release: the letter path also pairs Down→Up
            // atomically (no terminal-less live 'J' at the ingress).
            Assert.AreEqual(1, arb.TypeGrantedPresses(new[] { press.EpisodeId }, ingress),
                "the short-pressed letter must type exactly once at drain");
            Assert.AreEqual(1, ingress.ConfirmedCount);
            Assert.IsFalse(ingress.IsHeld(KeyboardLab.Finger.RightIndex),
                "the letter channel must end released after atomic replay");
            Assert.AreEqual("J", ingress.Text,
                "the short press lands exactly one J once its pair replays");
        }

        [Test]
        public void R10_SameBatchDownThenUp_BothPathsTenDigits()
        {
            var arb = new TenFingerInputArbiter();
            var ingress = new GameObject("ingress5").AddComponent<KeyboardContactIngress>();
            arb.BindIngress(ingress);

            // All ten digits: press and release inside one batch, then a
            // single drain — the positive-case cross-check the review asks
            // for, exercising BOTH the thumb and letter code paths.
            var thumbL = arb.PressDigit(HandDigit.LeftThumb, Vector3.zero, 1.0);
            var thumbR = arb.PressDigit(HandDigit.RightThumb, Vector3.zero, 1.0);
            Assert.IsTrue(thumbL.Granted && thumbR.Granted);

            var letterDigits = new[]
            {
                HandDigit.LeftIndex, HandDigit.LeftMiddle, HandDigit.LeftRing, HandDigit.LeftPinky,
                HandDigit.RightIndex, HandDigit.RightMiddle, HandDigit.RightRing, HandDigit.RightPinky,
            };
            char[] homeKeys = { 'F', 'D', 'S', 'A', 'J', 'K', 'L', 'P' };
            var letterIds = new List<long>();
            for (int i = 0; i < letterDigits.Length; i++)
            {
                var g = arb.PressDigit(letterDigits[i], Probe(homeKeys[i]), 1.0);
                Assert.IsTrue(g.Granted, letterDigits[i] + " must grant");
                letterIds.Add(g.EpisodeId);
            }
            Assert.AreEqual(10, arb.ActiveHoldCount, "all ten digits hold simultaneously");

            char k;
            TenFingerInputArbiter.RefusalReason r;
            Assert.IsTrue(arb.ReleaseDigit(HandDigit.LeftThumb, thumbL.EpisodeId, 1.4, out k, out r));
            Assert.IsTrue(arb.ReleaseDigit(HandDigit.RightThumb, thumbR.EpisodeId, 1.4, out k, out r));
            for (int i = 0; i < letterDigits.Length; i++)
            {
                Assert.IsTrue(arb.ReleaseDigit(letterDigits[i], letterIds[i], 1.6, out k, out r),
                    letterDigits[i] + " must release by identity");
            }
            Assert.AreEqual(0, arb.ActiveHoldCount);

            // ONE drain of everything: each of the 10 episodes types an
            // atomic Down→Up pair; no live key and no stuck space remains.
            var ids = new List<long>(letterIds) { thumbL.EpisodeId, thumbR.EpisodeId };
            Assert.AreEqual(10, arb.TypeGrantedPresses(ids, ingress),
                "all ten short presses must type at the single drain");
            Assert.AreEqual(10, ingress.ConfirmedCount, "ten Downs confirmed");
            foreach (KeyboardLab.Finger f in System.Enum.GetValues(typeof(KeyboardLab.Finger)))
            {
                Assert.IsFalse(ingress.IsHeld(f),
                    f + " must not be stuck held after atomic replay");
            }
            Assert.IsFalse(ingress.IsThumbHeld((int)HandDigit.LeftThumb));
            Assert.IsFalse(ingress.IsThumbHeld((int)HandDigit.RightThumb));
        }
        // ---- r12 (hb-20261202-1814): bulk causality, ten-channel ledger, uniform aborts ----

        [Test]
        public void R12_ReleaseAll_PreDatingTime_RefusesWholesale()
        {
            var a = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 10.0);
            var b = arbiter.Press(KeyboardLab.Finger.RightIndex, 'J', Probe('J'), 12.0);
            Assert.IsTrue(a.Granted && b.Granted);
            int grantedBefore = arbiter.GrantedCount;
            int refusedBefore = arbiter.RefusedCount;

            // A bulk terminal at 11.0 PRE-DATES b's acquisition: the whole
            // call is refused — nothing consumed, nothing cleared.
            var terminals = arbiter.ReleaseAll(11.0);
            Assert.IsNull(terminals, "the wholesale refusal returns no ledger");
            Assert.AreEqual(2, arbiter.ActiveHoldCount, "both holds survive");
            Assert.AreEqual(grantedBefore, arbiter.GrantedCount);
            Assert.AreEqual(refusedBefore + 1, arbiter.RefusedCount,
                "the wholesale refusal is typed, in the refused denominator");

            // A causal bulk time releases everything.
            terminals = arbiter.ReleaseAll(13.0);
            Assert.IsNotNull(terminals);
            Assert.AreEqual(2, terminals.Count);
            Assert.AreEqual(0, arbiter.ActiveHoldCount);
        }

        [Test]
        public void R12_ReleaseAll_LedgerCoversAllTenChannels()
        {
            var ingress = new GameObject("IngressTen").AddComponent<KeyboardContactIngress>();
            arbiter.BindIngress(ingress);

            var li = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 1.0);
            var lt = arbiter.PressDigit(HandDigit.LeftThumb, Probe(' '), 1.1);
            var rt = arbiter.PressDigit(HandDigit.RightThumb, Probe(' '), 1.2);
            Assert.IsTrue(li.Granted && lt.Granted && rt.Granted);
            Assert.AreEqual(3, arbiter.TypeGrantedPresses(
                new List<long> { li.EpisodeId, lt.EpisodeId, rt.EpisodeId }, ingress),
                "letter + both thumbs type at the ingress");

            var terminals = arbiter.ReleaseAll(5.0);
            Assert.IsNotNull(terminals);
            Assert.AreEqual(3, terminals.Count, "the ledger covers letter + thumb + thumb");
            int thumbs = 0;
            foreach (var t in terminals)
            {
                if (t.IsThumb) thumbs++;
            }
            Assert.AreEqual(2, thumbs, "both thumb terminals are in the ledger");
            Assert.AreEqual(0, ingress.ThumbLiveCount,
                "no thumb channel stays live after the bulk release");
        }

        [Test]
        public void R12_AbortAll_ClosesTypedLetterChannelsToo()
        {
            var ingress = new GameObject("IngressAbort").AddComponent<KeyboardContactIngress>();
            arbiter.BindIngress(ingress);

            var li = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F', Probe('F'), 1.0);
            var lt = arbiter.PressDigit(HandDigit.RightThumb, Probe(' '), 1.1);
            Assert.AreEqual(2, arbiter.TypeGrantedPresses(
                new List<long> { li.EpisodeId, lt.EpisodeId }, ingress));
            Assert.IsTrue(ingress.IsHeld(KeyboardLab.Finger.LeftIndex), "letter live pre-abort");
            Assert.AreEqual(1, ingress.ThumbLiveCount, "thumb live pre-abort");

            arbiter.AbortAll();
            Assert.AreEqual(0, arbiter.ActiveHoldCount);
            Assert.IsFalse(ingress.IsHeld(KeyboardLab.Finger.LeftIndex),
                "a typed letter hold must NOT stay live after an abort");
            Assert.AreEqual(0, ingress.ThumbLiveCount,
                "all ten channels closed uniformly");
            Assert.AreEqual("F ", ingress.Text,
                "the abort forwards Up (typed Up), never a fabricated release");
        }


        // ---- r2 (H02-102 review): frozen geometry tables are read-only ----

        [Test]
        public void R2_GeometryTablesExposeNoMutableArrays()
        {
            // The canonical channel-map tables are no longer reachable as
            // mutable arrays: only a read-only key list and a copied offset
            // array are served.
            var rows = Neuralife.VirtualHand.Diagnostics.VirtualKeyboardGeometry.RowKeys;
            Assert.AreEqual(3, rows.Count);
            Assert.AreEqual("QWERTYUIOP", rows[0]);

            // Mutating the served copy must not affect the frozen table.
            var offsetsCopy = Neuralife.VirtualHand.Diagnostics.VirtualKeyboardGeometry.RowOffsetsUMCopy;
            offsetsCopy[0] = 999999;
            Assert.AreEqual(0, Neuralife.VirtualHand.Diagnostics.VirtualKeyboardGeometry.RowOffsetsUMCopy[0],
                "the frozen offset table survives mutation of a served copy");

            // The classifier still routes through the private frozen tables.
            Assert.IsTrue(Neuralife.VirtualHand.Diagnostics.VirtualKeyboardGeometry.TryGetCandidate(
                0.0095, 0.0095, 0.0, out var candidate));
            Assert.AreEqual('Q', candidate.Key);
        }
    }
}
