#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using StreetCrossing.Integration;

namespace StreetCrossing.Tests.EditMode
{
    /// <summary>
    /// Captures the same close first-person open-hand pose with only the Elena hand
    /// meshes, only the avatar body skin, and both combined. This isolates which
    /// skinned surface creates the visible wrist flare in the PICO screenshots.
    /// </summary>
    public sealed class PicoWristCuffIsolationCaptureTests
    {
        const string FullBodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const int CaptureWidth = 1440;
        const int CaptureHeight = 1440;

        GameObject _instance;
        GameObject _cameraObject;
        GameObject _lightObject;
        RenderTexture _target;
        SkinWeights _originalSkinWeights;

        [SetUp]
        public void SetUp()
        {
            _originalSkinWeights = QualitySettings.skinWeights;
        }

        [TearDown]
        public void TearDown()
        {
            if (_instance)
            {
                AvatarVisualStyle visualStyle = _instance.GetComponent<AvatarVisualStyle>();
                if (visualStyle)
                {
                    visualStyle.TrySetBlueMode(false);
                    MethodInfo cleanupStyle = typeof(AvatarVisualStyle).GetMethod("OnDestroy",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    cleanupStyle?.Invoke(visualStyle, null);
                }

                FullBodyAppearanceController appearance = _instance.GetComponent<FullBodyAppearanceController>();
                if (appearance)
                    appearance.SetMode(FullBodyAppearanceMode.Realistic);

                AvatarWristCuffFit fitter = _instance.GetComponent<AvatarWristCuffFit>();
                if (fitter)
                {
                    MethodInfo cleanup = typeof(AvatarWristCuffFit).GetMethod("OnDestroy",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    cleanup?.Invoke(fitter, null);
                }
            }

            if (_target)
            {
                _target.Release();
                UnityEngine.Object.DestroyImmediate(_target);
            }
            if (_cameraObject) UnityEngine.Object.DestroyImmediate(_cameraObject);
            if (_lightObject) UnityEngine.Object.DestroyImmediate(_lightObject);
            if (_instance) UnityEngine.Object.DestroyImmediate(_instance);
            QualitySettings.skinWeights = _originalSkinWeights;
        }

        [Test]
        public void CaptureSamePoseHandOnlyBodyOnlyAndComposite()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab, "The wrist isolation capture needs the delivered full-body prefab.");
            _instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            Assert.IsNotNull(_instance);

            FullBodyPoseController controller = _instance.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(controller);
            Assert.AreEqual(2, ElenaWristAligner.HealBody(_instance.transform),
                "Both Elena wrist pivots must align to the body wrist bones before capture.");
            HandRigDriver[] drivers = controller.GetComponentsInChildren<HandRigDriver>(true);
            Assert.AreEqual(2, drivers.Length);
            HandRigDriver leftDriver = FindDriver(drivers, true);
            HandRigDriver rightDriver = FindDriver(drivers, false);
            Assert.IsNotNull(leftDriver);
            Assert.IsNotNull(rightDriver);
            SkinnedMeshRenderer leftHand = leftDriver.GetComponentInChildren<SkinnedMeshRenderer>(true);
            SkinnedMeshRenderer rightHand = rightDriver.GetComponentInChildren<SkinnedMeshRenderer>(true);
            SkinnedMeshRenderer bodySkin = FindBodySkin(_instance.transform);
            Assert.IsNotNull(leftHand);
            Assert.IsNotNull(rightHand);
            Assert.IsNotNull(bodySkin, "The original Body skin renderer must be available for isolation.");

            // Match player initialization: pin four-bone skinning and fit the neutral,
            // healed wrist meshes before any desktop or tracked pose is applied.
            SkinnedMeshRenderer[] allSkinned = _instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (SkinnedMeshRenderer renderer in allSkinned)
                renderer.quality = SkinQuality.Bone4;
            QualitySettings.skinWeights = SkinWeights.FourBones;
            AvatarSkinQuality skinQuality = _instance.GetComponent<AvatarSkinQuality>();
            if (!skinQuality) skinQuality = _instance.AddComponent<AvatarSkinQuality>();
            skinQuality.Apply();
            AvatarWristCuffFit fitter = _instance.GetComponent<AvatarWristCuffFit>();
            if (!fitter) fitter = _instance.AddComponent<AvatarWristCuffFit>();
            fitter.Apply();

            Assert.IsTrue(controller.ApplyPose(FullBodyPoseController.PoseDesktopHandsVisible),
                "The fixed desktop-visible pose places the hands at first-person viewing distance.");
            StreetTrackedHands trackedHands = _instance.GetComponent<StreetTrackedHands>();
            if (!trackedHands) trackedHands = _instance.AddComponent<StreetTrackedHands>();
            trackedHands.Bind(controller, null);
            // Fingers point up and the palms face back toward the eye camera, as in
            // the user's close PICO captures. Both sides receive the same world frame.
            Quaternion visiblePalmFrame = controller.transform.rotation *
                Quaternion.LookRotation(Vector3.up, Vector3.back);
            Assert.IsTrue(trackedHands.ApplyTrackedPalmOrientation(SeatedHandSide.Left, visiblePalmFrame));
            Assert.IsTrue(trackedHands.ApplyTrackedPalmOrientation(SeatedHandSide.Right, visiblePalmFrame));

            // Use the same generated blue outline material on the exact skin surfaces
            // being isolated; prefab OnEnable is intentionally absent in EditMode.
            AvatarVisualStyle visualStyle = _instance.GetComponent<AvatarVisualStyle>();
            if (!visualStyle) visualStyle = _instance.AddComponent<AvatarVisualStyle>();
            visualStyle.targets = new Renderer[] { bodySkin, leftHand, rightHand };
            Assert.IsTrue(visualStyle.TrySetBlueMode(true),
                "The same translucent blue skin style used by PICO must be available for capture.");

            Camera camera = CreateEyeCamera(controller, leftHand.transform, rightHand.transform);
            Light keyLight = CreateCameraFacingLight(camera.transform);
            TestContext.WriteLine("wrist-isolation camera at EyeCenter: pos={0}, forward={1}, " +
                "FOV={2:F1}, palmFrameEuler={3}",
                Format(camera.transform.position), Format(camera.transform.forward),
                camera.fieldOfView, Format(visiblePalmFrame.eulerAngles));
            TestContext.WriteLine("wrist-isolation renderers: Body={0} mesh={1} bounds={2}; " +
                "LeftHand={3} mesh={4} bounds={5}; RightHand={6} mesh={7} bounds={8}",
                bodySkin.name, bodySkin.sharedMesh.name, Format(bodySkin.bounds.size),
                leftHand.name, leftHand.sharedMesh.name, Format(leftHand.bounds.size),
                rightHand.name, rightHand.sharedMesh.name, Format(rightHand.bounds.size));
            TestContext.WriteLine("wrist-isolation lighting: {0} intensity={1:F2}; fit measurements={2}",
                keyLight.name, keyLight.intensity,
                _instance.GetComponent<AvatarWristCuffFit>().Measurements.Count);

            Renderer[] renderers = _instance.GetComponentsInChildren<Renderer>(true);
            var handSet = new HashSet<Renderer> { leftHand, rightHand };
            var bodySet = new HashSet<Renderer> { bodySkin };
            string output = Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                "BuildOutput", "WristCuffIsolation-20261126");
            Directory.CreateDirectory(output);

