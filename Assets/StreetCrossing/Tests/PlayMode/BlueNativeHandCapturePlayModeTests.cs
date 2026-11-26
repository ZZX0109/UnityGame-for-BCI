#if UNITY_INCLUDE_TESTS
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using StreetCrossing.Integration;
using UnityEngine;
using UnityEngine.TestTools;

namespace StreetCrossing.Tests.PlayMode
{
    /// <summary>
    /// Captures the Blue native-body hand at the same first-person camera through
    /// open, fist, and palm-flipped poses. The body relay is allowed to run through
    /// normal PlayMode frames and its activation/restoration contract is checked directly.
    /// </summary>
    public sealed class BlueNativeHandCapturePlayModeTests
    {
        const string BodyResource = "FirstPersonFullBody";
        const int CaptureWidth = 1440;
        const int CaptureHeight = 1440;

        GameObject _avatar;
        GameObject _cameraObject;
        GameObject _lightObject;
        RenderTexture _target;
        Camera _camera;
        FullBodyPoseController _poseController;
        FullBodyAppearanceController _appearance;
        StreetTrackedHands _trackedHands;
        HandRigDriver _leftDriver;
        HandRigDriver _rightDriver;
        float _oldCaptureDeltaTime;
        SkinWeights _oldSkinWeights;

