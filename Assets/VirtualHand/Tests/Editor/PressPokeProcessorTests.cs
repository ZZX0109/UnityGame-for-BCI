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

        // ---- r3 (review): depth-driven simulated displacement -------------

        static FingerContactEvent EvAt(FingerContactEventType type, FingerContactHand hand,
            FingerContactFinger finger, int objectId, ulong seq, Vector3 point, double time = 1.0)
        {
            var e = Ev(type, hand, finger, objectId, seq, time);
            e.Point = point;
            return e;
        }

        [Test]
        public void DepthDrivenDisplacement_FollowsContactDepthNotConstant()
        {
            var target = new NonGraspActionTarget(7, 1, null,
                UnityEngine.Vector3.up, maxTravelMeters: 0.02);
            var go = new GameObject("pressTarget");
            go.transform.position = Vector3.zero; // rest plane through origin
            try
            {
                var proc = new PressPokeProcessor(target) { ObjectTransform = go.transform };

                // Shallow contact: 25% of the 0.02 m travel.
                var shallow = EvAt(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 7, 1, new Vector3(0f, 0.005f, 0f));
                var shallowResults = proc.EvaluatePressAllWithDepth(
                    new[] { shallow });
                Assert.AreEqual(PressPokeTransition.Pressed,
                    shallowResults[0].Transition);
                Assert.AreEqual(0.005, shallowResults[0].DisplacementMeters, 1e-6,
                    "displacement equals the projected contact depth, not a constant");

                // Release, then a DEEPER contact must yield a LARGER
                // displacement — the value tracks geometry.
                proc.ReleaseOrCancel();
                var deep = EvAt(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 7, 2, new Vector3(0f, 0.015f, 0f));
                var deepResults = proc.EvaluatePressAllWithDepth(new[] { deep });
                Assert.AreEqual(0.015, deepResults[0].DisplacementMeters, 1e-6,
                    "deeper contact yields larger displacement");

                // Travel beyond the limit clamps to MaxTravelMeters.
                proc.ReleaseOrCancel();
                var beyond = EvAt(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 7, 3, new Vector3(0f, 0.5f, 0f));
                var beyondResults = proc.EvaluatePressAllWithDepth(new[] { beyond });
                Assert.AreEqual(target.MaxTravelMeters,
                    beyondResults[0].DisplacementMeters, 1e-9,
                    "displacement clamps to the declared travel bound");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void DepthDrivenDisplacement_ActuationFractionBoundsTheDepth()
        {
            // Soft button: 50% actuation fraction caps the depth at half travel.
            var target = new NonGraspActionTarget(7, 1, null,
                UnityEngine.Vector3.up, maxTravelMeters: 0.02,
                pressActuationFraction: 0.5);
            var go = new GameObject("pressTargetSoft");
            go.transform.position = Vector3.zero;
            try
            {
                var proc = new PressPokeProcessor(target) { ObjectTransform = go.transform };
                var deep = EvAt(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 7, 1, new Vector3(0f, 0.015f, 0f));
                var results = proc.EvaluatePressAllWithDepth(new[] { deep });
                Assert.AreEqual(0.01, results[0].DisplacementMeters, 1e-9,
                    "soft button caps displacement at actuationFraction x travel");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void DepthDrivenDisplacement_NullTransformFallsBackToConstant()
        {
            var target = new NonGraspActionTarget(7, 1, null,
                UnityEngine.Vector3.up, maxTravelMeters: 0.02,
                pressActuationFraction: 1.0);
            var proc = new PressPokeProcessor(target) { ObjectTransform = null };
            var down = EvAt(FingerContactEventType.Down, FingerContactHand.Left,
                FingerContactFinger.Index, 7, 1, new Vector3(0f, 0.005f, 0f));
            var results = proc.EvaluatePressAllWithDepth(new[] { down });
            Assert.AreEqual(target.SimulatedPressDisplacementMeters(),
                results[0].DisplacementMeters, 1e-9,
                "without a transform the documented constant fallback applies");
        }
        // ---- r4 (review): in-batch monotonicity against a TEMPORARY
        // watermark; atomic rejection of [8,7] and [8,8] ----

        [Test]
        public void Consume_RefusesInBatchRegression_BothAboveOldWatermark()
        {
            // Hour17 counterexample: previous watermark 5, batch [8,7].
            // Both are above 5, so the old pre-validation passed and the
            // committed watermark REGRESSED to 7. It must throw and leave
            // the watermark untouched.
            var target = new NonGraspActionTarget(objectId: 7, requiredFingerCount: 1);
            var proc = new PressPokeProcessor(target);
            proc.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 7, 5),
            });

            var regressing = new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 7, 8),
                Ev(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Middle, 7, 7),
            };
            Assert.Throws<InvalidOperationException>(() => proc.ConsumeAuthorizedEvents(regressing),
                "an in-batch regression must be refused atomically");

            // The watermark must NOT have moved (no half-committed state):
            // sequence 8 remains consumable in a valid later batch.
            Assert.DoesNotThrow(() => proc.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Held, FingerContactHand.Left,
                    FingerContactFinger.Index, 7, 8),
            }));
        }

        [Test]
        public void Consume_RefusesInBatchDuplicate()
        {
            // Hour17 counterexample: [8,8] — the duplicate passes any check
            // that only compares against the pre-batch watermark.
            var target = new NonGraspActionTarget(objectId: 7, requiredFingerCount: 1);
            var proc = new PressPokeProcessor(target);
            proc.ConsumeAuthorizedEvents(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 7, 5),
            });

            var duplicate = new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 7, 8),
                Ev(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Middle, 7, 8),
            };
            Assert.Throws<InvalidOperationException>(() => proc.ConsumeAuthorizedEvents(duplicate),
                "an in-batch duplicate sequence must be refused");
        }
    }
}
