#if UNITY_EDITOR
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
    public sealed class UpperLimbOpenXrHandRuntimePlayModeTests
    {
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";

        [System.Serializable]
        sealed class RuntimeEvidence
        {
            public string inputKind;
            public string inputSource;
            public bool actualHardwareUsed;
            public FrameEvidence[] frames;
        }

        [System.Serializable]
        sealed class FrameEvidence
        {
            public int frame;
            public double timestamp;
            public string sourceId;
            public int provenance;
            public float leftWristResidualM;
            public float rightWristDriftM;
            public float upperArmLengthDriftM;
            public float forearmLengthDriftM;
        }

        GameObject _root;
        float _previousCaptureDelta;
        bool _captureDeltaChanged;

        [UnityTest]
        public IEnumerator OpenXrWristAndJointsDriveTheSavedRigThroughTheExistingRuntime()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            _captureDeltaChanged = true;

            GameObject bodyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BodyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(bodyPrefab, "The saved Game03 full-body prefab is missing.");
            Assert.IsNotNull(handsPrefab, "The saved Elena first-person hands prefab is missing.");

            _root = new GameObject("OpenXR upper-limb adapter integration test");
            GameObject bodyInstance = Object.Instantiate(bodyPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            FullBodyPoseController body = bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            XRHandsPoseProvider provider = handsInstance.GetComponent<XRHandsPoseProvider>();
            Assert.IsNotNull(body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            Assert.IsNotNull(provider,
                "The exported first-person hands prefab must carry the optical provider.");

            provider.trackingOrigin = handsInstance.transform;
            provider.maximumFrameAgeSeconds = 0.5f;
            var controller = _root.AddComponent<BilateralUpperLimbController>();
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
            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry geometry));
            for (int i = 0; i < 20; i++) yield return null;

            UpperLimbJointAngles requested = controller.LeftCurrent;
            requested.shoulderFlexionDeg += 8f;
            requested.elbowFlexionDeg += 7f;
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                geometry, requested, controller.romProfile,
                out UpperLimbKinematicPose targetPose, out _));
            Transform bodySpace = controller.bodySpace;
            Vector3 targetWorldPosition = bodySpace.position + bodySpace.rotation * targetPose.wristPositionBodyM;
            Quaternion targetWorldRotation = bodySpace.rotation * targetPose.wristRotationBody;
            Transform origin = provider.trackingOrigin;
            Pose trackingWrist = new Pose(
                origin.InverseTransformPoint(targetWorldPosition),
                Quaternion.Inverse(origin.rotation) * targetWorldRotation);

            Vector3 rightWristBefore = body.rightWrist.position;
            HandTrackingFrame frame = BuildOpenXrFrame(
                SeatedHandSide.Left, trackingWrist, Time.realtimeSinceStartupAsDouble + 0.001d,
                origin.name);
            Assert.IsTrue(provider.TrySubmitTrackingFrame(frame),
                "The provider rejected a valid OpenXR-order 26-joint frame.");
            yield return null;
            yield return null;

            Assert.AreSame(provider, router.ActiveProviderLeft,
                "The optical provider was not routed to the tracked left hand.");
            Assert.AreNotSame(provider, router.ActiveProviderRight,
                "A left-only sample must not capture the right hand.");
            Assert.IsTrue(provider.TryGetWrist(
                SeatedHandSide.Left, out _, out _),
                "The simulated OpenXR wrist sample expired before the controller consumed it.");
            Assert.IsTrue(controller.TryGetWristTargetInputMetadata(
                SeatedHandSide.Left, out UpperLimbInputProvenance provenance, out string sourceId),
                controller.LastAdmissionError);
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, provenance);
            Assert.AreEqual("OpenXR.Hands", sourceId);

            var frameEvidence = new FrameEvidence[90];
            for (int i = 0; i < frameEvidence.Length; i++)
            {
                double timestamp = Time.realtimeSinceStartupAsDouble + 0.001d;
                Assert.IsTrue(provider.TrySubmitTrackingFrame(BuildOpenXrFrame(
                    SeatedHandSide.Left, trackingWrist, timestamp, origin.name)));
                yield return null;

                Assert.IsTrue(controller.TryGetWristTargetInputMetadata(
                    SeatedHandSide.Left, out UpperLimbInputProvenance frameProvenance,
                    out string frameSource));
                Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, frameProvenance);
                Assert.AreEqual("OpenXR.Hands", frameSource);
                frameEvidence[i] = new FrameEvidence
                {
                    frame = i,
                    timestamp = timestamp,
                    sourceId = frameSource,
                    provenance = (int)frameProvenance,
                    leftWristResidualM = Vector3.Distance(body.leftWrist.position, targetWorldPosition),
                    rightWristDriftM = Vector3.Distance(body.rightWrist.position, rightWristBefore),
                    upperArmLengthDriftM = Mathf.Abs(
                        Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position) -
                        geometry.upperArmLengthM),
                    forearmLengthDriftM = Mathf.Abs(
                        Vector3.Distance(body.leftElbow.position, body.leftWrist.position) -
                        geometry.forearmLengthM)
                };
            }
            float finalWristResidualM = Vector3.Distance(body.leftWrist.position, targetWorldPosition);
            float finalRightWristDriftM = Vector3.Distance(body.rightWrist.position, rightWristBefore);
            float upperArmLengthDriftM = Mathf.Abs(
                Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position) - geometry.upperArmLengthM);
            float forearmLengthDriftM = Mathf.Abs(
                Vector3.Distance(body.leftElbow.position, body.leftWrist.position) - geometry.forearmLengthM);
            Assert.That(finalWristResidualM, Is.LessThan(0.015f),
                "The measured wrist target did not reach the actual saved wrist bone.");
            Assert.That(finalRightWristDriftM, Is.LessThan(0.001f),
                "Left-hand tracking moved the opposite arm.");
            Assert.That(upperArmLengthDriftM, Is.LessThan(0.001f));
            Assert.That(forearmLengthDriftM, Is.LessThan(0.001f));

            string evidenceDirectory = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "evidence", "B5", "openxr-provider-r1"));
            Directory.CreateDirectory(evidenceDirectory);
            File.WriteAllText(Path.Combine(evidenceDirectory, "runtime-frame-metrics.json"),
                JsonUtility.ToJson(new RuntimeEvidence
                {
                    inputKind = "synthetic XR Hands 26-joint frame submitted through the OpenXR adapter seam",
                    inputSource = "OpenXR.Hands",
                    actualHardwareUsed = false,
                    frames = frameEvidence
                }, true));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_root) Object.Destroy(_root);
            if (_captureDeltaChanged)
            {
                Time.captureDeltaTime = _previousCaptureDelta;
                _captureDeltaChanged = false;
            }
            yield return null;
        }

        static HandTrackingFrame BuildOpenXrFrame(
            SeatedHandSide side, Pose wrist, double timestamp, string trackingOriginId)
        {
            var poses = new Pose[26];
            var validity = new bool[26];
            for (int i = 0; i < poses.Length; i++)
            {
                poses[i] = new Pose(
                    wrist.position + new Vector3(0.001f * i, 0.0003f * i, 0.0002f * i),
                    wrist.rotation);
                validity[i] = true;
            }
            poses[0] = wrist;
            return new HandTrackingFrame
            {
                timestamp = timestamp,
                side = side,
                trackingOriginId = trackingOriginId,
                wristPosition = wrist.position,
                wristRotation = wrist.rotation,
                wristPositionValid = true,
                wristRotationValid = true,
                jointPoses = poses,
                jointValidity = validity,
                inputSource = "OpenXR.Hands",
                validityWindow = 0.15d
            };
        }
    }
}
#endif
