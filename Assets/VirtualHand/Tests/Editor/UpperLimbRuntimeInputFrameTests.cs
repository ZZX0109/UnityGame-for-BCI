#if UNITY_EDITOR
using System;
using System.Linq;
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class UpperLimbRuntimeInputFrameTests
    {
        const double SilenceS = 0.2d;

        [Test]
        public void LeftAndRightStreamsKeepIndependentWatermarks()
        {
            var runtime = new UpperLimbRuntime();
            UpperLimbRuntimeTransition left = Submit(runtime,
                Frame(SeatedHandSide.Left, 1, 1, 0.1d, "left-source", "left-clock"), 1.0d);
            UpperLimbRuntimeTransition right = Submit(runtime,
                Frame(SeatedHandSide.Right, 1, 1, 0.1d, "right-source", "right-clock"), 1.0d);

            Assert.IsTrue(left.accepted);
            Assert.IsTrue(right.accepted);
            Assert.IsTrue(runtime.TryGetInputStreamState(SeatedHandSide.Left, out var leftState));
            Assert.IsTrue(runtime.TryGetInputStreamState(SeatedHandSide.Right, out var rightState));
            Assert.AreEqual("left-source", leftState.lastFrame.sourceId);
            Assert.AreEqual("right-source", rightState.lastFrame.sourceId);
            Assert.IsTrue(leftState.streamActive);
            Assert.IsTrue(rightState.streamActive);
            Assert.IsFalse(runtime.TryGetInputStreamState(SeatedHandSide.Unspecified, out _));
        }

        [Test]
        public void RejectedWatermarkDoesNotConsumeTheNextValidRevision()
        {
            var runtime = new UpperLimbRuntime();
            Submit(runtime, Frame(SeatedHandSide.Left, 1, 1, 0.1d), 1.0d);

            UpperLimbRuntimeTransition duplicate = Submit(runtime,
                Frame(SeatedHandSide.Left, 1, 2, 0.1d), 1.1d);
            Assert.IsFalse(duplicate.accepted);
            Assert.AreEqual(UpperLimbInputFrameReceiptKind.Rejected, duplicate.receipt.receiptKind);
            Assert.IsTrue(duplicate.requiresGenericInputRejection);
            Assert.IsTrue(runtime.TryGetInputStreamState(SeatedHandSide.Left, out var before));
            Assert.AreEqual(1, before.lastFrame.revision);

            UpperLimbRuntimeTransition next = Submit(runtime,
                Frame(SeatedHandSide.Left, 1, 2, 0.2d), 1.2d);
            Assert.IsTrue(next.accepted);
            Assert.IsTrue(runtime.TryGetInputStreamState(SeatedHandSide.Left, out var after));
            Assert.AreEqual(2, after.lastFrame.revision);
        }

        [Test]
        public void SourceChangeRequiresANewerEpoch()
        {
            var runtime = new UpperLimbRuntime();
            Submit(runtime, Frame(SeatedHandSide.Right, 1, 1, 0.1d, "source-a"), 1.0d);

            UpperLimbRuntimeTransition sameEpoch = Submit(runtime,
                Frame(SeatedHandSide.Right, 1, 2, 0.2d, "source-b"), 1.1d);
            Assert.IsFalse(sameEpoch.accepted);

            UpperLimbRuntimeTransition newEpoch = Submit(runtime,
                Frame(SeatedHandSide.Right, 2, 1, 0.05d, "source-b"), 1.2d);
            Assert.IsTrue(newEpoch.accepted);
            Assert.AreEqual(UpperLimbInputFrameReceiptKind.SourceChanged,
                newEpoch.receipt.receiptKind);
            Assert.IsTrue(newEpoch.shouldReleaseHandControls);
            Assert.IsTrue(newEpoch.hasControlEvent && newEpoch.controlEvent.eventKind == UpperLimbControlEventKind.InputFrameSourceChanged);
        }

        [Test]
        public void SilenceAndRecoveryAffectOnlyTheTimedOutSide()
        {
            var runtime = new UpperLimbRuntime();
            Submit(runtime, Frame(SeatedHandSide.Left, 1, 1, 0.1d), 1.0d);
            Submit(runtime, Frame(SeatedHandSide.Right, 1, 1, 0.1d), 1.1d);

            Assert.IsTrue(runtime.TryTickInputSilence(SeatedHandSide.Left, 1.201d, out var lost));
            Assert.IsTrue(lost.shouldFreezePose);
            Assert.AreEqual(UpperLimbInputFrameReceiptKind.TrackingLost, lost.receipt.receiptKind);
            Assert.IsFalse(runtime.TryTickInputSilence(SeatedHandSide.Right, 1.201d, out _));
            Assert.IsTrue(runtime.TryGetInputStreamState(SeatedHandSide.Left, out var stale));
            Assert.IsTrue(stale.stale);
            Assert.IsTrue(stale.hasWatermark);

            UpperLimbRuntimeTransition recovered = Submit(runtime,
                Frame(SeatedHandSide.Left, 1, 2, 0.2d), 1.22d);
            Assert.IsTrue(recovered.accepted);
            Assert.AreEqual(UpperLimbInputFrameReceiptKind.TrackingRecovered,
                recovered.receipt.receiptKind);
            Assert.IsTrue(recovered.hasControlEvent && recovered.controlEvent.eventKind == UpperLimbControlEventKind.InputFrameTrackingRecovered);
        }

        [Test]
        public void ExplicitEndRequiresANewerEpochToResume()
        {
            var runtime = new UpperLimbRuntime();
            Submit(runtime, Frame(SeatedHandSide.Left, 4, 1, 0.1d), 1.0d);

            Assert.IsTrue(runtime.TryEndInputStream(SeatedHandSide.Left, 1.1d,
                "test end", out var ended));
            Assert.AreEqual(UpperLimbInputFrameReceiptKind.StreamEnded, ended.receipt.receiptKind);
            Assert.IsTrue(runtime.TryGetInputStreamState(SeatedHandSide.Left, out var state));
            Assert.IsTrue(state.requireNewEpoch);
            Assert.IsFalse(state.streamActive);

            Assert.IsFalse(Submit(runtime,
                Frame(SeatedHandSide.Left, 4, 2, 0.2d), 1.2d).accepted);
            Assert.IsTrue(Submit(runtime,
                Frame(SeatedHandSide.Left, 5, 1, 0.1d), 1.3d).accepted);
        }

        [Test]
        public void ConsumerRigRejectionDoesNotAdvanceStreamWatermark()
        {
            var runtime = new UpperLimbRuntime();
            var frame = Frame(SeatedHandSide.Right, 1, 1, 0.1d);
            bool accepted = runtime.TrySubmitJointInputFrame(frame, SilenceS, 1.0d,
                true, false, RejectTarget, out var transition);

            Assert.IsFalse(accepted);
            Assert.IsFalse(transition.requiresGenericInputRejection);
            Assert.AreEqual(UpperLimbInputFrameReceiptKind.Rejected, transition.receipt.receiptKind);
            Assert.IsTrue(runtime.TryGetInputStreamState(SeatedHandSide.Right, out var state));
            Assert.IsFalse(state.hasWatermark);
        }

        [Test]
        public void NonFiniteFrameIsRejectedAndRecordedAsRawText()
        {
            var runtime = new UpperLimbRuntime();
            UpperLimbJointAnglesRadians radians = UpperLimbJointAnglesRadians.FromDegrees(default);
            radians.shoulderFlexionRad = float.NaN;
            UpperLimbJointInputFrame frame = Frame(SeatedHandSide.Left, 1, 1, 0.1d);
            frame.jointAnglesRad = radians;

            bool accepted = runtime.TrySubmitJointInputFrame(frame, SilenceS, 1.0d,
                true, false, AdmitTarget, out var transition);
            Assert.IsFalse(accepted);
            Assert.IsTrue(transition.receipt.rawNonFiniteValues.Any(value =>
                value.fieldName == "frame.jointAnglesRad.shoulderFlexionRad" &&
                value.rawValue == "NaN"));
            Assert.IsTrue(runtime.TryGetInputStreamState(SeatedHandSide.Left, out var state));
            Assert.IsFalse(state.hasWatermark);
        }

        static UpperLimbRuntimeTransition Submit(
            UpperLimbRuntime runtime, UpperLimbJointInputFrame frame, double receivedAtS)
        {
            runtime.TrySubmitJointInputFrame(frame, SilenceS, receivedAtS,
                true, false, AdmitTarget, out UpperLimbRuntimeTransition transition);
            return transition;
        }

        static bool AdmitTarget(
            SeatedHandSide side, UpperLimbJointAnglesRadians requested,
            out UpperLimbJointAnglesRadians accepted, out bool wasClamped, out string reason)
        {
            accepted = requested;
            wasClamped = false;
            reason = string.Empty;
            return requested.IsFinite && (side == SeatedHandSide.Left || side == SeatedHandSide.Right);
        }

        static bool RejectTarget(
            SeatedHandSide side, UpperLimbJointAnglesRadians requested,
            out UpperLimbJointAnglesRadians accepted, out bool wasClamped, out string reason)
        {
            accepted = default;
            wasClamped = false;
            reason = "Test rig rejected the pose.";
            return false;
        }

        static UpperLimbJointInputFrame Frame(
            SeatedHandSide side, long epoch, long revision, double timestampS,
            string sourceId = "test-source", string clockId = "test-clock") =>
            new UpperLimbJointInputFrame
            {
                recordType = UpperLimbJointInputFrame.RecordTypeValue,
                schemaVersion = UpperLimbJointInputFrame.CurrentSchemaVersion,
                bodyFrame = UpperLimbJointInputFrame.CanonicalBodyFrame,
                angleUnit = "rad",
                elbowFlexionConventionVersion = 1,
                jointIdentitySchema = UpperLimbJointInputFrame.CanonicalJointIdentitySchema,
                side = side,
                epoch = epoch,
                revision = revision,
                timestampS = timestampS,
                clockId = clockId,
                provenance = UpperLimbInputProvenance.Simulated,
                sourceId = sourceId,
                jointAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(
                    new UpperLimbJointAngles { elbowFlexionDeg = 35f })
            };
    }
}
#endif
