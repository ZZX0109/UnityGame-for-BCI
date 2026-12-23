using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>Exercises Game04's adapter to the shared arm input-stream state machine.</summary>
    public sealed class UpperLimbSharedRuntimeAdapterPlayModeTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const double SilenceLimitS = 1.0d;
        const float PositionToleranceM = 0.0005f;

        [UnityTest]
        public IEnumerator Game04AdapterAcceptsFreshFramesHoldsOnLossAndRecovers()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && !controller; i++)
            {
                controller = Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller) yield return null;
            }
            Assert.That(controller, Is.Not.Null, "The saved Game04 arm lab has no bilateral arm adapter.");
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);

            FullBodyPoseController body = controller.bodyController;
            Assert.That(body, Is.Not.Null, "The Game04 arm adapter must use the saved arm rig writer.");
            Transform bodyAnchor = controller.bodySpace ? controller.bodySpace : body.transform;
            Vector3 bodyAnchorStart = bodyAnchor.position;
            Quaternion bodyAnchorRotationStart = bodyAnchor.rotation;
            Vector3 rightWristStart = body.rightWrist.position;
            UpperLimbJointAngles leftAnglesStart = controller.LeftCurrent;
            List<string> traceSamples = new List<string>();
            float maximumRecoverySpeedDegS = 0f;
            float maximumRecoveryAccelerationDegS2 = 0f;
            float maximumReadbackPositionResidualM = 0f;
            float maximumReadbackRotationResidualDeg = 0f;
            float maximumSegmentLengthResidualM = 0f;

            UpperLimbJointAngles rightBefore = controller.RightCurrent;
            UpperLimbJointAngles requested = controller.LeftCurrent;
            requested.shoulderFlexionDeg += 8f;
            UpperLimbJointInputFrame first = MakeFrame(
                SeatedHandSide.Left, 1, 1, 1d, requested);
            var receipts = new List<UpperLimbInputFrameReceipt>();
            controller.InputFrameReceiptProduced += receipts.Add;

            Assert.That(controller.TrySetJointInputFrame(
                first, SilenceLimitS, out UpperLimbJointAngles accepted, out bool clamped),
                Is.True, controller.LastAdmissionError);
            Assert.That(clamped, Is.False);
            Assert.That(accepted.shoulderFlexionDeg,
                Is.EqualTo(requested.shoulderFlexionDeg).Within(0.01f));
            Assert.That(controller.TryGetInputStreamState(
                SeatedHandSide.Left, out UpperLimbInputStreamSnapshot acceptedState), Is.True);
            Assert.That(acceptedState.streamActive, Is.True);
            Assert.That(acceptedState.stale, Is.False);

            UpperLimbMotionFrame freshFrame = default;
            bool sawFresh = false;
            for (int i = 0; i < 90; i++)
            {
                yield return null;
                if (controller.TryGetMotionFrame(SeatedHandSide.Left, out freshFrame) &&
                    freshFrame.inputFrameStatus == UpperLimbInputFrameStatus.Fresh)
                {
                    sawFresh = true;
                    break;
                }
            }
            bool hasLatestFrame = controller.TryGetMotionFrame(SeatedHandSide.Left, out UpperLimbMotionFrame latestFrame);
            controller.TryGetInputStreamState(SeatedHandSide.Left, out UpperLimbInputStreamSnapshot latestState);
            Assert.That(sawFresh, Is.True,
                $"The fresh source frame was not reflected in Game04 motion output: " +
                $"latest={hasLatestFrame}, schema={latestFrame.schemaVersion}, status={latestFrame.inputFrameStatus}, " +
                $"source={latestFrame.sourceId}, active={latestState.streamActive}, stale={latestState.stale}, " +
                $"admitted={controller.LeftHandInputAccepted}, ready={controller.IsReady}, " +
                $"error='{controller.LastAdmissionError}'.");
            Assert.That(freshFrame.schemaVersion, Is.EqualTo(5));
            Assert.That(freshFrame.angleUnit, Is.EqualTo("rad"));
            Assert.That(freshFrame.provenance, Is.EqualTo(UpperLimbInputProvenance.DeviceEstimate));
            Assert.That(freshFrame.sourceId, Is.EqualTo("game04-arm-runtime-test"));
            Assert.That(freshFrame.sourceClockId, Is.EqualTo("game04-arm-clock"));
            Assert.That(freshFrame.sourceEpoch, Is.EqualTo(1));
            Assert.That(freshFrame.sourceRevision, Is.EqualTo(1));
            Assert.That(freshFrame.hasMeasuredInput, Is.False,
                "A simulated device estimate must not be labeled as measured input.");
            CaptureAndRecordArmFrame(controller, body, bodyAnchor, freshFrame,
                "fresh_motion", 0, rightWristStart, traceSamples,
                ref maximumReadbackPositionResidualM,
                ref maximumReadbackRotationResidualDeg,
                ref maximumSegmentLengthResidualM);

            yield return new WaitForSecondsRealtime(1.16f);
            UpperLimbMotionFrame staleFrame = default;
            bool sawStale = false;
            for (int i = 0; i < 60; i++)
            {
                yield return null;
                if (controller.TryGetMotionFrame(SeatedHandSide.Left, out staleFrame) &&
                    staleFrame.inputFrameStatus == UpperLimbInputFrameStatus.StaleHeld)
                {
                    sawStale = true;
                    break;
                }
            }
            Assert.That(sawStale, Is.True, "The shared silence watchdog did not mark the left arm stale-held.");
            Assert.That(staleFrame.hasFreshSourceInput, Is.False);
            Assert.That(staleFrame.hasMeasuredInput, Is.False);
            Assert.That(controller.TryGetInputStreamState(
                SeatedHandSide.Left, out UpperLimbInputStreamSnapshot staleState), Is.True);
            Assert.That(staleState.streamActive, Is.False);
            Assert.That(staleState.stale, Is.True);
            ArmReadbackSample frozen = CaptureAndRecordArmFrame(controller, body, bodyAnchor,
                staleFrame, "tracking_lost_stop", 0, rightWristStart, traceSamples,
                ref maximumReadbackPositionResidualM,
                ref maximumReadbackRotationResidualDeg,
                ref maximumSegmentLengthResidualM);
            Assert.That(Mathf.Abs(frozen.shoulderFlexionDeg - leftAnglesStart.shoulderFlexionDeg),
                Is.GreaterThan(1f), "The fresh target must move the real arm before loss is tested.");
            Assert.That(Vector3.Distance(frozen.wristWorld, body.leftWrist.position),
                Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(controller.RightCurrent.ApproximatelyEquals(rightBefore, 0.001f), Is.True,
                "The left-side stream watchdog changed the opposite arm.");

            for (int i = 0; i < 5; i++)
            {
                yield return null;
                Assert.That(controller.LeftCurrent.ApproximatelyEquals(frozen.angles, 0.001f), Is.True,
                    "The stale input must stop the current arm trajectory at the held pose.");
                Assert.That(Vector3.Distance(body.leftElbow.position, frozen.elbowWorld),
                    Is.LessThanOrEqualTo(PositionToleranceM));
                Assert.That(Vector3.Distance(body.leftWrist.position, frozen.wristWorld),
                    Is.LessThanOrEqualTo(PositionToleranceM));
                Assert.That(Quaternion.Angle(body.leftUpperArm.rotation, frozen.upperWorldRotation),
                    Is.LessThanOrEqualTo(0.05f));
                Assert.That(Quaternion.Angle(body.leftElbow.rotation, frozen.forearmWorldRotation),
                    Is.LessThanOrEqualTo(0.05f));
                Assert.That(Quaternion.Angle(body.leftWrist.rotation, frozen.wristWorldRotation),
                    Is.LessThanOrEqualTo(0.05f));
                Assert.That(Vector3.Distance(body.rightWrist.position, rightWristStart),
                    Is.LessThanOrEqualTo(PositionToleranceM),
                    "The left-side tracking watchdog changed the opposite wrist.");
                Assert.That(Vector3.Distance(bodyAnchor.position, bodyAnchorStart),
                    Is.LessThanOrEqualTo(PositionToleranceM));
                Assert.That(Quaternion.Angle(bodyAnchor.rotation, bodyAnchorRotationStart),
                    Is.LessThanOrEqualTo(0.05f));
                Assert.That(controller.TryGetMotionFrame(SeatedHandSide.Left,
                    out UpperLimbMotionFrame heldFrame), Is.True);
                Assert.That(heldFrame.inputFrameStatus, Is.EqualTo(UpperLimbInputFrameStatus.StaleHeld));
                Assert.That(heldFrame.continuityRmsDegS, Is.LessThan(0.001f),
                    "The stale arm must clear its joint velocity after freezing.");
            }
            traceSamples.Add(SerializeHeldFrame(frozen, staleFrame));

            UpperLimbJointAngles recoveredTarget = controller.LeftCurrent;
            recoveredTarget.shoulderFlexionDeg -= 3f;
            float recoveryDirection = Mathf.Sign(recoveredTarget.shoulderFlexionDeg - frozen.shoulderFlexionDeg);
            UpperLimbJointInputFrame recovery = MakeFrame(
                SeatedHandSide.Left, 1, 2, 1.1d, recoveredTarget);
            Assert.That(controller.TrySetJointInputFrame(
                recovery, SilenceLimitS, out _, out _), Is.True, controller.LastAdmissionError);
            Assert.That(controller.TryGetInputStreamState(
                SeatedHandSide.Left, out UpperLimbInputStreamSnapshot recoveredState), Is.True);
            Assert.That(recoveredState.streamActive, Is.True);
            Assert.That(recoveredState.stale, Is.False);
            Assert.That(receipts.Exists(x => x.receiptKind == UpperLimbInputFrameReceiptKind.Accepted), Is.True);
            Assert.That(receipts.Exists(x => x.receiptKind == UpperLimbInputFrameReceiptKind.TrackingLost), Is.True);
            Assert.That(receipts.Exists(x => x.receiptKind == UpperLimbInputFrameReceiptKind.TrackingRecovered), Is.True);

            float previousRecoveryAngle = frozen.shoulderFlexionDeg;
            float recoveryMovedDeg = 0f;
            for (int i = 0; i < 12; i++)
            {
                yield return new WaitForSecondsRealtime(0.02f);
                Assert.That(controller.TryGetMotionFrame(SeatedHandSide.Left,
                    out UpperLimbMotionFrame recoveryFrame), Is.True);
                Assert.That(recoveryFrame.inputFrameStatus, Is.EqualTo(UpperLimbInputFrameStatus.Fresh));
                Assert.That(recoveryFrame.hasFreshSourceInput, Is.True);
                float maxSpeed = 0f;
                float maxAcceleration = 0f;
                for (int joint = 0; joint < 10; joint++)
                {
                    maxSpeed = Mathf.Max(maxSpeed, Mathf.Abs(recoveryFrame.jointVelocityDegS.Get(joint)));
                    maxAcceleration = Mathf.Max(maxAcceleration, Mathf.Abs(recoveryFrame.jointAccelerationDegS2.Get(joint)));
                }
                maximumRecoverySpeedDegS = Mathf.Max(maximumRecoverySpeedDegS, maxSpeed);
                maximumRecoveryAccelerationDegS2 = Mathf.Max(maximumRecoveryAccelerationDegS2, maxAcceleration);
                Assert.That(maxSpeed, Is.LessThanOrEqualTo(controller.maximumJointSpeedDegPerSecond + 0.1f),
                    "Recovery exceeded the configured arm-joint speed limit.");
                Assert.That(maxAcceleration, Is.LessThanOrEqualTo(controller.maximumJointAccelerationDegPerSecondSquared + 0.1f),
                    "Recovery exceeded the configured arm-joint acceleration limit.");

                ArmReadbackSample sample = CaptureAndRecordArmFrame(controller, body, bodyAnchor,
                    recoveryFrame, "recovery", i, rightWristStart, traceSamples,
                    ref maximumReadbackPositionResidualM,
                    ref maximumReadbackRotationResidualDeg,
                    ref maximumSegmentLengthResidualM);
                float step = sample.shoulderFlexionDeg - previousRecoveryAngle;
                Assert.That(step * recoveryDirection, Is.GreaterThanOrEqualTo(-0.001f),
                    "Recovery reversed away from its new arm target.");
                Assert.That((recoveredTarget.shoulderFlexionDeg - sample.shoulderFlexionDeg) * recoveryDirection,
                    Is.GreaterThanOrEqualTo(-0.001f), "Recovery overshot the accepted shoulder target.");
                recoveryMovedDeg += Mathf.Abs(step);
                previousRecoveryAngle = sample.shoulderFlexionDeg;
                Assert.That(Vector3.Distance(body.rightWrist.position, rightWristStart),
                    Is.LessThanOrEqualTo(PositionToleranceM),
                    "Left-side recovery changed the opposite wrist.");
                Assert.That(Vector3.Distance(bodyAnchor.position, bodyAnchorStart),
                    Is.LessThanOrEqualTo(PositionToleranceM));
                Assert.That(Quaternion.Angle(bodyAnchor.rotation, bodyAnchorRotationStart),
                    Is.LessThanOrEqualTo(0.05f));
            }
            Assert.That(recoveryMovedDeg, Is.GreaterThan(0.25f),
                "A fresh source frame must resume the arm trajectory from the frozen pose.");
            WriteInputLossRecoveryEvidence(traceSamples, maximumRecoverySpeedDegS,
                maximumRecoveryAccelerationDegS2, maximumReadbackPositionResidualM,
                maximumReadbackRotationResidualDeg, maximumSegmentLengthResidualM,
                frozen.shoulderFlexionDeg, recoveryMovedDeg);

            controller.InputFrameReceiptProduced -= receipts.Add;
            yield return null;
        }

        [UnityTest]
        public IEnumerator BilateralJointAndWristAdmissionsRejectWithoutChangingEitherTarget()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && !controller; i++)
            {
                controller = Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller) yield return null;
            }
            Assert.That(controller, Is.Not.Null, "The saved Game04 arm lab has no bilateral arm adapter.");
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);

            UpperLimbJointAngles leftBefore = controller.leftTarget;
            UpperLimbJointAngles rightBefore = controller.rightTarget;

            UpperLimbJointAngles leftCandidate = leftBefore;
            leftCandidate.shoulderFlexionDeg += 5f;
            UpperLimbJointAngles invalidRight = rightBefore;
            invalidRight.elbowFlexionDeg = float.NaN;
            Assert.That(controller.TrySetBilateralJointAngles(
                leftCandidate, invalidRight, out _, out _), Is.False);
            Assert.That(controller.leftTarget.ApproximatelyEquals(leftBefore, 0.00001f), Is.True,
                "A rejected right joint command partially committed the left target.");
            Assert.That(controller.rightTarget.ApproximatelyEquals(rightBefore, 0.00001f), Is.True,
                "A rejected bilateral joint command changed the right target.");

            Assert.That(controller.bodyController.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry geometry), Is.True);
            UpperLimbJointAngles leftWristCandidate = controller.LeftCurrent;
            leftWristCandidate.shoulderFlexionDeg += 4f;
            Assert.That(UpperLimbKinematics.TryForward(
                geometry, leftWristCandidate, controller.romProfile,
                out UpperLimbKinematicPose leftPose, out _), Is.True);
            bool wristPairAccepted = controller.TrySetBilateralWristTargets(
                leftPose.wristPositionBodyM, leftPose.wristRotationBody,
                new Vector3(1000f, 1000f, 1000f), Quaternion.identity,
                out _, out UpperLimbIkResult rejectedRightResult);
            Assert.That(wristPairAccepted, Is.False,
                $"An unreachable right wrist target should reject the paired command; status={rejectedRightResult.status}.");
            Assert.That(rejectedRightResult.status, Is.EqualTo(UpperLimbIkStatus.PositionClamped),
                "The solver should expose that the requested endpoint was clamped to reach.");
            Assert.That(controller.leftTarget.ApproximatelyEquals(leftBefore, 0.00001f), Is.True,
                "The valid left IK solve was committed before the right wrist solve failed.");
            Assert.That(controller.rightTarget.ApproximatelyEquals(rightBefore, 0.00001f), Is.True,
                "A rejected bilateral wrist command changed the right target.");

            Assert.That(controller.TrySetWristTarget(
                SeatedHandSide.Left, leftPose.wristPositionBodyM,
                leftPose.wristRotationBody, out _), Is.True, controller.LastAdmissionError);
            yield return null;
            UpperLimbJointAngles lastAcceptedLeft = controller.leftTarget;
            UpperLimbJointAngles lastAcceptedRight = controller.rightTarget;
            Transform bodySpace = controller.bodySpace;
            var events = new List<UpperLimbControlEvent>();
            controller.ControlEventProduced += events.Add;
            bodySpace.position += Vector3.right * 5f;
            for (int i = 0; i < 5 && !events.Exists(e =>
                     e.eventKind == UpperLimbControlEventKind.InputRejected &&
                     e.reason.Contains("outside the reachable arm workspace")); i++)
                yield return null;
            controller.ControlEventProduced -= events.Add;
            Assert.That(controller.leftTarget.ApproximatelyEquals(lastAcceptedLeft, 0.00001f), Is.True,
                "A fixed-reference wrist target that became unreachable overwrote the last accepted left target.");
            Assert.That(controller.rightTarget.ApproximatelyEquals(lastAcceptedRight, 0.00001f), Is.True,
                "Re-solving the moved left target changed the right target.");
            Assert.That(events.Exists(e => e.eventKind == UpperLimbControlEventKind.InputRejected &&
                                           e.reason.Contains("outside the reachable arm workspace")), Is.True,
                "The active target re-solve did not emit an unreachable-target rejection event.");
        }

        static ArmReadbackSample CaptureAndRecordArmFrame(
            BilateralUpperLimbController controller, FullBodyPoseController body,
            Transform bodyAnchor, UpperLimbMotionFrame frame, string phase, int sampleIndex,
            Vector3 rightWristStart, List<string> trace,
            ref float maximumPositionResidualM, ref float maximumRotationResidualDeg,
            ref float maximumSegmentLengthResidualM)
        {
            Assert.That(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry geometry), Is.True);
            UpperLimbJointAngles current = controller.LeftCurrent;
            Assert.That(UpperLimbKinematics.TryForward(geometry, current, controller.romProfile,
                out UpperLimbKinematicPose expected, out bool wasClamped), Is.True);
            Assert.That(wasClamped, Is.False);

            Vector3 actualShoulder = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor,
                body.leftUpperArm.position);
            Vector3 actualElbow = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor,
                body.leftElbow.position);
            Vector3 actualWrist = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor,
                body.leftWrist.position);
            Vector3 expectedElbow = expected.elbowPositionBodyM;
            Vector3 expectedWrist = expected.wristPositionBodyM;
            float positionResidual = Mathf.Max(
                Vector3.Distance(actualShoulder, expected.shoulderPositionBodyM),
                Mathf.Max(Vector3.Distance(actualElbow, expectedElbow),
                    Vector3.Distance(actualWrist, expectedWrist)));
            Quaternion actualClavicle = UpperLimbCoordinateFrames.WorldToBodyRotation(
                bodyAnchor, body.leftUpperArm.parent.rotation);
            Quaternion actualUpper = UpperLimbCoordinateFrames.WorldToBodyRotation(
                bodyAnchor, body.leftUpperArm.rotation);
            Quaternion actualForearm = UpperLimbCoordinateFrames.WorldToBodyRotation(
                bodyAnchor, body.leftElbow.rotation);
            Quaternion actualWristRotation = UpperLimbCoordinateFrames.WorldToBodyRotation(
                bodyAnchor, body.leftWrist.rotation);
            float rotationResidual = Mathf.Max(
                Quaternion.Angle(actualClavicle, expected.clavicleRotationBody),
                Mathf.Max(Quaternion.Angle(actualUpper, expected.upperArmRotationBody),
                    Mathf.Max(Quaternion.Angle(actualForearm, expected.forearmRotationBody),
                        Quaternion.Angle(actualWristRotation, expected.wristRotationBody))));
            float upperLength = Vector3.Distance(actualShoulder, actualElbow);
            float forearmLength = Vector3.Distance(actualElbow, actualWrist);
            float segmentLengthResidual = Mathf.Max(
                Mathf.Abs(upperLength - geometry.upperArmLengthM),
                Mathf.Abs(forearmLength - geometry.forearmLengthM));
            Assert.That(positionResidual, Is.LessThanOrEqualTo(PositionToleranceM),
                phase + " FK position readback must match the real arm bones.");
            Assert.That(rotationResidual, Is.LessThanOrEqualTo(0.05f),
                phase + " FK rotation readback must match the real arm bones.");
            Assert.That(segmentLengthResidual, Is.LessThanOrEqualTo(PositionToleranceM),
                phase + " must preserve calibrated arm-segment lengths.");
            Assert.That(Vector3.Distance(body.rightWrist.position, rightWristStart),
                Is.LessThanOrEqualTo(PositionToleranceM), phase + " must leave the opposite arm stationary.");
            Assert.That(frame.finalOutputAngles.ApproximatelyEquals(current, 0.001f), Is.True,
                phase + " motion frame must describe the current joint command.");

            maximumPositionResidualM = Mathf.Max(maximumPositionResidualM, positionResidual);
            maximumRotationResidualDeg = Mathf.Max(maximumRotationResidualDeg, rotationResidual);
            maximumSegmentLengthResidualM = Mathf.Max(maximumSegmentLengthResidualM, segmentLengthResidual);
            float maximumSpeedDegS = MaximumAbsolute(frame.jointVelocityDegS);
            float maximumAccelerationDegS2 = MaximumAbsolute(frame.jointAccelerationDegS2);
            string line = "    {\"phase\": \"" + phase + "\", \"index\": " + sampleIndex +
                ", \"timestampS\": " + Number(frame.timestampS) +
                ", \"inputStatus\": \"" + frame.inputFrameStatus + "\", \"sourceRevision\": " + frame.sourceRevision +
                ", \"shoulderFlexionRad\": " + Number(frame.finalOutputAnglesRad.shoulderFlexionRad) +
                ", \"shoulderVelocityRadS\": " + Number(frame.jointVelocityRadS.shoulderFlexionRad) +
                ", \"shoulderAccelerationRadS2\": " + Number(frame.jointAccelerationRadS2.shoulderFlexionRad) +
                ", \"maxJointSpeedDegS\": " + Number(maximumSpeedDegS) +
                ", \"maxJointAccelerationDegS2\": " + Number(maximumAccelerationDegS2) +
                ", \"actualElbowBodyM\": " + VectorJson(actualElbow) +
                ", \"actualWristBodyM\": " + VectorJson(actualWrist) +
                ", \"positionResidualM\": " + Number(positionResidual) +
                ", \"rotationResidualDeg\": " + Number(rotationResidual) +
                ", \"segmentLengthResidualM\": " + Number(segmentLengthResidual) +
                ", \"oppositeWristDriftM\": " + Number(Vector3.Distance(body.rightWrist.position, rightWristStart)) + " }";
            trace.Add(line);
            return new ArmReadbackSample
            {
                angles = current,
                shoulderFlexionDeg = current.shoulderFlexionDeg,
                elbowWorld = body.leftElbow.position,
                wristWorld = body.leftWrist.position,
                upperWorldRotation = body.leftUpperArm.rotation,
                forearmWorldRotation = body.leftElbow.rotation,
                wristWorldRotation = body.leftWrist.rotation,
                elbowBodyM = actualElbow,
                wristBodyM = actualWrist,
                positionResidualM = positionResidual,
                rotationResidualDeg = rotationResidual,
                segmentLengthResidualM = segmentLengthResidual
            };
        }

        static string SerializeHeldFrame(ArmReadbackSample sample, UpperLimbMotionFrame frame) =>
            "    {\"phase\": \"stale_hold\", \"timestampS\": " + Number(frame.timestampS) +
            ", \"inputStatus\": \"" + frame.inputFrameStatus + "\", \"shoulderFlexionDeg\": " +
            Number(sample.shoulderFlexionDeg) + ", \"shoulderVelocityDegS\": " +
            Number(frame.jointVelocityDegS.shoulderFlexionDeg) + ", \"elbowBodyM\": " +
            VectorJson(sample.elbowBodyM) + ", \"wristBodyM\": " + VectorJson(sample.wristBodyM) +
            ", \"positionResidualM\": " + Number(sample.positionResidualM) +
            ", \"rotationResidualDeg\": " + Number(sample.rotationResidualDeg) + " }";

        static void WriteInputLossRecoveryEvidence(List<string> samples,
            float maximumSpeedDegS, float maximumAccelerationDegS2,
            float maximumPositionResidualM, float maximumRotationResidualDeg,
            float maximumSegmentLengthResidualM, float frozenShoulderFlexionDeg,
            float recoveryMovedDeg)
        {
            string directory = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "evidence", "ARM-ONLY-R1"));
            Directory.CreateDirectory(directory);
            string json = "{\n" +
                "  \"evidenceType\": \"Unity simulated Game04 arm input-loss and recovery bone trace\",\n" +
                "  \"armScope\": \"bilateral arms only; torso is a fixed coordinate reference\",\n" +
                "  \"sampleCount\": " + samples.Count + ",\n" +
                "  \"frozenShoulderFlexionDeg\": " + Number(frozenShoulderFlexionDeg) + ",\n" +
                "  \"recoveryMovementDeg\": " + Number(recoveryMovedDeg) + ",\n" +
                "  \"maximumRecoveryJointSpeedDegS\": " + Number(maximumSpeedDegS) + ",\n" +
                "  \"maximumRecoveryJointAccelerationDegS2\": " + Number(maximumAccelerationDegS2) + ",\n" +
                "  \"maximumFkPositionResidualM\": " + Number(maximumPositionResidualM) + ",\n" +
                "  \"maximumFkRotationResidualDeg\": " + Number(maximumRotationResidualDeg) + ",\n" +
                "  \"maximumSegmentLengthResidualM\": " + Number(maximumSegmentLengthResidualM) + ",\n" +
                "  \"samples\": [\n" + string.Join(",\n", samples.ToArray()) + "\n  ]\n}\n";
            File.WriteAllText(Path.Combine(directory,
                "game04-input-loss-recovery-bone-trace.json"), json);
        }

        static float MaximumAbsolute(UpperLimbJointAngles angles)
        {
            float maximum = 0f;
            for (int i = 0; i < 10; i++) maximum = Mathf.Max(maximum, Mathf.Abs(angles.Get(i)));
            return maximum;
        }

        static string VectorJson(Vector3 value) =>
            "[" + Number(value.x) + ", " + Number(value.y) + ", " + Number(value.z) + "]";

        static string Number(float value) => value.ToString("F9", CultureInfo.InvariantCulture);
        static string Number(double value) => value.ToString("F9", CultureInfo.InvariantCulture);

        struct ArmReadbackSample
        {
            public UpperLimbJointAngles angles;
            public float shoulderFlexionDeg;
            public Vector3 elbowWorld;
            public Vector3 wristWorld;
            public Quaternion upperWorldRotation;
            public Quaternion forearmWorldRotation;
            public Quaternion wristWorldRotation;
            public Vector3 elbowBodyM;
            public Vector3 wristBodyM;
            public float positionResidualM;
            public float rotationResidualDeg;
            public float segmentLengthResidualM;
        }

        static UpperLimbJointInputFrame MakeFrame(
            SeatedHandSide side, long epoch, long revision, double timestampS,
            UpperLimbJointAngles angles) => new UpperLimbJointInputFrame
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
            clockId = "game04-arm-clock",
            provenance = UpperLimbInputProvenance.DeviceEstimate,
            sourceId = "game04-arm-runtime-test",
            jointAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(angles)
        };
    }
}
