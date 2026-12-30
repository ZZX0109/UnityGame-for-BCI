using System;
using System.Collections.Generic;
using System.Linq;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public class VesselContinuationTests
    {
        const FingerContactHand Left = FingerContactHand.Left, Right = FingerContactHand.Right;
        FingerContactStateMachine contacts;
        BimanualGraspCoordinator grasps;
        double time;

        [SetUp]
        public void Setup()
        {
            contacts = new FingerContactStateMachine(0, .004f);
            grasps = new BimanualGraspCoordinator();
            time = 0;
        }

        IReadOnlyList<GraspTransition> Frame(int mask, int id = 1, FingerContactHand hand = Left,
            int skip = -1, int cancel = -1, int parallel = -1, int foreign = -1)
        {
            time += .01;
            for (int i = 0; i < 5; i++)
            {
                if (i == skip) continue;
                contacts.Step(new FingerContactSample
                {
                    Time = time, Hand = hand, Finger = (FingerContactFinger)i,
                    ObjectId = i == foreign ? 3 : id, Valid = i != cancel,
                    SignedDistance = (mask & (1 << i)) != 0 ? 0f : .004f,
                    Normal = i == 0 || i == parallel ? Vector3.right : Vector3.right * -1f,
                    TruthSource = FingerContactTruthSource.InferredContact
                });
            }
            return grasps.ConsumeAuthorizedFrame(contacts.DrainEvents());
        }

        void Start(int id = 1, FingerContactHand hand = Left)
        {
            Frame(3, id, hand);
            Assert.IsFalse(grasps.TryGetOwner(id, out _));
            Assert.AreEqual(GraspTransitionType.GraspAcquired, Frame(3, id, hand).Single().Type);
        }

        [TestCase(1, Left, 2)]
        [TestCase(2, Right, 3)]
        [TestCase(1, Right, 4)]
        public void SimultaneousUpAndConfirmedDownMaintainOnly(int id, FingerContactHand hand, int finger)
        {
            grasps.ConfigureVesselContinuation(id, true);
            Start(id, hand);
            int next = 1 | (1 << finger);
            Frame(next, id, hand);
            var edge = Frame(next, id, hand).Single();
            Assert.AreEqual(GraspTransitionType.GraspMaintained, edge.Type);
            CollectionAssert.AreEqual(new[] { FingerContactFinger.Thumb, (FingerContactFinger)finger },
                edge.ParticipatingFingers);
            Frame(next, id, hand);
            Assert.IsTrue(grasps.TryGetOwner(id, out var owner));
            Assert.AreEqual(hand, owner);
            Frame(0, id, hand);
            Assert.AreEqual(GraspTransitionType.GraspReleased, Frame(0, id, hand).Single().Type);
            Assert.IsFalse(grasps.TryGetOwner(id, out _));
            Frame(next, id, hand);
            Frame(next, id, hand);
            Assert.IsFalse(grasps.TryGetOwner(id, out _), "no reattachment after opening");
        }

        [Test]
        public void ConfirmedOverlapAllowsRepeatedFingerChanges()
        {
            grasps.ConfigureVesselContinuation(1, true);
            Start();
            foreach (int mask in new[] { 7, 5, 13, 9, 25, 17, 19, 3 })
                for (int i = 0; i < 2; i++)
                {
                    var changes = Frame(mask);
                    Assert.IsTrue(changes.All(x => x.Type == GraspTransitionType.GraspMaintained));
                    Assert.IsTrue(grasps.TryGetOwner(1, out var owner) && owner == Left);
                }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void DefaultOtherObjectAndDisabledKeepOriginalRelease(int option)
        {
            if (option == 1) grasps.ConfigureVesselContinuation(2, true);
            if (option == 2)
            {
                grasps.ConfigureVesselContinuation(1, true);
                grasps.ConfigureVesselContinuation(1, false);
            }
            Start();
            Frame(5);
            Assert.AreEqual(GraspTransitionType.GraspReleased, Frame(5).Single().Type);
            Assert.IsFalse(grasps.TryGetOwner(1, out _));
        }

        [TestCase("missing")]
        [TestCase("thumb")]
        [TestCase("pendingUp")]
        [TestCase("parallel")]
        [TestCase("foreign")]
        [TestCase("cancel")]
        [TestCase("pendingDown")]
        public void RejectsMissingOrInvalidEvidence(string reason)
        {
            grasps.ConfigureVesselContinuation(1, true);
            Start();
            if (reason != "pendingDown") { Frame(7); Frame(7); }
            Frame(reason == "pendingDown" ? 1 : 5);
            Frame(reason == "pendingUp" ? 1 : 5,
                skip: reason == "missing" ? 2 : reason == "thumb" ? 0 : -1,
                parallel: reason == "parallel" ? 2 : -1, foreign: reason == "foreign" ? 2 : -1,
                cancel: reason == "cancel" ? 1 : -1);
            Assert.IsFalse(grasps.TryGetOwner(1, out _));
        }

        [Test]
        public void ReceiverStillRequiresNormalAcquisitionAndHasPriority()
        {
            grasps.ConfigureVesselContinuation(1, true);
            Start();
            Frame(5, 1, Right);
            Assert.IsEmpty(Frame(5, 1, Right));
            Frame(7, 1, Right);
            Assert.AreEqual(GraspTransitionType.HandoverPending, Frame(7, 1, Right).Single().Type);
            Frame(5);
            Assert.AreEqual(GraspTransitionType.HandoverCompleted, Frame(5).Single().Type);
            Assert.IsTrue(grasps.TryGetOwner(1, out var owner) && owner == Right);
        }

        [Test]
        public void ResetRevokesSupportAndOptionsCanChangeOnlyBetweenTrials()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => grasps.ConfigureVesselContinuation(3, true));
            grasps.ConfigureVesselContinuation(1, true);
            Start();
            Frame(5); Frame(5);
            Assert.Throws<InvalidOperationException>(() => grasps.ConfigureVesselContinuation(1, false));
            Assert.AreEqual(GraspTransitionType.GraspCancelled, grasps.ResetHand(Left).Single().Type);
            Frame(5); Frame(5);
            Assert.IsFalse(grasps.TryGetOwner(1, out _));
            grasps.ConfigureVesselContinuation(1, false);
        }
    }
}
