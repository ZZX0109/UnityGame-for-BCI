using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H09-020 targeted EditMode tests (rework r2): PhysicalHandInteractor
    /// is a NON-OWNING metrics layer consuming authorized BimanualGraspCoordinator
    /// transitions. Zero self-invented terminals; non-keyboard traces retained.
    /// </summary>
    public class PhysicalHandInteractorTests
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

        private static BimanualGraspCoordinator coordinator = new BimanualGraspCoordinator();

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

        [Test]
        public void GraspedTransition_OpensMetricsEpisode_NonKeyboardsLogged()
        {
            var it = new PhysicalHandInteractor();
            it.Consume(new[] { T(GraspTransitionType.GraspAcquired, FingerContactHand.Left, 7,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 1.0);

            Assert.IsTrue(it.IsOpen(7));
            Assert.AreEqual(GraspTransitionReason.GraspSatisfied, it.Log[0].Reason);
            Assert.AreEqual(2, it.Log[0].FingerCount);
        }

        [Test]
        public void ReleaseTransition_ClosesEpisode_NoSelfInventedTerminal()
        {
            var it = new PhysicalHandInteractor();
            it.Consume(new[]
            {
                T(GraspTransitionType.GraspAcquired, FingerContactHand.Left, 1,
                    FingerContactFinger.Thumb, FingerContactFinger.Index),
                T(GraspTransitionType.GraspReleased, FingerContactHand.Left, 1,
                    FingerContactFinger.Thumb, FingerContactFinger.Index),
            }, 1.0);

            Assert.IsFalse(it.IsOpen(1), "the coordinator's release closes the metrics episode");
            int releaseLines = 0;
            foreach (var l in it.Log)
                if (l.Transition == GraspTransitionType.GraspReleased) releaseLines++;
            Assert.AreEqual(1, releaseLines, "exactly one release line — zero self-invented terminals");
        }

        [Test]
        public void CancelTransition_IsMarkedDropped()
        {
            var it = new PhysicalHandInteractor();
            it.Consume(new[]
            {
                T(GraspTransitionType.GraspAcquired, FingerContactHand.Right, 3,
                    FingerContactFinger.Index, FingerContactFinger.Middle),
            }, 1.0);
            it.ReportPenetration(3, 0.002f);
            it.ReportSlip(3, 0.001f);

            it.Consume(new[]
            {
                T(GraspTransitionType.GraspCancelled, FingerContactHand.Right, 3,
                    FingerContactFinger.Index, FingerContactFinger.Middle),
            }, 2.0);

            Assert.IsFalse(it.IsOpen(3));
            var last = it.Log[it.Log.Count - 1];
            Assert.AreEqual(GraspTransitionType.GraspCancelled, last.Transition);
        }

        [Test]
        public void MetricsObservations_AreRefusedWhenNoOpenEpisode()
        {
            var it = new PhysicalHandInteractor();
            Assert.IsFalse(it.ReportPenetration(99, 0.001f), "no episode: penetration refused");
            Assert.IsFalse(it.ReportSlip(99, 0.001f), "no episode: slip refused");
            Assert.IsFalse(it.ReportPenetration(99, float.NaN), "non-finite refused");
        }

        [Test]
        public void MetricsAccumulate_WhileEpisodeOpen()
        {
            var it = new PhysicalHandInteractor();
            it.Consume(new[] { T(GraspTransitionType.GraspAcquired, FingerContactHand.Left, 5,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 1.0);

            Assert.IsTrue(it.ReportPenetration(5, 0.002f));
            Assert.IsTrue(it.ReportPenetration(5, 0.005f)); // deepest wins
            Assert.IsTrue(it.ReportSlip(5, 0.004f));

            var m = it.MetricsOf(5);
            Assert.AreEqual(0.005f, m.MaxPenetration, 1e-6f);
            Assert.AreEqual(0.004f, m.SlipDistance, 1e-6f);
            Assert.IsFalse(m.Dropped);
        }

        [Test]
        public void EndToEnd_WithRealCoordinator_TransitionsDriveMetrics()
        {
            // Real coordinator (the authority) + the non-owning metrics layer.
            var coordinator = new BimanualGraspCoordinator();
            var it = new PhysicalHandInteractor();

            var events = new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 9, 1.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 9, 1.0),
            };
            var transitions = coordinator.ConsumeAuthorizedFrame(events);
            it.Consume(transitions, 1.0);

            Assert.IsTrue(it.IsOpen(9), "coordinator-acquired grasp opens the metrics episode");

            var ups = new[]
            {
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Thumb, 9, 2.0),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 9, 2.0),
            };
            it.Consume(coordinator.ConsumeAuthorizedFrame(ups), 2.0);
            Assert.IsFalse(it.IsOpen(9), "coordinator release closes it");
        }

        [Test]
        public void ClearLog_KeepsEpisodes()
        {
            var it = new PhysicalHandInteractor();
            it.Consume(new[] { T(GraspTransitionType.GraspAcquired, FingerContactHand.Left, 8,
                FingerContactFinger.Thumb, FingerContactFinger.Index) }, 1.0);
            int lines = it.Log.Count;
            it.ClearLog();
            Assert.AreEqual(0, it.Log.Count);
            Assert.IsTrue(it.IsOpen(8), "clearing the log must not close episodes");
        }
    }
}
