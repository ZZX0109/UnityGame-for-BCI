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
    public sealed class UpperLimbR60PostureStartupTests
    {
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string BaselineCommit = "bdf5d85cb548c2a9437ca7f776a3eeffbc621010";

        GameObject _root;
        float _previousCaptureDelta;
        bool _captureDeltaChanged;

        [UnityTest]
        public IEnumerator StandingStartupAndSeatSwitchPreserveBilateralLiveInput()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 30f;
            _captureDeltaChanged = true;

            GameObject bodyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BodyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(bodyPrefab, "The saved clean Game03 full-body prefab is missing.");
            Assert.IsNotNull(handsPrefab, "The saved Elena first-person hands prefab is missing.");

            _root = new GameObject("R60 standing startup integration test");
            GameObject bodyInstance = Object.Instantiate(bodyPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            FullBodyPoseController body = bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            ControllerHandPair handPair = handsInstance.GetComponent<ControllerHandPair>();
            Assert.IsNotNull(body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            Assert.IsNotNull(handPair);

            body.Seated = false;
            Assert.AreEqual(FullBodyPoseController.PoseStanding, body.CurrentPoseName);
            Vector3 standingLeftWrist = body.leftWrist.position;
            Vector3 standingRightWrist = body.rightWrist.position;

            var sentinel = handsInstance.AddComponent<R59InactiveHandPoseProvider>();
            router.providers = new IHandPoseProvider[] { sentinel };
            BilateralUpperLimbController controller = _root.AddComponent<BilateralUpperLimbController>();
            controller.bodyController = body;
            controller.handHost = host;
            controller.bodySpace = body.bodySpace ? body.bodySpace : body.transform;
            controller.trackingOrigin = handsInstance.transform;
            controller.applyNaturalSeatedPoseOnStart = true;
            controller.preventProxyPenetration = false;
            controller.maximumJointSpeedDegPerSecond = 1000f;
            controller.maximumJointAccelerationDegPerSecondSquared = 10000f;

            yield return null;
            yield return null;

            Assert.IsTrue(controller.IsReady, controller.LastAdmissionError);
            Assert.IsFalse(body.Seated, "Standing state must survive the bilateral controller startup.");
            Assert.AreEqual(FullBodyPoseController.PoseStanding, body.CurrentPoseName,
                "Startup must choose the idle pose for the current body mode.");
            Assert.That(Vector3.Distance(body.leftWrist.position, standingLeftWrist), Is.LessThan(0.001f),
                "The standing left wrist should not be reset to the seated pose at startup.");
            Assert.That(Vector3.Distance(body.rightWrist.position, standingRightWrist), Is.LessThan(0.001f),
                "The standing right wrist should not be reset to the seated pose at startup.");

            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            Vector3 leftBeforeInput = body.leftWrist.position;
            Vector3 rightBeforeInput = body.rightWrist.position;
            UpperLimbJointAngles leftTarget = controller.LeftCurrent;
            leftTarget.shoulderFlexionDeg += 16f;
            leftTarget.shoulderAbductionDeg += 6f;
            Assert.IsTrue(controller.TrySetJointAngles(
                SeatedHandSide.Left, leftTarget, out _, out _), controller.LastAdmissionError);
            for (int i = 0; i < 30; i++) yield return null;
            float leftMoveM = Vector3.Distance(body.leftWrist.position, leftBeforeInput);
            float oppositeDriftM = Vector3.Distance(body.rightWrist.position, rightBeforeInput);
            Assert.That(leftMoveM, Is.GreaterThan(0.01f));
            Assert.That(oppositeDriftM, Is.LessThan(0.001f));

            body.Seated = true;
            yield return null;
            yield return null;
            Assert.AreEqual(FullBodyPoseController.PoseNaturalSeated, body.CurrentPoseName);
            Assert.IsTrue(body.TryGetUpperLimbJointAngles(SeatedHandSide.Left, out UpperLimbJointAngles activeLeft));
            Assert.IsTrue(body.TryGetUpperLimbJointAngles(SeatedHandSide.Right, out UpperLimbJointAngles activeRight));
            Assert.That(activeLeft.shoulderFlexionDeg,
                Is.EqualTo(controller.LeftCurrent.shoulderFlexionDeg).Within(0.001f));
            Assert.That(activeRight.shoulderFlexionDeg,
                Is.EqualTo(controller.RightCurrent.shoulderFlexionDeg).Within(0.001f));
            Assert.That(Mathf.Abs(Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position) -
                                   leftGeometry.upperArmLengthM), Is.LessThan(0.001f));
            Assert.That(Mathf.Abs(Vector3.Distance(body.leftElbow.position, body.leftWrist.position) -
                                   leftGeometry.forearmLengthM), Is.LessThan(0.001f));

            body.Seated = false;
            yield return null;
            yield return null;
            Assert.AreEqual(FullBodyPoseController.PoseStanding, body.CurrentPoseName);
            Assert.IsTrue(body.TryGetUpperLimbJointAngles(SeatedHandSide.Left, out activeLeft));
            Assert.IsTrue(body.TryGetUpperLimbJointAngles(SeatedHandSide.Right, out activeRight));
            Assert.That(activeLeft.shoulderFlexionDeg,
                Is.EqualTo(controller.LeftCurrent.shoulderFlexionDeg).Within(0.001f));
            Assert.That(activeRight.shoulderFlexionDeg,
                Is.EqualTo(controller.RightCurrent.shoulderFlexionDeg).Within(0.001f));
            Assert.IsTrue(leftGeometry.IsValid && rightGeometry.IsValid);

            string evidenceDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R60"));
            Directory.CreateDirectory(evidenceDirectory);
            var evidence = new R60StandingStartupEvidence
            {
                baselineCommit = BaselineCommit,
                unityVersion = Application.unityVersion,
                simulatedSoftwareOnly = true,
                startupPose = FullBodyPoseController.PoseStanding,
                leftInputMoveM = leftMoveM,
                rightOppositeDriftM = oppositeDriftM,
                seatedAndStandingModesRestored = body.Seated == false && body.CurrentPoseName == FullBodyPoseController.PoseStanding,
                leftUpperLengthErrorM = Mathf.Abs(Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position) - leftGeometry.upperArmLengthM),
                leftForearmLengthErrorM = Mathf.Abs(Vector3.Distance(body.leftElbow.position, body.leftWrist.position) - leftGeometry.forearmLengthM)
            };
            File.WriteAllText(Path.Combine(evidenceDirectory, "standing-startup-runtime.json"),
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
        }
    }

    [Serializable]
    public sealed class R60StandingStartupEvidence
    {
        public string baselineCommit;
        public string unityVersion;
        public bool simulatedSoftwareOnly;
        public string startupPose;
        public float leftInputMoveM;
        public float rightOppositeDriftM;
        public bool seatedAndStandingModesRestored;
        public float leftUpperLengthErrorM;
        public float leftForearmLengthErrorM;
    }
}
#endif
