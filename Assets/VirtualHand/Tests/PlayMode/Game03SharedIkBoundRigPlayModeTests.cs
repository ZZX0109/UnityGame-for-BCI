#if UNITY_EDITOR
using System.Collections;
using UnityEditor;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class Game03SharedIkBoundRigPlayModeTests
    {
        const string ArmOnlyPrefabPath = "Assets/StreetCrossing/Resources/UpperLimbArmOnly.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const float ResidualLimitM = 0.005f;

        GameObject _root;
        FullBodyPoseController _body;
        BilateralUpperLimbController _controller;
        float _previousCaptureDelta;
        bool _captureDeltaChanged;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            _captureDeltaChanged = true;

            GameObject armPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmOnlyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(armPrefab, "The Game03 arm-only prefab is required.");
            Assert.IsNotNull(handsPrefab, "The saved Elena hands prefab is required.");

            _root = new GameObject("Game03 shared IK bound arm rig test");
            GameObject armInstance = Object.Instantiate(armPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            _body = armInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            Assert.IsNotNull(_body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            Assert.IsNotNull(_body.leftElbow);
            Assert.IsNotNull(_body.leftWrist);
            Assert.IsNotNull(_body.rightElbow);
            Assert.IsNotNull(_body.rightWrist);

            router.providers = new IHandPoseProvider[]
            {
                handsInstance.AddComponent<R59InactiveHandPoseProvider>()
            };

            _controller = _root.AddComponent<BilateralUpperLimbController>();
            _controller.bodyController = _body;
            _controller.handHost = host;
            _controller.bodySpace = _body.bodySpace ? _body.bodySpace : _body.transform;
            _controller.trackingOrigin = handsInstance.transform;
            _controller.applyNaturalSeatedPoseOnStart = true;
            _controller.preventProxyPenetration = false;
            _controller.maximumJointSpeedDegPerSecond = 1000f;
            _controller.maximumJointAccelerationDegPerSecondSquared = 10000f;

            yield return null;
            yield return null;
            Assert.IsTrue(_controller.IsReady, _controller.LastAdmissionError);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_captureDeltaChanged)
            {
                Time.captureDeltaTime = _previousCaptureDelta;
                _captureDeltaChanged = false;
            }
            if (_root) Object.Destroy(_root);
            yield return null;
            _root = null;
            _body = null;
            _controller = null;
        }

        [UnityTest]
        public IEnumerator SharedWristIkReadsBackArmOnlyBonesWithoutMovingOppositeSide()
        {
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry geometry));
            Transform bodySpace = _controller.bodySpace ? _controller.bodySpace : _body.transform;
            Vector3 anchorPosition = bodySpace.position;
            Quaternion anchorRotation = bodySpace.rotation;
            Vector3 oppositeElbowBefore = _body.rightElbow.position;
            Vector3 oppositeWristBefore = _body.rightWrist.position;
            Vector3 leftWristBefore = _body.leftWrist.position;

            UpperLimbJointAngles requested = _controller.LeftCurrent;
            requested.shoulderFlexionDeg += 4f;
            requested.elbowFlexionDeg += 3f;
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                geometry, requested, _controller.romProfile,
                out UpperLimbKinematicPose targetPose, out _));

            Assert.IsTrue(_controller.TrySetWristTarget(
                SeatedHandSide.Left, targetPose.wristPositionBodyM,
                targetPose.wristRotationBody, out UpperLimbIkResult ikResult),
                _controller.LastAdmissionError);
            Assert.IsTrue(ikResult.IsValid);
            Assert.AreNotEqual(UpperLimbIkStatus.PositionClamped, ikResult.status);
            Assert.Less(ikResult.positionResidualM, 0.025f);

            for (int i = 0; i < 120; i++)
            {
                yield return null;
                if (_controller.LeftCurrent.ApproximatelyEquals(ikResult.jointAngles, 0.25f))
                    break;
            }

            Assert.IsTrue(UpperLimbKinematics.TryForward(
                geometry, _controller.LeftCurrent, _controller.romProfile,
                out UpperLimbKinematicPose expectedCurrent, out _));
            Vector3 actualElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, _body.leftElbow.position);
            Vector3 actualWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, _body.leftWrist.position);
            float elbowResidualM = Vector3.Distance(actualElbowBody, expectedCurrent.elbowPositionBodyM);
            float wristResidualM = Vector3.Distance(actualWristBody, expectedCurrent.wristPositionBodyM);
            float upperLengthResidualM = Mathf.Abs(Vector3.Distance(
                _body.leftUpperArm.position, _body.leftElbow.position) - geometry.upperArmLengthM);
            float forearmLengthResidualM = Mathf.Abs(Vector3.Distance(
                _body.leftElbow.position, _body.leftWrist.position) - geometry.forearmLengthM);
            float oppositeElbowDriftM = Vector3.Distance(oppositeElbowBefore, _body.rightElbow.position);
            float oppositeWristDriftM = Vector3.Distance(oppositeWristBefore, _body.rightWrist.position);
            float bodyAnchorDriftM = Vector3.Distance(anchorPosition, bodySpace.position);
            float bodyAnchorRotationDriftDeg = Quaternion.Angle(anchorRotation, bodySpace.rotation);

            Assert.Greater(Vector3.Distance(leftWristBefore, _body.leftWrist.position), 0.001f);
            Assert.Less(elbowResidualM, ResidualLimitM);
            Assert.Less(wristResidualM, ResidualLimitM);
            Assert.Less(upperLengthResidualM, ResidualLimitM);
            Assert.Less(forearmLengthResidualM, ResidualLimitM);
            Assert.Less(oppositeElbowDriftM, ResidualLimitM);
            Assert.Less(oppositeWristDriftM, ResidualLimitM);
            Assert.Less(bodyAnchorDriftM, ResidualLimitM);
            Assert.Less(bodyAnchorRotationDriftDeg, 0.05f);

            Debug.LogFormat(
                "Game03 shared wrist IK arm-only bone readback: status={0}, solverResidual={1:F6} m, elbowFKResidual={2:F9} m, wristFKResidual={3:F9} m, segmentResiduals=({4:F9},{5:F9}) m, oppositeDrift=({6:F9},{7:F9}) m, bodyAnchorDrift={8:F9} m, bodyAnchorRotationDrift={9:F6} deg, selectedWristDisplacement={10:F9} m.",
                ikResult.status, ikResult.positionResidualM, elbowResidualM, wristResidualM,
                upperLengthResidualM, forearmLengthResidualM, oppositeElbowDriftM,
                oppositeWristDriftM, bodyAnchorDriftM, bodyAnchorRotationDriftDeg,
                Vector3.Distance(leftWristBefore, _body.leftWrist.position));
        }

        [UnityTest]
        public IEnumerator SharedBilateralWristIkRejectsHalfPairAndReadsBackBothArmOnlyChains()
        {
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(
                SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            Transform bodySpace = _controller.bodySpace ? _controller.bodySpace : _body.transform;
            Vector3 anchorPosition = bodySpace.position;
            Quaternion anchorRotation = bodySpace.rotation;

            UpperLimbJointAngles leftRequested = _controller.LeftCurrent;
            leftRequested.shoulderFlexionDeg += 4f;
            leftRequested.elbowFlexionDeg += 3f;
            UpperLimbJointAngles rightRequested = _controller.RightCurrent;
            rightRequested.shoulderFlexionDeg -= 4f;
            rightRequested.elbowFlexionDeg += 3f;
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                leftGeometry, leftRequested, _controller.romProfile,
                out UpperLimbKinematicPose leftTargetPose, out _));
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                rightGeometry, rightRequested, _controller.romProfile,
                out UpperLimbKinematicPose rightTargetPose, out _));

            UpperLimbJointAngles leftTargetBefore = _controller.leftTarget;
            UpperLimbJointAngles rightTargetBefore = _controller.rightTarget;
            Vector3 leftElbowBeforeReject = _body.leftElbow.position;
            Vector3 leftWristBeforeReject = _body.leftWrist.position;
            Vector3 rightElbowBeforeReject = _body.rightElbow.position;
            Vector3 rightWristBeforeReject = _body.rightWrist.position;
            Vector3 unreachableRightTarget = rightTargetPose.wristPositionBodyM + Vector3.right * 2f;
            Assert.IsFalse(_controller.TrySetBilateralWristTargets(
                leftTargetPose.wristPositionBodyM, leftTargetPose.wristRotationBody,
                unreachableRightTarget, rightTargetPose.wristRotationBody,
                out _, out UpperLimbIkResult rejectedRight));
            Assert.AreEqual(UpperLimbIkStatus.PositionClamped, rejectedRight.status);
            Assert.IsTrue(_controller.leftTarget.ApproximatelyEquals(leftTargetBefore, 0.001f));
            Assert.IsTrue(_controller.rightTarget.ApproximatelyEquals(rightTargetBefore, 0.001f));
            float rejectedLeftElbowDriftM = Vector3.Distance(leftElbowBeforeReject, _body.leftElbow.position);
            float rejectedLeftWristDriftM = Vector3.Distance(leftWristBeforeReject, _body.leftWrist.position);
            float rejectedRightElbowDriftM = Vector3.Distance(rightElbowBeforeReject, _body.rightElbow.position);
            float rejectedRightWristDriftM = Vector3.Distance(rightWristBeforeReject, _body.rightWrist.position);
            Assert.Less(rejectedLeftElbowDriftM, 0.000001f);
            Assert.Less(rejectedLeftWristDriftM, 0.000001f);
            Assert.Less(rejectedRightElbowDriftM, 0.000001f);
            Assert.Less(rejectedRightWristDriftM, 0.000001f);

            Vector3 leftElbowBefore = _body.leftElbow.position;
            Vector3 leftWristBefore = _body.leftWrist.position;
            Vector3 rightElbowBefore = _body.rightElbow.position;
            Vector3 rightWristBefore = _body.rightWrist.position;
            Assert.IsTrue(_controller.TrySetBilateralWristTargets(
                leftTargetPose.wristPositionBodyM, leftTargetPose.wristRotationBody,
                rightTargetPose.wristPositionBodyM, rightTargetPose.wristRotationBody,
                out UpperLimbIkResult leftResult, out UpperLimbIkResult rightResult),
                _controller.LastAdmissionError);
            Assert.IsTrue(leftResult.IsValid);
            Assert.IsTrue(rightResult.IsValid);
            Assert.AreNotEqual(UpperLimbIkStatus.PositionClamped, leftResult.status);
            Assert.AreNotEqual(UpperLimbIkStatus.PositionClamped, rightResult.status);

            for (int i = 0; i < 120; i++)
            {
                yield return null;
                if (_controller.LeftCurrent.ApproximatelyEquals(leftResult.jointAngles, 0.25f) &&
                    _controller.RightCurrent.ApproximatelyEquals(rightResult.jointAngles, 0.25f))
                    break;
            }

            Assert.IsTrue(_controller.LeftCurrent.ApproximatelyEquals(leftResult.jointAngles, 0.25f));
            Assert.IsTrue(_controller.RightCurrent.ApproximatelyEquals(rightResult.jointAngles, 0.25f));
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                leftGeometry, _controller.LeftCurrent, _controller.romProfile,
                out UpperLimbKinematicPose leftCurrentPose, out _));
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                rightGeometry, _controller.RightCurrent, _controller.romProfile,
                out UpperLimbKinematicPose rightCurrentPose, out _));

            Vector3 leftElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, _body.leftElbow.position);
            Vector3 leftWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, _body.leftWrist.position);
            Vector3 rightElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, _body.rightElbow.position);
            Vector3 rightWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, _body.rightWrist.position);
            float leftTargetResidualM = Vector3.Distance(leftWristBody, leftTargetPose.wristPositionBodyM);
            float rightTargetResidualM = Vector3.Distance(rightWristBody, rightTargetPose.wristPositionBodyM);
            float leftElbowResidualM = Vector3.Distance(leftElbowBody, leftCurrentPose.elbowPositionBodyM);
            float leftWristResidualM = Vector3.Distance(leftWristBody, leftCurrentPose.wristPositionBodyM);
            float rightElbowResidualM = Vector3.Distance(rightElbowBody, rightCurrentPose.elbowPositionBodyM);
            float rightWristResidualM = Vector3.Distance(rightWristBody, rightCurrentPose.wristPositionBodyM);
            float leftUpperLengthResidualM = Mathf.Abs(Vector3.Distance(
                _body.leftUpperArm.position, _body.leftElbow.position) - leftGeometry.upperArmLengthM);
            float leftForearmLengthResidualM = Mathf.Abs(Vector3.Distance(
                _body.leftElbow.position, _body.leftWrist.position) - leftGeometry.forearmLengthM);
            float rightUpperLengthResidualM = Mathf.Abs(Vector3.Distance(
                _body.rightUpperArm.position, _body.rightElbow.position) - rightGeometry.upperArmLengthM);
            float rightForearmLengthResidualM = Mathf.Abs(Vector3.Distance(
                _body.rightElbow.position, _body.rightWrist.position) - rightGeometry.forearmLengthM);
            float bodyAnchorDriftM = Vector3.Distance(anchorPosition, bodySpace.position);
            float bodyAnchorRotationDriftDeg = Quaternion.Angle(anchorRotation, bodySpace.rotation);

            Assert.Greater(Vector3.Distance(leftWristBefore, _body.leftWrist.position), 0.001f);
            Assert.Greater(Vector3.Distance(rightWristBefore, _body.rightWrist.position), 0.001f);
            Assert.Less(leftTargetResidualM, 0.015f);
            Assert.Less(rightTargetResidualM, 0.015f);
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
                "Game03 shared bilateral wrist IK arm-only readback: solverResiduals=({0:F6},{1:F6}) m, targetResiduals=({2:F6},{3:F6}) m, elbowFK=({4:F9},{5:F9}) m, wristFK=({6:F9},{7:F9}) m, segmentResiduals=({8:F9},{9:F9},{10:F9},{11:F9}) m, rejectedPairBoneDrift=({12:F9},{13:F9},{14:F9},{15:F9}) m, acceptedPairBoneDisplacement=({16:F9},{17:F9},{18:F9},{19:F9}) m, bodyAnchorDrift={20:F9} m, bodyAnchorRotationDrift={21:F6} deg.",
                leftResult.positionResidualM, rightResult.positionResidualM,
                leftTargetResidualM, rightTargetResidualM,
                leftElbowResidualM, rightElbowResidualM, leftWristResidualM, rightWristResidualM,
                leftUpperLengthResidualM, leftForearmLengthResidualM,
                rightUpperLengthResidualM, rightForearmLengthResidualM,
                rejectedLeftElbowDriftM, rejectedLeftWristDriftM,
                rejectedRightElbowDriftM, rejectedRightWristDriftM,
                Vector3.Distance(leftElbowBefore, _body.leftElbow.position),
                Vector3.Distance(leftWristBefore, _body.leftWrist.position),
                Vector3.Distance(rightElbowBefore, _body.rightElbow.position),
                Vector3.Distance(rightWristBefore, _body.rightWrist.position),
                bodyAnchorDriftM, bodyAnchorRotationDriftDeg);
        }
    }
}
#endif
