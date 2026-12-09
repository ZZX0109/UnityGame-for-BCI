using System.Collections;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class Game04SharedIkBoundRigPlayModeTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const float ResidualLimitM = 0.005f;
        const float TargetResidualLimitM = 0.015f;

        float _previousCaptureDelta;
        bool _captureDeltaChanged;

        [UnitySetUp]
        public IEnumerator SetUpFixedCaptureDelta()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            _captureDeltaChanged = true;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator RestoreCaptureDelta()
        {
            if (_captureDeltaChanged)
            {
                Time.captureDeltaTime = _previousCaptureDelta;
                _captureDeltaChanged = false;
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator SharedWristIkReadsBackRealArmBonesWithoutMovingOppositeSide()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && (!controller || !controller.IsReady); i++)
            {
                controller = Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller || !controller.IsReady) yield return null;
            }
            Assert.IsNotNull(controller);
            Assert.IsTrue(controller.IsReady, controller.LastAdmissionError);
            controller.preventProxyPenetration = false;
            controller.maximumJointSpeedDegPerSecond = 1000f;
            controller.maximumJointAccelerationDegPerSecondSquared = 10000f;

            FullBodyPoseController body = controller.bodyController;
            Assert.IsNotNull(body);
            Assert.IsTrue(body.leftUpperArm && body.leftElbow && body.leftWrist);
            Assert.IsTrue(body.rightElbow && body.rightWrist);
            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry geometry));
            Transform bodySpace = controller.bodySpace ? controller.bodySpace : body.transform;
            Vector3 anchorPosition = bodySpace.position;
            Quaternion anchorRotation = bodySpace.rotation;
            Vector3 oppositeElbowBefore = body.rightElbow.position;
            Vector3 oppositeWristBefore = body.rightWrist.position;
            Vector3 leftWristBefore = body.leftWrist.position;

            UpperLimbJointAngles requested = controller.LeftCurrent;
            requested.shoulderFlexionDeg += 4f;
            requested.elbowFlexionDeg += 3f;
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                geometry, requested, controller.romProfile,
                out UpperLimbKinematicPose targetPose, out _));

            Assert.IsTrue(controller.TrySetWristTarget(
                SeatedHandSide.Left, targetPose.wristPositionBodyM,
                targetPose.wristRotationBody, out UpperLimbIkResult ikResult),
                controller.LastAdmissionError);
            Assert.IsTrue(ikResult.IsValid);
            Assert.AreNotEqual(UpperLimbIkStatus.PositionClamped, ikResult.status);
            Assert.Less(ikResult.positionResidualM, 0.025f);

            for (int i = 0; i < 90; i++)
            {
                yield return null;
                if (controller.LeftCurrent.ApproximatelyEquals(ikResult.jointAngles, 0.25f))
                    break;
            }

            Assert.IsTrue(UpperLimbKinematics.TryForward(
                geometry, controller.LeftCurrent, controller.romProfile,
                out UpperLimbKinematicPose expectedCurrent, out _));
            Vector3 actualElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, body.leftElbow.position);
            Vector3 actualWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, body.leftWrist.position);
            float elbowResidualM = Vector3.Distance(actualElbowBody, expectedCurrent.elbowPositionBodyM);
            float wristResidualM = Vector3.Distance(actualWristBody, expectedCurrent.wristPositionBodyM);
            float upperLengthResidualM = Mathf.Abs(Vector3.Distance(
                body.leftUpperArm.position, body.leftElbow.position) - geometry.upperArmLengthM);
            float forearmLengthResidualM = Mathf.Abs(Vector3.Distance(
                body.leftElbow.position, body.leftWrist.position) - geometry.forearmLengthM);

            Assert.Greater(Vector3.Distance(leftWristBefore, body.leftWrist.position), 0.001f);
            Assert.Less(elbowResidualM, ResidualLimitM);
            Assert.Less(wristResidualM, ResidualLimitM);
            Assert.Less(upperLengthResidualM, ResidualLimitM);
            Assert.Less(forearmLengthResidualM, ResidualLimitM);
            Assert.Less(Vector3.Distance(oppositeElbowBefore, body.rightElbow.position), ResidualLimitM);
            Assert.Less(Vector3.Distance(oppositeWristBefore, body.rightWrist.position), ResidualLimitM);
            Assert.Less(Vector3.Distance(anchorPosition, bodySpace.position), ResidualLimitM);
            Assert.Less(Quaternion.Angle(anchorRotation, bodySpace.rotation), 0.05f);

            Debug.LogFormat(
                "Game04 shared wrist IK bone readback: status={0}, solverResidual={1:F6} m, elbowFKResidual={2:F9} m, wristFKResidual={3:F9} m, segmentResiduals=({4:F9},{5:F9}) m, oppositeWristDrift={6:F9} m, bodyAnchorDrift={7:F9} m, bodyAnchorRotationDrift={8:F6} deg, selectedWristDisplacement={9:F9} m.",
                ikResult.status, ikResult.positionResidualM, elbowResidualM, wristResidualM,
                upperLengthResidualM, forearmLengthResidualM,
                Vector3.Distance(oppositeWristBefore, body.rightWrist.position),
                Vector3.Distance(anchorPosition, bodySpace.position),
                Quaternion.Angle(anchorRotation, bodySpace.rotation),
                Vector3.Distance(leftWristBefore, body.leftWrist.position));
        }

        [UnityTest]
        public IEnumerator SharedBilateralWristIkRejectsHalfPairAndReadsBackBothArmChains()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && (!controller || !controller.IsReady); i++)
            {
                controller = Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller || !controller.IsReady) yield return null;
            }
            Assert.IsNotNull(controller);
            Assert.IsTrue(controller.IsReady, controller.LastAdmissionError);

            FullBodyPoseController body = controller.bodyController;
            Assert.IsNotNull(body);
            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            Transform bodySpace = controller.bodySpace ? controller.bodySpace : body.transform;
            Vector3 anchorPosition = bodySpace.position;
            Quaternion anchorRotation = bodySpace.rotation;

            UpperLimbJointAngles leftRequested = controller.LeftCurrent;
            leftRequested.shoulderFlexionDeg += 4f;
            leftRequested.elbowFlexionDeg += 3f;
            UpperLimbJointAngles rightRequested = controller.RightCurrent;
            rightRequested.shoulderFlexionDeg -= 4f;
            rightRequested.elbowFlexionDeg += 3f;
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                leftGeometry, leftRequested, controller.romProfile,
                out UpperLimbKinematicPose leftTargetPose, out _));
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                rightGeometry, rightRequested, controller.romProfile,
                out UpperLimbKinematicPose rightTargetPose, out _));

            UpperLimbJointAngles leftTargetBefore = controller.leftTarget;
            UpperLimbJointAngles rightTargetBefore = controller.rightTarget;
            Vector3 leftElbowBeforeReject = body.leftElbow.position;
            Vector3 leftWristBeforeReject = body.leftWrist.position;
            Vector3 rightElbowBeforeReject = body.rightElbow.position;
            Vector3 rightWristBeforeReject = body.rightWrist.position;
            Vector3 unreachableRightTarget = rightTargetPose.wristPositionBodyM + Vector3.right * 2f;
            Assert.IsFalse(controller.TrySetBilateralWristTargets(
                leftTargetPose.wristPositionBodyM, leftTargetPose.wristRotationBody,
                unreachableRightTarget, rightTargetPose.wristRotationBody,
                out _, out UpperLimbIkResult rejectedRight));
            Assert.AreEqual(UpperLimbIkStatus.PositionClamped, rejectedRight.status);
            Assert.IsTrue(controller.leftTarget.ApproximatelyEquals(leftTargetBefore, 0.001f));
            Assert.IsTrue(controller.rightTarget.ApproximatelyEquals(rightTargetBefore, 0.001f));
            float rejectedLeftElbowDriftM = Vector3.Distance(leftElbowBeforeReject, body.leftElbow.position);
            float rejectedLeftWristDriftM = Vector3.Distance(leftWristBeforeReject, body.leftWrist.position);
            float rejectedRightElbowDriftM = Vector3.Distance(rightElbowBeforeReject, body.rightElbow.position);
            float rejectedRightWristDriftM = Vector3.Distance(rightWristBeforeReject, body.rightWrist.position);
            Assert.Less(rejectedLeftElbowDriftM, 0.000001f);
            Assert.Less(rejectedLeftWristDriftM, 0.000001f);
            Assert.Less(rejectedRightElbowDriftM, 0.000001f);
            Assert.Less(rejectedRightWristDriftM, 0.000001f);

            Vector3 leftElbowBefore = body.leftElbow.position;
            Vector3 leftWristBefore = body.leftWrist.position;
            Vector3 rightElbowBefore = body.rightElbow.position;
            Vector3 rightWristBefore = body.rightWrist.position;
            Assert.IsTrue(controller.TrySetBilateralWristTargets(
                leftTargetPose.wristPositionBodyM, leftTargetPose.wristRotationBody,
                rightTargetPose.wristPositionBodyM, rightTargetPose.wristRotationBody,
                out UpperLimbIkResult leftResult, out UpperLimbIkResult rightResult),
                controller.LastAdmissionError);
            Assert.IsTrue(leftResult.IsValid);
            Assert.IsTrue(rightResult.IsValid);
            Assert.AreNotEqual(UpperLimbIkStatus.PositionClamped, leftResult.status);
            Assert.AreNotEqual(UpperLimbIkStatus.PositionClamped, rightResult.status);

            for (int i = 0; i < 240; i++)
            {
                yield return null;
                if (controller.LeftCurrent.ApproximatelyEquals(leftResult.jointAngles, 0.25f) &&
                    controller.RightCurrent.ApproximatelyEquals(rightResult.jointAngles, 0.25f))
                    break;
            }

            float leftJointSeedDeltaDeg = MaxJointAngleResidual(controller.LeftCurrent, leftResult.jointAngles);
            float rightJointSeedDeltaDeg = MaxJointAngleResidual(controller.RightCurrent, rightResult.jointAngles);
            Debug.LogFormat(
                "Game04 bilateral IK re-solve: paused={0}, collisionLimited={1}, leftJointSeedDelta={2:F5} deg, rightJointSeedDelta={3:F5} deg, leftCurrent=(flex={4:F3},abd={5:F3},rot={6:F3},elbow={7:F3}), leftFirstSolve=(flex={8:F3},abd={9:F3},rot={10:F3},elbow={11:F3}), rightCurrent=(flex={12:F3},abd={13:F3},rot={14:F3},elbow={15:F3}), rightFirstSolve=(flex={16:F3},abd={17:F3},rot={18:F3},elbow={19:F3}).",
                controller.MotionPaused, controller.CollisionMotionLimited,
                leftJointSeedDeltaDeg, rightJointSeedDeltaDeg,
                controller.LeftCurrent.shoulderFlexionDeg, controller.LeftCurrent.shoulderAbductionDeg,
                controller.LeftCurrent.shoulderRotationDeg, controller.LeftCurrent.elbowFlexionDeg,
                leftResult.jointAngles.shoulderFlexionDeg, leftResult.jointAngles.shoulderAbductionDeg,
                leftResult.jointAngles.shoulderRotationDeg, leftResult.jointAngles.elbowFlexionDeg,
                controller.RightCurrent.shoulderFlexionDeg, controller.RightCurrent.shoulderAbductionDeg,
                controller.RightCurrent.shoulderRotationDeg, controller.RightCurrent.elbowFlexionDeg,
                rightResult.jointAngles.shoulderFlexionDeg, rightResult.jointAngles.shoulderAbductionDeg,
                rightResult.jointAngles.shoulderRotationDeg, rightResult.jointAngles.elbowFlexionDeg);
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                leftGeometry, controller.LeftCurrent, controller.romProfile,
                out UpperLimbKinematicPose leftCurrentPose, out _));
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                rightGeometry, controller.RightCurrent, controller.romProfile,
                out UpperLimbKinematicPose rightCurrentPose, out _));

            Vector3 leftElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, body.leftElbow.position);
            Vector3 leftWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, body.leftWrist.position);
            Vector3 rightElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, body.rightElbow.position);
            Vector3 rightWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, body.rightWrist.position);
            float leftTargetResidualM = Vector3.Distance(leftWristBody, leftTargetPose.wristPositionBodyM);
            float rightTargetResidualM = Vector3.Distance(rightWristBody, rightTargetPose.wristPositionBodyM);
            float leftElbowResidualM = Vector3.Distance(leftElbowBody, leftCurrentPose.elbowPositionBodyM);
            float leftWristResidualM = Vector3.Distance(leftWristBody, leftCurrentPose.wristPositionBodyM);
            float rightElbowResidualM = Vector3.Distance(rightElbowBody, rightCurrentPose.elbowPositionBodyM);
            float rightWristResidualM = Vector3.Distance(rightWristBody, rightCurrentPose.wristPositionBodyM);
            float leftUpperLengthResidualM = Mathf.Abs(Vector3.Distance(
                body.leftUpperArm.position, body.leftElbow.position) - leftGeometry.upperArmLengthM);
            float leftForearmLengthResidualM = Mathf.Abs(Vector3.Distance(
                body.leftElbow.position, body.leftWrist.position) - leftGeometry.forearmLengthM);
            float rightUpperLengthResidualM = Mathf.Abs(Vector3.Distance(
                body.rightUpperArm.position, body.rightElbow.position) - rightGeometry.upperArmLengthM);
            float rightForearmLengthResidualM = Mathf.Abs(Vector3.Distance(
                body.rightElbow.position, body.rightWrist.position) - rightGeometry.forearmLengthM);
            float bodyAnchorDriftM = Vector3.Distance(anchorPosition, bodySpace.position);
            float bodyAnchorRotationDriftDeg = Quaternion.Angle(anchorRotation, bodySpace.rotation);

            Assert.Greater(Vector3.Distance(leftWristBefore, body.leftWrist.position), 0.001f);
            Assert.Greater(Vector3.Distance(rightWristBefore, body.rightWrist.position), 0.001f);
            Assert.Less(leftTargetResidualM, TargetResidualLimitM);
            Assert.Less(rightTargetResidualM, TargetResidualLimitM);
            Assert.Less(leftElbowResidualM, ResidualLimitM);
            Assert.Less(leftWristResidualM, ResidualLimitM);
            Assert.Less(rightElbowResidualM, ResidualLimitM);
            Assert.Less(rightWristResidualM, ResidualLimitM);
            Assert.Less(leftUpperLengthResidualM, ResidualLimitM);
            Assert.Less(leftForearmLengthResidualM, ResidualLimitM);
            Assert.Less(rightUpperLengthResidualM, ResidualLimitM);
            Assert.Less(rightForearmLengthResidualM, ResidualLimitM);
            Assert.Less(bodyAnchorDriftM, ResidualLimitM);
            Assert.Less(bodyAnchorRotationDriftDeg, 0.05f);

            Debug.LogFormat(
                "Game04 shared bilateral wrist IK bone readback: solverResiduals=({0:F6},{1:F6}) m, targetResiduals=({2:F6},{3:F6}) m, elbowFK=({4:F9},{5:F9}) m, wristFK=({6:F9},{7:F9}) m, segmentResiduals=({8:F9},{9:F9},{10:F9},{11:F9}) m, rejectedPairBoneDrift=({12:F9},{13:F9},{14:F9},{15:F9}) m, acceptedPairBoneDisplacement=({16:F9},{17:F9},{18:F9},{19:F9}) m, bodyAnchorDrift={20:F9} m, bodyAnchorRotationDrift={21:F6} deg.",
                leftResult.positionResidualM, rightResult.positionResidualM,
                leftTargetResidualM, rightTargetResidualM,
                leftElbowResidualM, rightElbowResidualM, leftWristResidualM, rightWristResidualM,
                leftUpperLengthResidualM, leftForearmLengthResidualM,
                rightUpperLengthResidualM, rightForearmLengthResidualM,
                rejectedLeftElbowDriftM, rejectedLeftWristDriftM,
                rejectedRightElbowDriftM, rejectedRightWristDriftM,
                Vector3.Distance(leftElbowBefore, body.leftElbow.position),
                Vector3.Distance(leftWristBefore, body.leftWrist.position),
                Vector3.Distance(rightElbowBefore, body.rightElbow.position),
                Vector3.Distance(rightWristBefore, body.rightWrist.position),
                bodyAnchorDriftM, bodyAnchorRotationDriftDeg);
        }

        static float MaxJointAngleResidual(UpperLimbJointAngles expected, UpperLimbJointAngles actual)
        {
            float residual = 0f;
            for (int i = 0; i < 10; i++)
                residual = Mathf.Max(residual, Mathf.Abs(expected.Get(i) - actual.Get(i)));
            return residual;
        }

    }
}
