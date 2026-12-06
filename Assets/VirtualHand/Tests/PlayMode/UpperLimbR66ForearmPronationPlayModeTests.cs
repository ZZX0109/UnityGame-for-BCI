#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class UpperLimbR66ForearmPronationPlayModeTests
    {
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string BaselineCommit = "9f3d592100217c29dd5c5c7b3fe358e24576381b";
        const float CommandMagnitudeDeg = 30f;
        const float PositionToleranceM = 0.001f;
        const int MaximumSettleFrames = 180;

        GameObject _root;
        FullBodyPoseController _body;
        BilateralUpperLimbController _controller;
        ControllerHandPair _handPair;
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

            _root = new GameObject("R66 saved-prefab forearm pronation test");
            GameObject bodyInstance = Object.Instantiate(bodyPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            _body = bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            _handPair = handsInstance.GetComponent<ControllerHandPair>();
            Assert.IsNotNull(_body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            Assert.IsNotNull(_handPair);
            Assert.IsNotNull(_body.leftUpperArm);
            Assert.IsNotNull(_body.leftElbow);
            Assert.IsNotNull(_body.leftWrist);
            Assert.IsNotNull(_body.rightUpperArm);
            Assert.IsNotNull(_body.rightElbow);
            Assert.IsNotNull(_body.rightWrist);
            Assert.IsNotNull(_handPair.leftWrist);
            Assert.IsNotNull(_handPair.rightWrist);

            Assert.IsTrue(_body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));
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
            float[] openControls = OpenHandControls();
            Assert.IsTrue(_controller.TrySetHandControls(SeatedHandSide.Left, openControls));
            Assert.IsTrue(_controller.TrySetHandControls(SeatedHandSide.Right, openControls));
            for (int i = 0; i < 3; i++) yield return null;
        }

        [UnityTest]
        public IEnumerator SavedPrefabsApplyBilateralIsolatedForearmPronationWithoutTranslationDrift()
        {
            var evidence = new R66ForearmPronationEvidence
            {
                schemaVersion = 1,
                baselineCommit = BaselineCommit,
                unityVersion = Application.unityVersion,
                graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString(),
                simulatedSoftwareOnly = true,
                bodyPrefabPath = BodyPrefabPath,
                handsPrefabPath = HandsPrefabPath,
                commandMagnitudeDeg = CommandMagnitudeDeg,
                positionToleranceM = PositionToleranceM,
                sides = new[]
                {
                    new R66ForearmSideEvidence { side = "Left", expectedSideSign = -1f },
                    new R66ForearmSideEvidence { side = "Right", expectedSideSign = 1f }
                }
            };

            yield return MeasureSide(SeatedHandSide.Left, evidence.sides[0], true);
            yield return MeasureSide(SeatedHandSide.Right, evidence.sides[1], true);

            UpperLimbJointAngles left = CurrentFor(SeatedHandSide.Left);
            UpperLimbJointAngles right = CurrentFor(SeatedHandSide.Right);
            left.forearmPronationDeg = CommandMagnitudeDeg;
            right.forearmPronationDeg = -CommandMagnitudeDeg;
            Assert.IsTrue(_controller.TrySetJointAngles(SeatedHandSide.Left, left, out _, out bool leftClamped),
                _controller.LastAdmissionError);
            Assert.IsFalse(leftClamped);
            Assert.IsTrue(_controller.TrySetJointAngles(SeatedHandSide.Right, right, out _, out bool rightClamped),
                _controller.LastAdmissionError);
            Assert.IsFalse(rightClamped);
            yield return WaitForPronation(SeatedHandSide.Left, CommandMagnitudeDeg);
            yield return WaitForPronation(SeatedHandSide.Right, -CommandMagnitudeDeg);

            evidence.simultaneousLeftMeasuredTwistDeg = SignedForearmTwist(
                _body.leftElbow.rotation, evidence.sides[0].zeroForearmRotationWorld,
                evidence.sides[0].forearmAxisWorld);
            evidence.simultaneousRightMeasuredTwistDeg = SignedForearmTwist(
                _body.rightElbow.rotation, evidence.sides[1].zeroForearmRotationWorld,
                evidence.sides[1].forearmAxisWorld);
            Assert.That(evidence.simultaneousLeftMeasuredTwistDeg,
                Is.EqualTo(-CommandMagnitudeDeg).Within(1.5f));
            Assert.That(evidence.simultaneousRightMeasuredTwistDeg,
                Is.EqualTo(-CommandMagnitudeDeg).Within(1.5f));
            evidence.simultaneousVisualScreenshotPath = CaptureRuntimeScreenshot("bilateral-pronation.png");
            Assert.IsFalse(string.IsNullOrEmpty(evidence.simultaneousVisualScreenshotPath),
                "The saved-prefab bilateral runtime view was not captured.");

            AssertHandSeam(SeatedHandSide.Left, evidence.sides[0]);
            AssertHandSeam(SeatedHandSide.Right, evidence.sides[1]);
            WriteEvidence("forearm-pronation-runtime.json", JsonUtility.ToJson(evidence, true));
        }

        IEnumerator MeasureSide(SeatedHandSide side, R66ForearmSideEvidence metrics, bool captureVisual)
        {
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry));
            metrics.forearmLengthM = geometry.forearmLengthM;
            metrics.upperArmLengthM = geometry.upperArmLengthM;
            metrics.forearmAxisLocal = geometry.forearmLongAxisLocal;
            yield return WaitForPronation(side, 0f);

            Transform upper = UpperArmFor(side);
            Transform elbow = ElbowFor(side);
            Transform wrist = WristFor(side);
            Transform otherUpper = UpperArmFor(Opposite(side));
            Transform otherElbow = ElbowFor(Opposite(side));
            Transform otherWrist = WristFor(Opposite(side));
            Vector3 upperStart = upper.position;
            Vector3 elbowStart = elbow.position;
            Vector3 wristStart = wrist.position;
            Quaternion forearmStart = elbow.rotation;
            metrics.zeroForearmRotationWorld = forearmStart;
            metrics.forearmAxisWorld = (forearmStart * geometry.forearmLongAxisLocal).normalized;
            Vector3 otherUpperStart = otherUpper.position;
            Vector3 otherElbowStart = otherElbow.position;
            Vector3 otherWristStart = otherWrist.position;
            Quaternion otherUpperRotationStart = otherUpper.rotation;
            Quaternion otherForearmRotationStart = otherElbow.rotation;
            Quaternion otherWristRotationStart = otherWrist.rotation;
            metrics.zeroTargetJointAngleDeg = CurrentFor(side).forearmPronationDeg;
            Assert.That(metrics.zeroTargetJointAngleDeg, Is.EqualTo(0f).Within(0.02f));

            float[] commands = { CommandMagnitudeDeg, -CommandMagnitudeDeg, 0f };
            metrics.samples = new List<R66ForearmSample>();
            for (int i = 0; i < commands.Length; i++)
            {
                float command = commands[i];
                yield return SetPronation(side, command);
                yield return WaitForPronation(side, command);

                UpperLimbJointAngles applied = CurrentFor(side);
                Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, applied, _controller.romProfile,
                    out UpperLimbKinematicPose expectedPose, out _));
                Quaternion expectedForearmWorld = _controller.bodySpace.rotation * expectedPose.forearmRotationBody;
                float fkForearmRotationResidualDeg = Quaternion.Angle(expectedForearmWorld, elbow.rotation);
                float actualTwistDeg = SignedForearmTwist(elbow.rotation, forearmStart, metrics.forearmAxisWorld);
                float expectedTwistDeg = command * metrics.expectedSideSign;
                float upperLengthDriftM = Mathf.Abs(Vector3.Distance(upper.position, elbow.position) - geometry.upperArmLengthM);
                float forearmLengthDriftM = Mathf.Abs(Vector3.Distance(elbow.position, wrist.position) - geometry.forearmLengthM);
                float oppositePositionDriftM = Mathf.Max(
                    Vector3.Distance(otherUpper.position, otherUpperStart),
                    Vector3.Distance(otherElbow.position, otherElbowStart),
                    Vector3.Distance(otherWrist.position, otherWristStart));
                float oppositeRotationDriftDeg = Mathf.Max(
                    Quaternion.Angle(otherUpper.rotation, otherUpperRotationStart),
                    Quaternion.Angle(otherElbow.rotation, otherForearmRotationStart),
                    Quaternion.Angle(otherWrist.rotation, otherWristRotationStart));
                float wristPositionDriftM = Vector3.Distance(wrist.position, wristStart);

                var sample = new R66ForearmSample
                {
                    side = side.ToString(),
                    commandedPronationDeg = command,
                    appliedPronationDeg = applied.forearmPronationDeg,
                    expectedSignedForearmTwistDeg = expectedTwistDeg,
                    measuredSignedForearmTwistDeg = actualTwistDeg,
                    signedTwistErrorDeg = actualTwistDeg - expectedTwistDeg,
                    fkForearmRotationResidualDeg = fkForearmRotationResidualDeg,
                    upperArmLengthDriftM = upperLengthDriftM,
                    forearmLengthDriftM = forearmLengthDriftM,
                    wristPositionDriftM = wristPositionDriftM,
                    oppositeArmPositionDriftM = oppositePositionDriftM,
                    oppositeArmRotationDriftDeg = oppositeRotationDriftDeg,
                    finiteOutput = IsFinite(elbow.rotation) && IsFinite(wrist.position) &&
                        IsFinite(actualTwistDeg) && IsFinite(fkForearmRotationResidualDeg)
                };
                metrics.samples.Add(sample);

                Assert.IsTrue(sample.finiteOutput, side + " generated a non-finite forearm pose.");
                Assert.That(applied.forearmPronationDeg, Is.EqualTo(command).Within(0.05f));
                Assert.That(actualTwistDeg, Is.EqualTo(expectedTwistDeg).Within(1.5f),
                    side + " forearm bone twist did not follow the signed pronation channel.");
                Assert.That(fkForearmRotationResidualDeg, Is.LessThan(0.15f),
                    side + " saved bone rotation diverged from the solver's FK forearm rotation.");
                Assert.That(wristPositionDriftM, Is.LessThan(PositionToleranceM),
                    side + " isolated axial rotation translated the wrist endpoint.");
                Assert.That(Vector3.Distance(upper.position, upperStart), Is.LessThan(PositionToleranceM));
                Assert.That(Vector3.Distance(elbow.position, elbowStart), Is.LessThan(PositionToleranceM));
                Assert.That(upperLengthDriftM, Is.LessThan(PositionToleranceM));
                Assert.That(forearmLengthDriftM, Is.LessThan(PositionToleranceM));
                Assert.That(oppositePositionDriftM, Is.LessThan(PositionToleranceM),
                    side + " pronation moved the opposite arm.");
                Assert.That(oppositeRotationDriftDeg, Is.LessThan(0.15f),
                    side + " pronation rotated the opposite arm.");
                AssertHandSeam(side, metrics, sample);

                if (captureVisual && Mathf.Abs(command - CommandMagnitudeDeg) < 0.01f)
                    metrics.visualScreenshotPath = CaptureRuntimeScreenshot(side.ToString().ToLowerInvariant() + "-forearm-pronation.png");
            }

            metrics.maximumWristPositionDriftM = MaxSample(metrics.samples, s => s.wristPositionDriftM);
            metrics.maximumUpperArmLengthDriftM = MaxSample(metrics.samples, s => s.upperArmLengthDriftM);
            metrics.maximumForearmLengthDriftM = MaxSample(metrics.samples, s => s.forearmLengthDriftM);
            metrics.maximumOppositeArmPositionDriftM = MaxSample(metrics.samples, s => s.oppositeArmPositionDriftM);
            metrics.maximumOppositeArmRotationDriftDeg = MaxSample(metrics.samples, s => s.oppositeArmRotationDriftDeg);
            Assert.IsFalse(string.IsNullOrEmpty(metrics.visualScreenshotPath),
                side + " saved-prefab runtime image is missing.");
        }

        IEnumerator SetPronation(SeatedHandSide side, float angleDeg)
        {
            UpperLimbJointAngles target = CurrentFor(side);
            target.forearmPronationDeg = angleDeg;
            Assert.IsTrue(_controller.TrySetJointAngles(side, target,
                out UpperLimbJointAngles accepted, out bool wasClamped), _controller.LastAdmissionError);
            Assert.IsFalse(wasClamped, side + " pronation test command unexpectedly hit a ROM limit.");
            Assert.That(accepted.forearmPronationDeg, Is.EqualTo(angleDeg).Within(0.001f));
            yield break;
        }

        IEnumerator WaitForPronation(SeatedHandSide side, float angleDeg)
        {
            int frame = 0;
            while (Mathf.Abs(CurrentFor(side).forearmPronationDeg - angleDeg) > 0.02f &&
                   frame < MaximumSettleFrames)
            {
                frame++;
                yield return null;
            }
            Assert.That(CurrentFor(side).forearmPronationDeg,
                Is.EqualTo(angleDeg).Within(0.05f), side + " did not settle to its pronation target.");
            for (int i = 0; i < 18; i++) yield return null;
        }

        void AssertHandSeam(SeatedHandSide side, R66ForearmSideEvidence metrics = null,
            R66ForearmSample sample = null)
        {
            Transform bodyWrist = WristFor(side);
            Transform handWrist = side == SeatedHandSide.Left
                ? _handPair.leftWrist.transform : _handPair.rightWrist.transform;
            float positionResidualM = Vector3.Distance(bodyWrist.position, handWrist.position);
            float rotationResidualDeg = Quaternion.Angle(bodyWrist.rotation, handWrist.rotation);
            if (metrics != null)
            {
                metrics.maximumWristHandPositionResidualM = Mathf.Max(
                    metrics.maximumWristHandPositionResidualM, positionResidualM);
                metrics.maximumWristHandRotationResidualDeg = Mathf.Max(
                    metrics.maximumWristHandRotationResidualDeg, rotationResidualDeg);
            }
            if (sample != null)
            {
                sample.wristHandPositionResidualM = positionResidualM;
                sample.wristHandRotationResidualDeg = rotationResidualDeg;
            }
            Assert.That(positionResidualM, Is.LessThan(PositionToleranceM),
                side + " Elena hand wrist position detached from the solved body wrist.");
            Assert.That(rotationResidualDeg, Is.LessThan(0.15f),
                side + " Elena hand wrist rotation detached from the solved body wrist.");
        }

        string CaptureRuntimeScreenshot(string fileName)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return string.Empty;
            const int width = 1280;
            const int height = 720;
            Transform bodySpace = _controller.bodySpace;
            Vector3 center = (UpperArmFor(SeatedHandSide.Left).position +
                              UpperArmFor(SeatedHandSide.Right).position +
                              WristFor(SeatedHandSide.Left).position +
                              WristFor(SeatedHandSide.Right).position) * 0.25f;
            GameObject cameraObject = new GameObject("R66 forearm evidence camera");
            GameObject lightObject = new GameObject("R66 forearm evidence light");
            Camera camera = cameraObject.AddComponent<Camera>();
            Light light = lightObject.AddComponent<Light>();
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.08f, 0.10f, 0.14f, 1f);
                camera.fieldOfView = 48f;
                camera.aspect = width / (float)height;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 20f;
                camera.cullingMask = ~0;
                camera.targetTexture = target;
                camera.transform.position = center + bodySpace.forward * 1.25f + bodySpace.up * 0.04f;
                camera.transform.rotation = Quaternion.LookRotation(center - camera.transform.position, bodySpace.up);
                light.type = LightType.Directional;
                light.intensity = 1.25f;
                light.transform.rotation = Quaternion.LookRotation(-bodySpace.forward, bodySpace.up);
                camera.Render();
                RenderTexture.active = target;
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                image.Apply(false, false);
                Color32 background = image.GetPixel(0, 0);
                Color32[] pixels = image.GetPixels32();
                int foregroundSamples = 0;
                for (int i = 0; i < pixels.Length; i += 64)
                {
                    Color32 pixel = pixels[i];
                    if (Mathf.Abs(pixel.r - background.r) > 12 ||
                        Mathf.Abs(pixel.g - background.g) > 12 ||
                        Mathf.Abs(pixel.b - background.b) > 12)
                        foregroundSamples++;
                }
                Assert.That(foregroundSamples, Is.GreaterThan(100),
                    "The R66 runtime camera rendered only its clear color.");
                string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R66", "visuals"));
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory, fileName), image.EncodeToPNG());
                return Path.Combine("evidence", "R66", "visuals", fileName).Replace('\\', '/');
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = null;
                target.Release();
                if (image) Object.DestroyImmediate(image);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(lightObject);
            }
        }

        static float SignedForearmTwist(Quaternion current, Quaternion reference, Vector3 worldAxis)
        {
            Quaternion delta = (current * Quaternion.Inverse(reference)).normalized;
            if (delta.w < 0f)
                delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
            float projected = Vector3.Dot(new Vector3(delta.x, delta.y, delta.z), worldAxis.normalized);
            float angle = 2f * Mathf.Atan2(projected, delta.w) * Mathf.Rad2Deg;
            while (angle > 180f) angle -= 360f;
            while (angle < -180f) angle += 360f;
            return angle;
        }

        static float MaxSample(List<R66ForearmSample> samples, Func<R66ForearmSample, float> selector)
        {
            float maximum = 0f;
            for (int i = 0; i < samples.Count; i++) maximum = Mathf.Max(maximum, selector(samples[i]));
            return maximum;
        }

        static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        static bool IsFinite(Quaternion value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static float[] OpenHandControls()
        {
            var result = new float[20];
            result[3] = result[7] = result[11] = result[15] = result[19] = 0.5f;
            return result;
        }

        UpperLimbJointAngles CurrentFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _controller.LeftCurrent : _controller.RightCurrent;
        Transform UpperArmFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _body.leftUpperArm : _body.rightUpperArm;
        Transform ElbowFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _body.leftElbow : _body.rightElbow;
        Transform WristFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _body.leftWrist : _body.rightWrist;
        static SeatedHandSide Opposite(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? SeatedHandSide.Right : SeatedHandSide.Left;

        static void WriteEvidence(string fileName, string contents)
        {
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R66"));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, fileName), contents);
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
            _handPair = null;
        }
    }

    [Serializable]
    public sealed class R66ForearmPronationEvidence
    {
        public int schemaVersion;
        public string baselineCommit;
        public string unityVersion;
        public string graphicsDeviceType;
        public bool simulatedSoftwareOnly;
        public string bodyPrefabPath;
        public string handsPrefabPath;
        public float commandMagnitudeDeg;
        public float positionToleranceM;
        public R66ForearmSideEvidence[] sides;
        public float simultaneousLeftMeasuredTwistDeg;
        public float simultaneousRightMeasuredTwistDeg;
        public string simultaneousVisualScreenshotPath;
    }

    [Serializable]
    public sealed class R66ForearmSideEvidence
    {
        public string side;
        public float expectedSideSign;
        public float upperArmLengthM;
        public float forearmLengthM;
        public float zeroTargetJointAngleDeg;
        public Vector3 forearmAxisLocal;
        public Vector3 forearmAxisWorld;
        public Quaternion zeroForearmRotationWorld;
        public float maximumWristPositionDriftM;
        public float maximumUpperArmLengthDriftM;
        public float maximumForearmLengthDriftM;
        public float maximumOppositeArmPositionDriftM;
        public float maximumOppositeArmRotationDriftDeg;
        public float maximumWristHandPositionResidualM;
        public float maximumWristHandRotationResidualDeg;
        public string visualScreenshotPath;
        public List<R66ForearmSample> samples;
    }

    [Serializable]
    public sealed class R66ForearmSample
    {
        public string side;
        public float commandedPronationDeg;
        public float appliedPronationDeg;
        public float expectedSignedForearmTwistDeg;
        public float measuredSignedForearmTwistDeg;
        public float signedTwistErrorDeg;
        public float fkForearmRotationResidualDeg;
        public float upperArmLengthDriftM;
        public float forearmLengthDriftM;
        public float wristPositionDriftM;
        public float oppositeArmPositionDriftM;
        public float oppositeArmRotationDriftDeg;
        public float wristHandPositionResidualM;
        public float wristHandRotationResidualDeg;
        public bool finiteOutput;
    }
}
#endif
