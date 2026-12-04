// GLM-H08-110 targeted EditMode tests: the non-grasp press/poke path —
// object-scoped event consumption, the press depth model, release vs
// abort semantics, batch pre-validation, per-event ordered transitions
// and the bounded press geometry. Deterministic, synthetic contact
// events over the accepted H08-021/H08-022 feed types.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.NonGrasp;

namespace Neuralife.VirtualHand.Tests
{
    public class PressPokeProcessorTests
    {
        static FingerContactEvent Ev(FingerContactEventType type, FingerContactHand hand,
            FingerContactFinger finger, int objectId, ulong seq, double time = 1.0)
        {
            return new FingerContactEvent
            {
                Type = type,
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                Point = Vector3.zero,
                Normal = Vector3.up,
                Time = time,
                Sequence = seq,
                TruthSource = FingerContactTruthSource.EngineCollision,
                CancelReason = FingerContactCancelReason.None,
            };
        }

        [Test]
        public void PressAchieves_AtDeclaredFingerCount_AndReleasesOnUp()
        {
            var target = new NonGraspActionTarget(objectId: 7, requiredFingerCount: 1);
            var proc = new PressPokeProcessor(target);
            var feed = new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 7, 1),
            };
            Assert.AreEqual(PressPokeTransition.Pressed, proc.EvaluatePress(proc.ConsumeAuthorizedEvents(feed)));
            Assert.IsTrue(proc.IsPressed);

            var release = new[]
            {
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 7, 2),
            };
            Assert.AreEqual(PressPokeTransition.Released, proc.EvaluatePress(proc.ConsumeAuthorizedEvents(release)));
            Assert.IsFalse(proc.IsPressed);
        }

        [Test]
        public void Consume_SkipsForeignObjects_AppliesHandFilter_RefusesReplay()
        {
            var target = new NonGraspActionTarget(objectId: 7, requiredFingerCount: 1,
                handFilter: FingerContactHand.Right);
            var proc = new PressPokeProcessor(target);
            var feed = new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 7, 1),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 8, 2),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 7, 3),
            };
            var consumed = proc.ConsumeAuthorizedEvents(feed);
            Assert.AreEqual(1, consumed.Count,
                "the left-hand event and the foreign-object event are both skipped");
            Assert.AreEqual(FingerContactHand.Right, consumed[0].Hand);

            // A replayed sequence is refused: the feed is monotonic.
            Assert.Throws<InvalidOperationException>(() => proc.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Held, FingerContactHand.Right, FingerContactFinger.Index, 7, 3),
            }), "a replayed sequence is refused");
        }

        [Test]
        public void R2_BatchPreValidation_NoHalfCommittedState()
        {
            var target = new NonGraspActionTarget(objectId: 7, requiredFingerCount: 1);
            var proc = new PressPokeProcessor(target);
            // First commit one event so the watermark is armed.
            proc.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 7, 5),
            });

            // A batch that is fine at the front but regresses at the back
            // must commit NOTHING (not even the valid front).
            var mixed = new[]
            {
                Ev(FingerContactEventType.Held, FingerContactHand.Left, FingerContactFinger.Index, 7, 6),
                Ev(FingerContactEventType.Held, FingerContactHand.Left, FingerContactFinger.Index, 7, 5), // regression
            };
            Assert.Throws<InvalidOperationException>(() => proc.ConsumeAuthorizedEvents(mixed),
                "a mid-batch sequence regression is refused");

            // The watermark is still 5: re-feeding the valid event works.
            var retried = proc.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Held, FingerContactHand.Left, FingerContactFinger.Index, 7, 6),
            });
            Assert.AreEqual(1, retried.Count,
                "no half-committed state: the whole batch is retriable after a refusal");
        }

        [Test]
        public void R2_PerEventTransitions_SameBatchDownThenUp()
        {
            var target = new NonGraspActionTarget(objectId: 7, requiredFingerCount: 1);
            var proc = new PressPokeProcessor(target);
            var batch = new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 7, 1),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 7, 2),
            };
            var transitions = proc.EvaluatePressAll(proc.ConsumeAuthorizedEvents(batch));
            Assert.AreEqual(2, transitions.Count,
                "per-event ordered transitions: the press edge is not hidden");
            Assert.AreEqual(PressPokeTransition.Pressed, transitions[0]);
            Assert.AreEqual(PressPokeTransition.Released, transitions[1]);
            Assert.IsFalse(proc.IsPressed);
        }

        [Test]
        public void R2_PressGeometry_BoundedSimulatedDisplacement()
        {
            var target = new NonGraspActionTarget(objectId: 7, requiredFingerCount: 1,
                localPressAxis: new Vector3(0f, 2f, 0f), // un-normalised on purpose
                maxTravelMeters: 0.02, pressActuationFraction: 0.75);
            Assert.AreEqual(1f, target.LocalPressAxis.y, 1e-5, "the press axis is normalised by the gate");
            Assert.AreEqual(0.015, target.SimulatedPressDisplacementMeters(), 1e-12,
                "the SIMULATED displacement = actuation fraction x travel, bounded");

            // Non-finite travel and out-of-range actuation refused.
            Assert.Throws<ArgumentException>(() => new NonGraspActionTarget(7, 1,
                maxTravelMeters: double.NaN));
            Assert.Throws<ArgumentException>(() => new NonGraspActionTarget(7, 1,
                pressActuationFraction: 1.5));
            Assert.Throws<ArgumentException>(() => new NonGraspActionTarget(7, 1,
                localPressAxis: Vector3.zero));
        }

        [Test]
        public void TwoHandButton_NeedsBothHands_CancelAbortsWithoutRelease()
        {
            var target = new NonGraspActionTarget(objectId: 9, requiredFingerCount: 2);
            var proc = new PressPokeProcessor(target);

            var oneHand = new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 9, 1),
            };
            Assert.AreEqual(PressPokeTransition.None, proc.EvaluatePress(proc.ConsumeAuthorizedEvents(oneHand)),
                "one finger does not achieve a 2-finger press");
            Assert.IsFalse(proc.IsPressed);

            var secondHand = new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 9, 2),
            };
            Assert.AreEqual(PressPokeTransition.Pressed, proc.EvaluatePress(proc.ConsumeAuthorizedEvents(secondHand)));
            Assert.IsTrue(proc.IsPressed);

            // Tracking loss mid-press: Abort, never a fabricated Released.
            var cancel = new[]
            {
                Ev(FingerContactEventType.Cancel, FingerContactHand.Right, FingerContactFinger.Index, 9, 3),
            };
            Assert.AreEqual(PressPokeTransition.Aborted, proc.EvaluatePress(proc.ConsumeAuthorizedEvents(cancel)),
                "a cancel mid-press aborts instead of fabricating a release");
            Assert.IsFalse(proc.IsPressed);
        }

        [Test]
        public void ReleaseOrCancel_OutOfBand_AbortsOnlyWhenPressed()
        {
            var target = new NonGraspActionTarget(objectId: 3, requiredFingerCount: 1);
            var proc = new PressPokeProcessor(target);
            Assert.AreEqual(PressPokeTransition.None, proc.ReleaseOrCancel(),
                "cancelling an idle press is a no-op");

            proc.EvaluatePress(proc.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 3, 1),
            }));
            Assert.AreEqual(PressPokeTransition.Aborted, proc.ReleaseOrCancel(),
                "an active press aborts on out-of-band cancel");
            Assert.IsFalse(proc.IsPressed);
        }
    }
}