        [UnityTest]
        public IEnumerator BlueNativeHandsCaptureOpenFistAndWristFlipCloseups()
        {
            _oldCaptureDeltaTime = Time.captureDeltaTime;
            _oldSkinWeights = QualitySettings.skinWeights;
            Time.captureDeltaTime = 1f / 60f;

            GameObject prefab = Resources.Load<GameObject>(BodyResource);
            Assert.IsNotNull(prefab, "The test requires the delivered FirstPersonFullBody prefab.");
            _avatar = UnityEngine.Object.Instantiate(prefab);
            _poseController = _avatar.GetComponentInChildren<FullBodyPoseController>(true);
            _appearance = _avatar.GetComponent<FullBodyAppearanceController>();
            Assert.IsNotNull(_poseController);
            Assert.IsNotNull(_appearance);

            Assert.AreEqual(2, ElenaWristAligner.HealBody(_avatar.transform),
                "Both Elena wrist anchors must be healed before building the body skin pose.");
            ApplySkinningQuality();
            Assert.IsTrue(_poseController.ApplyPose(FullBodyPoseController.PoseDesktopHandsVisible),
                "The hands must be near enough to the first-person eye for close inspection.");

            FindDrivers();
            Assert.IsTrue(_leftDriver.CacheBones());
            Assert.IsTrue(_rightDriver.CacheBones());
            Assert.AreEqual(20, _leftDriver.LastControls.Length);
            Assert.AreEqual(20, _rightDriver.LastControls.Length);

            _trackedHands = _avatar.GetComponent<StreetTrackedHands>();
            if (!_trackedHands) _trackedHands = _avatar.AddComponent<StreetTrackedHands>();
            _trackedHands.useTrackedControllerFallback = false;
            _trackedHands.Bind(_poseController, null);

            SkinnedMeshRenderer realisticBody = FindBodyRenderer();
            Assert.IsNotNull(realisticBody, "The delivered realistic Body renderer must remain available.");
            Mesh realisticBodyMesh = realisticBody.sharedMesh;
            Transform[] nativeDigits = FindNativeDigitBones();
            Assert.AreEqual(30, nativeDigits.Length,
                "The original 53-bone avatar skeleton must expose 30 native digit bones before the Blue handover.");
            Quaternion[] realisticNativePose = SnapshotLocalRotations(nativeDigits);
            Renderer[] elenaRenderers = _leftDriver.GetComponentsInChildren<Renderer>(true)
                .Concat(_rightDriver.GetComponentsInChildren<Renderer>(true)).Distinct().ToArray();
            bool[] realisticElenaVisibility = elenaRenderers.Select(renderer => renderer.forceRenderingOff).ToArray();

            FirstPersonVisibility visibility = _avatar.GetComponent<FirstPersonVisibility>();
            Assert.IsNotNull(visibility);
            visibility.SetFirstPerson(true);
            _appearance.SetMode(FullBodyAppearanceMode.Blue);
            Assert.AreEqual(FullBodyAppearanceMode.Blue, _appearance.Mode);

            // Let any continuous native-body finger relay observe a real frame after
            // the same Blue-mode transition used by the application.
            yield return null;
            yield return null;

            AssertBlueBodyAndHiddenElenaRenderers();
            ContinuousBlueBody continuousBody = _appearance.ContinuousBody;
            Assert.IsNotNull(continuousBody,
                "Blue mode must prepare the Blue-only continuous body component on this avatar.");
            Assert.IsTrue(continuousBody.IsPrepared, continuousBody.LastFailure);
            Assert.IsTrue(continuousBody.IsActive, "Blue mode must replace the open forearm cap with its native hand mesh.");
            Assert.AreEqual(30, continuousBody.DrivenFingerCount,
                "All 15 native finger bones per side must be driven while Blue is active.");
            Mesh generatedBlueMesh = Resources.Load<Mesh>(ContinuousBlueBody.MeshResourcePath);
            Assert.IsNotNull(generatedBlueMesh, "The Blue mesh must be built into Resources for the player.");
            Assert.AreSame(generatedBlueMesh, continuousBody.BodyRenderer.sharedMesh,
                "The active Body renderer must use the generated continuous native-hand mesh.");
            Assert.AreNotSame(realisticBodyMesh, continuousBody.BodyRenderer.sharedMesh,
                "Blue mode must replace the realistic handless mesh while preserving it for restoration.");

            Camera camera = CreateEyeCamera();
            CreateCameraFacingLight(camera.transform);
            Quaternion openPalm = _avatar.transform.rotation *
                Quaternion.LookRotation(_avatar.transform.up, -_avatar.transform.forward);
            Quaternion flippedPalm = _avatar.transform.rotation *
                Quaternion.LookRotation(_avatar.transform.up, _avatar.transform.forward);

            _leftDriver.SetControls(PoseLibrary.OpenPose(_leftDriver));
            _rightDriver.SetControls(PoseLibrary.OpenPose(_rightDriver));
            ApplyPalmFrames(openPalm);
            yield return CaptureAfterFrames(camera, "01-open.png");
            Quaternion[] openNativePose = SnapshotLocalRotations(nativeDigits);
            Quaternion leftOpenWrist = _poseController.leftWrist.rotation;
            Quaternion rightOpenWrist = _poseController.rightWrist.rotation;

            _leftDriver.SetControls(PoseLibrary.FistPose(_leftDriver));
            _rightDriver.SetControls(PoseLibrary.FistPose(_rightDriver));
            ApplyPalmFrames(openPalm);
            yield return CaptureAfterFrames(camera, "02-fist.png");
            Quaternion[] fistNativePose = SnapshotLocalRotations(nativeDigits);
            AssertNativePoseMovement(nativeDigits, openNativePose, fistNativePose);

            _leftDriver.SetControls(PoseLibrary.OpenPose(_leftDriver));
            _rightDriver.SetControls(PoseLibrary.OpenPose(_rightDriver));
            ApplyPalmFrames(flippedPalm);
            yield return CaptureAfterFrames(camera, "03-wrist-flip.png");
            Assert.Greater(Quaternion.Angle(leftOpenWrist, _poseController.leftWrist.rotation), 120f,
                "A palm flip must rotate the left body wrist through a clear pronation/supination change.");
            Assert.Greater(Quaternion.Angle(rightOpenWrist, _poseController.rightWrist.rotation), 120f,
                "A palm flip must rotate the right body wrist through a clear pronation/supination change.");

            _appearance.SetMode(FullBodyAppearanceMode.Realistic);
            Assert.AreEqual(FullBodyAppearanceMode.Realistic, _appearance.Mode);
            Assert.IsFalse(continuousBody.IsActive, "Leaving Blue must release the continuous native-hand mesh.");
            Assert.AreSame(realisticBodyMesh, realisticBody.sharedMesh,
                "Leaving Blue must restore the exact original Realistic mesh.");
            Assert.AreEqual(0, continuousBody.DrivenFingerCount,
                "Native finger follow must stop when the component is deactivated.");
            for (int i = 0; i < elenaRenderers.Length; i++)
                Assert.AreEqual(realisticElenaVisibility[i], elenaRenderers[i].forceRenderingOff,
                    "Elena renderer visibility must be restored exactly on Realistic transition: " + elenaRenderers[i].name);
            for (int i = 0; i < nativeDigits.Length; i++)
                Assert.LessOrEqual(Quaternion.Angle(realisticNativePose[i], nativeDigits[i].localRotation), 0.01f,
                    "Native digit local rotation must restore exactly on Realistic transition: " + nativeDigits[i].name);

            TestContext.WriteLine("Blue native-hand captures: {0}", CaptureDirectory());
            TestContext.WriteLine("Blue renderer set: {0}", string.Join(", ",
                _appearance.BlueSkinRenderers.Where(renderer => renderer)
                    .Select(renderer => renderer.name + "/" + (renderer is SkinnedMeshRenderer skin && skin.sharedMesh
                        ? skin.sharedMesh.name : "no-mesh"))));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_appearance && _appearance.Mode == FullBodyAppearanceMode.Blue)
                _appearance.SetMode(FullBodyAppearanceMode.Realistic);
            if (_target)
            {
                _target.Release();
                UnityEngine.Object.Destroy(_target);
            }
            if (_cameraObject) UnityEngine.Object.Destroy(_cameraObject);
            if (_lightObject) UnityEngine.Object.Destroy(_lightObject);
            if (_avatar) UnityEngine.Object.Destroy(_avatar);
            Time.captureDeltaTime = _oldCaptureDeltaTime;
            QualitySettings.skinWeights = _oldSkinWeights;
            yield return null;
        }

