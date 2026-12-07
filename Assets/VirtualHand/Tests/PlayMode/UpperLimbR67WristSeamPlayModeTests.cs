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
    public sealed class UpperLimbR67WristSeamPlayModeTests
    {
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string BaselineCommit = "52cb224c0f5ccd098202ed50b023d8a2d7045084";
        // Existing software seam reference (ElenaWristAligner); this is not a clinical limit.
        const float PositionToleranceM = 0.02f;
        // Accepted H06-111 software-reference single-axis rotation error target.
        const float RotationToleranceDegrees = 0.1f;
        const int MaximumSettleFrames = 180;

        GameObject _root;
        GameObject _bodyInstance;
        GameObject _handsInstance;
        FullBodyPoseController _body;
        BilateralUpperLimbController _controller;
        ControllerHandPair _handPair;
        AvatarSkinQuality _skinQuality;
        AvatarWristCuffFit _cuffFit;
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
            Assert.IsNotNull(handsPrefab, "The saved Elena host/hands prefab is missing.");

            _root = new GameObject("R67 production-prepared wrist seam test");
            _bodyInstance = Object.Instantiate(bodyPrefab, _root.transform);
            _body = _bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(_body);
            Assert.IsNotNull(_body.leftWrist);
            Assert.IsNotNull(_body.rightWrist);
            Assert.IsTrue(_body.leftWrist.IsChildOf(_body.transform));
            Assert.IsTrue(_body.rightWrist.IsChildOf(_body.transform));

            // Mirror the saved-avatar preparation order in StreetCrossingFullBodyBinding.
            ElenaWristAligner.HealBody(_bodyInstance.transform);
            _skinQuality = _bodyInstance.AddComponent<AvatarSkinQuality>();
            _skinQuality.Apply();
            _cuffFit = _bodyInstance.AddComponent<AvatarWristCuffFit>();
            _cuffFit.Apply();
            BodySkinTintApplier skinTint = _bodyInstance.AddComponent<BodySkinTintApplier>();
            skinTint.Apply();
            Assert.IsTrue(_body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));
            _body.blendPoseTransitions = true;
            _body.poseTransitionDurationSeconds = 0.25f;

            _handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            VirtualHandHost host = _handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = _handsInstance.GetComponent<HandInputRouter>();
            _handPair = _handsInstance.GetComponent<ControllerHandPair>();
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            Assert.IsNotNull(_handPair);
            router.providers = new IHandPoseProvider[]
            {
                _handsInstance.AddComponent<R59InactiveHandPoseProvider>()
            };

            _controller = _root.AddComponent<BilateralUpperLimbController>();
            _controller.bodyController = _body;
            _controller.handHost = host;
            _controller.bodySpace = _body.bodySpace ? _body.bodySpace : _body.transform;
            _controller.trackingOrigin = _handsInstance.transform;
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
        public IEnumerator ProductionPreparedSavedBodyShowsEmbeddedHandsAndOverlayAsSeparateVisualLayers()
        {
            var evidence = new R67WristSeamEvidence
            {
                schemaVersion = 1,
                baselineCommit = BaselineCommit,
                unityVersion = Application.unityVersion,
                graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString(),
                simulatedSoftwareOnly = true,
                bodyPrefabPath = BodyPrefabPath,
                handsPrefabPath = HandsPrefabPath,
                productionPreparationOrder = "ElenaWristAligner.HealBody -> AvatarSkinQuality.Apply -> AvatarWristCuffFit.Apply -> BodySkinTintApplier.Apply",
                skinQualityChangedRendererCount = _skinQuality.Apply(),
                cuffFitChangedMeshCount = _cuffFit.Measurements.Count,
                cuffFitMeasurements = _cuffFit.Measurements.ToArray(),
                runtimeWristToleranceM = PositionToleranceM,
                runtimeWristRotationToleranceDeg = RotationToleranceDegrees,
                toleranceBasis = "0.02 m existing software seam reference; 0.1 deg accepted GLM-H06-111 software rotation target; neither is clinical"
            };

            Transform leftEmbedded = FindNamed(_bodyInstance.transform, "ElenaHand_L");
            Transform rightEmbedded = FindNamed(_bodyInstance.transform, "ElenaHand_R");
            Assert.IsNotNull(leftEmbedded, "The full-body prefab must carry its embedded left Elena hand.");
            Assert.IsNotNull(rightEmbedded, "The full-body prefab must carry its embedded right Elena hand.");
            evidence.embeddedLeftRendererCount = leftEmbedded.GetComponentsInChildren<Renderer>(true).Length;
            evidence.embeddedRightRendererCount = rightEmbedded.GetComponentsInChildren<Renderer>(true).Length;
            Assert.Greater(evidence.embeddedLeftRendererCount, 0);
            Assert.Greater(evidence.embeddedRightRendererCount, 0);

            Transform leftOverlayVisual = _handPair.leftWrist.visualRoot;
            Transform rightOverlayVisual = _handPair.rightWrist.visualRoot;
            Assert.IsNotNull(leftOverlayVisual);
            Assert.IsNotNull(rightOverlayVisual);
            evidence.overlayLeftRendererCount = leftOverlayVisual.GetComponentsInChildren<Renderer>(true).Length;
            evidence.overlayRightRendererCount = rightOverlayVisual.GetComponentsInChildren<Renderer>(true).Length;
            Assert.Greater(evidence.overlayLeftRendererCount, 0);
            Assert.Greater(evidence.overlayRightRendererCount, 0);

            Quaternion leftEmbeddedNeutralOffset = CaptureWristRotationOffset(
                _body.leftWrist, leftEmbedded, SeatedHandSide.Left);
            Quaternion rightEmbeddedNeutralOffset = CaptureWristRotationOffset(
                _body.rightWrist, rightEmbedded, SeatedHandSide.Right);
            Quaternion leftOverlayNeutralOffset = CaptureWristRotationOffset(
                _body.leftWrist, leftOverlayVisual, SeatedHandSide.Left);
            Quaternion rightOverlayNeutralOffset = CaptureWristRotationOffset(
                _body.rightWrist, rightOverlayVisual, SeatedHandSide.Right);

            yield return DriveBilateralTwist();
            evidence.left = MeasureSeam(SeatedHandSide.Left, leftEmbedded,
                leftEmbeddedNeutralOffset, leftOverlayNeutralOffset);
            evidence.right = MeasureSeam(SeatedHandSide.Right, rightEmbedded,
                rightEmbeddedNeutralOffset, rightOverlayNeutralOffset);
            Assert.That(evidence.left.embeddedElenaWristMarkerResidualM,
                Is.LessThanOrEqualTo(evidence.left.elenaAlignerToleranceM));
            Assert.That(evidence.right.embeddedElenaWristMarkerResidualM,
                Is.LessThanOrEqualTo(evidence.right.elenaAlignerToleranceM));
            Assert.That(evidence.left.embeddedElenaWristMarkerRotationDriftDeg,
                Is.LessThan(RotationToleranceDegrees));
            Assert.That(evidence.right.embeddedElenaWristMarkerRotationDriftDeg,
                Is.LessThan(RotationToleranceDegrees));
            Assert.That(evidence.left.overlayWristRootPositionResidualM, Is.LessThan(PositionToleranceM));
            Assert.That(evidence.right.overlayWristRootPositionResidualM, Is.LessThan(PositionToleranceM));
            Assert.That(evidence.left.overlayWristRootRotationResidualDeg,
                Is.LessThan(RotationToleranceDegrees));
            Assert.That(evidence.right.overlayWristRootRotationResidualDeg,
                Is.LessThan(RotationToleranceDegrees));
            Assert.That(evidence.left.overlayWristLandmarkPositionResidualM,
                Is.LessThan(PositionToleranceM));
            Assert.That(evidence.right.overlayWristLandmarkPositionResidualM,
                Is.LessThan(PositionToleranceM));
            Assert.That(evidence.left.overlayWristLandmarkRotationDriftDeg,
                Is.LessThan(RotationToleranceDegrees));
            Assert.That(evidence.right.overlayWristLandmarkRotationDriftDeg,
                Is.LessThan(RotationToleranceDegrees));

            Renderer[] leftEmbeddedRenderers = leftEmbedded.GetComponentsInChildren<Renderer>(true);
            Renderer[] rightEmbeddedRenderers = rightEmbedded.GetComponentsInChildren<Renderer>(true);
            var embeddedRenderers = new Renderer[leftEmbeddedRenderers.Length + rightEmbeddedRenderers.Length];
            Array.Copy(leftEmbeddedRenderers, 0, embeddedRenderers, 0, leftEmbeddedRenderers.Length);
            Array.Copy(rightEmbeddedRenderers, 0, embeddedRenderers, leftEmbeddedRenderers.Length,
                rightEmbeddedRenderers.Length);
            bool[] embeddedEnabled = SaveAndHide(embeddedRenderers);
            try
            {
                evidence.embeddedHandsHiddenForFullComposition = CountEnabledRenderers(embeddedRenderers) == 0;
                evidence.overlayHandsVisibleForFullComposition =
                    CountEnabledRenderers(leftOverlayVisual.GetComponentsInChildren<Renderer>(true)) +
                    CountEnabledRenderers(rightOverlayVisual.GetComponentsInChildren<Renderer>(true)) > 0;
                Assert.IsTrue(evidence.embeddedHandsHiddenForFullComposition,
                    "The production overlay-authority composition must hide embedded body hands.");
                Assert.IsTrue(evidence.overlayHandsVisibleForFullComposition,
                    "The production overlay-authority composition must keep tracked overlay hands visible.");
                evidence.fullCompositionScreenshotPath =
                    CaptureRuntimeScreenshot("full-composition-overlay-authority-prepared.png");
            }
            finally
            {
                RestoreEnabled(embeddedRenderers, embeddedEnabled);
            }

            Renderer[] leftOverlayRenderers = leftOverlayVisual.GetComponentsInChildren<Renderer>(true);
            Renderer[] rightOverlayRenderers = rightOverlayVisual.GetComponentsInChildren<Renderer>(true);
            bool[] leftEnabled = SaveAndHide(leftOverlayRenderers);
            bool[] rightEnabled = SaveAndHide(rightOverlayRenderers);
            try
            {
                evidence.embeddedBodyHandsOnlyScreenshotPath =
                    CaptureRuntimeScreenshot("embedded-body-hands-only-prepared.png");
            }
            finally
            {
                RestoreEnabled(leftOverlayRenderers, leftEnabled);
                RestoreEnabled(rightOverlayRenderers, rightEnabled);
            }

            Assert.IsFalse(string.IsNullOrEmpty(evidence.fullCompositionScreenshotPath));
            Assert.IsFalse(string.IsNullOrEmpty(evidence.embeddedBodyHandsOnlyScreenshotPath));
            WriteEvidence("wrist-seam-runtime.json", JsonUtility.ToJson(evidence, true));
        }

        IEnumerator DriveBilateralTwist()
        {
            UpperLimbJointAngles left = _controller.LeftCurrent;
            UpperLimbJointAngles right = _controller.RightCurrent;
            left.forearmPronationDeg = 30f;
            right.forearmPronationDeg = -30f;
            Assert.IsTrue(_controller.TrySetJointAngles(SeatedHandSide.Left, left, out _, out bool leftClamped),
                _controller.LastAdmissionError);
            Assert.IsFalse(leftClamped);
            Assert.IsTrue(_controller.TrySetJointAngles(SeatedHandSide.Right, right, out _, out bool rightClamped),
                _controller.LastAdmissionError);
            Assert.IsFalse(rightClamped);
            int frame = 0;
            while ((Mathf.Abs(_controller.LeftCurrent.forearmPronationDeg - 30f) > 0.02f ||
                    Mathf.Abs(_controller.RightCurrent.forearmPronationDeg + 30f) > 0.02f) &&
                   frame < MaximumSettleFrames)
            {
                frame++;
                yield return null;
            }
            Assert.That(_controller.LeftCurrent.forearmPronationDeg, Is.EqualTo(30f).Within(0.05f));
            Assert.That(_controller.RightCurrent.forearmPronationDeg, Is.EqualTo(-30f).Within(0.05f));
            for (int i = 0; i < 18; i++) yield return null;
        }

        static Quaternion CaptureWristRotationOffset(
            Transform bodyWrist, Transform handRoot, SeatedHandSide side)
        {
            Transform landmark = FindWristLandmark(handRoot, side);
            Assert.IsNotNull(landmark, side + " wrist landmark is missing at neutral capture.");
            return Quaternion.Inverse(bodyWrist.rotation) * landmark.rotation;
        }

        R67WristSideEvidence MeasureSeam(SeatedHandSide side, Transform embeddedHandRoot,
            Quaternion embeddedNeutralOffset, Quaternion overlayNeutralOffset)
        {
            Transform bodyWrist = side == SeatedHandSide.Left ? _body.leftWrist : _body.rightWrist;
            FirstPersonWrist overlayWrist = side == SeatedHandSide.Left
                ? _handPair.leftWrist : _handPair.rightWrist;
            ElenaWristAligner aligner = embeddedHandRoot.GetComponent<ElenaWristAligner>();
            Assert.IsNotNull(aligner, side + " embedded hand has no existing ElenaWristAligner.");
            // HealBody performed the one-time saved-avatar calibration during setup.
            // Do not call AlignNow after motion: this measurement must expose runtime drift.
            Transform marker = FindWristLandmark(embeddedHandRoot, side);
            Assert.IsNotNull(marker, side + " embedded Elena wrist landmark is missing.");
            Transform overlayMarker = FindWristLandmark(overlayWrist.visualRoot, side);
            Assert.IsNotNull(overlayMarker, side + " overlay Elena wrist landmark is missing.");
            return new R67WristSideEvidence
            {
                side = side.ToString(),
                elenaAlignerToleranceM = aligner.toleranceMeters,
                embeddedElenaWristMarkerResidualM = Vector3.Distance(marker.position, bodyWrist.position),
                embeddedElenaWristMarkerRotationOffsetDeg = Quaternion.Angle(
                    Quaternion.identity, embeddedNeutralOffset),
                embeddedElenaWristMarkerRotationDriftDeg = Quaternion.Angle(
                    bodyWrist.rotation * embeddedNeutralOffset, marker.rotation),
                embeddedElenaRootPositionResidualM = Vector3.Distance(embeddedHandRoot.position, bodyWrist.position),
                overlayWristRootPositionResidualM = Vector3.Distance(overlayWrist.transform.position, bodyWrist.position),
                overlayWristRootRotationResidualDeg = Quaternion.Angle(overlayWrist.transform.rotation, bodyWrist.rotation),
                overlayWristLandmarkPositionResidualM = Vector3.Distance(overlayMarker.position, bodyWrist.position),
                overlayWristLandmarkRotationOffsetDeg = Quaternion.Angle(
                    Quaternion.identity, overlayNeutralOffset),
                overlayWristLandmarkRotationDriftDeg = Quaternion.Angle(
                    bodyWrist.rotation * overlayNeutralOffset, overlayMarker.rotation),
                embeddedMeshRendererCount = embeddedHandRoot.GetComponentsInChildren<Renderer>(true).Length,
                overlayMeshRendererCount = overlayWrist.visualRoot.GetComponentsInChildren<Renderer>(true).Length
            };
        }

        string CaptureRuntimeScreenshot(string fileName)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return string.Empty;
            const int width = 1280;
            const int height = 720;
            Transform bodySpace = _controller.bodySpace;
            Vector3 center = ( _body.leftUpperArm.position + _body.rightUpperArm.position +
                               _body.leftWrist.position + _body.rightWrist.position) * 0.25f;
            GameObject cameraObject = new GameObject("R68 wrist-seam evidence camera");
            GameObject lightObject = new GameObject("R68 wrist-seam evidence light");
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
                Assert.That(CountForegroundPixels(image), Is.GreaterThan(100),
                    "The R68 runtime camera rendered only its clear color.");
                string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R68", "visuals"));
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory, fileName), image.EncodeToPNG());
                return Path.Combine("evidence", "R68", "visuals", fileName).Replace('\\', '/');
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

        static int CountForegroundPixels(Texture2D image)
        {
            Color32 background = image.GetPixel(0, 0);
            Color32[] pixels = image.GetPixels32();
            int count = 0;
            for (int i = 0; i < pixels.Length; i += 64)
            {
                Color32 pixel = pixels[i];
                if (Mathf.Abs(pixel.r - background.r) > 12 ||
                    Mathf.Abs(pixel.g - background.g) > 12 ||
                    Mathf.Abs(pixel.b - background.b) > 12)
                    count++;
            }
            return count;
        }

        static bool[] SaveAndHide(Renderer[] renderers)
        {
            var enabled = new bool[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
            {
                enabled[i] = renderers[i] && renderers[i].enabled;
                if (renderers[i]) renderers[i].enabled = false;
            }
            return enabled;
        }

        static void RestoreEnabled(Renderer[] renderers, bool[] enabled)
        {
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i]) renderers[i].enabled = enabled[i];
        }

        static int CountEnabledRenderers(Renderer[] renderers)
        {
            int count = 0;
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] && renderers[i].enabled)
                    count++;
            return count;
        }

        static Transform FindNamed(Transform root, string name)
        {
            foreach (Transform item in root.GetComponentsInChildren<Transform>(true))
                if (item.name == name) return item;
            return null;
        }

        static Transform FindWristLandmark(Transform root, SeatedHandSide side)
        {
            string primary = side == SeatedHandSide.Left ? "hand.L_02" : "hand.R_02";
            string secondary = side == SeatedHandSide.Left ? "hand.R_02" : "hand.L_02";
            Transform[] bones = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < bones.Length; i++)
                if (ElenaNativeRigProfile.MatchesBone(bones[i].name, primary)) return bones[i];
            for (int i = 0; i < bones.Length; i++)
                if (ElenaNativeRigProfile.MatchesBone(bones[i].name, secondary)) return bones[i];
            return null;
        }

        static float[] OpenHandControls()
        {
            var result = new float[20];
            result[3] = result[7] = result[11] = result[15] = result[19] = 0.5f;
            return result;
        }

        static void WriteEvidence(string fileName, string contents)
        {
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R68"));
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
            _bodyInstance = null;
            _handsInstance = null;
        }
    }

    [Serializable]
    public sealed class R67WristSeamEvidence
    {
        public int schemaVersion;
        public string baselineCommit;
        public string unityVersion;
        public string graphicsDeviceType;
        public bool simulatedSoftwareOnly;
        public string bodyPrefabPath;
        public string handsPrefabPath;
        public string productionPreparationOrder;
        public int skinQualityChangedRendererCount;
        public int cuffFitChangedMeshCount;
        public AvatarWristCuffFit.FitMeasurement[] cuffFitMeasurements;
        public float runtimeWristToleranceM;
        public int embeddedLeftRendererCount;
        public int embeddedRightRendererCount;
        public int overlayLeftRendererCount;
        public int overlayRightRendererCount;
        public bool embeddedHandsHiddenForFullComposition;
        public bool overlayHandsVisibleForFullComposition;
        public R67WristSideEvidence left;
        public R67WristSideEvidence right;
        public string fullCompositionScreenshotPath;
        public string embeddedBodyHandsOnlyScreenshotPath;
        public float runtimeWristRotationToleranceDeg;
        public string toleranceBasis;
    }

    [Serializable]
    public sealed class R67WristSideEvidence
    {
        public string side;
        public float elenaAlignerToleranceM;
        public float embeddedElenaWristMarkerResidualM;
        public float embeddedElenaWristMarkerRotationOffsetDeg;
        public float embeddedElenaWristMarkerRotationDriftDeg;
        public float embeddedElenaRootPositionResidualM;
        public float overlayWristRootPositionResidualM;
        public float overlayWristRootRotationResidualDeg;
        public float overlayWristLandmarkPositionResidualM;
        public float overlayWristLandmarkRotationOffsetDeg;
        public float overlayWristLandmarkRotationDriftDeg;
        public int embeddedMeshRendererCount;
        public int overlayMeshRendererCount;
    }
}
#endif
