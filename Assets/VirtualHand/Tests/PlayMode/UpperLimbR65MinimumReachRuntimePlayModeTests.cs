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
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class UpperLimbR65MinimumReachRuntimePlayModeTests
    {
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string BaselineCommit = "18dee42bc855ccc0a679c8fdf913b0352cc7cad5";
        const float InnerReachOffsetM = 0.06f;
        const int SettleFrameLimit = 120;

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

            _root = new GameObject("R65 saved-prefab minimum-reach test");
            GameObject bodyInstance = Object.Instantiate(bodyPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            _body = bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            Assert.IsNotNull(_body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            Assert.IsNotNull(_body.leftUpperArm);
            Assert.IsNotNull(_body.leftElbow);
            Assert.IsNotNull(_body.leftWrist);
            Assert.IsNotNull(_body.rightUpperArm);
            Assert.IsNotNull(_body.rightElbow);
            Assert.IsNotNull(_body.rightWrist);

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
        }

        [UnityTest]
        public IEnumerator SavedPrefabsMeasureElbowLimitAndBestEffortForInnerTargets()
        {
            var evidence = new R65MinimumReachRuntimeEvidence
            {
                baselineCommit = BaselineCommit,
                unityVersion = Application.unityVersion,
                graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString(),
                simulatedSoftwareOnly = true,
                bodyPrefabPath = BodyPrefabPath,
                handsPrefabPath = HandsPrefabPath,
                positionToleranceM = _controller.ikOptions.positionToleranceM,
                orientationToleranceDeg = _controller.ikOptions.orientationToleranceDeg,
                innerReachOffsetM = InnerReachOffsetM,
                sides = new[]
                {
                    new R65MinimumReachSideEvidence { side = "Left" },
                    new R65MinimumReachSideEvidence { side = "Right" }
                }
            };

            yield return MeasureInnerReach(SeatedHandSide.Left, evidence.sides[0]);
            evidence.leftVisualScreenshotPath = CaptureRuntimeScreenshot("left-minimum-reach.png");
            yield return MeasureInnerReach(SeatedHandSide.Right, evidence.sides[1]);
            evidence.bilateralVisualScreenshotPath = CaptureRuntimeScreenshot("bilateral-minimum-reach.png");

            Assert.IsFalse(string.IsNullOrEmpty(evidence.leftVisualScreenshotPath),
                "The GPU-backed PlayMode run must save the left runtime view.");
            Assert.IsFalse(string.IsNullOrEmpty(evidence.bilateralVisualScreenshotPath),
                "The GPU-backed PlayMode run must save the bilateral runtime view.");
            WriteEvidence("minimum-reach-runtime.json", JsonUtility.ToJson(evidence, true));
        }

        IEnumerator MeasureInnerReach(SeatedHandSide side, R65MinimumReachSideEvidence metrics)
        {
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry));
            metrics.upperArmLengthM = geometry.upperArmLengthM;
            metrics.forearmLengthM = geometry.forearmLengthM;
            metrics.elbowFlexionLimitDeg = _controller.romProfile.elbowFlexion.maxDeg;
            metrics.positionToleranceM = _controller.ikOptions.positionToleranceM;
            metrics.orientationToleranceDeg = _controller.ikOptions.orientationToleranceDeg;
            metrics.oppositeWristStartWorldM = WristFor(Opposite(side)).position;
            float initialUpperLength = SegmentLength(UpperArmFor(side), ElbowFor(side));
            float initialForearmLength = SegmentLength(ElbowFor(side), WristFor(side));

            UpperLimbJointAngles folded = CurrentFor(side);
            folded.elbowFlexionDeg = metrics.elbowFlexionLimitDeg;
            Assert.IsTrue(_controller.TrySetJointAngles(side, folded,
                out UpperLimbJointAngles accepted, out bool wasClamped), _controller.LastAdmissionError);
            metrics.angleCommandWasClamped = wasClamped;
            metrics.acceptedElbowFlexionDeg = accepted.elbowFlexionDeg;
            Assert.That(accepted.elbowFlexionDeg,
                Is.EqualTo(metrics.elbowFlexionLimitDeg).Within(0.001f));

            Vector3 previousElbow = ElbowFor(side).position;
            for (int frame = 1; frame <= SettleFrameLimit; frame++)
            {
                yield return null;
                metrics.elbowLimitApproachFrames = frame;
                metrics.maximumElbowFrameStepM = Mathf.Max(metrics.maximumElbowFrameStepM,
                    Vector3.Distance(previousElbow, ElbowFor(side).position));
                previousElbow = ElbowFor(side).position;
                UpdateLengthDrift(metrics, side, initialUpperLength, initialForearmLength);
                metrics.appliedElbowFlexionDeg = CurrentFor(side).elbowFlexionDeg;
                if (Mathf.Abs(metrics.appliedElbowFlexionDeg - metrics.elbowFlexionLimitDeg) <= 0.5f)
                    break;
            }
            Assert.That(Mathf.Abs(metrics.appliedElbowFlexionDeg - metrics.elbowFlexionLimitDeg),
                Is.LessThanOrEqualTo(1f), side + " did not reach the configured elbow-flexion ROM boundary.");

            Transform space = _controller.bodySpace;
            Vector3 shoulderBody = geometry.shoulderPositionBodyM;
            Vector3 wristBody = BodyPosition(WristFor(side).position);
            Vector3 radial = wristBody - shoulderBody;
            Assert.That(radial.magnitude, Is.GreaterThan(0.0001f));
            metrics.measuredShoulderWristRadiusAtRomLimitM = radial.magnitude;

            UpperLimbJointAngles actualAngles = CurrentFor(side);
            Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, actualAngles,
                _controller.romProfile, out UpperLimbKinematicPose boundaryPose, out _));
            Vector3 fkWristWorld = UpperLimbCoordinateFrames.BodyToWorldPosition(
                space, boundaryPose.wristPositionBodyM);
            metrics.boundaryFkActualWristResidualM = Vector3.Distance(fkWristWorld, WristFor(side).position);
            Assert.That(metrics.boundaryFkActualWristResidualM, Is.LessThan(0.01f),
                side + " saved-prefab wrist does not match its FK state at the ROM boundary.");

            radial.Normalize();
            metrics.requestedInnerTargetRadiusM = Mathf.Max(0.03f,
                metrics.measuredShoulderWristRadiusAtRomLimitM - InnerReachOffsetM);
            metrics.minimumReachGapRequestedM =
                metrics.measuredShoulderWristRadiusAtRomLimitM - metrics.requestedInnerTargetRadiusM;
            Assert.That(metrics.minimumReachGapRequestedM, Is.GreaterThanOrEqualTo(0.05f),
                "The target must be measurably inside the observed ROM-limited radius.");

            Vector3 targetBody = shoulderBody + radial * metrics.requestedInnerTargetRadiusM;
            Transform target = CreateTarget("R65 " + side + " inside minimum reach");
            target.SetPositionAndRotation(
                UpperLimbCoordinateFrames.BodyToWorldPosition(space, targetBody),
                UpperLimbCoordinateFrames.BodyToWorldRotation(space, boundaryPose.wristRotationBody));
            SetSpatialTarget(side, target);
            Assert.IsTrue(_controller.TryReachSpatialTarget(side, out UpperLimbIkResult initialResult),
                _controller.LastAdmissionError);
            Assert.IsTrue(initialResult.IsValid, initialResult.status.ToString());
            metrics.initialIkStatus = initialResult.status.ToString();

            metrics.samples = new List<R65MinimumReachSample>();
            previousElbow = ElbowFor(side).position;
            for (int frame = 1; frame <= SettleFrameLimit; frame++)
            {
                Vector3 elbowBeforeFrame = previousElbow;
                yield return null;
                previousElbow = ElbowFor(side).position;
                metrics.maximumElbowFrameStepM = Mathf.Max(metrics.maximumElbowFrameStepM,
                    Vector3.Distance(elbowBeforeFrame, previousElbow));
                UpdateLengthDrift(metrics, side, initialUpperLength, initialForearmLength);
                Vector3 actualWrist = WristFor(side).position;
                float targetError = Vector3.Distance(actualWrist, target.position);
                Quaternion actualRotation = WristFor(side).rotation;
                float orientationError = Quaternion.Angle(actualRotation, target.rotation);
                UpperLimbJointAngles applied = CurrentFor(side);
                Assert.IsTrue(IsFinite(actualWrist) && IsFinite(actualRotation) && IsFinite(applied),
                    side + " generated a non-finite output at the minimum-reach boundary.");
                Assert.That(applied.elbowFlexionDeg,
                    Is.LessThanOrEqualTo(metrics.elbowFlexionLimitDeg + 0.1f),
                    side + " exceeded its configured elbow-flexion ROM limit.");

                if (frame == 1 || frame % 10 == 0 || frame == SettleFrameLimit)
                {
                    metrics.samples.Add(new R65MinimumReachSample
                    {
                        frame = frame,
                        simulatedTimeS = Time.timeSinceLevelLoad,
                        targetPositionErrorM = targetError,
                        targetOrientationErrorDeg = orientationError,
                        actualShoulderWristRadiusM = Vector3.Distance(
                            ShoulderWorldFor(side), actualWrist),
                        appliedElbowFlexionDeg = applied.elbowFlexionDeg,
                        upperArmLengthM = SegmentLength(UpperArmFor(side), ElbowFor(side)),
                        forearmLengthM = SegmentLength(ElbowFor(side), WristFor(side))
                    });
                }
            }

            Assert.IsTrue(_controller.TryGetMotionFrame(side, out UpperLimbMotionFrame finalFrame));
            metrics.finalIkStatus = finalFrame.ikStatus.ToString();
            metrics.finalTargetPositionErrorM = Vector3.Distance(WristFor(side).position, target.position);
            metrics.finalTargetOrientationErrorDeg = Quaternion.Angle(WristFor(side).rotation, target.rotation);
            metrics.finalShoulderWristRadiusM = Vector3.Distance(ShoulderWorldFor(side), WristFor(side).position);
            metrics.appliedElbowFlexionAtFinalDeg = CurrentFor(side).elbowFlexionDeg;
            metrics.oppositeWristDriftM = Vector3.Distance(
                WristFor(Opposite(side)).position, metrics.oppositeWristStartWorldM);
            metrics.maximumUpperArmLengthDriftM = Mathf.Abs(
                SegmentLength(UpperArmFor(side), ElbowFor(side)) - initialUpperLength);
            metrics.maximumForearmLengthDriftM = Mathf.Abs(
                SegmentLength(ElbowFor(side), WristFor(side)) - initialForearmLength);
            metrics.outputsFinite = IsFinite(WristFor(side).position) &&
                IsFinite(WristFor(side).rotation) && IsFinite(CurrentFor(side)) &&
                IsFinite(metrics.finalTargetPositionErrorM) && IsFinite(metrics.finalTargetOrientationErrorDeg);

            Assert.IsTrue(metrics.outputsFinite);
            Assert.That(metrics.finalTargetPositionErrorM,
                Is.GreaterThan(metrics.positionToleranceM + 0.02f),
                "The requested target is inside the measured elbow-ROM envelope and should remain visibly best-effort.");
            Assert.AreNotEqual(UpperLimbIkStatus.Converged.ToString(), metrics.finalIkStatus,
                "An inner target below the measured ROM-limited radius must not be reported as converged.");
            Assert.That(Mathf.Abs(metrics.appliedElbowFlexionAtFinalDeg - metrics.elbowFlexionLimitDeg),
                Is.LessThanOrEqualTo(2f), "The best-effort solve should stay at the configured flexion boundary.");
            Assert.That(metrics.maximumUpperArmLengthDriftM, Is.LessThan(0.001f));
            Assert.That(metrics.maximumForearmLengthDriftM, Is.LessThan(0.001f));
            Assert.That(metrics.oppositeWristDriftM, Is.LessThan(0.001f));
        }

        void UpdateLengthDrift(R65MinimumReachSideEvidence metrics, SeatedHandSide side,
            float initialUpperLength, float initialForearmLength)
        {
            metrics.maximumUpperArmLengthDriftM = Mathf.Max(metrics.maximumUpperArmLengthDriftM,
                Mathf.Abs(SegmentLength(UpperArmFor(side), ElbowFor(side)) - initialUpperLength));
            metrics.maximumForearmLengthDriftM = Mathf.Max(metrics.maximumForearmLengthDriftM,
                Mathf.Abs(SegmentLength(ElbowFor(side), WristFor(side)) - initialForearmLength));
        }

        string CaptureRuntimeScreenshot(string fileName)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return string.Empty;

            const int width = 1280;
            const int height = 720;
            Renderer[] renderers = _root.GetComponentsInChildren<Renderer>(false);
            bool hasBounds = false;
            Bounds bounds = default;
            foreach (Renderer renderer in renderers)
            {
                if (!renderer || !renderer.enabled) continue;
                if (!hasBounds) { bounds = renderer.bounds; hasBounds = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            Assert.IsTrue(hasBounds, "The saved full-body and hand prefabs have no visible renderers.");

            Transform bodySpace = _controller.bodySpace;
            Vector3 center = bounds.center - bodySpace.up * 0.12f;
            GameObject cameraObject = new GameObject("R65 evidence camera");
            GameObject lightObject = new GameObject("R65 evidence light");
            Camera camera = cameraObject.AddComponent<Camera>();
            Light light = lightObject.AddComponent<Light>();
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.08f, 0.10f, 0.14f, 1f);
                camera.fieldOfView = 40f;
                camera.aspect = width / (float)height;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 20f;
                camera.cullingMask = ~0;
                camera.targetTexture = target;
                float verticalDistance = bounds.extents.y /
                    Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
                float horizontalDistance = bounds.extents.x /
                    (Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f) * camera.aspect);
                float distance = Mathf.Max(2.7f, verticalDistance, horizontalDistance) * 1.12f;
                camera.transform.position = center + bodySpace.rotation * new Vector3(1.3f, 0.45f, distance);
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
                    "The runtime camera rendered only the clear color.");

                string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R65", "visuals"));
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory, fileName), image.EncodeToPNG());
                return Path.Combine("evidence", "R65", "visuals", fileName).Replace('\\', '/');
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

        void SetSpatialTarget(SeatedHandSide side, Transform target)
        {
            if (side == SeatedHandSide.Left) _controller.leftSpatialTarget = target;
            else _controller.rightSpatialTarget = target;
        }

        UpperLimbJointAngles CurrentFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _controller.LeftCurrent : _controller.RightCurrent;
        Transform WristFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _body.leftWrist : _body.rightWrist;
        Transform ElbowFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _body.leftElbow : _body.rightElbow;
        Transform UpperArmFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _body.leftUpperArm : _body.rightUpperArm;
        Vector3 ShoulderWorldFor(SeatedHandSide side)
        {
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry));
            return UpperLimbCoordinateFrames.BodyToWorldPosition(_controller.bodySpace,
                geometry.shoulderPositionBodyM);
        }
        static SeatedHandSide Opposite(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? SeatedHandSide.Right : SeatedHandSide.Left;
        Vector3 BodyPosition(Vector3 world) =>
            UpperLimbCoordinateFrames.WorldToBodyPosition(_controller.bodySpace, world);
        float SegmentLength(Transform from, Transform to) => Vector3.Distance(from.position, to.position);

        Transform CreateTarget(string name)
        {
            Transform target = new GameObject(name).transform;
            target.SetParent(_root.transform, false);
            return target;
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
        static bool IsFinite(UpperLimbJointAngles value) => value.IsFinite;
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static void WriteEvidence(string fileName, string contents)
        {
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R65"));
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
        }
    }

    [Serializable]
    public sealed class R65MinimumReachRuntimeEvidence
    {
        public string baselineCommit;
        public string unityVersion;
        public string graphicsDeviceType;
        public bool simulatedSoftwareOnly;
        public string bodyPrefabPath;
        public string handsPrefabPath;
        public float positionToleranceM;
        public float orientationToleranceDeg;
        public float innerReachOffsetM;
        public string leftVisualScreenshotPath;
        public string bilateralVisualScreenshotPath;
        public R65MinimumReachSideEvidence[] sides;
    }

    [Serializable]
    public sealed class R65MinimumReachSideEvidence
    {
        public string side;
        public float upperArmLengthM;
        public float forearmLengthM;
        public float elbowFlexionLimitDeg;
        public float acceptedElbowFlexionDeg;
        public bool angleCommandWasClamped;
        public int elbowLimitApproachFrames;
        public float appliedElbowFlexionDeg;
        public float measuredShoulderWristRadiusAtRomLimitM;
        public float boundaryFkActualWristResidualM;
        public float requestedInnerTargetRadiusM;
        public float minimumReachGapRequestedM;
        public string initialIkStatus;
        public string finalIkStatus;
        public float finalShoulderWristRadiusM;
        public float finalTargetPositionErrorM;
        public float finalTargetOrientationErrorDeg;
        public float appliedElbowFlexionAtFinalDeg;
        public float maximumElbowFrameStepM;
        public float maximumUpperArmLengthDriftM;
        public float maximumForearmLengthDriftM;
        public float oppositeWristDriftM;
        public Vector3 oppositeWristStartWorldM;
        public float positionToleranceM;
        public float orientationToleranceDeg;
        public bool outputsFinite;
        public List<R65MinimumReachSample> samples;
    }

    [Serializable]
    public sealed class R65MinimumReachSample
    {
        public int frame;
        public float simulatedTimeS;
        public float targetPositionErrorM;
        public float targetOrientationErrorDeg;
        public float actualShoulderWristRadiusM;
        public float appliedElbowFlexionDeg;
        public float upperArmLengthM;
        public float forearmLengthM;
    }
}
#endif