        void ApplySkinningQuality()
        {
            QualitySettings.skinWeights = SkinWeights.FourBones;
            foreach (SkinnedMeshRenderer renderer in _avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                renderer.quality = SkinQuality.Bone4;

            AvatarSkinQuality skinQuality = _avatar.GetComponent<AvatarSkinQuality>();
            if (!skinQuality) skinQuality = _avatar.AddComponent<AvatarSkinQuality>();
            skinQuality.Apply();

            AvatarWristCuffFit cuffFit = _avatar.GetComponent<AvatarWristCuffFit>();
            if (!cuffFit) cuffFit = _avatar.AddComponent<AvatarWristCuffFit>();
            cuffFit.Apply();
        }

        void FindDrivers()
        {
            foreach (HandRigDriver driver in _avatar.GetComponentsInChildren<HandRigDriver>(true))
            {
                if (!driver) continue;
                if (driver.IsMirrored) _leftDriver = driver;
                else _rightDriver = driver;
            }
            Assert.IsNotNull(_leftDriver, "The left Elena driver must remain active in Blue mode.");
            Assert.IsNotNull(_rightDriver, "The right Elena driver must remain active in Blue mode.");
        }

        void AssertBlueBodyAndHiddenElenaRenderers()
        {
            AvatarVisualStyle style = _avatar.GetComponent<AvatarVisualStyle>();
            Assert.IsNotNull(style);
            Assert.IsTrue(style.IsBlueApplied, "Blue appearance must be applied before rendering.");

            Renderer[] blueBody = _appearance.BlueSkinRenderers.Where(renderer => renderer &&
                (renderer.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 (renderer is SkinnedMeshRenderer skin && skin.sharedMesh &&
                  skin.sharedMesh.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0))).ToArray();
            Assert.Greater(blueBody.Length, 0, "The unified native hand body must be included in the Blue skin set.");

            foreach (HandRigDriver driver in new[] { _leftDriver, _rightDriver })
            {
                Assert.IsTrue(driver.gameObject.activeInHierarchy,
                    "The Elena rig must remain active as the tracked pose source.");
                Assert.IsTrue(driver.enabled, "The Elena driver must remain enabled while its mesh is hidden.");
                SkinnedMeshRenderer hand = driver.GetComponentInChildren<SkinnedMeshRenderer>(true);
                Assert.IsNotNull(hand);
                Assert.IsTrue(!hand.enabled || hand.forceRenderingOff,
                    "Blue native hands must render from the unified body, not the separate Elena mesh.");
            }
        }

        SkinnedMeshRenderer FindBodyRenderer()
        {
            return _avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(renderer => renderer && renderer.name == "Body");
        }

        Transform[] FindNativeDigitBones()
        {
            var matches = new List<Transform>();
            foreach (Transform transform in _avatar.GetComponentsInChildren<Transform>(true))
                if (IsNativeDigitName(transform.name))
                    matches.Add(transform);
            return matches.ToArray();
        }

        static bool IsNativeDigitName(string name)
        {
            string[] fingers = { "thumb", "index", "middle", "ring", "pinky" };
            string[] sides = { "_l", "_r" };
            foreach (string finger in fingers)
                for (int segment = 1; segment <= 3; segment++)
                    foreach (string side in sides)
                        if (name == finger + "_0" + segment + side)
                            return true;
            return false;
        }

        void ApplyPalmFrames(Quaternion frame)
        {
            Assert.IsTrue(_trackedHands.ApplyTrackedPalmOrientation(SeatedHandSide.Left, frame));
            Assert.IsTrue(_trackedHands.ApplyTrackedPalmOrientation(SeatedHandSide.Right, frame));
        }

        IEnumerator CaptureAfterFrames(Camera camera, string filename)
        {
            // Give the runtime body relay the same player-loop opportunity it gets
            // during normal tracking before taking a still image.
            yield return null;
            yield return null;
            Capture(camera, Path.Combine(CaptureDirectory(), filename));
        }

        void Capture(Camera camera, string path)
        {
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(CaptureWidth, CaptureHeight, TextureFormat.RGBA32, false);
            try
            {
                camera.Render();
                RenderTexture.active = _target;
                image.ReadPixels(new Rect(0, 0, CaptureWidth, CaptureHeight), 0, 0, false);
                image.Apply(false, false);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.Destroy(image);
            }
            Assert.Greater(new FileInfo(path).Length, 1024,
                "Each native-body pose capture must contain a rendered image.");
            TestContext.WriteLine("native Blue hand capture: {0}", path);
        }

        Camera CreateEyeCamera()
        {
            Transform eyeCenter = _avatar.transform.Find("BodyRoot/EyeCenter");
            Assert.IsNotNull(eyeCenter, "The first-person camera anchor must be present.");
            _cameraObject = new GameObject("Blue Native Hand Eye Camera");
            _camera = _cameraObject.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.035f, 0.045f, 0.065f, 1f);
            _camera.fieldOfView = 62f;
            _camera.nearClipPlane = 0.005f;
            _camera.farClipPlane = 5f;
            _camera.aspect = 1f;
            Vector3 target = (_leftDriver.transform.position + _rightDriver.transform.position) * 0.5f;
            _camera.transform.SetPositionAndRotation(eyeCenter.position,
                Quaternion.LookRotation(target - eyeCenter.position, _avatar.transform.up));
            _target = new RenderTexture(CaptureWidth, CaptureHeight, 24,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = "Blue Native Hands RenderTexture",
                antiAliasing = 1,
                useMipMap = false,
                autoGenerateMips = false
            };
            _camera.targetTexture = _target;
            TestContext.WriteLine("native Blue camera position={0}, forward={1}, FOV={2:F1}",
                _camera.transform.position, _camera.transform.forward, _camera.fieldOfView);
            return _camera;
        }

