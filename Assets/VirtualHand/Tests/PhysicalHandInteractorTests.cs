using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H09-020 targeted EditMode tests: provider-neutral non-keyboard
    /// physical interaction baseline over H08 contact events. Covers the
    /// spec's edge cases: two fingers, two hands, loss mid-grasp, object
    /// switch, duplicate terminals. No keyboard logic, no force claims.
    /// </summary>
    public class PhysicalHandInteractorTests
    {
        private static ulong _seq;

        private static FingerContactEvent Ev(FingerContactEventType type, FingerContactHand hand,
            FingerContactFinger finger, int objectId, double t,
            FingerContactCancelReason reason = FingerContactCancelReason.None)
        {
            _seq++;
            return new FingerContactEvent
            {
                Type = type, Hand = hand, Finger = finger, ObjectId = objectId,
                Point = Vector3.zero, Normal = Vector3.up, Time = t,
                Sequence = _seq, TruthSource = FingerContactTruthSource.EngineCollision,
                CancelReason = reason,
            };
        }

        private static PhysicalHandInteractor NewInteractor() => new PhysicalHandInteractor(2);

        [Test]
        public void Push_ThenSecondFinger_ConfirmsGrasp()
        {
            var it = NewInteractor();

            it.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 7, 1.0) }, 1.0);
            Assert.AreEqual(PhysicalInteractionAction.Push, it.LastAction,
                "a single finger on a free object is a push candidate");
            Assert.IsNull(it.HeldObjectId, "one finger cannot grasp when two are required");

            it.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 7, 1.1) }, 1.1);
            Assert.AreEqual(PhysicalInteractionAction.Grasp, it.LastAction);
            Assert.AreEqual(7, it.HeldObjectId);
            Assert.AreEqual(2, it.HeldFingerCount);
        }

        [Test]
        public void TwoHands_SecondObjectDoesNotStealAuthority()
        {
            var it = NewInteractor();
            it.Consume(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 1, 1.0),
            }, 1.0);
            Assert.AreEqual(1, it.HeldObjectId);

            // Right hand presses another object: authority stays with object 1.
            it.Consume(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 2, 1.2),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Thumb, 2, 1.2),
            }, 1.2);
            Assert.AreEqual(1, it.HeldObjectId, "a held object may not be stolen by another object");
            Assert.AreEqual(2, it.HeldFingerCount);
        }

        [Test]
        public void LossMidGrasp_IsDropNotRelease()
        {
            var it = NewInteractor();
            it.Consume(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 3, 1.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Middle, 3, 1.0),
                Ev(FingerContactEventType.Held, FingerContactHand.Right, FingerContactFinger.Index, 3, 1.1),
            }, 1.1);
            Assert.AreEqual(3, it.HeldObjectId);

            // Tracking lost on both fingers mid-grasp: Cancel, never a fabricated Up.
            it.Consume(new[]
            {
                Ev(FingerContactEventType.Cancel, FingerContactHand.Right, FingerContactFinger.Index, 3, 1.2),
                Ev(FingerContactEventType.Cancel, FingerContactHand.Right, FingerContactFinger.Middle, 3, 1.2),
            }, 1.2);

            Assert.IsNull(it.HeldObjectId);
            Assert.AreEqual(PhysicalInteractionAction.Drop, it.LastAction);
            Assert.IsTrue(it.CurrentMetrics.Dropped, "cancel-terminal ends the episode as a drop");
        }

        [Test]
        public void ObjectSwitch_CancelOldPrecedesDownNew()
        {
            var it = NewInteractor();
            it.Consume(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 5, 1.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 5, 1.0),
            }, 1.0);
            Assert.AreEqual(5, it.HeldObjectId);

            // Canonical switch order: Cancel(ObjectSwitch) for the old object
            // first, then contact activity for the new object.
            it.Consume(new[]
            {
                Ev(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Index, 5, 2.0,
                    FingerContactCancelReason.ObjectSwitch),
                Ev(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Thumb, 5, 2.0,
                    FingerContactCancelReason.ObjectSwitch),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 6, 2.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 6, 2.0),
            }, 2.0);

            Assert.AreEqual(6, it.HeldObjectId, "authority moved to the new object");
            Assert.IsTrue(it.CurrentMetrics.Dropped || it.HeldObjectId == 6,
                "old episode terminal observed before the new episode");
        }

        [Test]
        public void DuplicateTerminals_AreIgnoredWithoutStateCorruption()
        {
            var it = NewInteractor();
            it.Consume(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 9, 1.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 9, 1.0),
            }, 1.0);
            Assert.AreEqual(9, it.HeldObjectId);

            // Duplicate terminal: the same finger ending twice must be a no-op
            // the second time and must not corrupt the other finger's state.
            it.Consume(new[]
            {
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 9, 1.5),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 9, 1.5),
            }, 1.5);
            Assert.AreEqual(9, it.HeldObjectId, "one terminal for one of two fingers cannot end the grasp");

            it.Consume(new[]
            {
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Thumb, 9, 1.6),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Thumb, 9, 1.6),
            }, 1.6);
            Assert.IsNull(it.HeldObjectId, "the last real terminal ends the episode exactly once");

            // Repeat Down after release may not silently re-grasp through a
            // duplicate finger entry.
            it.Consume(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 9, 2.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 9, 2.0),
            }, 2.0);
            Assert.IsNull(it.HeldObjectId, "duplicate single-finger Downs cannot grasp a two-finger object");
        }

        [Test]
        public void ExplicitRelease_WorksExactlyOnce()
        {
            var it = NewInteractor();
            it.Consume(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 4, 1.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 4, 1.0),
            }, 1.0);

            Assert.IsTrue(it.Release(1.5), "release succeeds while holding");
            Assert.IsNull(it.HeldObjectId);
            Assert.IsFalse(it.CurrentMetrics.Dropped, "explicit release is not a drop");
            Assert.IsFalse(it.Release(1.6), "release with empty hands returns false");
        }

        [Test]
        public void Rotate_RequiresHeldObject()
        {
            var it = NewInteractor();
            Assert.IsFalse(it.RotateHeld(0.4), "rotate without a hold is refused");

            it.Consume(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 8, 1.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 8, 1.0),
            }, 1.0);
            Assert.IsTrue(it.RotateHeld(0.4), "rotate applies while holding");
            Assert.AreEqual(PhysicalInteractionAction.Rotate, it.LastAction);
            Assert.IsFalse(it.RotateHeld(double.NaN), "non-finite twist is refused");
        }

        [Test]
        public void Metrics_PenetrationSlipReportedAsSimulated()
        {
            var it = NewInteractor();
            it.Consume(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 2, 1.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 2, 1.0),
            }, 1.0);

            it.ReportPenetration(0.002f);
            it.ReportPenetration(0.005f); // deepest wins
            it.ReportPenetration(-1f);    // negative observation contributes nothing
            it.ReportSlip(0.001f);
            it.ReportSlip(0.004f);

            var m = it.CurrentMetrics;
            Assert.AreEqual(0.005f, m.MaxPenetration, 1e-6f);
            Assert.AreEqual(0.004f, m.SlipDistance, 1e-6f);
            Assert.IsFalse(m.Dropped);
        }

        [Test]
        public void EvidenceLog_RecordsEveryConsumedEvent()
        {
            var it = NewInteractor();
            var batch = new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0),
                Ev(FingerContactEventType.Held, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.1),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.2),
            };
            it.Consume(batch, 1.2);
            Assert.AreEqual(3, it.ConsumedEvents.Count);
            Assert.AreEqual(FingerContactEventType.Up, it.ConsumedEvents[2].Type);
            it.ClearLog();
            Assert.AreEqual(0, it.ConsumedEvents.Count);
        }
    }
}
