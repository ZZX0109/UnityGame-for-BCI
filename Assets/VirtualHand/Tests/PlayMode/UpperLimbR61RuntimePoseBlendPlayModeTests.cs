#if UNITY_EDITOR
using System;
using System.Collections;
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
    public sealed class UpperLimbR61RuntimePoseBlendPlayModeTests
    {
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string BaselineCommit = "d1fe01d18cf5072c8e3dfc0247d360e70f7d6c5e";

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
            Assert.IsNotNull(bodyPrefab, "The saved clean Game03 full-body prefab is missing.");
            Assert.IsNotNull(handsPrefab, "The saved Elena first-person hands prefab is missing.");
            _root = new GameObject("R61 automatic pose transition test");
            GameObject bodyInstance = Object.Instantiate(bodyPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            _body = bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(_body);
            Assert.IsNotNull(_body.leftUpperArm);
            Assert.IsNotNull(_body.leftElbow);
            Assert.IsNotNull(_body.leftWrist);
            Assert.IsNotNull(_body.rightUpperArm);
            Assert.IsNotNull(_body.rightElbow);
            Assert.IsNotNull(_body.rightWrist);

            Assert.IsTrue(_body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));
            _body.blendPoseTransitions = true;
            _body.poseTransitionDurationSeconds = 0.25f;
            Assert.IsTrue(_body.autoUpdatePoseTransitions,
                "Runtime pose transition stepping should be enabled by default.");
            yield return null;
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            ControllerHandPair handPair = handsInstance.GetComponent<ControllerHandPair>();
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            Assert.IsNotNull(handPair);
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

        [UnityTest]
        public IEnumerator SeatedStandingTransitionsAdvanceAutomaticallyWithoutSnappingOrStretching()
        {
            Assert.IsFalse(_body.BlendTowardCurrent(float.NaN),
                "A non-finite delta must not move the skeletal rig.");
            Assert.IsFalse(_body.BlendTowardCurrent(float.PositiveInfinity),
                "An infinite delta must not move the skeletal rig.");

            UpperLimbJointAngles leftRequested = _controller.LeftCurrent;
            leftRequested.shoulderFlexionDeg += 12f;
            leftRequested.shoulderAbductionDeg += 5f;
            UpperLimbJointAngles rightRequested = _controller.RightCurrent;
            rightRequested.shoulderFlexionDeg += 10f;
            rightRequested.shoulderAbductionDeg -= 5f;
            Assert.IsTrue(_controller.TrySetJointAngles(
                SeatedHandSide.Left, leftRequested, out _, out _), _controller.LastAdmissionError);
            Assert.IsTrue(_controller.TrySetJointAngles(
                SeatedHandSide.Right, rightRequested, out _, out _), _controller.LastAdmissionError);
            for (int i = 0; i < 30; i++) yield return null;

            float leftUpperLength = Vector3.Distance(_body.leftUpperArm.position, _body.leftElbow.position);
            float leftForearmLength = Vector3.Distance(_body.leftElbow.position, _body.leftWrist.position);
            float rightUpperLength = Vector3.Distance(_body.rightUpperArm.position, _body.rightElbow.position);
            float rightForearmLength = Vector3.Distance(_body.rightElbow.position, _body.rightWrist.position);

            Vector3 leftSeated = _body.leftWrist.position;
            Vector3 rightSeated = _body.rightWrist.position;
            _body.Seated = false;
            Assert.AreEqual(FullBodyPoseController.PoseStanding, _body.CurrentPoseName);
            Vector3 leftStandingTarget = WorldWristTargetForAngles(SeatedHandSide.Left, _controller.LeftCurrent);
            Vector3 rightStandingTarget = WorldWristTargetForAngles(SeatedHandSide.Right, _controller.RightCurrent);
            float leftStandingGap = Vector3.Distance(leftSeated, leftStandingTarget);
            float rightStandingGap = Vector3.Distance(rightSeated, rightStandingTarget);
            Assert.That(leftStandingGap, Is.GreaterThan(0.02f));
            Assert.That(rightStandingGap, Is.GreaterThan(0.02f));
            Assert.That(Vector3.Distance(_body.leftWrist.position, leftSeated), Is.LessThan(0.00001f),
                "Applying a blended pose must not snap the left wrist before LateUpdate.");
            Assert.That(Vector3.Distance(_body.rightWrist.position, rightSeated), Is.LessThan(0.00001f),
                "Applying a blended pose must not snap the right wrist before LateUpdate.");

            yield return null;
            Vector3 leftBeforeRepeatedPose = _body.leftWrist.position;
            Vector3 rightBeforeRepeatedPose = _body.rightWrist.position;
            Assert.IsTrue(_body.ApplyPose(FullBodyPoseController.PoseStanding));
            Assert.That(Vector3.Distance(_body.leftWrist.position, leftBeforeRepeatedPose), Is.LessThan(0.00001f),
                "Reapplying a pose during its transition must preserve the current left arm state.");
            Assert.That(Vector3.Distance(_body.rightWrist.position, rightBeforeRepeatedPose), Is.LessThan(0.00001f),
                "Reapplying a pose during its transition must preserve the current right arm state.");
            yield return null;
            yield return null;
            float leftFirstStepM = Vector3.Distance(_body.leftWrist.position, leftSeated);
            float rightFirstStepM = Vector3.Distance(_body.rightWrist.position, rightSeated);
            Assert.That(leftFirstStepM, Is.GreaterThan(0f));
            Assert.That(rightFirstStepM, Is.GreaterThan(0f));
            Assert.That(leftFirstStepM, Is.LessThan(leftStandingGap * 0.5f));
            Assert.That(rightFirstStepM, Is.LessThan(rightStandingGap * 0.5f));

            for (int i = 0; i < 60; i++) yield return null;
            float leftStandingResidual = Vector3.Distance(_body.leftWrist.position, leftStandingTarget);
            float rightStandingResidual = Vector3.Distance(_body.rightWrist.position, rightStandingTarget);
            Assert.That(leftStandingResidual, Is.LessThan(0.001f));
            Assert.That(rightStandingResidual, Is.LessThan(0.001f));
            Assert.IsTrue(_body.TryGetUpperLimbJointAngles(SeatedHandSide.Left, out UpperLimbJointAngles activeLeft));
            Assert.IsTrue(_body.TryGetUpperLimbJointAngles(SeatedHandSide.Right, out UpperLimbJointAngles activeRight));
            Assert.That(activeLeft.shoulderFlexionDeg, Is.EqualTo(_controller.LeftCurrent.shoulderFlexionDeg).Within(0.001f));
            Assert.That(activeRight.shoulderFlexionDeg, Is.EqualTo(_controller.RightCurrent.shoulderFlexionDeg).Within(0.001f));

            Vector3 leftStanding = _body.leftWrist.position;
            Vector3 rightStanding = _body.rightWrist.position;
            _body.Seated = true;
            Assert.AreEqual(FullBodyPoseController.PoseNaturalSeated, _body.CurrentPoseName);
            Vector3 leftSeatedTarget = WorldWristTargetForAngles(SeatedHandSide.Left, _controller.LeftCurrent);
            Vector3 rightSeatedTarget = WorldWristTargetForAngles(SeatedHandSide.Right, _controller.RightCurrent);
            float leftSeatedGap = Vector3.Distance(leftStanding, leftSeatedTarget);
            float rightSeatedGap = Vector3.Distance(rightStanding, rightSeatedTarget);
            Assert.That(leftSeatedGap, Is.GreaterThan(0.02f));
            Assert.That(rightSeatedGap, Is.GreaterThan(0.02f));
            Assert.That(Vector3.Distance(_body.leftWrist.position, leftStanding), Is.LessThan(0.00001f));
            Assert.That(Vector3.Distance(_body.rightWrist.position, rightStanding), Is.LessThan(0.00001f));

            yield return null;
            yield return null;
            float leftReturnFirstStepM = Vector3.Distance(_body.leftWrist.position, leftStanding);
            float rightReturnFirstStepM = Vector3.Distance(_body.rightWrist.position, rightStanding);
            Assert.That(leftReturnFirstStepM, Is.GreaterThan(0f));
            Assert.That(rightReturnFirstStepM, Is.GreaterThan(0f));
            Assert.That(leftReturnFirstStepM, Is.LessThan(leftSeatedGap * 0.5f));
            Assert.That(rightReturnFirstStepM, Is.LessThan(rightSeatedGap * 0.5f));

            for (int i = 0; i < 60; i++) yield return null;
            float leftSeatedResidual = Vector3.Distance(_body.leftWrist.position, leftSeatedTarget);
            float rightSeatedResidual = Vector3.Distance(_body.rightWrist.position, rightSeatedTarget);
            Assert.That(leftSeatedResidual, Is.LessThan(0.001f));
            Assert.That(rightSeatedResidual, Is.LessThan(0.001f));

            float leftUpperDrift = Mathf.Abs(Vector3.Distance(_body.leftUpperArm.position, _body.leftElbow.position) - leftUpperLength);
            float leftForearmDrift = Mathf.Abs(Vector3.Distance(_body.leftElbow.position, _body.leftWrist.position) - leftForearmLength);
            float rightUpperDrift = Mathf.Abs(Vector3.Distance(_body.rightUpperArm.position, _body.rightElbow.position) - rightUpperLength);
            float rightForearmDrift = Mathf.Abs(Vector3.Distance(_body.rightElbow.position, _body.rightWrist.position) - rightForearmLength);
            Assert.That(leftUpperDrift, Is.LessThan(0.001f));
            Assert.That(leftForearmDrift, Is.LessThan(0.001f));
            Assert.That(rightUpperDrift, Is.LessThan(0.001f));
            Assert.That(rightForearmDrift, Is.LessThan(0.001f));

            string evidenceDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R61"));
            Directory.CreateDirectory(evidenceDirectory);
            var evidence = new R61PoseTransitionRuntimeEvidence
            {
                baselineCommit = BaselineCommit,
                unityVersion = Application.unityVersion,
                simulatedSoftwareOnly = true,
                automaticRuntimeStepping = _body.autoUpdatePoseTransitions,
                leftStandingFirstStepM = leftFirstStepM,
                rightStandingFirstStepM = rightFirstStepM,
                leftStandingTargetResidualM = leftStandingResidual,
                rightStandingTargetResidualM = rightStandingResidual,
                leftSeatedReturnFirstStepM = leftReturnFirstStepM,
                rightSeatedReturnFirstStepM = rightReturnFirstStepM,
                leftSeatedTargetResidualM = leftSeatedResidual,
                rightSeatedTargetResidualM = rightSeatedResidual,
                leftUpperLengthDriftM = leftUpperDrift,
                leftForearmLengthDriftM = leftForearmDrift,
                rightUpperLengthDriftM = rightUpperDrift,
                rightForearmLengthDriftM = rightForearmDrift
            };
            File.WriteAllText(Path.Combine(evidenceDirectory, "seated-standing-transition-runtime.json"),
                JsonUtility.ToJson(evidence, true));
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

        Vector3 WorldWristTargetForAngles(SeatedHandSide side, UpperLimbJointAngles angles)
        {
            Transform space = _body.bodySpace ? _body.bodySpace : _body.transform;
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry));
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                geometry, angles, _controller.romProfile, out UpperLimbKinematicPose pose, out _));
            return UpperLimbCoordinateFrames.BodyToWorldPosition(space, pose.wristPositionBodyM);
        }
    }

    [Serializable]
    public sealed class R61PoseTransitionRuntimeEvidence
    {
        public string baselineCommit;
        public string unityVersion;
        public bool simulatedSoftwareOnly;
        public bool automaticRuntimeStepping;
        public float leftStandingFirstStepM;
        public float rightStandingFirstStepM;
        public float leftStandingTargetResidualM;
        public float rightStandingTargetResidualM;
        public float leftSeatedReturnFirstStepM;
        public float rightSeatedReturnFirstStepM;
        public float leftSeatedTargetResidualM;
        public float rightSeatedTargetResidualM;
        public float leftUpperLengthDriftM;
        public float leftForearmLengthDriftM;
        public float rightUpperLengthDriftM;
        public float rightForearmLengthDriftM;
    }
}
#endif
