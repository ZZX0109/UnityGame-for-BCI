using System;
using System.Collections;
using System.IO;
using System.Linq;
using Neuralife.UpperLimbTaskLab;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using StreetCrossing.Integration;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.UpperLimbTaskLab.Tests
{
    public sealed class UpperLimbTaskLabPlayModeTests
    {
        const string LabScenePath = "Assets/UpperLimbTaskLab/Scenes/UpperLimbTaskLab.unity";
        const float OppositeWristDriftToleranceM = 0.002f;

        [Serializable]
        sealed class TaskLabEvidence
        {
            public string baselineCommit;
            public string scenePath;
            public bool softwareSimulatedInputOnly;
            public int hostCount;
            public int routerCount;
            public int bodyPoseControllerCount;
            public int upperLimbControllerCount;
            public float leftOnlyWristMotionM;
            public float rightDriftDuringLeftOnlyM;
            public float rightOnlyWristMotionM;
            public float leftDriftDuringRightOnlyM;
            public bool bothCommandAccepted;
            public bool standingPostureObserved;
            public bool seatedPostureObserved;
            public bool initialPostureRestored;
            public bool handChannelAccepted;
            public bool handReleaseAccepted;
            public int traceLineCount;
            public string tracePath;
            public string capturePath;
            public string captureMethod;
            public string externalViewCapturePath;
            public string externalViewCaptureMethod;
            public string externalViewCapturePose;
            public string profileCapturePath;
            public string postureEvidenceLevel;
        }

        [UnityTest]
        public IEnumerator InteractiveLabDrivesActualGame03RigAndRecordsUserInput()
        {
            foreach (StreetCrossingFullBodyBinding old in Object.FindObjectsOfType<StreetCrossingFullBodyBinding>(true))
                if (old) Object.Destroy(old.gameObject);
            yield return null;

            Scene loaded = EditorSceneManager.LoadSceneInPlayMode(
                LabScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            Assert.IsTrue(loaded.IsValid(), "The isolated R72 task-lab scene could not be loaded.");
            yield return null;

            UpperLimbTaskLabDriver lab = null;
            StreetCrossingFullBodyBinding binding = null;
            for (int frame = 0; frame < 300; frame++)
            {
                lab = Object.FindObjectOfType<UpperLimbTaskLabDriver>();
                binding = Object.FindObjectOfType<StreetCrossingFullBodyBinding>();
                if (lab && lab.IsReady && binding && binding.IsUpperLimbRuntimeReady)
                    break;
                yield return null;
            }

            Assert.IsNotNull(lab, "The generated scene did not contain its task-lab driver.");
            Assert.IsTrue(lab.IsReady, lab.Status);
            Assert.IsNotNull(binding);
            Assert.IsTrue(binding.IsUpperLimbRuntimeReady);
            Assert.AreEqual(1, binding.UpperLimbHandsInstance.GetComponentsInChildren<VirtualHandHost>(true).Length,
                "The scene must reuse exactly one existing hand Host.");
            Assert.AreEqual(1, binding.UpperLimbHandsInstance.GetComponentsInChildren<HandInputRouter>(true).Length,
                "The scene must reuse exactly one existing hand Router.");
            Assert.AreEqual(1, binding.BodyInstance.GetComponentsInChildren<FullBodyPoseController>(true).Length);
            Assert.AreEqual(1, binding.BodyInstance.GetComponentsInChildren<BilateralUpperLimbController>(true).Length);

            BilateralUpperLimbController controller = lab.Controller;
            FullBodyPoseController body = controller.bodyController;
            var evidence = new TaskLabEvidence
            {
                baselineCommit = "30e059953749ca6a07c1c9aa106c55aeda85bf8a",
                scenePath = LabScenePath,
                softwareSimulatedInputOnly = true,
                hostCount = 1,
                routerCount = 1,
                bodyPoseControllerCount = 1,
                upperLimbControllerCount = 1,
                postureEvidenceLevel = "Unity software scene; not measured human motion"
            };

            // Let scene binding, the saved torso pose, and the arm controller's
            // startup transition settle before measuring user-commanded movement.
            for (int frame = 0; frame < 90; frame++) yield return null;
            yield return WaitForSettled(controller, SeatedHandSide.Left, 240);
            yield return WaitForSettled(controller, SeatedHandSide.Right, 240);

            // Align the saved rig to the lab's seeded wrist targets first. The
            // measured unilateral deltas below then isolate deliberate target motion.
            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Left));
            Assert.IsTrue(lab.TryReachSelectedTarget(), lab.Status);
            yield return WaitForSettled(controller, SeatedHandSide.Left, 240);
            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Right));
            Assert.IsTrue(lab.TryReachSelectedTarget(), lab.Status);
            yield return WaitForSettled(controller, SeatedHandSide.Right, 240);
            for (int frame = 0; frame < 20; frame++) yield return null;

            Assert.IsTrue(lab.StartTrace(), lab.Status);
            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Left));
            Assert.IsTrue(lab.TrySetSelectedHandChannel(0, 0.25f), controller.LastAdmissionError);
            evidence.handChannelAccepted = true;
            yield return null;

            Vector3 rightWristBeforeLeft = body.rightWrist.position;
            Vector3 leftWristBefore = body.leftWrist.position;
            Assert.IsTrue(lab.TryMoveTargetWorld(SeatedHandSide.Left,
                lab.LeftTarget.position + controller.bodySpace.forward * 0.018f));
            Assert.IsTrue(lab.TryReachSelectedTarget(), lab.Status);
            yield return WaitForSettled(controller, SeatedHandSide.Left, 240);
            evidence.leftOnlyWristMotionM = Vector3.Distance(body.leftWrist.position, leftWristBefore);
            evidence.rightDriftDuringLeftOnlyM = Vector3.Distance(body.rightWrist.position, rightWristBeforeLeft);
            Assert.Greater(evidence.leftOnlyWristMotionM, 0.004f,
                "The left wrist did not respond to the moved spatial target.");
            Assert.LessOrEqual(evidence.rightDriftDuringLeftOnlyM, OppositeWristDriftToleranceM,
                "Left-only spatial input moved the opposite wrist beyond the R71 software tolerance.");

            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Right));
            Vector3 leftWristBeforeRight = body.leftWrist.position;
            Vector3 rightWristBefore = body.rightWrist.position;
            Assert.IsTrue(lab.TryMoveTargetWorld(SeatedHandSide.Right,
                lab.RightTarget.position + controller.bodySpace.forward * 0.018f));
            Assert.IsTrue(lab.TryReachSelectedTarget(), lab.Status);
            yield return WaitForSettled(controller, SeatedHandSide.Right, 240);
            evidence.rightOnlyWristMotionM = Vector3.Distance(body.rightWrist.position, rightWristBefore);
            evidence.leftDriftDuringRightOnlyM = Vector3.Distance(body.leftWrist.position, leftWristBeforeRight);
            Assert.Greater(evidence.rightOnlyWristMotionM, 0.004f,
                "The right wrist did not respond to the moved spatial target.");
            Assert.LessOrEqual(evidence.leftDriftDuringRightOnlyM, OppositeWristDriftToleranceM,
                "Right-only spatial input moved the opposite wrist beyond the R71 software tolerance.");

            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Both));
            Assert.IsTrue(lab.TryMoveSelectedTarget(Vector3.up * 0.008f));
            bool bothAccepted = lab.TryReachSelectedTarget();
            evidence.bothCommandAccepted = bothAccepted;
            Assert.IsTrue(bothAccepted, lab.Status);
            yield return WaitForSettled(controller, SeatedHandSide.Left, 180);
            yield return WaitForSettled(controller, SeatedHandSide.Right, 180);

            bool initialSeated = body.Seated;
            Assert.IsTrue(lab.TogglePosture(), lab.Status);
            for (int frame = 0; frame < 60; frame++) yield return null;
            bool toggledSeated = body.Seated;
            Assert.AreNotEqual(initialSeated, toggledSeated,
                "The existing full-body pose controller did not switch posture modes.");
            evidence.standingPostureObserved = !initialSeated || !toggledSeated;
            evidence.seatedPostureObserved = initialSeated || toggledSeated;
            Assert.IsTrue(evidence.standingPostureObserved, "Standing posture was not observed.");
            Assert.IsTrue(evidence.seatedPostureObserved, "Seated posture was not observed.");
            Assert.IsTrue(lab.TogglePosture(), lab.Status);
            for (int frame = 0; frame < 60; frame++) yield return null;
            evidence.initialPostureRestored = body.Seated == initialSeated;
            Assert.IsTrue(evidence.initialPostureRestored,
                "The existing full-body pose controller did not restore the starting posture mode.");

            Assert.IsTrue(lab.RelaxSelectedHands(), lab.Status);
            evidence.handReleaseAccepted = true;
            lab.StopTrace();
            string tracePath = lab.TraceRecorder.FilePath;
            Assert.IsTrue(File.Exists(tracePath), "The shared upper-limb trace recorder did not publish a completed JSONL trace.");
            string[] traceLines = File.ReadAllLines(tracePath).Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
            evidence.traceLineCount = traceLines.Length;
            evidence.tracePath = tracePath;
            Assert.Greater(traceLines.Length, 5, "The trace should contain motion samples and controller events, not only a final result.");

            string evidenceRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R72"));
            Directory.CreateDirectory(evidenceRoot);
            string jsonPath = Path.Combine(evidenceRoot, "r72-playmode.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(evidence, true));
            string screenshotPath = Path.Combine(evidenceRoot, "upper-limb-task-lab-first-person.png");
            evidence.capturePath = screenshotPath;
            Assert.IsTrue(TryCaptureRuntimeCameraFrame(Camera.main, screenshotPath, out string captureError),
                "The task-lab runtime camera could not be captured: " + captureError);
            evidence.captureMethod = "PlayMode camera RenderTexture; software scene rendering";

            string poseBeforeEvidenceCapture = body.CurrentPoseName;
            controller.CancelMotion();
            Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseBothArmsForward),
                "The existing bilateral arm pose could not be applied for the external inspection image.");
            yield return WaitForSettled(controller, SeatedHandSide.Left, 240);
            yield return WaitForSettled(controller, SeatedHandSide.Right, 240);
            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Both));
            Assert.IsTrue(lab.TryMoveTargetWorld(SeatedHandSide.Left, body.leftWrist.position), lab.Status);
            Assert.IsTrue(lab.TryMoveTargetWorld(SeatedHandSide.Right, body.rightWrist.position), lab.Status);
            Assert.IsTrue(lab.TryReachSelectedTarget(), lab.Status);
            yield return WaitForSettled(controller, SeatedHandSide.Left, 240);
            yield return WaitForSettled(controller, SeatedHandSide.Right, 240);
            evidence.externalViewCapturePose = body.CurrentPoseName;
            for (int frame = 0; frame < 3; frame++) yield return null;
            lab.ToggleView();
            yield return null;
            string externalViewPath = Path.Combine(evidenceRoot, "upper-limb-task-lab-external-body.png");
            Vector3 threeQuarterOffset = body.transform.forward * 2.2f + body.transform.right * 2.2f;
            Assert.IsTrue(TryCaptureExternalBodyFrame(body, externalViewPath, threeQuarterOffset,
                    out string externalCaptureError),
                "The task-lab external body view could not be captured: " + externalCaptureError);
            evidence.externalViewCapturePath = externalViewPath;
            evidence.externalViewCaptureMethod = "PlayMode diagnostic camera; actual bound Game03 body transforms; bilateral three-quarter angle";
            string profilePath = Path.Combine(evidenceRoot, "upper-limb-task-lab-external-profile.png");
            Assert.IsTrue(TryCaptureExternalBodyFrame(body, profilePath,
                    body.transform.right * 2.8f + body.transform.forward * 1.0f,
                    out string profileCaptureError),
                "The task-lab profile view could not be captured: " + profileCaptureError);
            evidence.profileCapturePath = profilePath;
            Assert.IsTrue(body.ApplyPose(poseBeforeEvidenceCapture),
                "The initial body pose could not be restored after the evidence captures.");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(evidence, true));
            for (int frame = 0; frame < 3; frame++) yield return null;
        }

        static bool TryCaptureExternalBodyFrame(
            FullBodyPoseController body, string path, Vector3 cameraOffsetWorld, out string error)
        {
            error = null;
            if (!body || !body.leftUpperArm || !body.rightUpperArm)
            {
                error = "Both actual upper-arm transforms are required for the external view.";
                return false;
            }

            var cameraObject = new GameObject("Upper-limb PlayMode evidence camera");
            try
            {
                Vector3 up = body.transform.up;
                Vector3 target = 0.5f * (body.leftUpperArm.position + body.rightUpperArm.position) + up * 0.08f;
                Camera camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.cullingMask = ~0;
                camera.fieldOfView = 38f;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 100f;
                camera.transform.position = target + cameraOffsetWorld + up * 0.08f;
                camera.transform.LookAt(target, up);
                return TryCaptureRuntimeCameraFrame(camera, path, out error);
            }
            catch (Exception exception)
            {
                error = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
            finally
            {
                Object.Destroy(cameraObject);
            }
        }

        static bool TryCaptureRuntimeCameraFrame(Camera camera, string path, out string error)
        {
            error = null;
            if (!camera || string.IsNullOrWhiteSpace(path))
            {
                error = "A runtime camera and output path are required.";
                return false;
            }

            const int width = 1280;
            const int height = 720;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D pixels = null;
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            float previousAspect = camera.aspect;
            try
            {
                target.Create();
                camera.targetTexture = target;
                camera.aspect = (float)width / height;
                camera.Render();
                RenderTexture.active = target;
                pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                pixels.Apply(false, false);
                File.WriteAllBytes(path, pixels.EncodeToPNG());
                return new FileInfo(path).Length > 0;
            }
            catch (Exception exception)
            {
                error = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                camera.aspect = previousAspect;
                RenderTexture.active = previousActive;
                target.Release();
                Object.Destroy(target);
                if (pixels) Object.Destroy(pixels);
            }
        }

        static IEnumerator WaitForSettled(BilateralUpperLimbController controller, SeatedHandSide side, int maxFrames)
        {
            for (int frame = 0; frame < maxFrames; frame++)
            {
                UpperLimbJointAngles current = side == SeatedHandSide.Left
                    ? controller.LeftCurrent : controller.RightCurrent;
                UpperLimbJointAngles goal = side == SeatedHandSide.Left
                    ? controller.leftTarget : controller.rightTarget;
                if (current.ApproximatelyEquals(goal, 0.5f)) yield break;
                yield return null;
            }
            Assert.Fail(side + " arm did not settle at the configured software target.");
        }
    }
}
