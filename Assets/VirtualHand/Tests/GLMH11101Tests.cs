using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H11-101 targeted EditMode tests: bimanual handover and
    /// stable/operating hand accounting over accepted coordinator
    /// transitions. Deterministic; no contact events fabricated.
    /// </summary>
    public class GLMH11101Tests
    {
        private static ulong _seq;

        private static GraspTransition T(GraspTransitionType type, FingerContactHand owner,
            int objectId, params FingerContactFinger[] fingers)
        {
            _seq++;
            return new GraspTransition
            {
                Type = type, ObjectId = objectId, OwnerHand = owner, HasOwner = true,
                ParticipatingFingers = fingers, Mode = GraspMode.Pinch,
                Reason = GraspTransitionReason.GraspSatisfied,
                TransitionSequence = _seq, TriggeringEventSequence = _seq,
                Time = 1.0 + _seq * 0.1,
            };
        }

        private static GraspTransition TReceiver(GraspTransitionType type, FingerContactHand owner,
            FingerContactHand receiver, int objectId, params FingerContactFinger[] fingers)
        {
            var t = T(type, owner, objectId, fingers);
            t.ReceiverHand = receiver;
            return t;
        }

        [Test]
        public void Acquire_MakesHandOperating()
        {
            var rt = new GLMH11101Runtime();
            rt.Consume(new[] { T(GraspTransitionType.GraspAcquired, FingerContactHand.Left, 1,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 1.0);

            Assert.AreEqual(HandRole.Operating, rt.RoleOf(FingerContactHand.Left));
            Assert.AreEqual(HandRole.Idle, rt.RoleOf(FingerContactHand.Right));
            Assert.AreEqual(1, rt.ObjectOf(FingerContactHand.Left));
            Assert.AreEqual("operating", rt.Log[0].Reason);
            Assert.AreEqual(2, rt.Log[0].ContactFingers);
        }

        [Test]
        public void HandoverPending_ThenCompleted_RolesSwap()
        {
            var rt = new GLMH11101Runtime();
            rt.Consume(new[] { T(GraspTransitionType.GraspAcquired, FingerContactHand.Left, 1,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 1.0);

            // Receiver touches the object: handover pending.
            rt.Consume(new[] { TReceiver(GraspTransitionType.HandoverPending, FingerContactHand.Left,
                FingerContactHand.Right, 1, FingerContactFinger.Thumb) }, 1.5);
            Assert.AreEqual(HandRole.HandoverSource, rt.RoleOf(FingerContactHand.Left));
            Assert.AreEqual(HandRole.HandoverReceiver, rt.RoleOf(FingerContactHand.Right));

            // Completion: receiver operates, previous owner becomes stable.
            rt.Consume(new[] { TReceiver(GraspTransitionType.HandoverCompleted, FingerContactHand.Right,
                FingerContactHand.Right, 1, FingerContactFinger.Thumb, FingerContactFinger.Index) }, 2.0);
            Assert.AreEqual(HandRole.Stable, rt.RoleOf(FingerContactHand.Left));
            Assert.AreEqual(HandRole.Operating, rt.RoleOf(FingerContactHand.Right));

            var last = rt.Log[rt.Log.Count - 1];
            Assert.AreEqual("handover_completed", last.Reason);
            Assert.AreEqual(FingerContactHand.Right, last.Hand);
        }

        [Test]
        public void HandoverAborted_OwnerResumesOperating()
        {
            var rt = new GLMH11101Runtime();
            rt.Consume(new[] { T(GraspTransitionType.GraspAcquired, FingerContactHand.Right, 2,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 1.0);
            rt.Consume(new[] { TReceiver(GraspTransitionType.HandoverPending, FingerContactHand.Right,
                FingerContactHand.Left, 2, FingerContactFinger.Index) }, 1.5);
            rt.Consume(new[] { TReceiver(GraspTransitionType.HandoverAborted, FingerContactHand.Right,
                FingerContactHand.Left, 2, FingerContactFinger.Thumb) }, 2.0);

            Assert.AreEqual(HandRole.Operating, rt.RoleOf(FingerContactHand.Right));
            Assert.AreEqual(HandRole.Idle, rt.RoleOf(FingerContactHand.Left));
            Assert.AreEqual(-1, rt.ObjectOf(FingerContactHand.Left),
                "aborted receiver must not retain a ghost object binding");
            StringAssert.Contains("handover_aborted", rt.Log[rt.Log.Count - 1].Reason);

            int beforeRelease = rt.Log.Count;
            rt.Consume(new[] { T(GraspTransitionType.GraspReleased, FingerContactHand.Right, 2,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 2.5);
            Assert.AreEqual(beforeRelease + 1, rt.Log.Count,
                "release must account only the surviving owner after abort");
            Assert.AreEqual(FingerContactHand.Right, rt.Log[rt.Log.Count - 1].Hand);
        }

        [Test]
        public void Release_ClearsAccounting()
        {
            var rt = new GLMH11101Runtime();
            rt.Consume(new[] { T(GraspTransitionType.GraspAcquired, FingerContactHand.Left, 3,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 1.0);
            rt.Consume(new[] { T(GraspTransitionType.GraspReleased, FingerContactHand.Left, 3,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 2.0);

            Assert.AreEqual(HandRole.Idle, rt.RoleOf(FingerContactHand.Left));
            Assert.AreEqual(-1, rt.ObjectOf(FingerContactHand.Left));
            Assert.AreEqual("released", rt.Log[rt.Log.Count - 1].Reason);
        }

        [Test]
        public void StableHand_AccountedThroughHandover()
        {
            var rt = new GLMH11101Runtime();
            rt.Consume(new[] { T(GraspTransitionType.GraspAcquired, FingerContactHand.Left, 4,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 1.0);
            rt.Consume(new[] { TReceiver(GraspTransitionType.HandoverPending, FingerContactHand.Left,
                FingerContactHand.Right, 4, FingerContactFinger.Index) }, 1.5);
            rt.Consume(new[] { TReceiver(GraspTransitionType.HandoverCompleted, FingerContactHand.Right,
                FingerContactHand.Right, 4, FingerContactFinger.Thumb, FingerContactFinger.Index) }, 2.0);

            // Count per-hand role lines: Left must have exactly one stable_hold.
            int stableLeft = 0;
            foreach (var entry in rt.Log)
                if (entry.Hand == FingerContactHand.Left && entry.Reason == "stable_hold")
                    stableLeft++;
            Assert.AreEqual(1, stableLeft, "stable hand accounted exactly once per handover");
        }

        [Test]
        public void Reset_ClearsRolesButKeepsLog()
        {
            var rt = new GLMH11101Runtime();
            rt.Consume(new[] { T(GraspTransitionType.GraspAcquired, FingerContactHand.Right, 5,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 1.0);
            int lines = rt.Log.Count;

            rt.Reset();
            Assert.AreEqual(HandRole.Idle, rt.RoleOf(FingerContactHand.Right));
            Assert.AreEqual(-1, rt.ObjectOf(FingerContactHand.Right));
            Assert.AreEqual(lines, rt.Log.Count, "reset keeps the evidence log");
        }
        // ------------------------------------------------------------------
        // Rework r2: per-hand contribution + exact-object terminal clearing
        // ------------------------------------------------------------------

        [Test]
        public void R2_StableHold_CreditedFromItsOwnContacts()
        {
            var rt = new GLMH11101Runtime();
            // Original owner had 2 fingers at acquire.
            rt.Consume(new[] { T(GraspTransitionType.GraspAcquired, FingerContactHand.Left, 1,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 1.0);

            // Receiver joins with 1 finger; completion transition carries the
            // NEW owner's finger set (2 fingers at completion).
            rt.Consume(new[] { TReceiver(GraspTransitionType.HandoverPending, FingerContactHand.Left,
                FingerContactHand.Right, 1, FingerContactFinger.Index) }, 1.5);
            rt.Consume(new[] { TReceiver(GraspTransitionType.HandoverCompleted, FingerContactHand.Right,
                FingerContactHand.Right, 1,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 2.0);

            var stable = FindLog(rt, FingerContactHand.Left, "stable_hold");
            Assert.AreEqual(2, stable.ContactFingers,
                "the previous owner is credited from ITS OWN acquired contacts (2), not the new owner's completion set");
        }

        [Test]
        public void R2_TerminalClearsExactObject_PastOwnerRolesDoNotSurvive()
        {
            var rt = new GLMH11101Runtime();
            rt.Consume(new[] { T(GraspTransitionType.GraspAcquired, FingerContactHand.Left, 2,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 1.0);
            rt.Consume(new[] { TReceiver(GraspTransitionType.HandoverPending, FingerContactHand.Left,
                FingerContactHand.Right, 2, FingerContactFinger.Index) }, 1.5);
            rt.Consume(new[] { TReceiver(GraspTransitionType.HandoverCompleted, FingerContactHand.Right,
                FingerContactHand.Right, 2,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 2.0);

            // Both hands now reference object 2 (Stable + Operating). A
            // release transition must clear BOTH (exact object id), leaving
            // no stale role/object behind.
            rt.Consume(new[] { T(GraspTransitionType.GraspReleased, FingerContactHand.Right, 2,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 3.0);

            Assert.AreEqual(HandRole.Idle, rt.RoleOf(FingerContactHand.Left),
                "the past owner's Stable role must not survive the terminal");
            Assert.AreEqual(HandRole.Idle, rt.RoleOf(FingerContactHand.Right));
            Assert.AreEqual(-1, rt.ObjectOf(FingerContactHand.Left));
            Assert.AreEqual(-1, rt.ObjectOf(FingerContactHand.Right));
            int releaseLines = 0;
            foreach (var l in rt.Log)
                if (l.Reason == "released") releaseLines++;
            Assert.AreEqual(2, releaseLines, "both hands get one exact released line");
        }

        private static HandAccountingEntry FindLog(GLMH11101Runtime rt, FingerContactHand hand, string reason)
        {
            foreach (var l in rt.Log)
                if (l.Hand == hand && l.Reason == reason)
                    return l;
            return default;
        }
    }
}
