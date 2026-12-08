using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class GeometricGraspCoordinatorTests
    {
        static ulong _sequence;

        static FingerContactEvent Event(FingerContactEventType type,
            FingerContactHand hand, FingerContactFinger finger, int objectId,
            Vector3 point, Vector3 normal, FingerContactRegion region)
        {
            return new FingerContactEvent
            {
                Type = type,
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                Point = point,
                Normal = normal,
                Time = _sequence * 0.02,
                Sequence = ++_sequence,
                TruthSource = FingerContactTruthSource.ExternalTruth,
                Region = region,
            };
        }

        static FingerContactEvent Pinch(FingerContactEventType type,
            FingerContactHand hand, FingerContactFinger finger, int objectId)
        {
            bool thumb = finger == FingerContactFinger.Thumb;
            return Event(type, hand, finger, objectId,
                thumb ? Vector3.zero : Vector3.right * 0.05f,
                thumb ? Vector3.right : Vector3.left,
                FingerContactRegion.Tip);
        }

        [SetUp]
        public void ResetSequence() => _sequence = 0;

        [Test]
        public void DisabledGate_PreservesLegacyCombinationAcquisition()
        {
            var coordinator = new BimanualGraspCoordinator();
            var transitions = coordinator.ConsumeAuthorizedEvents(new[]
            {
                Event(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Thumb, 10, Vector3.zero, Vector3.forward,
                    FingerContactRegion.Unknown),
                Event(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 10, Vector3.right * 0.02f,
                    Vector3.forward, FingerContactRegion.Unknown),
            });

            Assert.That(transitions, Has.Count.EqualTo(1));
            Assert.That(transitions[0].Type, Is.EqualTo(GraspTransitionType.GraspAcquired));
            Assert.That(transitions[0].Mode, Is.EqualTo(GraspMode.Pinch));
            Assert.That(transitions[0].CandidateMode, Is.EqualTo(GraspCandidateMode.None));
            Assert.That(coordinator.TryGetOwner(10, out var owner), Is.True);
            Assert.That(owner, Is.EqualTo(FingerContactHand.Left));
        }

        [Test]
        public void Gate_RejectsSameDirectionParallelCandidateWithoutOwner()
        {
            var legacyCandidate = new GraspModePolicy(GraspMode.Tripod,
                FingerContactFinger.Index, FingerContactFinger.Middle,
                FingerContactFinger.Ring);
            var coordinator = new BimanualGraspCoordinator(
                new[] { legacyCandidate }, useGeometricCandidateGate: true);
            GraspCandidate refusal = null;
            coordinator.GeometricCandidateRefused += candidate => refusal = candidate;

            var transitions = coordinator.ConsumeAuthorizedEvents(new[]
            {
                Event(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Index, 11, Vector3.zero, Vector3.forward,
                    FingerContactRegion.Tip),
                Event(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Middle, 11, Vector3.right * 0.02f,
                    Vector3.forward, FingerContactRegion.Tip),
                Event(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Ring, 11, Vector3.up * 0.02f,
                    Vector3.forward, FingerContactRegion.Tip),
            });

            Assert.That(transitions, Is.Empty);
            Assert.That(refusal, Is.Not.Null);
            Assert.That(refusal.RefusalCode,
                Is.EqualTo(GraspRefusalCode.SameDirectionParallelTouch));
            Assert.That(coordinator.TryGetOwner(11, out _), Is.False);
        }

        [Test]
        public void Gate_AcceptsOpposedTipPinchAndKeepsLegacyModeContract()
        {
            var coordinator = new BimanualGraspCoordinator(useGeometricCandidateGate: true);
            GraspCandidate refusal = null;
            coordinator.GeometricCandidateRefused += candidate => refusal = candidate;

            var transitions = coordinator.ConsumeAuthorizedEvents(new[]
            {
                Pinch(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Thumb, 12),
                Pinch(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 12),
            });

            Assert.That(transitions, Has.Count.EqualTo(1));
            Assert.That(transitions[0].Mode, Is.EqualTo(GraspMode.Pinch));
            Assert.That(transitions[0].CandidateMode,
                Is.EqualTo(GraspCandidateMode.TipPinch));
            Assert.That(refusal, Is.Null);
        }

        [Test]
        public void Gate_UnknownRegionRefusesInsteadOfAssumingLegacyGeometry()
        {
            var coordinator = new BimanualGraspCoordinator(useGeometricCandidateGate: true);
            GraspCandidate refusal = null;
            coordinator.GeometricCandidateRefused += candidate => refusal = candidate;
            var transitions = coordinator.ConsumeAuthorizedEvents(new[]
            {
                Event(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Thumb, 13, Vector3.zero, Vector3.right,
                    FingerContactRegion.Unknown),
                Event(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 13, Vector3.right * 0.05f,
                    Vector3.left, FingerContactRegion.Unknown),
            });

            Assert.That(transitions, Is.Empty);
            Assert.That(refusal, Is.Not.Null);
            Assert.That(refusal.RefusalCode,
                Is.EqualTo(GraspRefusalCode.LegacyRegionUnknown));
            Assert.That(coordinator.TryGetOwner(13, out _), Is.False);
        }

        [Test]
        public void Gate_DoesNotCombineHandsObjectsOrPreResetEpisodes()
        {
            var coordinator = new BimanualGraspCoordinator(useGeometricCandidateGate: true);
            coordinator.ConsumeAuthorizedEvents(new[]
            {
                Pinch(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Thumb, 14),
                Pinch(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Index, 14),
                Pinch(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 15),
            });
            Assert.That(coordinator.TryGetOwner(14, out _), Is.False,
                "the left thumb and right index cannot form one candidate");
            Assert.That(coordinator.TryGetOwner(15, out _), Is.False,
                "contacts from two object ids cannot form one candidate");

            coordinator.ResetHand(FingerContactHand.Left);
            coordinator.ConsumeAuthorizedEvents(Pinch(FingerContactEventType.Held,
                FingerContactHand.Left, FingerContactFinger.Thumb, 14));
            coordinator.ConsumeAuthorizedEvents(Pinch(FingerContactEventType.Down,
                FingerContactHand.Left, FingerContactFinger.Index, 14));

            Assert.That(coordinator.TryGetOwner(14, out _), Is.False,
                "Held after reset cannot restore the old thumb episode");
        }

        [Test]
        public void Gate_PreservesBimanualHandoverAndCandidateClassification()
        {
            var coordinator = new BimanualGraspCoordinator(useGeometricCandidateGate: true);
            var transitions = new List<GraspTransition>();
            coordinator.TransitionEmitted += transitions.Add;

            coordinator.ConsumeAuthorizedEvents(new[]
            {
                Pinch(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Thumb, 16),
                Pinch(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 16),
                Pinch(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Thumb, 16),
                Pinch(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Index, 16),
            });

            Assert.That(transitions, Has.Count.EqualTo(2));
            Assert.That(transitions[0].Type, Is.EqualTo(GraspTransitionType.GraspAcquired));
            Assert.That(transitions[1].Type, Is.EqualTo(GraspTransitionType.HandoverPending));
            Assert.That(coordinator.TryGetOwner(16, out var owner), Is.True);
            Assert.That(owner, Is.EqualTo(FingerContactHand.Left));

            var transfer = coordinator.ConsumeAuthorizedEvents(Pinch(
                FingerContactEventType.Up, FingerContactHand.Left,
                FingerContactFinger.Thumb, 16));
            Assert.That(transfer, Has.Count.EqualTo(1));
            Assert.That(transfer[0].Type, Is.EqualTo(GraspTransitionType.HandoverCompleted));
            Assert.That(transfer[0].CandidateMode, Is.EqualTo(GraspCandidateMode.TipPinch));
            Assert.That(coordinator.TryGetOwner(16, out owner), Is.True);
            Assert.That(owner, Is.EqualTo(FingerContactHand.Right));
        }

        [Test]
        public void Gate_ReceiverLossAbortsPendingHandoverWithoutChangingOwner()
        {
            var coordinator = new BimanualGraspCoordinator(useGeometricCandidateGate: true);
            coordinator.ConsumeAuthorizedEvents(new[]
            {
                Pinch(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Thumb, 17),
                Pinch(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 17),
                Pinch(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Thumb, 17),
                Pinch(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Index, 17),
            });

            var aborted = coordinator.ConsumeAuthorizedEvents(Pinch(
                FingerContactEventType.Up, FingerContactHand.Right,
                FingerContactFinger.Thumb, 17));

            Assert.That(aborted, Has.Count.EqualTo(1));
            Assert.That(aborted[0].Type, Is.EqualTo(GraspTransitionType.HandoverAborted));
            Assert.That(aborted[0].Reason, Is.EqualTo(GraspTransitionReason.ReceiverLostGrasp));
            Assert.That(coordinator.TryGetOwner(17, out var owner), Is.True);
            Assert.That(owner, Is.EqualTo(FingerContactHand.Left));
        }
    }
}
