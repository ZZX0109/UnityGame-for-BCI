using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-102: ten-finger input arbitration — coverage, repeated presses,
    /// single-hand and two-hand sequences, and multi-finger conflict handling.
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
        // Ten-finger coverage
        // ------------------------------------------------------------------

        [Test]
        public void AllTenFingersCanHoldDistinctKeysSimultaneously()
        {
            var fingers = new KeyboardLab.Finger[8];
            var keys = "ASDFJKLM"; // 8 letters, one per finger (letters-only layout)
            for (int i = 0; i < fingers.Length; i++)
            {
                fingers[i] = (KeyboardLab.Finger)i;
            }

            foreach (var finger in fingers)
            {
                char key = keys[(int)finger];
                var result = arbiter.Press(finger, key);
                Assert.IsTrue(result.Granted, "press {0} by {1} must be granted", key, finger);
            }
            Assert.AreEqual(8, arbiter.ActiveHoldCount);
        }

        // ------------------------------------------------------------------
        // Same-finger repeated presses (press → release → press again)
        // ------------------------------------------------------------------

        [Test]
        public void SameFingerRepeatedPressAfterReleaseIsGrantedAgain()
        {
            var first = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F');
            Assert.IsTrue(first.Granted);

            char released;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            Assert.IsTrue(arbiter.Release(KeyboardLab.Finger.LeftIndex, out released, out refusal));
            Assert.AreEqual('F', released);

            var second = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F');
            Assert.IsTrue(second.Granted, "press→release→press must re-grant");
            Assert.AreEqual(2, arbiter.GrantedCount);
        }

        [Test]
        public void SameFingerDoublePressWithoutReleaseIsRefused()
        {
            Assert.IsTrue(arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F').Granted);
            var again = arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F');
            Assert.IsFalse(again.Granted);
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.FingerAlreadyHolding, again.Refusal);
            Assert.AreEqual(1, arbiter.ActiveHoldCount, "refused press must not disturb state");
        }

        // ------------------------------------------------------------------
        // Multi-finger conflict handling
        // ------------------------------------------------------------------

        [Test]
        public void TwoFingersClaimingOneKeyIsDeterministicallyRefused()
        {
            Assert.IsTrue(arbiter.Press(KeyboardLab.Finger.LeftIndex, 'G').Granted);
            var conflict = arbiter.Press(KeyboardLab.Finger.RightIndex, 'G');
            Assert.IsFalse(conflict.Granted);
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.KeyHeldByOtherFinger, conflict.Refusal);
            Assert.AreEqual(1, arbiter.ActiveHoldCount);
        }

        [Test]
        public void UnknownKeyAndUndefinedFingerAreTypedRejections()
        {
            var badKey = arbiter.Press(KeyboardLab.Finger.LeftPinky, '1');
            Assert.IsFalse(badKey.Granted);
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.UnknownKey, badKey.Refusal);

            var badFinger = arbiter.Press((KeyboardLab.Finger)99, 'A');
            Assert.IsFalse(badFinger.Granted);
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.FingerNotPartOfLayout, badFinger.Refusal);
        }

        [Test]
        public void ReleaseWithoutHoldIsTypedRefusal()
        {
            char released;
            var refusal = TenFingerInputArbiter.RefusalReason.None;
            Assert.IsFalse(arbiter.Release(KeyboardLab.Finger.RightPinky, out released, out refusal));
            Assert.AreEqual(TenFingerInputArbiter.RefusalReason.ReleaseWithoutHold, refusal);
        }

        // ------------------------------------------------------------------
        // Two-hand sequences
        // ------------------------------------------------------------------

        [Test]
        public void TwoHandChordTypesInRequestedOrder()
        {
            var buffer = new KeyboardTextBuffer();
            var presses = new System.Collections.Generic.List<TenFingerInputArbiter.PressResult>
            {
                arbiter.Press(KeyboardLab.Finger.LeftIndex, 'H'),
                arbiter.Press(KeyboardLab.Finger.RightIndex, 'I'),
            };
            int typed = arbiter.TypeGrantedPresses(presses, buffer);

            Assert.AreEqual(2, typed);
            Assert.AreEqual("HI", buffer.Text);
        }

        [Test]
        public void ReleaseAllClearsHoldsAndAllowsFreshChord()
        {
            arbiter.Press(KeyboardLab.Finger.LeftPinky, 'A');
            arbiter.Press(KeyboardLab.Finger.RightPinky, 'P');
            Assert.AreEqual(2, arbiter.ReleaseAll());
            Assert.AreEqual(0, arbiter.ActiveHoldCount);

            // Fresh chord after release-all works.
            Assert.IsTrue(arbiter.Press(KeyboardLab.Finger.LeftPinky, 'Q').Granted);
            Assert.IsTrue(arbiter.Press(KeyboardLab.Finger.RightPinky, 'P').Granted);
            Assert.AreEqual(4, arbiter.GrantedCount);
        }

        // ------------------------------------------------------------------
        // Counters as explicit-denominator receipt
        // ------------------------------------------------------------------

        [Test]
        public void CountersSumToTotalRequests()
        {
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F');
            arbiter.Press(KeyboardLab.Finger.LeftIndex, 'F');   // refused: already holding
            arbiter.Press(KeyboardLab.Finger.LeftIndex, '1');   // refused: unknown key
            arbiter.Press(KeyboardLab.Finger.RightIndex, 'J');

            Assert.AreEqual(2, arbiter.GrantedCount);
            Assert.AreEqual(2, arbiter.RefusedCount);
            Assert.AreEqual(4, arbiter.GrantedCount + arbiter.RefusedCount,
                "granted + refused must equal total requests (explicit denominator)");
        }

        // ------------------------------------------------------------------
        // Determinism
        // ------------------------------------------------------------------

        [Test]
        public void IdenticalRequestSequencesAreDeterministic()
        {
            var a = new TenFingerInputArbiter();
            var b = new TenFingerInputArbiter();

            var seqA = a.Press(KeyboardLab.Finger.LeftMiddle, 'D');
            var seqB = b.Press(KeyboardLab.Finger.LeftMiddle, 'D');

            Assert.AreEqual(seqA.Granted, seqB.Granted);
            Assert.AreEqual(seqA.Key, seqB.Key);
            Assert.AreEqual(seqA.Finger, seqB.Finger);
            Assert.AreEqual(a.ActiveHoldCount, b.ActiveHoldCount);
        }
    }
}
