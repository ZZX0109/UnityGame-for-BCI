using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Preview;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests.R14
{
    public sealed class GraspConstraintCommandMapperTests
    {
        static readonly Pose ObjectPose = new Pose(new Vector3(1f, 2f, 3f), Quaternion.identity);
        static readonly Pose AnchorPose = new Pose(new Vector3(-1f, 0.5f, 0f), Quaternion.Euler(0f, 30f, 0f));

        static GraspConstraintObservation Observation(FingerContactHand hand, long revision = 1,
                                                      long epoch = 1,
                                                      Pose? objectPose = null,
                                                      Pose? anchorPose = null) =>
            new GraspConstraintObservation(
                new GraspObservationIdentity(hand, epoch, revision),
                objectPose ?? ObjectPose,
                anchorPose ?? AnchorPose);

        static GraspTransition Transition(GraspTransitionType type, ulong sequence,
                                          FingerContactHand hand,
                                          bool hasOwner, GraspMode mode = GraspMode.Pinch,
                                          FingerContactHand? receiver = null,
                                          GraspTransitionReason reason = GraspTransitionReason.GraspSatisfied) =>
            new GraspTransition
            {
                Type = type,
                ObjectId = 7,
                OwnerHand = hand,
                HasOwner = hasOwner,
                Mode = mode,
                Reason = reason,
                ReceiverHand = receiver,
                TransitionSequence = sequence,
                TriggeringEventSequence = sequence,
            };

        [Test]
        public void EmitsAttachUpdateAndSingleReleaseFromEmittedBinding()
        {
            var sink = new RecordingGraspPreviewCommandSink();
            var mapper = new GraspConstraintCommandMapper(sink);

            var attach = mapper.Submit(
                Transition(GraspTransitionType.GraspAcquired, 1, FingerContactHand.Left, true),
                Observation(FingerContactHand.Left));
            Assert.That(attach.Accepted, Is.True);
            Assert.That(attach.Command.Type, Is.EqualTo(GraspPreviewCommandType.Attach));

            var duplicate = mapper.Submit(
                Transition(GraspTransitionType.GraspAcquired, 1, FingerContactHand.Left, true),
                Observation(FingerContactHand.Left, revision: 2));
            Assert.That(duplicate.Refusal, Is.EqualTo(GraspPreviewRefusal.DuplicateTransition));

            var update = mapper.Submit(
                Transition(GraspTransitionType.GraspMaintained, 2, FingerContactHand.Left, true,
                    mode: GraspMode.Tripod),
                Observation(FingerContactHand.Left, revision: 2));
            Assert.That(update.Accepted, Is.True);
            Assert.That(update.Command.Type, Is.EqualTo(GraspPreviewCommandType.Update));

            var release = mapper.Submit(
                Transition(GraspTransitionType.GraspCancelled, 3, FingerContactHand.Left, false,
                    reason: GraspTransitionReason.HandReset),
                Observation(FingerContactHand.Left, revision: 2));
            Assert.That(release.Accepted, Is.True);
            Assert.That(release.Command.Type, Is.EqualTo(GraspPreviewCommandType.Release));
            Assert.That(release.Command.HasPoses, Is.False);
            Assert.That(mapper.CurrentBindingCount, Is.EqualTo(0));
            Assert.That(sink.Commands, Has.Count.EqualTo(3));

            var releaseAgain = mapper.Submit(
                Transition(GraspTransitionType.GraspCancelled, 4, FingerContactHand.Left, false),
                Observation(FingerContactHand.Left, revision: 3));
            Assert.That(releaseAgain.Refusal, Is.EqualTo(GraspPreviewRefusal.MissingBinding));
            Assert.That(sink.Commands, Has.Count.EqualTo(3));
        }

        [Test]
        public void TransitionWatermarkRejectsAnOlderUnseenAcquireAfterRelease()
        {
            var sink = new RecordingGraspPreviewCommandSink();
            var mapper = new GraspConstraintCommandMapper(sink);
            Assert.That(mapper.Submit(
                Transition(GraspTransitionType.GraspAcquired, 1, FingerContactHand.Left, true),
                Observation(FingerContactHand.Left, revision: 1)).Accepted, Is.True);
            Assert.That(mapper.Submit(
                Transition(GraspTransitionType.GraspReleased, 3, FingerContactHand.Left, false,
                    reason: GraspTransitionReason.OwnerReleased),
                Observation(FingerContactHand.Left, revision: 3)).Accepted, Is.True);

            // Sequence 2 was never delivered to this mapper. It is still old
            // coordinator history and must not resurrect a released binding.
            var oldAcquire = mapper.Submit(
                Transition(GraspTransitionType.GraspAcquired, 2, FingerContactHand.Left, true),
                Observation(FingerContactHand.Left, revision: 4));
            Assert.That(oldAcquire.Refusal, Is.EqualTo(GraspPreviewRefusal.DuplicateTransition));
            Assert.That(mapper.CurrentBindingCount, Is.EqualTo(0));
            Assert.That(sink.Commands, Has.Count.EqualTo(2));
        }

        [Test]
        public void TransferUsesOnlyTheCoordinatorReceiverAndCurrentBinding()
        {
            var sink = new RecordingGraspPreviewCommandSink();
            var mapper = new GraspConstraintCommandMapper(sink);
            Assert.That(mapper.Submit(
                Transition(GraspTransitionType.GraspAcquired, 1, FingerContactHand.Left, true),
                Observation(FingerContactHand.Left)).Accepted, Is.True);

            var transfer = mapper.Submit(
                Transition(GraspTransitionType.HandoverCompleted, 2, FingerContactHand.Right, true,
                    receiver: FingerContactHand.Right,
                    reason: GraspTransitionReason.OwnerReleasedAfterHandover),
                Observation(FingerContactHand.Right));

            Assert.That(transfer.Accepted, Is.True);
            Assert.That(transfer.Command.Type, Is.EqualTo(GraspPreviewCommandType.Transfer));
            Assert.That(transfer.Command.PreviousOwnerHand, Is.EqualTo(FingerContactHand.Left));
            Assert.That(transfer.Command.OwnerHand, Is.EqualTo(FingerContactHand.Right));
            Assert.That(mapper.TryGetBinding(7, out var binding), Is.True);
            Assert.That(binding.OwnerHand, Is.EqualTo(FingerContactHand.Right));
        }

        [Test]
        public void RejectsStalePoseAndNonFinitePoseWithoutRecording()
        {
            var sink = new RecordingGraspPreviewCommandSink();
            var mapper = new GraspConstraintCommandMapper(sink);
            Assert.That(mapper.Submit(
                Transition(GraspTransitionType.GraspAcquired, 1, FingerContactHand.Left, true),
                Observation(FingerContactHand.Left, revision: 3)).Accepted, Is.True);

            var stale = mapper.Submit(
                Transition(GraspTransitionType.GraspMaintained, 2, FingerContactHand.Left, true),
                Observation(FingerContactHand.Left, revision: 2));
            Assert.That(stale.Refusal, Is.EqualTo(GraspPreviewRefusal.StaleObservation));

            var invalid = mapper.Submit(
                Transition(GraspTransitionType.GraspMaintained, 3, FingerContactHand.Left, true),
                Observation(FingerContactHand.Left, revision: 4,
                    objectPose: new Pose(new Vector3(float.NaN, 0f, 0f), Quaternion.identity)));
            Assert.That(invalid.Refusal, Is.EqualTo(GraspPreviewRefusal.InvalidObjectPose));
            Assert.That(sink.Commands, Has.Count.EqualTo(1));
        }

        [Test]
        public void PendingHandoverDoesNotCreateASecondCommandOrBinding()
        {
            var sink = new RecordingGraspPreviewCommandSink();
            var mapper = new GraspConstraintCommandMapper(sink);
            var result = mapper.Submit(
                Transition(GraspTransitionType.HandoverPending, 1, FingerContactHand.Left, true,
                    receiver: FingerContactHand.Right),
                Observation(FingerContactHand.Left));

            Assert.That(result.Refusal, Is.EqualTo(GraspPreviewRefusal.UnsupportedTransition));
            Assert.That(mapper.CurrentBindingCount, Is.EqualTo(0));
            Assert.That(sink.Commands, Is.Empty);
        }
    }
}
