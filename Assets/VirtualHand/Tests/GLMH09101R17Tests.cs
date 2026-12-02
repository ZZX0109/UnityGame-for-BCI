using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H09-101 targeted EditMode tests (rework r3, R17 baseline 259ea61):
    /// the classifier is submitted as PARTIAL reusable infrastructure —
    /// these tests drive the Host-owned BimanualGraspCoordinator read-only
    /// to demonstrate the classification contract; they do NOT constitute
    /// a playable scene or Host policy adoption (single integration owner).
    /// </summary>
    public class GLMH09101R17Tests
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

        /// <summary>
        /// Drives the REAL Host-owned coordinator (R17) with a finger set and
        /// returns the grip classification of the first acquisition.
        /// </summary>
        private static (object _, GripShapeVerdict verdict, BimanualGraspCoordinator coordinator)
            GraspAndClassify(FingerContactFinger[] fingers, int objectId)
        {
            var coordinator = new BimanualGraspCoordinator(new[]
            {
                // Hook-shaped: all four non-thumb fingers required.
                new GraspModePolicy(GraspMode.Power,
                    FingerContactFinger.Index, FingerContactFinger.Middle,
                    FingerContactFinger.Ring, FingerContactFinger.Little),
                GraspModePolicy.Defaults()[0],
                GraspModePolicy.Defaults()[1],
                GraspModePolicy.Defaults()[2],
            });
            var classifier = new GLMH09101GripClassifier();
            var batch = new List<FingerContactEvent>();
            foreach (var f in fingers)
                batch.Add(Ev(FingerContactEventType.Down, FingerContactHand.Left, f, objectId, 1.0));
            var transitions = coordinator.ConsumeAuthorizedFrame(batch);
            var verdicts = classifier.ClassifyAll(transitions);
            Assert.GreaterOrEqual(verdicts.Count, 1, "an acquisition must produce a verdict");
            return (null, verdicts[verdicts.Count - 1], coordinator);
        }

        [Test]
        public void ThumblessFingerSet_ClassifiesAsHook()
        {
            var (_, verdict, _) = GraspAndClassify(new[]
            {
                FingerContactFinger.Index, FingerContactFinger.Middle,
                FingerContactFinger.Ring, FingerContactFinger.Little,
            }, 1);
            Assert.AreEqual(GripShape.Hook, verdict.Shape);
            Assert.IsTrue(verdict.IsHook);
            Assert.AreEqual(4, verdict.FingerCount);
        }

        [Test]
        public void ThumbPlusIndex_ClassifiesAsPadPinch()
        {
            var (_, verdict, _) = GraspAndClassify(new[]
            {
                FingerContactFinger.Thumb, FingerContactFinger.Index,
            }, 2);
            Assert.AreEqual(GripShape.PadPinch, verdict.Shape);
            Assert.IsFalse(verdict.IsHook);
        }

        [Test]
        public void ThumbIndexMiddle_ClassifiesAsTripod()
        {
            var (_, verdict, _) = GraspAndClassify(new[]
            {
                FingerContactFinger.Thumb, FingerContactFinger.Index, FingerContactFinger.Middle,
            }, 3);
            Assert.AreEqual(GripShape.Tripod, verdict.Shape);
        }

        [Test]
        public void WholeHand_ClassifiesAsPowerWrap()
        {
            var (_, verdict, _) = GraspAndClassify(new[]
            {
                FingerContactFinger.Thumb, FingerContactFinger.Index,
                FingerContactFinger.Middle, FingerContactFinger.Ring,
            }, 4);
            Assert.AreEqual(GripShape.PowerWrap, verdict.Shape);
        }

        /// <summary>
        /// R3 rename: this is an INFRASTRUCTURE trace over the Host-owned
        /// coordinator (EditMode, private instance) — not a claim of a
        /// playable scene. Rename reflects the partial-infrastructure
        /// submission; assertions unchanged.
        /// </summary>
        [Test]
        public void R3_InfrastructureTrace_HookCarriesBar_ThenPadPinchTakesSphere()
        {
            var coordinator = new BimanualGraspCoordinator(new[]
            {
                new GraspModePolicy(GraspMode.Power,
                    FingerContactFinger.Index, FingerContactFinger.Middle,
                    FingerContactFinger.Ring, FingerContactFinger.Little),
                GraspModePolicy.Defaults()[0],
                GraspModePolicy.Defaults()[1],
                GraspModePolicy.Defaults()[2],
            });
            var classifier = new GLMH09101GripClassifier();

            // Case 1: four fingers hook the bar (id 10).
            var bar = new List<FingerContactEvent>();
            foreach (var f in new[]
                     {
                         FingerContactFinger.Index, FingerContactFinger.Middle,
                         FingerContactFinger.Ring, FingerContactFinger.Little,
                     })
                bar.Add(Ev(FingerContactEventType.Down, FingerContactHand.Left, f, 10, 1.0));
            var hookVerdicts = classifier.ClassifyAll(coordinator.ConsumeAuthorizedFrame(bar));
            Assert.AreEqual(GripShape.Hook, hookVerdicts[hookVerdicts.Count - 1].Shape);

            // Release the bar.
            var ups = new List<FingerContactEvent>();
            foreach (var f in new[]
                     {
                         FingerContactFinger.Index, FingerContactFinger.Middle,
                         FingerContactFinger.Ring, FingerContactFinger.Little,
                     })
                ups.Add(Ev(FingerContactEventType.Up, FingerContactHand.Left, f, 10, 2.0));
            coordinator.ConsumeAuthorizedFrame(ups);

            // Case 2: thumb+index pinch the sphere (id 11).
            var sphere = new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 11, 3.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 11, 3.0),
            };
            var pinchVerdicts = classifier.ClassifyAll(coordinator.ConsumeAuthorizedFrame(sphere));
            Assert.AreEqual(GripShape.PadPinch, pinchVerdicts[pinchVerdicts.Count - 1].Shape);
        }
    }

}
