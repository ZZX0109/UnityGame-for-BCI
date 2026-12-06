#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class UpperLimbR62SpatialTargetFollowPlayModeTests
    {
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string BaselineCommit = "2f9a8585dba881ad6f9b32a16aa8123a73a4b264";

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

            GameObject bodyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BodyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(bodyPrefab, "The saved Game03 full-body prefab is missing.");
            Assert.IsNotNull(handsPrefab, "The saved Elena first-person hands prefab is missing.");

            _root = new GameObject("R62 live spatial target test");
            GameObject bodyInstance = Object.Instantiate(bodyPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            _body = bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            Assert.IsNotNull(_body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            Assert.IsNotNull(_body.leftWrist);
            Assert.IsNotNull(_body.rightWrist);

            _body.ApplyPose(FullBodyPoseController.PoseNaturalSeated);
            _body.blendPoseTransitions = true;
            _body.poseTransitionDurationSeconds = 0.25f;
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
            for (int i = 0; i < 30; i++) yield return null;
        }

        [UnityTest]
        public IEnumerator SpatialTargetFollowsLiveTransformPerSideAndDirectWristTargetRemainsFixed()
        {
            Transform leftTarget = CreateTarget("R62 left live spatial target");
            Transform rightTarget = CreateTarget("R62 right live spatial target");
            _controller.leftSpatialTarget = leftTarget;
            _controller.rightSpatialTarget = rightTarget;

            UpperLimbJointAngles leftInitialGoal = _controller.LeftCurrent;
            leftInitialGoal.shoulderFlexionDeg += 12f;
            leftInitialGoal.shoulderAbductionDeg += 4f;
            UpperLimbJointAngles rightInitialGoal = _controller.RightCurrent;
            rightInitialGoal.shoulderFlexionDeg += 11f;
            rightInitialGoal.shoulderAbductionDeg -= 4f;
            SetTargetPose(leftTarget, SeatedHandSide.Left, leftInitialGoal);
            SetTargetPose(rightTarget, SeatedHandSide.Right, rightInitialGoal);

            Assert.IsTrue(_controller.TryReachSpatialTarget(
                SeatedHandSide.Left, out UpperLimbIkResult leftInitialResult),
                _controller.LastAdmissionError);
            Assert.IsTrue(_controller.TryReachSpatialTarget(
                SeatedHandSide.Right, out UpperLimbIkResult rightInitialResult),
                _controller.LastAdmissionError);
            Assert.IsTrue(leftInitialResult.IsValid, leftInitialResult.status.ToString());
            Assert.IsTrue(rightInitialResult.IsValid, rightInitialResult.status.ToString());
            for (int i = 0; i < 70; i++) yield return null;

            float toleranceM = _controller.ikOptions.positionToleranceM + 0.002f;
            float orientationToleranceDeg = _controller.ikOptions.orientationToleranceDeg + 0.1f;
            float leftInitialResidualM = Vector3.Distance(_body.leftWrist.position, leftTarget.position);
            float rightInitialResidualM = Vector3.Distance(_body.rightWrist.position, rightTarget.position);
            float leftInitialOrientationResidualDeg = Quaternion.Angle(_body.leftWrist.rotation, leftTarget.rotation);
            float rightInitialOrientationResidualDeg = Quaternion.Angle(_body.rightWrist.rotation, rightTarget.rotation);
            Assert.That(leftInitialResidualM, Is.LessThan(toleranceM));
            Assert.That(rightInitialResidualM, Is.LessThan(toleranceM));
            Assert.That(leftInitialOrientationResidualDeg, Is.LessThan(orientationToleranceDeg));
            Assert.That(rightInitialOrientationResidualDeg, Is.LessThan(orientationToleranceDeg));
            Vector3 rightBeforeLeftRetarget = _body.rightWrist.position;
            Vector3 leftBeforeRetarget = _body.leftWrist.position;
            float leftUpperArmLengthBefore = Vector3.Distance(_body.leftUpperArm.position, _body.leftElbow.position);
            float leftForearmLengthBefore = Vector3.Distance(_body.leftElbow.position, _body.leftWrist.position);
            float rightUpperArmLengthBefore = Vector3.Distance(_body.rightUpperArm.position, _body.rightElbow.position);
            float rightForearmLengthBefore = Vector3.Distance(_body.rightElbow.position, _body.rightWrist.position);

            UpperLimbJointAngles leftMovedGoal = _controller.LeftCurrent;
            leftMovedGoal.shoulderFlexionDeg += 12f;
            leftMovedGoal.shoulderAbductionDeg += 4f;
            SetTargetPose(leftTarget, SeatedHandSide.Left, leftMovedGoal);
            for (int i = 0; i < 70; i++) yield return null;

            float leftFollowDisplacementM = Vector3.Distance(_body.leftWrist.position, leftBeforeRetarget);
            float leftMovedTargetResidualM = Vector3.Distance(_body.leftWrist.position, leftTarget.position);
            float leftMovedTargetOrientationResidualDeg = Quaternion.Angle(
                _body.leftWrist.rotation, leftTarget.rotation);
            float rightDriftDuringLeftFollowM = Vector3.Distance(_body.rightWrist.position, rightBeforeLeftRetarget);
            Assert.That(leftFollowDisplacementM, Is.GreaterThan(0.02f));
            Assert.That(leftMovedTargetResidualM, Is.LessThan(toleranceM));
            Assert.That(leftMovedTargetOrientationResidualDeg, Is.LessThan(orientationToleranceDeg));
            Assert.That(rightDriftDuringLeftFollowM, Is.LessThan(0.001f));

            UpperLimbJointAngles directGoal = _controller.LeftCurrent;
            directGoal.shoulderFlexionDeg += 6f;
            directGoal.shoulderAbductionDeg -= 3f;
            Pose directTarget = GetWorldPose(SeatedHandSide.Left, directGoal);
            UpperLimbTargetReferenceFrame bodyReference =
                UpperLimbTargetReferenceFrame.FromTransform(_controller.bodySpace);
            Assert.IsTrue(_controller.TrySetWristTarget(
                SeatedHandSide.Left,
                bodyReference.ToReferencePosition(directTarget.position),
                bodyReference.ToReferenceRotation(directTarget.rotation),
                out UpperLimbIkResult directResult), _controller.LastAdmissionError);
            Assert.IsTrue(directResult.IsValid, directResult.status.ToString());
            for (int i = 0; i < 70; i++) yield return null;

            float directTargetResidualM = Vector3.Distance(_body.leftWrist.position, directTarget.position);
            float directTargetOrientationResidualDeg = Quaternion.Angle(
                _body.leftWrist.rotation, directTarget.rotation);
            Assert.That(directTargetResidualM, Is.LessThan(toleranceM));
            Assert.That(directTargetOrientationResidualDeg, Is.LessThan(orientationToleranceDeg));
            UpperLimbJointAngles decoyGoal = _controller.LeftCurrent;
            decoyGoal.shoulderFlexionDeg += 10f;
            decoyGoal.shoulderAbductionDeg += 4f;
            SetTargetPose(leftTarget, SeatedHandSide.Left, decoyGoal);
            for (int i = 0; i < 45; i++) yield return null;

            float directSnapshotResidualM = Vector3.Distance(_body.leftWrist.position, directTarget.position);
            float directSnapshotOrientationResidualDeg = Quaternion.Angle(
                _body.leftWrist.rotation, directTarget.rotation);
            float decoyMarkerSeparationM = Vector3.Distance(_body.leftWrist.position, leftTarget.position);
            Assert.That(directSnapshotResidualM, Is.LessThan(toleranceM));
            Assert.That(directSnapshotOrientationResidualDeg, Is.LessThan(orientationToleranceDeg));
            Assert.That(decoyMarkerSeparationM, Is.GreaterThan(0.02f));

            float leftUpperArmLengthDriftM = Mathf.Abs(
                Vector3.Distance(_body.leftUpperArm.position, _body.leftElbow.position) - leftUpperArmLengthBefore);
            float leftForearmLengthDriftM = Mathf.Abs(
                Vector3.Distance(_body.leftElbow.position, _body.leftWrist.position) - leftForearmLengthBefore);
            float rightUpperArmLengthDriftM = Mathf.Abs(
                Vector3.Distance(_body.rightUpperArm.position, _body.rightElbow.position) - rightUpperArmLengthBefore);
            float rightForearmLengthDriftM = Mathf.Abs(
                Vector3.Distance(_body.rightElbow.position, _body.rightWrist.position) - rightForearmLengthBefore);
            Assert.That(leftUpperArmLengthDriftM, Is.LessThan(0.001f));
            Assert.That(leftForearmLengthDriftM, Is.LessThan(0.001f));
            Assert.That(rightUpperArmLengthDriftM, Is.LessThan(0.001f));
            Assert.That(rightForearmLengthDriftM, Is.LessThan(0.001f));

            WriteEvidence(new R62SpatialTargetEvidence
            {
                baselineCommit = BaselineCommit,
                unityVersion = Application.unityVersion,
                simulatedSoftwareOnly = true,
                bodyPrefabPath = BodyPrefabPath,
                handsPrefabPath = HandsPrefabPath,
                leftInitialIkStatus = leftInitialResult.status.ToString(),
                rightInitialIkStatus = rightInitialResult.status.ToString(),
                directIkStatus = directResult.status.ToString(),
                positionToleranceM = _controller.ikOptions.positionToleranceM,
                orientationToleranceDeg = _controller.ikOptions.orientationToleranceDeg,
                leftInitialResidualM = leftInitialResidualM,
                rightInitialResidualM = rightInitialResidualM,
                leftInitialOrientationResidualDeg = leftInitialOrientationResidualDeg,
                rightInitialOrientationResidualDeg = rightInitialOrientationResidualDeg,
                leftFollowDisplacementM = leftFollowDisplacementM,
                leftMovedTargetResidualM = leftMovedTargetResidualM,
                leftMovedTargetOrientationResidualDeg = leftMovedTargetOrientationResidualDeg,
                rightDriftDuringLeftFollowM = rightDriftDuringLeftFollowM,
                directTargetResidualM = directTargetResidualM,
                directTargetOrientationResidualDeg = directTargetOrientationResidualDeg,
                directSnapshotResidualM = directSnapshotResidualM,
                directSnapshotOrientationResidualDeg = directSnapshotOrientationResidualDeg,
                decoyMarkerSeparationM = decoyMarkerSeparationM,
                leftUpperArmLengthDriftM = leftUpperArmLengthDriftM,
                leftForearmLengthDriftM = leftForearmLengthDriftM,
                rightUpperArmLengthDriftM = rightUpperArmLengthDriftM,
                rightForearmLengthDriftM = rightForearmLengthDriftM
            });
        }

        [UnityTest]
        public IEnumerator LostSpatialTargetCancelsFollowAndHoldsTheCurrentWristPose()
        {
            Transform leftTarget = CreateTarget("R62 target to remove");
            _controller.leftSpatialTarget = leftTarget;
            UpperLimbJointAngles goal = _controller.LeftCurrent;
            goal.shoulderFlexionDeg += 12f;
            goal.shoulderAbductionDeg += 5f;
            SetTargetPose(leftTarget, SeatedHandSide.Left, goal);
            Assert.IsTrue(_controller.TryReachSpatialTarget(
                SeatedHandSide.Left, out UpperLimbIkResult result), _controller.LastAdmissionError);
            Assert.IsTrue(result.IsValid, result.status.ToString());
            for (int i = 0; i < 70; i++) yield return null;

            var controlEvents = new List<UpperLimbControlEvent>();
            _controller.ControlEventProduced += controlEvents.Add;
            Vector3 wristBeforeLoss = _body.leftWrist.position;
            Object.Destroy(leftTarget.gameObject);
            _controller.leftSpatialTarget = null;
            for (int i = 0; i < 30; i++) yield return null;

            float wristHoldDriftM = Vector3.Distance(_body.leftWrist.position, wristBeforeLoss);
            Assert.That(wristHoldDriftM, Is.LessThan(0.001f));
            Assert.IsTrue(_controller.TryGetMotionFrame(
                SeatedHandSide.Left, out UpperLimbMotionFrame frame));
            Assert.IsFalse(frame.hasEndEffectorTarget,
                "Removing a followed target should cancel IK instead of chasing its stale last pose.");
            Assert.IsTrue(controlEvents.Exists(e => e.eventKind == UpperLimbControlEventKind.InputRejected &&
                e.side == SeatedHandSide.Left && e.reason.Contains("spatial target was lost")),
                "Target loss should be traceable as a rejected tracking update.");

            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R62"));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "spatial-target-loss-runtime.json"),
                JsonUtility.ToJson(new R62SpatialTargetLossEvidence
                {
                    baselineCommit = BaselineCommit,
                    unityVersion = Application.unityVersion,
                    simulatedSoftwareOnly = true,
                    lostTargetRejected = true,
                    hasEndEffectorTargetAfterLoss = frame.hasEndEffectorTarget,
                    wristHoldDriftM = wristHoldDriftM
                }, true));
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
        }

        Transform CreateTarget(string name)
        {
            var target = new GameObject(name).transform;
            target.SetParent(_root.transform, false);
            return target;
        }

        void SetTargetPose(Transform target, SeatedHandSide side, UpperLimbJointAngles angles)
        {
            Pose pose = GetWorldPose(side, angles);
            target.SetPositionAndRotation(pose.position, pose.rotation);
        }

        Pose GetWorldPose(SeatedHandSide side, UpperLimbJointAngles angles)
        {
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry));
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                geometry, angles, _controller.romProfile, out UpperLimbKinematicPose pose, out _));
            Transform space = _body.bodySpace ? _body.bodySpace : _body.transform;
            return new Pose(
                UpperLimbCoordinateFrames.BodyToWorldPosition(space, pose.wristPositionBodyM),
                UpperLimbCoordinateFrames.BodyToWorldRotation(space, pose.wristRotationBody));
        }

        static void WriteEvidence(R62SpatialTargetEvidence evidence)
        {
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R62"));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "spatial-target-follow-runtime.json"),
                JsonUtility.ToJson(evidence, true));
        }
    }

    [Serializable]
    public sealed class R62SpatialTargetEvidence
    {
        public string baselineCommit;
        public string unityVersion;
        public bool simulatedSoftwareOnly;
        public string bodyPrefabPath;
        public string handsPrefabPath;
        public string leftInitialIkStatus;
        public string rightInitialIkStatus;
        public string directIkStatus;
        public float positionToleranceM;
        public float orientationToleranceDeg;
        public float leftInitialResidualM;
        public float rightInitialResidualM;
        public float leftInitialOrientationResidualDeg;
        public float rightInitialOrientationResidualDeg;
        public float leftFollowDisplacementM;
        public float leftMovedTargetResidualM;
        public float leftMovedTargetOrientationResidualDeg;
        public float rightDriftDuringLeftFollowM;
        public float directTargetResidualM;
        public float directTargetOrientationResidualDeg;
        public float directSnapshotResidualM;
        public float directSnapshotOrientationResidualDeg;
        public float decoyMarkerSeparationM;
        public float leftUpperArmLengthDriftM;
        public float leftForearmLengthDriftM;
        public float rightUpperArmLengthDriftM;
        public float rightForearmLengthDriftM;
    }

    [Serializable]
    public sealed class R62SpatialTargetLossEvidence
    {
        public string baselineCommit;
        public string unityVersion;
        public bool simulatedSoftwareOnly;
        public bool lostTargetRejected;
        public bool hasEndEffectorTargetAfterLoss;
        public float wristHoldDriftM;
    }
}
#endif