        void CreateCameraFacingLight(Transform camera)
        {
            _lightObject = new GameObject("Blue Native Hand Camera Light");
            _lightObject.transform.position = camera.position;
            Light light = _lightObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = Color.white;
            light.intensity = 1.5f;
            light.range = 4f;
        }

        static Quaternion[] SnapshotLocalRotations(Transform[] bones)
        {
            return bones.Select(bone => bone.localRotation).ToArray();
        }

        static void AssertNativePoseMovement(Transform[] bones, Quaternion[] open, Quaternion[] fist)
        {
            var changes = new Dictionary<string, float>();
            int moved = 0;
            float total = 0f;
            float maximum = 0f;
            for (int i = 0; i < bones.Length; i++)
            {
                float angle = Quaternion.Angle(open[i], fist[i]);
                changes[bones[i].name] = angle;
                if (angle > 1f) moved++;
                total += angle;
                maximum = Mathf.Max(maximum, angle);
            }
            TestContext.WriteLine("native digit pose delta: moved={0}/{1} (>1deg), mean={2:F1}deg, max={3:F1}deg",
                moved, bones.Length, total / Mathf.Max(1, bones.Length), maximum);

            foreach (string side in new[] { "_l", "_r" })
            foreach (string finger in new[] { "thumb", "index", "middle", "ring", "pinky" })
            {
                int changedSegments = 0;
                for (int segment = 1; segment <= 3; segment++)
                    if (changes.TryGetValue(finger + "_0" + segment + side, out float angle) && angle > 1f)
                        changedSegments++;
                Assert.GreaterOrEqual(changedSegments, 2,
                    $"The fist pose must reach at least two native {finger} phalanges on side {side}.");
            }
        }

        static string CaptureDirectory()
        {
            return Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                "BuildOutput", "BlueNativeHands-20261126");
        }
    }
}
#endif
