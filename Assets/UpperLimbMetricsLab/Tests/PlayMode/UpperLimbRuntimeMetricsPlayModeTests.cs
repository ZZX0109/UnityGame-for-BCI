using System.Collections;
using System.IO;
using Neuralife.UpperLimbMetricsLab;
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

namespace Neuralife.UpperLimbMetricsLab.Tests
{
    public sealed class UpperLimbRuntimeMetricsPlayModeTests
    {
        const string LabScenePath = "Assets/UpperLimbMetricsLab/Scenes/UpperLimbMetricsLab.unity";

        [UnityTest]
        public IEnumerator RecordsActualGame03BilateralRigMetricsAndExportsJson()
        {
            foreach (StreetCrossingFullBodyBinding old in Object.FindObjectsOfType<StreetCrossingFullBodyBinding>(true))
                if (old) Object.Destroy(old.gameObject);
            yield return null;

            Scene loaded = EditorSceneManager.LoadSceneInPlayMode(
                LabScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            Assert.IsTrue(loaded.IsValid(), "The independent R73 scene could not be loaded.");
            yield return null;

            UpperLimbTaskLabDriver lab = null;
            UpperLimbRuntimeMetricsRecorder recorder = null;
            StreetCrossingFullBodyBinding binding = null;
            for (int frame = 0; frame < 300; frame++)
            {
                lab = Object.FindObjectOfType<UpperLimbTaskLabDriver>();
                recorder = Object.FindObjectOfType<UpperLimbRuntimeMetricsRecorder>();
                binding = Object.FindObjectOfType<StreetCrossingFullBodyBinding>();
                if (lab && lab.IsReady && recorder && recorder.IsReady && binding && binding.IsUpperLimbRuntimeReady)
                    break;
                yield return null;
            }

            Assert.IsNotNull(lab);
            Assert.IsTrue(lab.IsReady, lab ? lab.Status : "Missing task-lab driver.");
            Assert.IsNotNull(recorder);
            Assert.IsTrue(recorder.IsReady, recorder ? recorder.LastError : "Missing metrics recorder.");
            Assert.IsNotNull(binding);
            Assert.IsTrue(recorder.HasLeftHandRig && recorder.HasRightHandRig,
                "Metrics must bind the existing bilateral HandRigDriver transforms.");
            Assert.AreEqual(1, binding.UpperLimbHandsInstance.GetComponentsInChildren<VirtualHandHost>(true).Length);
            Assert.AreEqual(1, binding.UpperLimbHandsInstance.GetComponentsInChildren<HandInputRouter>(true).Length);
            Assert.AreEqual(1, binding.BodyInstance.GetComponentsInChildren<FullBodyPoseController>(true).Length);
            Assert.AreEqual(1, binding.BodyInstance.GetComponentsInChildren<BilateralUpperLimbController>(true).Length);

            BilateralUpperLimbController controller = lab.Controller;
            FullBodyPoseController body = controller.bodyController;
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            Assert.Greater(leftGeometry.upperArmLengthM, 0f);
            Assert.Greater(leftGeometry.forearmLengthM, 0f);
            Assert.Greater(rightGeometry.upperArmLengthM, 0f);
            Assert.Greater(rightGeometry.forearmLengthM, 0f);

            // Activate the existing software pose provider for both overlay wrists.
            // Without an active provider, ControllerHandPair intentionally leaves
            // the overlay wrist at its authored default rather than following the body.
            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Left));
            Assert.IsTrue(lab.TrySetSelectedHandChannel(0, 0.25f), lab.Status);
            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Right));
            Assert.IsTrue(lab.TrySetSelectedHandChannel(0, 0.75f), lab.Status);
            for (int frame = 0; frame < 5; frame++) yield return null;

            Assert.IsTrue(recorder.StartRecording(), recorder.LastError);
            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Left));
            Assert.IsTrue(lab.TryMoveTargetWorld(SeatedHandSide.Left,
                lab.LeftTarget.position + controller.bodySpace.forward * 0.015f), lab.Status);
            Assert.IsTrue(lab.TryReachSelectedTarget(), lab.Status);
            yield return WaitForSettled(controller, SeatedHandSide.Left, 240);

            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Right));
            Assert.IsTrue(lab.TryMoveTargetWorld(SeatedHandSide.Right,
                lab.RightTarget.position + controller.bodySpace.forward * 0.015f), lab.Status);
            Assert.IsTrue(lab.TryReachSelectedTarget(), lab.Status);
            yield return WaitForSettled(controller, SeatedHandSide.Right, 240);
            for (int frame = 0; frame < 3; frame++) yield return null;

            recorder.StopRecording();
            UpperLimbRuntimeMetricsRecorder.SessionDocument document = recorder.BuildDocument();
            Assert.Greater(document.left.sampleCount, 0, "No left-arm runtime metric frames were recorded.");
            Assert.Greater(document.right.sampleCount, 0, "No right-arm runtime metric frames were recorded.");
            Assert.AreEqual(0, document.invalidFrameCount, "Invalid frames must be rejected and counted.");
            Assert.Greater(document.samples.Count, 5);
            Assert.Greater(document.left.elbowPoleContinuityPairCount, 0,
                "Left arm runtime must produce consecutive nonsingular elbow-pole observations.");
            Assert.Greater(document.right.elbowPoleContinuityPairCount, 0,
                "Right arm runtime must produce consecutive nonsingular elbow-pole observations.");
            Assert.AreEqual(0, document.left.elbowPoleDirectionFlipCount,
                "The small left target excursion should not reverse the observed elbow pole.");
            Assert.AreEqual(0, document.right.elbowPoleDirectionFlipCount,
                "The small right target excursion should not reverse the observed elbow pole.");
            Assert.AreEqual(document.left.sampleCount, document.left.elbowPoleSampleCount);
            Assert.AreEqual(document.right.sampleCount, document.right.elbowPoleSampleCount);
            Assert.IsTrue(AllMetricsFinite(document), "The exported metric session contains NaN or Infinity.");

            string evidenceDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R74"));
            Directory.CreateDirectory(evidenceDirectory);
            string evidencePath = Path.Combine(evidenceDirectory, "runtime-metrics.json");
            Assert.IsTrue(recorder.WriteJson(evidencePath, out string writeError), writeError);
            Assert.IsTrue(File.Exists(evidencePath));
            Assert.Greater(new FileInfo(evidencePath).Length, 1000);
        }

        static bool AllMetricsFinite(UpperLimbRuntimeMetricsRecorder.SessionDocument document)
        {
            for (int i = 0; i < document.samples.Count; i++)
            {
                UpperLimbRuntimeMetricsRecorder.MotionSample sample = document.samples[i];
                if (!UpperLimbMetricMath.IsFinite(sample.shoulderPositionResidualM) ||
                    !UpperLimbMetricMath.IsFinite(sample.elbowPositionResidualM) ||
                    !UpperLimbMetricMath.IsFinite(sample.wristPositionResidualM) ||
                    !UpperLimbMetricMath.IsFinite(sample.overlayWristPositionResidualM) ||
                    !UpperLimbMetricMath.IsFinite(sample.overlayWristRotationResidualDeg) ||
                    !UpperLimbMetricMath.IsFinite(sample.upperArmRotationResidualDeg) ||
                    !UpperLimbMetricMath.IsFinite(sample.forearmRotationResidualDeg) ||
                    !UpperLimbMetricMath.IsFinite(sample.wristRotationResidualDeg) ||
                    !UpperLimbMetricMath.IsFinite(sample.upperArmLengthDriftM) ||
                    !UpperLimbMetricMath.IsFinite(sample.forearmLengthDriftM) ||
                    !UpperLimbMetricMath.IsFinite(sample.wristPalmRelativePositionDriftM) ||
                    !UpperLimbMetricMath.IsFinite(sample.wristPalmRelativeRotationDriftDeg) ||
                    !UpperLimbMetricMath.IsFinite(sample.elbowPoleRadiusM) ||
                    !UpperLimbMetricMath.IsFinite(sample.elbowPoleDirectionWorld) ||
                    !UpperLimbMetricMath.IsFinite(sample.elbowPoleDirectionBody) ||
                    (sample.hasElbowPoleContinuity &&
                     !UpperLimbMetricMath.IsFinite(sample.elbowPoleContinuityDot)) ||
                    !UpperLimbMetricMath.IsFinite(sample.wristSpeedMPerS) ||
                    !UpperLimbMetricMath.IsFinite(sample.wristAccelerationMPerS2))
                    return false;
            }
            return true;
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