            RenderersOnly(renderers, handSet);
            Capture(camera, Path.Combine(output, "01-hand-only.png"));
            TestContext.WriteLine("capture hand-only: " + leftHand.name + " + " + rightHand.name);

            RenderersOnly(renderers, bodySet);
            Capture(camera, Path.Combine(output, "02-body-only.png"));
            TestContext.WriteLine("capture body-only: " + bodySkin.name);

            var compositeSet = new HashSet<Renderer>(handSet);
            compositeSet.Add(bodySkin);
            RenderersOnly(renderers, compositeSet);
            Capture(camera, Path.Combine(output, "03-composite.png"));
            TestContext.WriteLine("capture composite: " + bodySkin.name + " + " +
                leftHand.name + " + " + rightHand.name);
            TestContext.WriteLine("wrist-isolation image directory: " + output);
        }

        Camera CreateEyeCamera(FullBodyPoseController controller, Transform leftHand, Transform rightHand)
        {
            Transform eyes = _instance.transform.Find("BodyRoot/EyeCenter");
            Assert.IsNotNull(eyes, "The first-person camera anchor must be BodyRoot/EyeCenter.");
            _cameraObject = new GameObject("WristIsolation Eye Camera");
            Camera camera = _cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.035f, 0.045f, 0.065f, 1f);
            camera.fieldOfView = 62f;
            camera.nearClipPlane = 0.005f;
            camera.farClipPlane = 5f;
            camera.aspect = 1f;
            Vector3 target = (leftHand.position + rightHand.position) * 0.5f;
            camera.transform.SetPositionAndRotation(eyes.position,
                Quaternion.LookRotation(target - eyes.position, controller.transform.up));
            _target = new RenderTexture(CaptureWidth, CaptureHeight, 24,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = "WristIsolation RenderTexture",
                antiAliasing = 1,
                useMipMap = false,
                autoGenerateMips = false
            };
            camera.targetTexture = _target;
            return camera;
        }

        Light CreateCameraFacingLight(Transform camera)
        {
            _lightObject = new GameObject("WristIsolation Camera Light");
            _lightObject.transform.position = camera.position;
            Light light = _lightObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = Color.white;
            light.intensity = 1.5f;
            light.range = 4f;
            return light;
        }

        void Capture(Camera camera, string path)
        {
            RenderTexture previous = RenderTexture.active;
            Texture2D pixels = new Texture2D(CaptureWidth, CaptureHeight, TextureFormat.RGBA32, false);
            try
            {
                camera.Render();
                RenderTexture.active = _target;
                pixels.ReadPixels(new Rect(0, 0, CaptureWidth, CaptureHeight), 0, 0, false);
                pixels.Apply(false, false);
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(pixels);
            }
            Assert.Greater(new FileInfo(path).Length, 1024,
                "The isolation capture must contain a rendered image, not an empty file.");
        }

        static void RenderersOnly(Renderer[] renderers, HashSet<Renderer> visible)
        {
            foreach (Renderer renderer in renderers)
            {
                if (!renderer) continue;
                bool show = visible.Contains(renderer);
                renderer.enabled = show;
                renderer.forceRenderingOff = !show;
            }
        }

        static HandRigDriver FindDriver(HandRigDriver[] drivers, bool left)
        {
            foreach (HandRigDriver driver in drivers)
                if (driver && driver.IsMirrored == left) return driver;
            return null;
        }

        static SkinnedMeshRenderer FindBodySkin(Transform root)
        {
            foreach (SkinnedMeshRenderer renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (renderer && string.Equals(renderer.gameObject.name, "Body", StringComparison.Ordinal))
                    return renderer;
            return null;
        }

        static string Format(Vector3 value) => "(" + value.x.ToString("F3") + "," +
            value.y.ToString("F3") + "," + value.z.ToString("F3") + ")";
    }
}
#endif
