using System.Collections;
using System.IO;
using Neuralife.VirtualHand;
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
    public sealed class UpperLimbR70ReusableRuntimeBindingPlayModeTests
    {
        const string SceneName = "StreetCrossingScene";
        const float PositionToleranceM = 0.001f;

        [UnityTest]
        public IEnumerator ExistingSceneRigInstallsIdempotentlyAndRejectsInvalidHandRig()
        {
            StreetCrossingFullBodyBinding[] oldBindings =
                Object.FindObjectsOfType<StreetCrossingFullBodyBinding>(true);
            for (int i = 0; i < oldBindings.Length; i++)
                if (oldBindings[i]) Object.Destroy(oldBindings[i].gameObject);
            yield return null;

            AsyncOperation load = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            Assert.IsNotNull(load, "The authorized StreetCrossing scene could not be loaded.");
            yield return load;

            StreetCrossingFullBodyBinding binding = null;
            for (int frame = 0; frame < 180; frame++)
            {
                binding = Object.FindObjectOfType<StreetCrossingFullBodyBinding>();
                if (binding && binding.IsWired && binding.IsUpperLimbRuntimeReady)
                    break;
                yield return null;
            }

            Assert.IsNotNull(binding);
            Assert.IsTrue(binding.IsUpperLimbRuntimeReady,
                binding.UpperLimbController ? binding.UpperLimbController.LastAdmissionError : "Controller missing.");
            Assert.IsFalse(binding.Adapter.gesturePosesEnabled,
                "The arm writer and gesture full-body pose mapper must not compete.");

            GameObject bodyRoot = binding.BodyInstance;
            GameObject handRigRoot = binding.UpperLimbHandsInstance;
            BilateralUpperLimbController original = binding.UpperLimbController;
            Assert.AreEqual(1, bodyRoot.GetComponentsInChildren<BilateralUpperLimbController>(true).Length);
            Assert.AreEqual(1, handRigRoot.GetComponentsInChildren<VirtualHandHost>(true).Length);
            Assert.AreEqual(1, handRigRoot.GetComponentsInChildren<HandInputRouter>(true).Length);
            Assert.AreEqual(1, handRigRoot.GetComponentsInChildren<UpperLimbHandPoseProvider>(true).Length);

            bool installed = BilateralUpperLimbRuntimeInstaller.TryInstall(
                bodyRoot, handRigRoot, handRigRoot.transform,
                out BilateralUpperLimbController reused, out string installError);
            Assert.IsTrue(installed, installError);
            Assert.AreSame(original, reused, "A second install must reuse the same controller.");
            Assert.AreSame(original.bodyController, reused.bodyController);
            Assert.AreSame(original.handHost, reused.handHost);
            Assert.AreSame(original.trackingOrigin, reused.trackingOrigin);
            Assert.AreEqual(1, bodyRoot.GetComponentsInChildren<BilateralUpperLimbController>(true).Length);
            Assert.AreEqual(1, handRigRoot.GetComponentsInChildren<VirtualHandHost>(true).Length);
            Assert.AreEqual(1, handRigRoot.GetComponentsInChildren<HandInputRouter>(true).Length);

            GameObject invalidHandRoot = new GameObject("R70_InvalidHandRig_NoHostOrRouter");
            bool invalidAccepted;
            BilateralUpperLimbController invalidResult;
            string invalidError;
            try
            {
                invalidAccepted = BilateralUpperLimbRuntimeInstaller.TryInstall(
                    bodyRoot, invalidHandRoot, handRigRoot.transform,
                    out invalidResult, out invalidError);
            }
            finally
            {
                Object.Destroy(invalidHandRoot);
            }
            Assert.IsFalse(invalidAccepted, "An incomplete rig must be rejected before controller mutation.");
            Assert.IsNull(invalidResult);
            Assert.IsNotEmpty(invalidError);
            Assert.AreEqual(1, bodyRoot.GetComponentsInChildren<BilateralUpperLimbController>(true).Length);
            Assert.AreEqual(1, handRigRoot.GetComponentsInChildren<VirtualHandHost>(true).Length);
            Assert.AreEqual(1, handRigRoot.GetComponentsInChildren<HandInputRouter>(true).Length);

            var player = Object.FindObjectOfType<PedestrianPlayerController>();
            Assert.IsNotNull(player);
            Assert.IsNotNull(player.View);
            var body = original.bodyController;
            Vector3 leftBefore = body.leftWrist.position;
            Vector3 rightBefore = body.rightWrist.position;
            var leftTarget = original.LeftCurrent;
            leftTarget.shoulderFlexionDeg += 20f;
            leftTarget.elbowFlexionDeg += 12f;
            Assert.IsTrue(original.TrySetJointAngles(
                SeatedHandSide.Left, leftTarget, out _, out _), original.LastAdmissionError);
            for (int frame = 0; frame < 90; frame++) yield return null;

            float leftWristMoveM = Vector3.Distance(body.leftWrist.position, leftBefore);
            float rightWristDriftM = Vector3.Distance(body.rightWrist.position, rightBefore);
            Assert.That(leftWristMoveM, Is.GreaterThan(0.01f));
            Assert.That(rightWristDriftM, Is.LessThan(PositionToleranceM));

            leftTarget = original.LeftCurrent;
            leftTarget.shoulderFlexionDeg = 75f;
            leftTarget.shoulderAbductionDeg = 15f;
            leftTarget.elbowFlexionDeg = 70f;
            var rightTarget = original.RightCurrent;
            rightTarget.shoulderFlexionDeg = 75f;
            rightTarget.shoulderAbductionDeg = -15f;
            rightTarget.elbowFlexionDeg = 70f;
            Assert.IsTrue(original.TrySetJointAngles(
                SeatedHandSide.Left, leftTarget, out _, out bool leftClamped), original.LastAdmissionError);
            Assert.IsFalse(leftClamped);
            Assert.IsTrue(original.TrySetJointAngles(
                SeatedHandSide.Right, rightTarget, out _, out bool rightClamped), original.LastAdmissionError);
            Assert.IsFalse(rightClamped);
            for (int frame = 0; frame < 120; frame++) yield return null;

            var provider = handRigRoot.GetComponent<UpperLimbHandPoseProvider>();
            var handPair = handRigRoot.GetComponent<ControllerHandPair>();
            Assert.IsNotNull(provider);
            Assert.IsNotNull(handPair);
            float[] leftControls = new float[20];
            float[] rightControls = new float[20];
            leftControls[5] = 0.92f;
            rightControls[5] = 0.92f;
            Assert.IsTrue(original.TrySetHandControls(SeatedHandSide.Left, leftControls));
            Assert.IsTrue(original.TrySetHandControls(SeatedHandSide.Right, rightControls));
            for (int frame = 0; frame < 4; frame++) yield return null;
            var router = handRigRoot.GetComponent<HandInputRouter>();
            Assert.AreSame(provider, router.ActiveProviderLeft);
            Assert.AreSame(provider, router.ActiveProviderRight);
            float leftWristHandResidualM = Vector3.Distance(handPair.leftWrist.transform.position, body.leftWrist.position);
            float rightWristHandResidualM = Vector3.Distance(handPair.rightWrist.transform.position, body.rightWrist.position);
            Assert.That(leftWristHandResidualM, Is.LessThan(PositionToleranceM));
            Assert.That(rightWristHandResidualM, Is.LessThan(PositionToleranceM));
            Renderer[] overlayRenderers = handRigRoot.GetComponentsInChildren<Renderer>(true);
            int overlayRendererCount = CountEnabled(overlayRenderers);
            Assert.Greater(overlayRendererCount, 0);

            string screenshot = CapturePlayerView(player.View,
                "evidence/R70/visuals/reusable-runtime-player-camera-routed-hands.png");
            WriteMetrics(new R70RuntimeEvidence
            {
                schemaVersion = 1,
                baselineCommit = "1e22a80d0888860feb28a563b17ef1190d93d2a5",
                scenePath = "Assets/StreetCrossing/Scenes/StreetCrossingScene.unity",
                installerType = typeof(BilateralUpperLimbRuntimeInstaller).FullName,
                controllerCount = bodyRoot.GetComponentsInChildren<BilateralUpperLimbController>(true).Length,
                hostCount = handRigRoot.GetComponentsInChildren<VirtualHandHost>(true).Length,
                routerCount = handRigRoot.GetComponentsInChildren<HandInputRouter>(true).Length,
                providerCount = handRigRoot.GetComponentsInChildren<UpperLimbHandPoseProvider>(true).Length,
                bothHandsRouted = ReferenceEquals(router.ActiveProviderLeft, provider) && ReferenceEquals(router.ActiveProviderRight, provider),
                overlayRendererCount = overlayRendererCount,
                leftWristHandResidualM = leftWristHandResidualM,
                rightWristHandResidualM = rightWristHandResidualM,
                idempotentInstallReusedController = reused == original,
                invalidRigRefused = !invalidAccepted,
                invalidRigRefusal = invalidError,
                controllerReady = original.IsReady,
                leftWristMoveM = leftWristMoveM,
                rightOppositeWristDriftM = rightWristDriftM,
                positionEngineeringToleranceM = PositionToleranceM,
                toleranceBasis = "R58 accepted software integration reference; not a clinical threshold",
                simulatedSoftwareOnly = true,
                screenshotPath = screenshot
            });
            Assert.IsNotEmpty(screenshot, "The actual player view was not captured.");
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

        static int CountEnabled(Renderer[] renderers)
        {
            int count = 0;
            if (renderers == null) return count;
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] && renderers[i].enabled) count++;
            return count;
        }

        static void WriteMetrics(R70RuntimeEvidence evidence)
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R70"));
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "reusable-runtime-final.json"),
                JsonUtility.ToJson(evidence, true), System.Text.Encoding.UTF8);
        }

        [System.Serializable]
        sealed class R70RuntimeEvidence
        {
            public int schemaVersion;
            public string baselineCommit;
            public string scenePath;
            public string installerType;
            public int controllerCount;
            public int hostCount;
            public int routerCount;
            public int providerCount;
            public bool bothHandsRouted;
            public int overlayRendererCount;
            public float leftWristHandResidualM;
            public float rightWristHandResidualM;
            public bool idempotentInstallReusedController;
            public bool invalidRigRefused;
            public string invalidRigRefusal;
            public bool controllerReady;
            public float leftWristMoveM;
            public float rightOppositeWristDriftM;
            public float positionEngineeringToleranceM;
            public string toleranceBasis;
            public bool simulatedSoftwareOnly;
            public string screenshotPath;
        }
    }
}
