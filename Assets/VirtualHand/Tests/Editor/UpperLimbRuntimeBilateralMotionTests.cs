using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class UpperLimbRuntimeBilateralMotionTests
    {
        [Test]
        public void RuntimeAdvancesBothArmsThroughTheSharedPlanner()
        {
            var runtime = new UpperLimbRuntime();
            UpperLimbJointAnglesRadians neutral = default;
            UpperLimbJointAnglesRadians leftTarget = neutral.With(0, 30f * Mathf.Deg2Rad);
            UpperLimbJointAnglesRadians rightTarget = neutral.With(0, -25f * Mathf.Deg2Rad);
            float maximumSpeedRadPerSecond = 90f * Mathf.Deg2Rad;
            float maximumAccelerationRadPerSecondSquared = 180f * Mathf.Deg2Rad;

            Assert.IsTrue(runtime.TryAdvanceBilateralMotion(
                neutral, leftTarget, true, neutral, rightTarget, true, false,
                maximumSpeedRadPerSecond, maximumAccelerationRadPerSecondSquared,
                0.1f, out UpperLimbBilateralMotionStep step));

            UpperLimbJointAnglesRadians expectedLeftVelocity = default;
            UpperLimbJointAnglesRadians expectedRightVelocity = default;
            UpperLimbJointAnglesRadians expectedLeft = UpperLimbMotionPlanner.Step(
                neutral, leftTarget, ref expectedLeftVelocity,
                out UpperLimbJointAnglesRadians expectedLeftAcceleration,
                maximumSpeedRadPerSecond, maximumAccelerationRadPerSecondSquared, 0.1f);
            UpperLimbJointAnglesRadians expectedRight = UpperLimbMotionPlanner.Step(
                neutral, rightTarget, ref expectedRightVelocity,
                out UpperLimbJointAnglesRadians expectedRightAcceleration,
                maximumSpeedRadPerSecond, maximumAccelerationRadPerSecondSquared, 0.1f);

            Assert.That(step.leftPosition.Get(0), Is.EqualTo(expectedLeft.Get(0)).Within(0.00001f));
            Assert.That(step.rightPosition.Get(0), Is.EqualTo(expectedRight.Get(0)).Within(0.00001f));
            Assert.That(step.leftVelocity.Get(0), Is.EqualTo(expectedLeftVelocity.Get(0)).Within(0.00001f));
            Assert.That(step.rightVelocity.Get(0), Is.EqualTo(expectedRightVelocity.Get(0)).Within(0.00001f));
            Assert.That(step.leftAcceleration.Get(0), Is.EqualTo(expectedLeftAcceleration.Get(0)).Within(0.00001f));
            Assert.That(step.rightAcceleration.Get(0), Is.EqualTo(expectedRightAcceleration.Get(0)).Within(0.00001f));
            Assert.That(step.leftPosition.Get(0), Is.EqualTo(1.8f * Mathf.Deg2Rad).Within(0.000001f));
            Assert.That(Mathf.Abs(step.leftVelocity.Get(0)), Is.LessThanOrEqualTo(maximumSpeedRadPerSecond));
            Assert.That(Mathf.Abs(step.leftAcceleration.Get(0)),
                Is.LessThanOrEqualTo(maximumAccelerationRadPerSecondSquared + 0.00001f));
        }

        [Test]
        public void CollisionStopForOneSidePreservesOppositeArmMotionState()
        {
            var runtime = new UpperLimbRuntime();
            UpperLimbJointAnglesRadians neutral = default;
            UpperLimbJointAnglesRadians leftTarget = neutral.With(0, 30f * Mathf.Deg2Rad);
            UpperLimbJointAnglesRadians rightTarget = neutral.With(0, -30f * Mathf.Deg2Rad);
            Assert.IsTrue(runtime.TryAdvanceBilateralMotion(
                neutral, leftTarget, true, neutral, rightTarget, true, false,
                90f * Mathf.Deg2Rad, 180f * Mathf.Deg2Rad, 0.1f,
                out UpperLimbBilateralMotionStep step));

            Assert.That(Mathf.Abs(step.leftVelocity.Get(0)), Is.GreaterThan(0f));
            Assert.That(Mathf.Abs(step.rightVelocity.Get(0)), Is.GreaterThan(0f));
            Assert.IsTrue(runtime.StopMotionForSide(SeatedHandSide.Right, 0.1f));
            Assert.IsTrue(runtime.TryGetMotionDynamics(
                SeatedHandSide.Left, out UpperLimbJointAnglesRadians leftVelocity,
                out UpperLimbJointAnglesRadians leftAcceleration));
            Assert.IsTrue(runtime.TryGetMotionDynamics(
                SeatedHandSide.Right, out UpperLimbJointAnglesRadians rightVelocity,
                out UpperLimbJointAnglesRadians rightAcceleration));

            Assert.That(leftVelocity.Get(0), Is.EqualTo(step.leftVelocity.Get(0)).Within(0.000001f));
            Assert.That(leftAcceleration.Get(0), Is.EqualTo(step.leftAcceleration.Get(0)).Within(0.000001f));
            Assert.That(rightVelocity.Get(0), Is.EqualTo(0f).Within(0.000001f));
            Assert.That(rightAcceleration.Get(0),
                Is.EqualTo(-step.rightVelocity.Get(0) / 0.1f).Within(0.000001f));
        }

        [Test]
        public void PlannerUsesPredictedStoppingDistanceAndSettlesWithoutOvershoot()
        {
            const float maximumSpeed = 1f;
            const float maximumAcceleration = 4f;
            const float deltaTime = 0.01f;
            const float targetPosition = 1f;
            const float tolerance = 0.00001f;
            UpperLimbJointAnglesRadians current = default;
            UpperLimbJointAnglesRadians velocity = default;
            bool observedEarlyBraking = false;
            float distanceWhenBrakingStarted = 0f;
            float velocityWhenBrakingStarted = 0f;
            int sampleCount = 0;

            for (int i = 0; i < 600; i++)
            {
                sampleCount = i + 1;
                float previousPosition = current.Get(0);
                float previousVelocity = velocity.Get(0);
                current = UpperLimbMotionPlanner.Step(
                    current, current.With(0, targetPosition), ref velocity,
                    out UpperLimbJointAnglesRadians acceleration,
                    maximumSpeed, maximumAcceleration, deltaTime);

                float nextPosition = current.Get(0);
                float nextVelocity = velocity.Get(0);
                Assert.That(Mathf.Abs(nextVelocity), Is.LessThanOrEqualTo(maximumSpeed + tolerance));
                Assert.That(Mathf.Abs(acceleration.Get(0)),
                    Is.LessThanOrEqualTo(maximumAcceleration + tolerance));
                Assert.That(nextPosition, Is.GreaterThanOrEqualTo(previousPosition - tolerance));
                Assert.That(nextPosition, Is.LessThanOrEqualTo(targetPosition + tolerance),
                    "The predicted braking profile must not step through its target.");

                if (!observedEarlyBraking && previousVelocity > maximumSpeed * 0.9f &&
                    nextVelocity < previousVelocity - tolerance)
                {
                    observedEarlyBraking = true;
                    distanceWhenBrakingStarted = targetPosition - previousPosition;
                    velocityWhenBrakingStarted = previousVelocity;
                }

                if (Mathf.Abs(nextPosition - targetPosition) <= tolerance &&
                    Mathf.Abs(nextVelocity) <= tolerance)
                    break;
            }

            Assert.IsTrue(observedEarlyBraking,
                "The planner must begin decelerating while it still has distance to the target.");
            float continuousStoppingDistance = velocityWhenBrakingStarted * velocityWhenBrakingStarted /
                (2f * maximumAcceleration);
            Assert.That(distanceWhenBrakingStarted,
                Is.GreaterThan(continuousStoppingDistance - maximumSpeed * deltaTime - tolerance),
                "Braking should begin near the predicted stopping distance, accounting for one discrete step.");
            Assert.That(distanceWhenBrakingStarted, Is.GreaterThan(0.1f));
            Assert.That(current.Get(0), Is.EqualTo(targetPosition).Within(tolerance));
            Assert.That(velocity.Get(0), Is.EqualTo(0f).Within(tolerance));
            Debug.LogFormat(
                "UPPER_LIMB_PREDICTIVE_BRAKING samples={0}, targetRad={1:F6}, brakingStartDistanceRad={2:F6}, brakingStartVelocityRadS={3:F6}, continuousStoppingDistanceRad={4:F6}, finalPositionRad={5:F6}, finalVelocityRadS={6:F6}",
                sampleCount, targetPosition, distanceWhenBrakingStarted, velocityWhenBrakingStarted,
                continuousStoppingDistance, current.Get(0), velocity.Get(0));
        }

        [Test]
        public void RejectedPairDoesNotPartiallyCommitAndStopOrPauseClearsSharedState()
        {
            var runtime = new UpperLimbRuntime();
            UpperLimbJointAnglesRadians neutral = default;
            UpperLimbJointAnglesRadians target = neutral.With(0, 30f * Mathf.Deg2Rad);
            float maximumSpeedRadPerSecond = 90f * Mathf.Deg2Rad;
            float maximumAccelerationRadPerSecondSquared = 180f * Mathf.Deg2Rad;
            Assert.IsTrue(runtime.TryAdvanceBilateralMotion(
                neutral, target, true, neutral, target, true, false,
                maximumSpeedRadPerSecond, maximumAccelerationRadPerSecondSquared,
                0.1f, out UpperLimbBilateralMotionStep accepted));

            UpperLimbJointAnglesRadians invalidTarget = target.With(0, float.NaN);
            Assert.IsFalse(runtime.TryAdvanceBilateralMotion(
                accepted.leftPosition, target, true,
                accepted.rightPosition, invalidTarget, true, false,
                maximumSpeedRadPerSecond, maximumAccelerationRadPerSecondSquared,
                0.1f, out _));
            Assert.IsTrue(runtime.TryGetMotionDynamics(
                SeatedHandSide.Left, out UpperLimbJointAnglesRadians leftVelocity,
                out UpperLimbJointAnglesRadians leftAcceleration));
            Assert.IsTrue(runtime.TryGetMotionDynamics(
                SeatedHandSide.Right, out UpperLimbJointAnglesRadians rightVelocity,
                out UpperLimbJointAnglesRadians rightAcceleration));
            Assert.That(leftVelocity.Get(0), Is.EqualTo(accepted.leftVelocity.Get(0)).Within(0.00001f));
            Assert.That(rightVelocity.Get(0), Is.EqualTo(accepted.rightVelocity.Get(0)).Within(0.00001f));

            runtime.StopBilateralMotion(0.1f);
            Assert.IsTrue(runtime.TryGetMotionDynamics(
                SeatedHandSide.Left, out leftVelocity, out leftAcceleration));
            Assert.IsTrue(runtime.TryGetMotionDynamics(
                SeatedHandSide.Right, out rightVelocity, out rightAcceleration));
            Assert.That(leftVelocity.Get(0), Is.EqualTo(0f).Within(0.00001f));
            Assert.That(rightVelocity.Get(0), Is.EqualTo(0f).Within(0.00001f));
            Assert.That(leftAcceleration.Get(0), Is.EqualTo(-accepted.leftVelocity.Get(0) / 0.1f).Within(0.00001f));
            Assert.That(rightAcceleration.Get(0), Is.EqualTo(-accepted.rightVelocity.Get(0) / 0.1f).Within(0.00001f));

            Assert.IsTrue(runtime.TryAdvanceBilateralMotion(
                accepted.leftPosition, invalidTarget, true,
                accepted.rightPosition, invalidTarget, true, true,
                maximumSpeedRadPerSecond, maximumAccelerationRadPerSecondSquared,
                0.1f, out UpperLimbBilateralMotionStep paused));
            Assert.That(paused.leftPosition.Get(0), Is.EqualTo(accepted.leftPosition.Get(0)).Within(0.00001f));
            Assert.That(paused.rightPosition.Get(0), Is.EqualTo(accepted.rightPosition.Get(0)).Within(0.00001f));
            Assert.IsTrue(runtime.TryGetMotionDynamics(
                SeatedHandSide.Left, out leftVelocity, out leftAcceleration));
            Assert.IsTrue(runtime.TryGetMotionDynamics(
                SeatedHandSide.Right, out rightVelocity, out rightAcceleration));
            Assert.That(leftVelocity.Get(0), Is.EqualTo(0f).Within(0.00001f));
            Assert.That(rightVelocity.Get(0), Is.EqualTo(0f).Within(0.00001f));
            Assert.That(leftAcceleration.Get(0), Is.EqualTo(0f).Within(0.00001f));
            Assert.That(rightAcceleration.Get(0), Is.EqualTo(0f).Within(0.00001f));
        }

        [Test]
        public void BilateralInputFramesCommitBothIndependentWatermarksAfterAtomicAdmission()
        {
            var runtime = new UpperLimbRuntime();
            UpperLimbJointInputFrame leftFrame = Frame(SeatedHandSide.Left, 1, 1);
            UpperLimbJointInputFrame rightFrame = Frame(SeatedHandSide.Right, 1, 1);

            Assert.IsTrue(runtime.TrySubmitBilateralJointInputFrames(
                leftFrame, rightFrame, 0.2d, 0.2d, 10d,
                true, false, false, AdmitBilateral,
                out UpperLimbRuntimeTransition leftTransition,
                out UpperLimbRuntimeTransition rightTransition));

            Assert.IsTrue(leftTransition.accepted);
            Assert.IsTrue(rightTransition.accepted);
            Assert.AreEqual(SeatedHandSide.Left, leftTransition.side);
            Assert.AreEqual(SeatedHandSide.Right, rightTransition.side);
            Assert.That(leftTransition.acceptedTarget.shoulderFlexionRad,
                Is.EqualTo(11f * Mathf.Deg2Rad).Within(0.000001f));
            Assert.That(rightTransition.acceptedTarget.shoulderFlexionRad,
                Is.EqualTo(-11f * Mathf.Deg2Rad).Within(0.000001f));
            Assert.IsTrue(runtime.TryGetInputStreamState(
                SeatedHandSide.Left, out UpperLimbInputStreamSnapshot leftState));
            Assert.IsTrue(runtime.TryGetInputStreamState(
                SeatedHandSide.Right, out UpperLimbInputStreamSnapshot rightState));
            Assert.IsTrue(leftState.streamActive);
            Assert.IsTrue(rightState.streamActive);
            Assert.AreEqual(1L, leftState.lastFrame.revision);
            Assert.AreEqual(1L, rightState.lastFrame.revision);
        }

        [Test]
        public void RejectedBilateralInputFrameOrTargetPreservesBothWatermarks()
        {
            var runtime = new UpperLimbRuntime();
            UpperLimbJointInputFrame leftInitial = Frame(SeatedHandSide.Left, 1, 1);
            UpperLimbJointInputFrame rightInitial = Frame(SeatedHandSide.Right, 1, 1);
            Assert.IsTrue(runtime.TrySubmitBilateralJointInputFrames(
                leftInitial, rightInitial, 0.2d, 0.2d, 10d,
                true, false, false, AdmitBilateral, out _, out _));

            UpperLimbJointInputFrame leftNext = Frame(SeatedHandSide.Left, 1, 2);
            Assert.IsFalse(runtime.TrySubmitBilateralJointInputFrames(
                leftNext, rightInitial, 0.2d, 0.2d, 10.1d,
                true, false, false, AdmitBilateral,
                out UpperLimbRuntimeTransition rejectedLeft,
                out UpperLimbRuntimeTransition rejectedRight));
            Assert.IsFalse(rejectedLeft.accepted);
            Assert.IsFalse(rejectedRight.accepted);
            Assert.IsTrue(runtime.TryGetInputStreamState(
                SeatedHandSide.Left, out UpperLimbInputStreamSnapshot leftState));
            Assert.IsTrue(runtime.TryGetInputStreamState(
                SeatedHandSide.Right, out UpperLimbInputStreamSnapshot rightState));
            Assert.AreEqual(1L, leftState.lastFrame.revision);
            Assert.AreEqual(1L, rightState.lastFrame.revision);

            UpperLimbJointInputFrame rightNext = Frame(SeatedHandSide.Right, 1, 2);
            Assert.IsFalse(runtime.TrySubmitBilateralJointInputFrames(
                leftNext, rightNext, 0.2d, 0.2d, 10.1d,
                true, false, false, RejectBilateral,
                out rejectedLeft, out rejectedRight));
            Assert.IsFalse(rejectedLeft.accepted);
            Assert.IsFalse(rejectedRight.accepted);
            Assert.IsTrue(runtime.TryGetInputStreamState(
                SeatedHandSide.Left, out leftState));
            Assert.IsTrue(runtime.TryGetInputStreamState(
                SeatedHandSide.Right, out rightState));
            Assert.AreEqual(1L, leftState.lastFrame.revision);
            Assert.AreEqual(1L, rightState.lastFrame.revision);
        }

        static bool AdmitBilateral(
            UpperLimbJointAnglesRadians leftRequested,
            UpperLimbJointAnglesRadians rightRequested,
            out UpperLimbJointAnglesRadians leftAccepted,
            out bool leftWasClamped,
            out UpperLimbJointAnglesRadians rightAccepted,
            out bool rightWasClamped,
            out string rejectionReason)
        {
            leftAccepted = leftRequested;
            rightAccepted = rightRequested;
            leftWasClamped = rightWasClamped = false;
            rejectionReason = string.Empty;
            return leftRequested.IsFinite && rightRequested.IsFinite;
        }

        static bool RejectBilateral(
            UpperLimbJointAnglesRadians leftRequested,
            UpperLimbJointAnglesRadians rightRequested,
            out UpperLimbJointAnglesRadians leftAccepted,
            out bool leftWasClamped,
            out UpperLimbJointAnglesRadians rightAccepted,
            out bool rightWasClamped,
            out string rejectionReason)
        {
            leftAccepted = leftRequested;
            rightAccepted = rightRequested;
            leftWasClamped = rightWasClamped = false;
            rejectionReason = "The paired rig rejected the right-side target.";
            return false;
        }

        [Test]
        public void WristPosePredictorExtrapolatesBoundedLinearMotionAndKeepsProvenance()
        {
            var runtime = new UpperLimbRuntime();
            UpperLimbWristPosePredictionOptions options =
                UpperLimbWristPosePredictionOptions.Default;
            UpperLimbWristPosePredictor predictor = runtime.WristPosePredictor;

            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Left,
                Vector3.zero, Quaternion.identity, 1d, "unity-clock",
                UpperLimbInputProvenance.SensorMeasured, "openxr-left", options));
            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Left,
                new Vector3(0.01f, 0f, 0f), Quaternion.identity, 1.01d, "unity-clock",
                UpperLimbInputProvenance.SensorMeasured, "openxr-left", options));
            Assert.IsTrue(predictor.TryPredict(SeatedHandSide.Left, 1.01d,
                options, out UpperLimbWristPosePrediction prediction));

            Assert.That(prediction.positionReferenceM.x, Is.EqualTo(0.026f).Within(0.0001f));
            Assert.That(prediction.extrapolationHorizonSeconds, Is.EqualTo(0.016f).Within(0.0001f));
            Assert.That(prediction.provenance, Is.EqualTo(UpperLimbInputProvenance.KinematicInference));
            Assert.That(prediction.originalProvenance, Is.EqualTo(UpperLimbInputProvenance.SensorMeasured));
            Assert.That(prediction.originalSourceId, Is.EqualTo("openxr-left"));
            Assert.That(prediction.sourceClockId, Is.EqualTo("unity-clock"));
        }

        [Test]
        public void WristPosePredictorUsesShortestQuaternionArcAndAngularSpeedBound()
        {
            var predictor = new UpperLimbWristPosePredictor();
            UpperLimbWristPosePredictionOptions options =
                UpperLimbWristPosePredictionOptions.Default;
            options.maximumAngularSpeedDegreesPerSecond = 400f;
            Quaternion at170 = Quaternion.Euler(0f, 170f, 0f);
            Quaternion at230 = Quaternion.Euler(0f, 230f, 0f);
            var oppositeSignAt230 = new Quaternion(-at230.x, -at230.y, -at230.z, -at230.w);

            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Right,
                Vector3.zero, at170, 2d, "unity-clock",
                UpperLimbInputProvenance.DeviceEstimate, "imu-right", options));
            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Right,
                Vector3.zero, oppositeSignAt230, 2.1d, "unity-clock",
                UpperLimbInputProvenance.DeviceEstimate, "imu-right", options));
            Assert.IsTrue(predictor.TryPredict(SeatedHandSide.Right, 2.1d,
                options, out UpperLimbWristPosePrediction prediction));

            Quaternion expected = Quaternion.Euler(0f, 236.4f, 0f);
            Assert.That(Quaternion.Angle(prediction.rotationReference, expected), Is.LessThan(0.05f));
        }

        [Test]
        public void WristPosePredictorIsolatesSidesAndResetsOnSourceSwitch()
        {
            var predictor = new UpperLimbWristPosePredictor();
            UpperLimbWristPosePredictionOptions options =
                UpperLimbWristPosePredictionOptions.Default;
            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Left,
                Vector3.zero, Quaternion.identity, 3d, "unity-clock",
                UpperLimbInputProvenance.SensorMeasured, "left-a", options));
            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Left,
                Vector3.right * 0.01f, Quaternion.identity, 3.01d, "unity-clock",
                UpperLimbInputProvenance.SensorMeasured, "left-a", options));
            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Right,
                Vector3.zero, Quaternion.identity, 3d, "unity-clock",
                UpperLimbInputProvenance.SensorMeasured, "right-a", options));
            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Right,
                Vector3.right * 0.01f, Quaternion.identity, 3.01d, "unity-clock",
                UpperLimbInputProvenance.SensorMeasured, "right-b", options));

            Assert.IsTrue(predictor.TryPredict(SeatedHandSide.Left, 3.01d,
                options, out UpperLimbWristPosePrediction left));
            Assert.That(left.positionReferenceM.x, Is.GreaterThan(0.01f));
            Assert.IsFalse(predictor.TryPredict(SeatedHandSide.Right, 3.01d,
                options, out _), "The source switch must start a fresh right-side history.");
        }

        [Test]
        public void WristPosePredictorRejectsNonmonotonicAndStaleSamplesAndClampsSpeed()
        {
            var predictor = new UpperLimbWristPosePredictor();
            UpperLimbWristPosePredictionOptions options =
                UpperLimbWristPosePredictionOptions.Default;
            options.maximumLinearSpeedMetersPerSecond = 0.5f;
            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Left,
                Vector3.zero, Quaternion.identity, 4d, "unity-clock",
                UpperLimbInputProvenance.SensorMeasured, "stereo-left", options));
            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Left,
                Vector3.right * 0.2f, Quaternion.identity, 4.1d, "unity-clock",
                UpperLimbInputProvenance.SensorMeasured, "stereo-left", options));
            Assert.IsFalse(predictor.TryAddSample(SeatedHandSide.Left,
                Vector3.one, Quaternion.identity, 4.05d, "unity-clock",
                UpperLimbInputProvenance.SensorMeasured, "stereo-left", options));
            Assert.IsTrue(predictor.TryPredict(SeatedHandSide.Left, 4.1d,
                options, out UpperLimbWristPosePrediction capped));
            Assert.That(capped.positionReferenceM.x, Is.EqualTo(0.208f).Within(0.0001f));
            Assert.IsFalse(predictor.TryPredict(SeatedHandSide.Left, 4.201d,
                options, out _), "Stale input must stop pose extrapolation.");
        }

        [Test]
        public void WristPosePredictorResetsHistoryWhenClockChanges()
        {
            var predictor = new UpperLimbWristPosePredictor();
            UpperLimbWristPosePredictionOptions options =
                UpperLimbWristPosePredictionOptions.Default;
            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Left,
                Vector3.zero, Quaternion.identity, 5d, "clock-a",
                UpperLimbInputProvenance.SensorMeasured, "xr-left", options));
            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Left,
                Vector3.right * 0.01f, Quaternion.identity, 5.01d, "clock-a",
                UpperLimbInputProvenance.SensorMeasured, "xr-left", options));
            Assert.IsTrue(predictor.TryPredict(SeatedHandSide.Left, 5.01d,
                options, out _));

            Assert.IsTrue(predictor.TryAddSample(SeatedHandSide.Left,
                Vector3.right * 0.02f, Quaternion.identity, 1d, "clock-b",
                UpperLimbInputProvenance.SensorMeasured, "xr-left", options));
            Assert.IsFalse(predictor.TryPredict(SeatedHandSide.Left, 1d,
                options, out _), "A clock change must begin a fresh sample history.");
        }

        static UpperLimbJointInputFrame Frame(
            SeatedHandSide side, long epoch, long revision)
        {
            float shoulderFlexion = side == SeatedHandSide.Left ? 10f + revision : -10f - revision;
            return new UpperLimbJointInputFrame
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
                timestampS = revision * 0.1d,
                clockId = side == SeatedHandSide.Left ? "left-clock" : "right-clock",
                provenance = UpperLimbInputProvenance.Simulated,
                sourceId = side == SeatedHandSide.Left ? "left-source" : "right-source",
                jointAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(
                    new UpperLimbJointAngles { shoulderFlexionDeg = shoulderFlexion })
            };
        }
    }
}
