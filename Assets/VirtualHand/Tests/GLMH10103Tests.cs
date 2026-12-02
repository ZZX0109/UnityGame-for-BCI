using Neuralife.VirtualHand.Interaction;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H10-103 targeted EditMode tests: finger switching, finger gaiting,
    /// regrasp and failure recovery scenario layer over accepted H08 events.
    /// </summary>
    public class GLMH10103Tests
    {
        private static ulong _seq;

        private static FingerContactEvent Ev(FingerContactEventType type, FingerContactHand hand,
            FingerContactFinger finger, int objectId, double t)
        {
            _seq++;
            return new FingerContactEvent
            {
                Type = type, Hand = hand, Finger = finger, ObjectId = objectId,
                Point = Vector3.zero, Normal = Vector3.up, Time = t,
                Sequence = _seq, TruthSource = FingerContactTruthSource.EngineCollision,
                CancelReason = FingerContactCancelReason.None,
            };
        }

        [Test]
        public void FreshCarry_ThenFingerGait()
        {
            var rt = new GLMH10103Runtime();
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0) }, 1.0);
            Assert.AreEqual(FingerContactFinger.Index, rt.CarrierOf(FingerContactHand.Left, 1));

            // Middle finger takes over: a gait switch.
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Middle, 1, 1.2) }, 1.2);
            Assert.AreEqual(FingerContactFinger.Middle, rt.CarrierOf(FingerContactHand.Left, 1));
            Assert.AreEqual("switch", rt.Log[rt.Log.Count - 1].Reason);
            Assert.AreEqual(FingerContactFinger.Index, rt.Log[rt.Log.Count - 1].FromFinger);
            Assert.AreEqual(FingerContactFinger.Middle, rt.Log[rt.Log.Count - 1].ToFinger);
        }

        [Test]
        public void CancelThenRegrasp_SameFinger_InsideWindow()
        {
            var rt = new GLMH10103Runtime();
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Thumb, 2, 1.0) }, 1.0);
            rt.Consume(new[] { Ev(FingerContactEventType.Cancel, FingerContactHand.Right, FingerContactFinger.Thumb, 2, 1.5) }, 1.5);
            Assert.IsTrue(rt.AwaitingRecovery(FingerContactHand.Right));

            // Same finger returns inside the window: regrasp.
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Thumb, 2, 1.8) }, 1.8);
            Assert.AreEqual(FingerContactFinger.Thumb, rt.CarrierOf(FingerContactHand.Right, 2));
            Assert.IsFalse(rt.AwaitingRecovery(FingerContactHand.Right));
            Assert.AreEqual("regrasp", rt.Log[rt.Log.Count - 1].Reason);
            Assert.AreEqual(RecoveryStrategy.Regrasp, rt.Log[rt.Log.Count - 1].Strategy);
        }

        [Test]
        public void CancelThenOtherFinger_RecoveredGait()
        {
            var rt = new GLMH10103Runtime();
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 3, 1.0) }, 1.0);
            rt.Consume(new[] { Ev(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Index, 3, 1.5) }, 1.5);

            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Middle, 3, 1.7) }, 1.7);
            Assert.AreEqual(FingerContactFinger.Middle, rt.CarrierOf(FingerContactHand.Left, 3));
            Assert.AreEqual("recovered_gait", rt.Log[rt.Log.Count - 1].Reason);
            Assert.AreEqual(RecoveryStrategy.FingerGait, rt.Log[rt.Log.Count - 1].Strategy);
        }

        [Test]
        public void RecoveryWindowExpiry_DropsTheObject()
        {
            var rt = new GLMH10103Runtime { RecoveryWindowSeconds = 0.5 };
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 4, 1.0) }, 1.0);
            rt.Consume(new[] { Ev(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Index, 4, 1.5) }, 1.5);

            // Return after the window: dropped, and the Down starts a fresh carry.
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 4, 3.0) }, 3.0);
            Assert.AreEqual("dropped", rt.Log[rt.Log.Count - 2].Reason);
            Assert.AreEqual(RecoveryStrategy.Reset, rt.Log[rt.Log.Count - 2].Strategy);
            Assert.AreEqual(FingerContactFinger.Index, rt.CarrierOf(FingerContactHand.Left, 4),
                "the late Down re-acquires as a fresh carry");
        }

        [Test]
        public void CancelOfNonCarrier_IsIgnored()
        {
            var rt = new GLMH10103Runtime();
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 5, 1.0) }, 1.0);
            // Middle finger was never carrying; a cancel from it must not
            // disturb the episode (defensive de-duplication).
            rt.Consume(new[] { Ev(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Middle, 5, 1.1) }, 1.1);
            Assert.IsFalse(rt.AwaitingRecovery(FingerContactHand.Left));
            Assert.AreEqual(FingerContactFinger.Index, rt.CarrierOf(FingerContactHand.Left, 5));
        }

        [Test]
        public void BothHands_Independent()
        {
            var rt = new GLMH10103Runtime();
            rt.Consume(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 6, 1.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Thumb, 7, 1.0),
            }, 1.0);
            rt.Consume(new[] { Ev(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Index, 6, 1.5) }, 1.5);

            Assert.IsTrue(rt.AwaitingRecovery(FingerContactHand.Left));
            Assert.IsFalse(rt.AwaitingRecovery(FingerContactHand.Right), "the other hand is untouched");
            Assert.AreEqual(FingerContactFinger.Thumb, rt.CarrierOf(FingerContactHand.Right, 7));

            rt.ResetHand(FingerContactHand.Left);
            Assert.IsNull(rt.CarrierOf(FingerContactHand.Left, 6));
        }
        // ------------------------------------------------------------------
        // Rework r2: episode identity on terminals, Up handling, categories
        // ------------------------------------------------------------------

        [Test]
        public void R2_OrdinaryUp_IsNormalRelease()
        {
            var rt = new GLMH10103Runtime();
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0) }, 1.0);
            rt.Consume(new[] { Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.5) }, 1.5);

            Assert.IsNull(rt.CarrierOf(FingerContactHand.Left, 1));
            Assert.AreEqual("normal_release", rt.Log[rt.Log.Count - 1].Reason);
            Assert.AreEqual(RecoveryStrategy.None, rt.Log[rt.Log.Count - 1].Strategy);
            Assert.IsFalse(rt.AwaitingRecovery(FingerContactHand.Left),
                "a normal release is not a loss: no recovery window opens");
        }

        [Test]
        public void R2_CancelFromUnrelatedObject_IsIgnored()
        {
            var rt = new GLMH10103Runtime();
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 2, 1.0) }, 1.0);
            // Cancel naming a DIFFERENT object (stale/foreign): must not move
            // the active episode into recovery.
            rt.Consume(new[] { Ev(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Index, 99, 1.2) }, 1.2);
            Assert.IsFalse(rt.AwaitingRecovery(FingerContactHand.Left));
            Assert.AreEqual(FingerContactFinger.Index, rt.CarrierOf(FingerContactHand.Left, 2),
                "the active episode is untouched by the foreign cancel");
        }

        [Test]
        public void R2_TransferLossRecoveryRelease_AreDistinctLogCategories()
        {
            var rt = new GLMH10103Runtime();

            // Transfer: gait switch.
            rt.Consume(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 3, 1.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Middle, 3, 1.1),
            }, 1.1);
            Assert.AreEqual("switch", rt.Log[0].Reason, "gait switch = transfer");

            // Loss: cancel opens the recovery window.
            rt.Consume(new[] { Ev(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Middle, 3, 1.5) }, 1.5);
            Assert.IsTrue(rt.AwaitingRecovery(FingerContactHand.Left));

            // Recovery: same finger regrasps in the window.
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Middle, 3, 1.8) }, 1.8);
            Assert.AreEqual("regrasp", rt.Log[rt.Log.Count - 1].Reason);

            // Normal release.
            rt.Consume(new[] { Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Middle, 3, 2.2) }, 2.2);
            Assert.AreEqual("normal_release", rt.Log[rt.Log.Count - 1].Reason);
        }

        [Test]
        public void R2_DuplicateUpAfterRelease_IsIgnored()
        {
            var rt = new GLMH10103Runtime();
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 4, 1.0) }, 1.0);
            rt.Consume(new[] { Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 4, 1.5) }, 1.5);
            int lines = rt.Log.Count;
            rt.Consume(new[] { Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 4, 1.6) }, 1.6);
            Assert.AreEqual(lines, rt.Log.Count, "a duplicate Up is a no-op (zero ghost terminals)");
        }
    }
}
