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
    public sealed class UpperLimbR63TargetValidityRecoveryPlayModeTests
    {
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string BaselineCommit = "b1f4e0f9a0764b2c3a9b80f3c772f5d8331c7e37";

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

            _root = new GameObject("R63 spatial target tracking validity test");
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
        public IEnumerator DisabledTargetFreezesAndExplicitReacquisitionRecoversContinuously()
        {
            Transform target = new GameObject("R63 tracked left wrist target").transform;
            target.SetParent(_root.transform, false);
            _controller.leftSpatialTarget = target;

            UpperLimbJointAngles initialGoal = _controller.LeftCurrent;
            initialGoal.shoulderFlexionDeg += 12f;
            initialGoal.shoulderAbductionDeg += 4f;
            SetTargetPose(target, SeatedHandSide.Left, initialGoal);
            Assert.IsTrue(_controller.TryReachSpatialTarget(
                SeatedHandSide.Left, out UpperLimbIkResult initialResult), _controller.LastAdmissionError);
            Assert.IsTrue(initialResult.IsValid, initialResult.status.ToString());
            for (int i = 0; i < 70; i++) yield return null;

            float positionToleranceM = _controller.ikOptions.positionToleranceM;
            float orientationToleranceDeg = _controller.ikOptions.orientationToleranceDeg;
            Assert.That(Vector3.Distance(_body.leftWrist.position, target.position),
                Is.LessThan(positionToleranceM));

            var events = new List<UpperLimbControlEvent>();
            _controller.ControlEventProduced += events.Add;
            Vector3 rightWristBeforeLoss = _body.rightWrist.position;
            target.gameObject.SetActive(false);
            for (int i = 0; i < 30; i++) yield return null;

            Vector3 leftWristHeld = _body.leftWrist.position;
            float rightWristDriftDuringLossM = Vector3.Distance(
                _body.rightWrist.position, rightWristBeforeLoss);
            Assert.IsTrue(_controller.TryGetMotionFrame(
                SeatedHandSide.Left, out UpperLimbMotionFrame lostFrame));
            Assert.IsFalse(lostFrame.hasEndEffectorTarget);
            Assert.IsFalse(lostFrame.hasSpatialTarget);
            Assert.AreEqual(-1f, lostFrame.spatialTargetDistanceM);
            Assert.IsTrue(events.Exists(e => e.eventKind == UpperLimbControlEventKind.InputRejected &&
                e.side == SeatedHandSide.Left && e.reason.Contains("target was lost, disabled")));
            Assert.That(rightWristDriftDuringLossM, Is.LessThan(0.001f));

            UpperLimbJointAngles recoveryGoal = _controller.LeftCurrent;
            recoveryGoal.shoulderFlexionDeg += 18f;
            recoveryGoal.shoulderAbductionDeg -= 3f;
            SetTargetPose(target, SeatedHandSide.Left, recoveryGoal);
            Assert.IsFalse(_controller.TryReachSpatialTarget(
                SeatedHandSide.Left, out _),
                "A disabled target must not reactivate the stale IK command.");
            for (int i = 0; i < 30; i++) yield return null;
            float disabledHoldDriftM = Vector3.Distance(_body.leftWrist.position, leftWristHeld);
            Assert.That(disabledHoldDriftM, Is.LessThan(0.001f));

            target.gameObject.SetActive(true);
            Vector3 wristBeforeRecovery = _body.leftWrist.position;
            Vector3 newTargetPosition = target.position;
            Quaternion newTargetRotation = target.rotation;
            float recoveryGapM = Vector3.Distance(wristBeforeRecovery, newTargetPosition);
            Assert.That(recoveryGapM, Is.GreaterThan(0.02f));
            Assert.IsTrue(_controller.TryReachSpatialTarget(
                SeatedHandSide.Left, out UpperLimbIkResult recoveryResult), _controller.LastAdmissionError);
            Assert.IsTrue(recoveryResult.IsValid, recoveryResult.status.ToString());
            Assert.That(Vector3.Distance(_body.leftWrist.position, wristBeforeRecovery), Is.LessThan(0.00001f),
                "Reacquiring a valid target should not write a pose synchronously.");

            int recoveryFrames = 0;
            float recoveryGameTimeS = 0f;
            float firstRecoveryStepM = 0f;
            float positionResidualM = float.PositiveInfinity;
            float orientationResidualDeg = float.PositiveInfinity;
            while (recoveryFrames < 120)
            {
                Vector3 wristBeforeFrame = _body.leftWrist.position;
                yield return null;
                recoveryFrames++;
                recoveryGameTimeS += Time.deltaTime;
                if (recoveryFrames == 1)
                    firstRecoveryStepM = Vector3.Distance(_body.leftWrist.position, wristBeforeFrame);
                positionResidualM = Vector3.Distance(_body.leftWrist.position, newTargetPosition);
                orientationResidualDeg = Quaternion.Angle(_body.leftWrist.rotation, newTargetRotation);
                if (positionResidualM <= positionToleranceM &&
                    orientationResidualDeg <= orientationToleranceDeg)
                    break;
            }

            Assert.That(firstRecoveryStepM, Is.GreaterThan(0f));
            Assert.That(firstRecoveryStepM, Is.LessThan(recoveryGapM * 0.5f),
                "The first recovery step should remain a partial motion step, not snap to the target.");
            Assert.That(positionResidualM, Is.LessThanOrEqualTo(positionToleranceM));
            Assert.That(orientationResidualDeg, Is.LessThanOrEqualTo(orientationToleranceDeg));
            Assert.That(rightWristDriftDuringLossM, Is.LessThan(0.001f));

            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R63"));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "target-validity-recovery-runtime.json"),
                JsonUtility.ToJson(new R63TargetRecoveryEvidence
                {
                    baselineCommit = BaselineCommit,
                    unityVersion = Application.unityVersion,
                    simulatedSoftwareOnly = true,
                    bodyPrefabPath = BodyPrefabPath,
                    handsPrefabPath = HandsPrefabPath,
                    initialIkStatus = initialResult.status.ToString(),
                    recoveryIkStatus = recoveryResult.status.ToString(),
                    positionToleranceM = positionToleranceM,
                    orientationToleranceDeg = orientationToleranceDeg,
                    disabledTargetRejected = true,
                    endEffectorTargetAfterLoss = lostFrame.hasEndEffectorTarget,
                    spatialTargetAfterLoss = lostFrame.hasSpatialTarget,
                    disabledHoldDriftM = disabledHoldDriftM,
                    rightWristDriftDuringLossM = rightWristDriftDuringLossM,
                    recoveryGapM = recoveryGapM,
                    firstRecoveryStepM = firstRecoveryStepM,
                    recoveryFrames = recoveryFrames,
                    recoveryGameTimeS = recoveryGameTimeS,
                    recoveredPositionResidualM = positionResidualM,
                    recoveredOrientationResidualDeg = orientationResidualDeg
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

        void SetTargetPose(Transform target, SeatedHandSide side, UpperLimbJointAngles angles)
        {
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry));
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                geometry, angles, _controller.romProfile, out UpperLimbKinematicPose pose, out _));
            Transform space = _body.bodySpace ? _body.bodySpace : _body.transform;
            target.SetPositionAndRotation(
                UpperLimbCoordinateFrames.BodyToWorldPosition(space, pose.wristPositionBodyM),
                UpperLimbCoordinateFrames.BodyToWorldRotation(space, pose.wristRotationBody));
        }
    }

    [Serializable]
    public sealed class R63TargetRecoveryEvidence
    {
        public string baselineCommit;
        public string unityVersion;
        public bool simulatedSoftwareOnly;
        public string bodyPrefabPath;
        public string handsPrefabPath;
        public string initialIkStatus;
        public string recoveryIkStatus;
        public float positionToleranceM;
        public float orientationToleranceDeg;
        public bool disabledTargetRejected;
        public bool endEffectorTargetAfterLoss;
        public bool spatialTargetAfterLoss;
        public float disabledHoldDriftM;
        public float rightWristDriftDuringLossM;
        public float recoveryGapM;
        public float firstRecoveryStepM;
        public int recoveryFrames;
        public float recoveryGameTimeS;
        public float recoveredPositionResidualM;
        public float recoveredOrientationResidualDeg;
    }
}
#endif
