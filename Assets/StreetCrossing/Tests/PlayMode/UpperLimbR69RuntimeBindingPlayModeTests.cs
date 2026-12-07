using System.Collections;
using System.IO;
using System.Text;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using StreetCrossing.Integration;
using StreetCrossing.Player;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace StreetCrossing.Tests.PlayMode
{
    public sealed class UpperLimbR69RuntimeBindingPlayModeTests
    {
        const string SceneName = "StreetCrossingScene";
        const float PositionToleranceM = 0.001f;

        [UnityTest]
        public IEnumerator ShippingSceneUsesOneExistingHostRouterAndDrivesBothBodyArms()
        {
            // The Test Runner may have started with the project build scene already
            // loaded, or may leave the runtime bootstrap from its previous test scene.
            // Reloading the shipping scene proves its serialized prefab reference.
            StreetCrossingFullBodyBinding[] oldBindings =
                Object.FindObjectsOfType<StreetCrossingFullBodyBinding>(true);
            for (int i = 0; i < oldBindings.Length; i++)
                if (oldBindings[i]) Object.Destroy(oldBindings[i].gameObject);
            yield return null;

            AsyncOperation load = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            Assert.IsNotNull(load, "The StreetCrossing build scene could not be loaded.");
            yield return load;

            StreetCrossingFullBodyBinding binding = null;
            for (int frame = 0; frame < 180; frame++)
            {
                binding = Object.FindObjectOfType<StreetCrossingFullBodyBinding>();
                if (binding && binding.IsWired && binding.IsUpperLimbRuntimeReady)
                    break;
                yield return null;
            }

            Assert.IsNotNull(binding, "The shipping scene did not load its serialized full-body binding.");
            Assert.IsTrue(binding.enableUpperLimbRuntime);
            Assert.IsNotNull(binding.upperLimbHandsPrefab,
                "The shipping scene must serialize the existing FirstPersonHands prefab reference.");
            Assert.AreEqual("FirstPersonHands", binding.upperLimbHandsPrefab.name);
            Assert.IsTrue(binding.IsWired);
            Assert.IsTrue(binding.IsUpperLimbRuntimeReady,
                binding.UpperLimbController ? binding.UpperLimbController.LastAdmissionError : "Controller missing.");

            PedestrianPlayerController player = Object.FindObjectOfType<PedestrianPlayerController>();
            Assert.IsNotNull(player);
            Assert.IsNotNull(player.View);
            Assert.IsNotNull(binding.BodyInstance);
            Assert.IsNotNull(binding.UpperLimbHandsInstance);
            Assert.IsNotNull(binding.Adapter);
            Assert.IsFalse(binding.Adapter.gesturePosesEnabled,
                "Gesture pose mapping must not compete with the bilateral arm controller.");

            VirtualHandHost[] hosts = binding.PlayerRoot.GetComponentsInChildren<VirtualHandHost>(true);
            HandInputRouter[] routers = binding.PlayerRoot.GetComponentsInChildren<HandInputRouter>(true);
            Assert.AreEqual(1, hosts.Length, "The Game03 player must reuse one existing hand host.");
            Assert.AreEqual(1, routers.Length, "The Game03 player must reuse one existing hand router.");
            Assert.AreSame(hosts[0], binding.UpperLimbHandsInstance.GetComponent<VirtualHandHost>());
            Assert.AreSame(routers[0], hosts[0].inputRouter);
            Assert.AreEqual(1, binding.BodyInstance.GetComponentsInChildren<FullBodyPoseController>(true).Length);
            Assert.AreEqual(1, binding.BodyInstance.GetComponents<BilateralUpperLimbController>().Length);

            BilateralUpperLimbController controller = binding.UpperLimbController;
            FullBodyPoseController body = controller.bodyController;
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));

            Transform leftUpper = body.leftUpperArm;
            Transform leftElbow = body.leftElbow;
            Transform leftWrist = body.leftWrist;
            Transform rightUpper = body.rightUpperArm;
            Transform rightElbow = body.rightElbow;
            Transform rightWrist = body.rightWrist;
            Vector3 leftWristBefore = leftWrist.position;
            Vector3 rightUpperBeforeLeftMove = rightUpper.position;
            Vector3 rightElbowBeforeLeftMove = rightElbow.position;
            Vector3 rightWristBeforeLeftMove = rightWrist.position;

            UpperLimbJointAngles leftTarget = controller.LeftCurrent;
            leftTarget.shoulderFlexionDeg += 24f;
            leftTarget.shoulderAbductionDeg += 8f;
            leftTarget.elbowFlexionDeg += 12f;
            Assert.IsTrue(controller.TrySetJointAngles(
                SeatedHandSide.Left, leftTarget, out _, out _), controller.LastAdmissionError);
            for (int frame = 0; frame < 90; frame++) yield return null;

            float leftWristMoveM = Vector3.Distance(leftWrist.position, leftWristBefore);
            float rightDriftDuringLeftMoveM = Vector3.Distance(rightWrist.position, rightWristBeforeLeftMove);
            float leftUpperLengthErrorM = Mathf.Abs(
                Vector3.Distance(leftUpper.position, leftElbow.position) - leftGeometry.upperArmLengthM);
            float leftForearmLengthErrorM = Mathf.Abs(
                Vector3.Distance(leftElbow.position, leftWrist.position) - leftGeometry.forearmLengthM);
            Assert.That(leftWristMoveM, Is.GreaterThan(0.01f));
            Assert.That(Vector3.Distance(rightUpper.position, rightUpperBeforeLeftMove), Is.LessThan(PositionToleranceM));
            Assert.That(Vector3.Distance(rightElbow.position, rightElbowBeforeLeftMove), Is.LessThan(PositionToleranceM));
            Assert.That(rightDriftDuringLeftMoveM, Is.LessThan(PositionToleranceM));
            Assert.That(leftUpperLengthErrorM, Is.LessThan(PositionToleranceM));
            Assert.That(leftForearmLengthErrorM, Is.LessThan(PositionToleranceM));

            Vector3 leftUpperBeforeRightMove = leftUpper.position;
            Vector3 leftElbowBeforeRightMove = leftElbow.position;
            Vector3 leftWristBeforeRightMove = leftWrist.position;
            Vector3 rightWristBefore = rightWrist.position;
            UpperLimbJointAngles rightTarget = controller.RightCurrent;
            rightTarget.shoulderFlexionDeg += 22f;
            rightTarget.shoulderAbductionDeg -= 7f;
            rightTarget.elbowFlexionDeg += 10f;
            Assert.IsTrue(controller.TrySetJointAngles(
                SeatedHandSide.Right, rightTarget, out _, out _), controller.LastAdmissionError);
            for (int frame = 0; frame < 90; frame++) yield return null;

            float rightWristMoveM = Vector3.Distance(rightWrist.position, rightWristBefore);
            float leftDriftDuringRightMoveM = Vector3.Distance(leftWrist.position, leftWristBeforeRightMove);
            float rightUpperLengthErrorM = Mathf.Abs(
                Vector3.Distance(rightUpper.position, rightElbow.position) - rightGeometry.upperArmLengthM);
            float rightForearmLengthErrorM = Mathf.Abs(
                Vector3.Distance(rightElbow.position, rightWrist.position) - rightGeometry.forearmLengthM);
            Assert.That(rightWristMoveM, Is.GreaterThan(0.01f));
            Assert.That(Vector3.Distance(leftUpper.position, leftUpperBeforeRightMove), Is.LessThan(PositionToleranceM));
            Assert.That(Vector3.Distance(leftElbow.position, leftElbowBeforeRightMove), Is.LessThan(PositionToleranceM));
            Assert.That(leftDriftDuringRightMoveM, Is.LessThan(PositionToleranceM));
            Assert.That(rightUpperLengthErrorM, Is.LessThan(PositionToleranceM));
            Assert.That(rightForearmLengthErrorM, Is.LessThan(PositionToleranceM));

            // Move both controlled wrists into a forward workspace for runtime
            // screenshots; this remains API-driven joint input, not a recorded animation.
            leftTarget = controller.LeftCurrent;
            leftTarget.shoulderFlexionDeg = 75f;
            leftTarget.shoulderAbductionDeg = 15f;
            leftTarget.elbowFlexionDeg = 70f;
            rightTarget = controller.RightCurrent;
            rightTarget.shoulderFlexionDeg = 75f;
            rightTarget.shoulderAbductionDeg = -15f;
            rightTarget.elbowFlexionDeg = 70f;
            Assert.IsTrue(controller.TrySetJointAngles(
                SeatedHandSide.Left, leftTarget, out _, out bool leftWasClamped), controller.LastAdmissionError);
            Assert.IsFalse(leftWasClamped);
            Assert.IsTrue(controller.TrySetJointAngles(
                SeatedHandSide.Right, rightTarget, out _, out bool rightWasClamped), controller.LastAdmissionError);
            Assert.IsFalse(rightWasClamped);
            for (int frame = 0; frame < 120; frame++) yield return null;

            Renderer[] embedded = GetEmbeddedHandRenderers(binding.BodyInstance.transform);
            Renderer[] overlay = binding.UpperLimbHandsInstance.GetComponentsInChildren<Renderer>(true);
            Assert.AreEqual(0, CountEnabled(embedded),
                "First-person mode should show the existing overlay hands and hide body-embedded duplicates.");
            Assert.Greater(CountEnabled(overlay), 0);
            Assert.IsNotNull(binding.DesktopShowcase);
            Assert.IsTrue(binding.DesktopShowcase.enabled);
            Assert.IsTrue(binding.DesktopShowcase.leftHand.transform.IsChildOf(binding.UpperLimbHandsInstance.transform),
                "The existing desktop hand actions must target the visible overlay in first-person mode.");
            binding.ToggleFirstPerson();
            Assert.Greater(CountEnabled(embedded), 0);
            Assert.AreEqual(0, CountEnabled(overlay),
                "With no routed hand input, external body mode should show only the embedded hands.");
            Assert.IsTrue(binding.DesktopShowcase.leftHand.transform.IsChildOf(binding.BodyInstance.transform),
                "The existing desktop hand actions must follow the visible embedded hand layer.");
            string externalScreenshot = CaptureRuntimeComposition(
                binding, "evidence/R69/visuals/streetcrossing-external-body-hands.png");
            binding.ToggleFirstPerson();
            Assert.AreEqual(0, CountEnabled(embedded));
            Assert.Greater(CountEnabled(overlay), 0);
            Assert.IsTrue(binding.DesktopShowcase.leftHand.transform.IsChildOf(binding.UpperLimbHandsInstance.transform));

            var handPair = binding.UpperLimbHandsInstance.GetComponent<ControllerHandPair>();
            Assert.IsNotNull(handPair);

            var provider = binding.UpperLimbHandsInstance.GetComponent<UpperLimbHandPoseProvider>();
            Assert.IsNotNull(provider);
            float[] leftControls = new float[20];
            leftControls[5] = 0.92f;
            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Left, leftControls));
            for (int i = 0; i < 3; i++) yield return null;
            Assert.AreSame(provider, routers[0].ActiveProviderLeft);
            Assert.AreNotSame(provider, routers[0].ActiveProviderRight,
                "A left-only finger source must not capture the other hand.");
            float wristHandResidualM = Vector3.Distance(handPair.leftWrist.transform.position, leftWrist.position);
            Assert.That(wristHandResidualM, Is.LessThan(PositionToleranceM));

            float[] rightControls = new float[20];
            rightControls[5] = 0.92f;
            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Right, rightControls));
            for (int i = 0; i < 3; i++) yield return null;
            Assert.AreSame(provider, routers[0].ActiveProviderRight);
            float rightWristHandResidualM = Vector3.Distance(handPair.rightWrist.transform.position, rightWrist.position);
            Assert.That(rightWristHandResidualM, Is.LessThan(PositionToleranceM));
            Assert.IsTrue(controller.TryGetMotionFrame(SeatedHandSide.Left, out UpperLimbMotionFrame motion));
            Assert.IsTrue(motion.isValid);
            Assert.Greater(motion.epoch, 0);
            Assert.Greater(motion.revision, 0);
            Assert.AreEqual(0, CountEnabled(embedded),
                "First-person mode should show the existing overlay hands and hide body-embedded duplicates.");
            Assert.Greater(CountEnabled(overlay), 0);
            Assert.IsFalse(binding.DesktopShowcase.enabled,
                "The direct showcase writer should yield while the shared router has accepted an input source.");

            string firstPersonScreenshot = CaptureRuntimeComposition(
                binding, "evidence/R69/visuals/streetcrossing-first-person-overlay-hands.png");
            string playerCameraScreenshot = CapturePlayerView(
                player.View, "evidence/R69/visuals/streetcrossing-player-camera-hands.png");
            Assert.IsFalse(string.IsNullOrEmpty(externalScreenshot),
                "The external full-body runtime composition was not captured.");
            Assert.IsFalse(string.IsNullOrEmpty(firstPersonScreenshot),
                "The first-person overlay-hand runtime composition was not captured.");
            Assert.IsFalse(string.IsNullOrEmpty(playerCameraScreenshot),
                "The actual player camera view was not captured.");

            var evidence = new R69RuntimeEvidence
            {
                schemaVersion = 1,
                baselineCommit = "6a0d1507e856923a34f040dc2c90af51588265b0",
                scenePath = "Assets/StreetCrossing/Scenes/StreetCrossingScene.unity",
                bodyPrefabPath = StreetCrossingFullBodyBinding.BodyPrefabPath,
                handsPrefabName = binding.upperLimbHandsPrefab.name,
                unityVersion = Application.unityVersion,
                graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString(),
                simulatedSoftwareOnly = true,
                hostCountUnderPlayer = hosts.Length,
                routerCountUnderPlayer = routers.Length,
                bindingComponentCount = Object.FindObjectsOfType<StreetCrossingFullBodyBinding>(true).Length,
                controllerReady = controller.IsReady,
                adapterGesturePoseMappingDisabled = !binding.Adapter.gesturePosesEnabled,
                leftWristMoveM = leftWristMoveM,
                rightWristMoveM = rightWristMoveM,
                rightOppositeWristDriftDuringLeftM = rightDriftDuringLeftMoveM,
                leftOppositeWristDriftDuringRightM = leftDriftDuringRightMoveM,
                leftUpperLengthErrorM = leftUpperLengthErrorM,
                leftForearmLengthErrorM = leftForearmLengthErrorM,
                rightUpperLengthErrorM = rightUpperLengthErrorM,
                rightForearmLengthErrorM = rightForearmLengthErrorM,
                wristHandResidualM = wristHandResidualM,
                rightWristHandResidualM = rightWristHandResidualM,
                positionEngineeringToleranceM = PositionToleranceM,
                toleranceBasis = "R58 accepted software integration reference; not a clinical threshold",
                desktopShowcaseDisabledForRoutedInput = !binding.DesktopShowcase.enabled,
                firstPersonEmbeddedRenderersEnabled = CountEnabled(embedded),
                firstPersonOverlayRenderersEnabled = CountEnabled(overlay),
                externalScreenshotPath = externalScreenshot,
                firstPersonScreenshotPath = firstPersonScreenshot,
                playerCameraScreenshotPath = playerCameraScreenshot
            };
            WriteEvidence(evidence);
        }

        static Renderer[] GetEmbeddedHandRenderers(Transform bodyRoot)
        {
            Transform left = FindNamed(bodyRoot, "ElenaHand_L");
            Transform right = FindNamed(bodyRoot, "ElenaHand_R");
            Assert.IsNotNull(left);
            Assert.IsNotNull(right);
            Renderer[] leftRenderers = left.GetComponentsInChildren<Renderer>(true);
            Renderer[] rightRenderers = right.GetComponentsInChildren<Renderer>(true);
            var result = new Renderer[leftRenderers.Length + rightRenderers.Length];
            System.Array.Copy(leftRenderers, 0, result, 0, leftRenderers.Length);
            System.Array.Copy(rightRenderers, 0, result, leftRenderers.Length, rightRenderers.Length);
            return result;
        }

        static Transform FindNamed(Transform root, string name)
        {
            if (!root) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindNamed(root.GetChild(i), name);
                if (found) return found;
            }
            return null;
        }

        static int CountEnabled(Renderer[] renderers)
        {
            int count = 0;
            if (renderers == null) return count;
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] && renderers[i].enabled) count++;
            return count;
        }

        static string CaptureRuntimeComposition(StreetCrossingFullBodyBinding binding, string relativePath)
        {
            if (!binding || !binding.BodyInstance || !binding.UpperLimbController ||
                SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return string.Empty;

            const int width = 1280;
            const int height = 720;
            FullBodyPoseController body = binding.UpperLimbController.bodyController;
            Transform bodySpace = binding.UpperLimbController.bodySpace;
            Vector3 center = (body.leftUpperArm.position + body.rightUpperArm.position +
                              body.leftWrist.position + body.rightWrist.position) * 0.25f;
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", relativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            GameObject cameraObject = new GameObject("R69 runtime composition evidence camera");
            GameObject lightObject = new GameObject("R69 runtime composition evidence light");
            Camera camera = cameraObject.AddComponent<Camera>();
            Light light = lightObject.AddComponent<Light>();
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            RenderTexture previous = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            try
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.08f, 0.10f, 0.14f, 1f);
                camera.fieldOfView = 48f;
                camera.aspect = width / (float)height;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 20f;
                camera.cullingMask = ~0;
                camera.transform.position = center + bodySpace.forward * 1.25f + bodySpace.up * 0.04f;
                camera.transform.rotation = Quaternion.LookRotation(center - camera.transform.position, bodySpace.up);
                light.type = LightType.Directional;
                light.intensity = 1.25f;
                light.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
                return path;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previous;
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(lightObject);
                if (image) Object.DestroyImmediate(image);
                target.Release();
                Object.DestroyImmediate(target);
            }
        }

        static string CapturePlayerView(Camera camera, string relativePath)
        {
            if (!camera || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return string.Empty;

            const int width = 1280;
            const int height = 720;
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", relativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            RenderTexture previous = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
                return path;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previous;
                if (image) Object.DestroyImmediate(image);
                target.Release();
                Object.DestroyImmediate(target);
            }
        }

        static void WriteEvidence(R69RuntimeEvidence evidence)
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R69"));
            Directory.CreateDirectory(path);
            string json = JsonUtility.ToJson(evidence, true);
            File.WriteAllText(Path.Combine(path, "runtime-binding.json"), json, Encoding.UTF8);
        }

        [System.Serializable]
        sealed class R69RuntimeEvidence
        {
            public int schemaVersion;
            public string baselineCommit;
            public string scenePath;
            public string bodyPrefabPath;
            public string handsPrefabName;
            public string unityVersion;
            public string graphicsDeviceType;
            public bool simulatedSoftwareOnly;
            public int hostCountUnderPlayer;
            public int routerCountUnderPlayer;
            public int bindingComponentCount;
            public bool controllerReady;
            public bool adapterGesturePoseMappingDisabled;
            public float leftWristMoveM;
            public float rightWristMoveM;
            public float rightOppositeWristDriftDuringLeftM;
            public float leftOppositeWristDriftDuringRightM;
            public float leftUpperLengthErrorM;
            public float leftForearmLengthErrorM;
            public float rightUpperLengthErrorM;
            public float rightForearmLengthErrorM;
            public float wristHandResidualM;
            public float rightWristHandResidualM;
            public float positionEngineeringToleranceM;
            public string toleranceBasis;
            public bool desktopShowcaseDisabledForRoutedInput;
            public int firstPersonEmbeddedRenderersEnabled;
            public int firstPersonOverlayRenderersEnabled;
            public string externalScreenshotPath;
            public string firstPersonScreenshotPath;
            public string playerCameraScreenshotPath;
        }
    }
}
