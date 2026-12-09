using System.Collections;
using System.Collections.Generic;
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

        [System.Serializable]
        public sealed class ArmTransformSnapshot
        {
            public Vector3 shoulderWorldM;
            public Vector3 elbowWorldM;
            public Vector3 wristWorldM;
            public Quaternion shoulderWorldRotation;
            public Quaternion elbowWorldRotation;
            public Quaternion wristWorldRotation;
            public Vector3 shoulderBodyM;
            public Vector3 elbowBodyM;
            public Vector3 wristBodyM;
            public Quaternion shoulderBodyRotation;
            public Quaternion elbowBodyRotation;
            public Quaternion wristBodyRotation;
            public UpperLimbJointAngles jointAngles;
        }

        [System.Serializable]
        public sealed class NonTargetMotionObservation
        {
            public string drivenSide;
            public string measuredNonTargetSide;
            public string inputSource;
            public bool seatedPosture;
            public string bodyPoseName;
            public float startTimeS;
            public float endTimeS;
            public ArmTransformSnapshot start;
            public ArmTransformSnapshot end;
            public float shoulderDisplacementM;
            public float elbowDisplacementM;
            public float wristDisplacementM;
            public float shoulderRotationChangeDeg;
            public float elbowRotationChangeDeg;
            public float wristRotationChangeDeg;
            public float shoulderBodyDisplacementM;
            public float elbowBodyDisplacementM;
            public float wristBodyDisplacementM;
            public float shoulderBodyRotationChangeDeg;
            public float elbowBodyRotationChangeDeg;
            public float wristBodyRotationChangeDeg;
            public float maximumJointAngleChangeDeg;
            public float maximumAllowedRotationChangeDeg;
        }

        [System.Serializable]
        public sealed class NonTargetMotionReport
        {
            public int schemaVersion = 3;
            public string environment = "Unity software simulation using the saved Game03 body; not human motion or clinical evidence.";
            public string frame = "World- and body-space Transform positions in metres, quaternion angles in degrees, and admitted runtime joint angles in degrees.";
            public string thresholdPolicy = "Both arms must remain within 0.01 degrees of their goals with joint speed below 0.05 degrees/second for three consecutive frames before crosstalk measurement. World-space allowance is 5 mm; body-space endpoint allowance is 1 mm; body-space angular allowance is 0.05 degrees; joint-state allowance is 0.01 degrees. Engineering tolerances only, no clinical interpretation.";
            public List<NonTargetMotionObservation> observations = new List<NonTargetMotionObservation>();
        }

        [UnityTest]
        public IEnumerator RecordsActualGame03BilateralRigMetricsAcrossPosturesAndExportsJson()
        {
            foreach (StreetCrossingFullBodyBinding old in Object.FindObjectsOfType<StreetCrossingFullBodyBinding>(true))
                if (old) Object.Destroy(old.gameObject);
            yield return null;

            Scene loaded = EditorSceneManager.LoadSceneInPlayMode(
                LabScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            Assert.IsTrue(loaded.IsValid(), "The isolated upper-limb metrics scene could not be loaded.");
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
            StreetTrackedHands trackedHands = binding.BodyInstance.GetComponentInChildren<StreetTrackedHands>(true);
            if (!trackedHands)
            {
                var trackedHandsHost = new GameObject("R84 tracked-hands shared-runtime integration");
                trackedHandsHost.transform.SetParent(binding.BodyInstance.transform, false);
                trackedHands = trackedHandsHost.AddComponent<StreetTrackedHands>();
                trackedHands.Bind(body, controller.bodySpace ? controller.bodySpace : body.transform);
            }
            Assert.IsNotNull(trackedHands);
            Assert.AreSame(body, trackedHands.poseController,
                "The tracked-hands integration must route to the tested body's shared runtime.");
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            Assert.Greater(leftGeometry.upperArmLengthM, 0f);
            Assert.Greater(leftGeometry.forearmLengthM, 0f);
            Assert.Greater(rightGeometry.upperArmLengthM, 0f);
            Assert.Greater(rightGeometry.forearmLengthM, 0f);

            const string wristWorldProbeSourceId = "R84.PlayMode.WorldWristProbe";
            const string postureSourceId = "Neuralife.FullBodyPoseController.Posture";
            string initialPoseName = body.CurrentPoseName;
            controller.CancelMotion();
            Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseBothArmsForward));
            Assert.IsTrue(controller.IsWristTargetInputSource(
                SeatedHandSide.Left, postureSourceId));
            Assert.IsTrue(trackedHands.CanAcceptTrackedWristInput(
                SeatedHandSide.Left, UpperLimbInputProvenance.SensorMeasured),
                "Measured hand tracking must be able to replace an inferred posture target.");
            Assert.IsTrue(trackedHands.CanAcceptTrackedWristInput(
                SeatedHandSide.Left, UpperLimbInputProvenance.DeviceEstimate),
                "A tracked controller estimate must be able to replace an inferred posture target.");
            Assert.IsFalse(trackedHands.CanAcceptTrackedWristInput(
                SeatedHandSide.Left, UpperLimbInputProvenance.KinematicInference),
                "An unrelated inferred source must not replace the current posture target at equal priority.");
            Assert.IsTrue(body.ApplyPose(initialPoseName));

            Vector3 wristWorldProbe = body.leftWrist.position + controller.bodySpace.forward * 0.005f;
            Assert.IsTrue(controller.TrySetWristTargetWorld(
                SeatedHandSide.Left, wristWorldProbe, body.leftWrist.rotation,
                UpperLimbInputProvenance.SensorMeasured, wristWorldProbeSourceId,
                out _), controller.LastAdmissionError);
            Assert.IsTrue(controller.HasActiveMotionCommand(SeatedHandSide.Left));
            Assert.IsTrue(controller.IsWristTargetInputSource(
                SeatedHandSide.Left, wristWorldProbeSourceId));
            Assert.IsFalse(trackedHands.CanAcceptTrackedWristInput(
                SeatedHandSide.Left, UpperLimbInputProvenance.SensorMeasured));
            Assert.IsFalse(trackedHands.CanAcceptTrackedWristInput(
                SeatedHandSide.Left, UpperLimbInputProvenance.DeviceEstimate));
            yield return null;
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, controller.LeftFrame.provenance,
                "The arm joint angles solved from a measured wrist target must remain labeled as inferred.");
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, controller.LeftFrame.originalProvenance,
                "The contributing measured wrist input must remain recorded separately.");
            Assert.AreEqual(wristWorldProbeSourceId, controller.LeftFrame.originalSourceId);
            Assert.AreNotEqual(wristWorldProbeSourceId, controller.LeftFrame.sourceId,
                "The inferred joint solution must not be attributed directly to the wrist sensor.");
            Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, controller.LeftFrame.inputFrameStatus);
            Assert.IsTrue(controller.LeftFrame.hasMeasuredInput,
                "A fresh measured wrist target must be recorded as contributing input to the inferred joint solution.");
            string wristProvenanceEvidenceDirectory = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "evidence", "SHARED-MOTION-R9"));
            Directory.CreateDirectory(wristProvenanceEvidenceDirectory);
            string wristProvenanceJson = "{\n" +
                "  \"evidenceType\": \"Game03 simulated wrist provenance integration\",\n" +
                "  \"scope\": \"arm-only; existing bilateral arm writer\",\n" +
                "  \"testInput\": \"software probe explicitly labeled SensorMeasured to exercise provenance; no live device or patient data\",\n" +
                "  \"armJointProvenance\": \"" + controller.LeftFrame.provenance + "\",\n" +
                "  \"originalWristInputProvenance\": \"" + controller.LeftFrame.originalProvenance + "\",\n" +
                "  \"inferredSourceId\": \"" + controller.LeftFrame.sourceId + "\",\n" +
                "  \"originalWristSourceId\": \"" + controller.LeftFrame.originalSourceId + "\",\n" +
                "  \"inputFrameStatus\": \"" + controller.LeftFrame.inputFrameStatus + "\",\n" +
                "  \"hasFreshSourceInput\": " + controller.LeftFrame.hasFreshSourceInput.ToString().ToLowerInvariant() + ",\n" +
                "  \"hasMeasuredInputContribution\": " + controller.LeftFrame.hasMeasuredInput.ToString().ToLowerInvariant() + "\n" +
                "}\n";
            File.WriteAllText(Path.Combine(wristProvenanceEvidenceDirectory,
                "game03-wrist-provenance-runtime.json"), wristProvenanceJson);
            Debug.LogFormat("Game03 wrist provenance: current={0}, original={1}, source={2}, originalSource={3}.",
                controller.LeftFrame.provenance, controller.LeftFrame.originalProvenance,
                controller.LeftFrame.sourceId, controller.LeftFrame.originalSourceId);

            Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseBothArmsForward));
            yield return null;
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, controller.LeftFrame.provenance);
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, controller.LeftFrame.originalProvenance);
            Assert.AreEqual(wristWorldProbeSourceId, controller.LeftFrame.originalSourceId,
                "A body-pose change must preserve the original measured wrist source.");
            Assert.IsTrue(controller.IsWristTargetInputSource(
                SeatedHandSide.Left, wristWorldProbeSourceId));
            Assert.IsTrue(body.ApplyPose(initialPoseName));
            yield return null;

            controller.CancelMotion();
            yield return null;
            Assert.IsTrue(controller.TrySetJointAngles(
                SeatedHandSide.Left, controller.LeftCurrent,
                out _, out _), controller.LastAdmissionError);
            Assert.IsTrue(controller.HasActiveJointControlSource(SeatedHandSide.Left));
            Assert.IsFalse(trackedHands.CanAcceptTrackedWristInput(
                SeatedHandSide.Left, UpperLimbInputProvenance.SensorMeasured),
                "Tracked input must not take over an active explicit joint-control command.");
            Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseBothArmsForward));
            yield return null;
            Assert.IsTrue(controller.HasActiveJointControlSource(SeatedHandSide.Left),
                "A body-pose change must preserve an active joint-control owner.");
            Assert.AreNotEqual("Neuralife.FullBodyPoseController.Posture", controller.LeftFrame.sourceId,
                "The default posture target must not replace an active joint-control command.");
            Assert.IsTrue(body.ApplyPose(initialPoseName));
            controller.CancelMotion();
            yield return null;

            // Activate the existing software pose provider for both overlay wrists.
            // Without an active provider, ControllerHandPair intentionally leaves
            // the overlay wrist at its authored default rather than following the body.
            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Left));
            Assert.IsTrue(lab.TrySetSelectedHandChannel(0, 0.25f), lab.Status);
            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Right));
            Assert.IsTrue(lab.TrySetSelectedHandChannel(0, 0.75f), lab.Status);
            for (int frame = 0; frame < 5; frame++) yield return null;

            yield return WaitForBothSidesSettled(controller, 240);
            for (int frame = 0; frame < 2; frame++) yield return null;

            Assert.IsTrue(recorder.StartRecording(), recorder.LastError);
            NonTargetMotionReport nonTargetReport = new NonTargetMotionReport();
            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Left));
            yield return WaitForBothSidesSettled(controller, 240);
            ArmTransformSnapshot rightBeforeLeftInput = CaptureArm(body, controller, SeatedHandSide.Right);
            float leftInputStartS = Time.time;
            Assert.IsTrue(lab.TryMoveTargetWorld(SeatedHandSide.Left,
                lab.LeftTarget.position + controller.bodySpace.forward * 0.015f), lab.Status);
            Assert.IsTrue(lab.TryReachSelectedTarget(), lab.Status);
            yield return WaitForBothSidesSettled(controller, 240);
            nonTargetReport.observations.Add(MeasureNonTargetMotion(
                SeatedHandSide.Left, SeatedHandSide.Right, body, rightBeforeLeftInput,
                CaptureArm(body, controller, SeatedHandSide.Right), leftInputStartS, Time.time));

            Assert.IsTrue(lab.TrySetSelection(UpperLimbTaskLabSelection.Right));
            yield return WaitForBothSidesSettled(controller, 240);
            ArmTransformSnapshot leftBeforeRightInput = CaptureArm(body, controller, SeatedHandSide.Left);
            float rightInputStartS = Time.time;
            Assert.IsTrue(lab.TryMoveTargetWorld(SeatedHandSide.Right,
                lab.RightTarget.position + controller.bodySpace.forward * 0.015f), lab.Status);
            Assert.IsTrue(lab.TryReachSelectedTarget(), lab.Status);
            yield return WaitForBothSidesSettled(controller, 240);
            nonTargetReport.observations.Add(MeasureNonTargetMotion(
                SeatedHandSide.Right, SeatedHandSide.Left, body, leftBeforeRightInput,
                CaptureArm(body, controller, SeatedHandSide.Left), rightInputStartS, Time.time));

            const float maximumNonTargetArmDriftM = 0.005f;
            const float maximumNonTargetBodySpaceDriftM = 0.001f;
            const float maximumNonTargetBodySpaceRotationDeg = 0.05f;
            const float maximumNonTargetJointStateChangeDeg = 0.01f;
            for (int i = 0; i < nonTargetReport.observations.Count; i++)
            {
                NonTargetMotionObservation observation = nonTargetReport.observations[i];
                UpperLimbArmGeometry nonTargetGeometry = observation.measuredNonTargetSide == "Left"
                    ? leftGeometry : rightGeometry;
                float nonTargetArmReachM =
                    nonTargetGeometry.upperArmLengthM + nonTargetGeometry.forearmLengthM;
                Assert.Greater(nonTargetArmReachM, maximumNonTargetArmDriftM,
                    observation.measuredNonTargetSide + " calibrated reach is too short for the crosstalk bound.");
                observation.maximumAllowedRotationChangeDeg = Mathf.Asin(
                    maximumNonTargetArmDriftM / nonTargetArmReachM) * Mathf.Rad2Deg;
                Assert.LessOrEqual(observation.shoulderDisplacementM, maximumNonTargetArmDriftM,
                    observation.measuredNonTargetSide + " shoulder moved during single-side target input.");
                Assert.LessOrEqual(observation.elbowDisplacementM, maximumNonTargetArmDriftM,
                    observation.measuredNonTargetSide + " elbow moved during single-side target input.");
                Assert.LessOrEqual(observation.wristDisplacementM, maximumNonTargetArmDriftM,
                    observation.measuredNonTargetSide + " wrist moved during single-side target input.");
                Assert.LessOrEqual(observation.shoulderRotationChangeDeg,
                    observation.maximumAllowedRotationChangeDeg,
                    observation.measuredNonTargetSide + " shoulder rotated beyond the 5 mm reach-equivalent software bound.");
                Assert.LessOrEqual(observation.elbowRotationChangeDeg,
                    observation.maximumAllowedRotationChangeDeg,
                    observation.measuredNonTargetSide + " elbow rotated beyond the 5 mm reach-equivalent software bound.");
                Assert.LessOrEqual(observation.wristRotationChangeDeg,
                    observation.maximumAllowedRotationChangeDeg,
                    observation.measuredNonTargetSide + " wrist rotated beyond the 5 mm reach-equivalent software bound.");
                Assert.LessOrEqual(observation.shoulderBodyDisplacementM, maximumNonTargetBodySpaceDriftM,
                    observation.measuredNonTargetSide + " shoulder moved in body space during single-side target input.");
                Assert.LessOrEqual(observation.elbowBodyDisplacementM, maximumNonTargetBodySpaceDriftM,
                    observation.measuredNonTargetSide + " elbow moved in body space during single-side target input.");
                Assert.LessOrEqual(observation.wristBodyDisplacementM, maximumNonTargetBodySpaceDriftM,
                    observation.measuredNonTargetSide + " wrist moved in body space during single-side target input.");
                Assert.LessOrEqual(observation.shoulderBodyRotationChangeDeg, maximumNonTargetBodySpaceRotationDeg,
                    observation.measuredNonTargetSide + " shoulder rotated in body space during single-side target input.");
                Assert.LessOrEqual(observation.elbowBodyRotationChangeDeg, maximumNonTargetBodySpaceRotationDeg,
                    observation.measuredNonTargetSide + " elbow rotated in body space during single-side target input.");
                Assert.LessOrEqual(observation.wristBodyRotationChangeDeg, maximumNonTargetBodySpaceRotationDeg,
                    observation.measuredNonTargetSide + " wrist rotated in body space during single-side target input.");
                Assert.LessOrEqual(observation.maximumJointAngleChangeDeg, maximumNonTargetJointStateChangeDeg,
                    observation.measuredNonTargetSide + " runtime joint state changed during single-side target input.");
            }
            for (int frame = 0; frame < 3; frame++) yield return null;

            bool initialSeatedPosture = body.Seated;
            Assert.IsTrue(lab.TogglePosture(), lab.Status);
            for (int frame = 0; frame < 60; frame++) yield return null;
            Assert.AreNotEqual(initialSeatedPosture, body.Seated,
                "The actual body pose did not enter the alternate posture during metrics capture.");
            Assert.IsTrue(lab.TogglePosture(), lab.Status);
            for (int frame = 0; frame < 60; frame++) yield return null;
            Assert.AreEqual(initialSeatedPosture, body.Seated,
                "The actual body pose did not return to its initial posture during metrics capture.");

            recorder.StopRecording();
            UpperLimbRuntimeMetricsRecorder.SessionDocument document = recorder.BuildDocument();
            Assert.AreEqual("7e5dbfd35a53f3d6d1bf0df049683b2277a73c00", document.baselineCommit);
            Assert.AreEqual("cad0f9cd250cfe100d21d4b0f95f52bbe89889c6", document.rigSceneBaselineCommit);
            Assert.Greater(document.left.sampleCount, 0, "No left-arm runtime metric frames were recorded.");
            Assert.Greater(document.right.sampleCount, 0, "No right-arm runtime metric frames were recorded.");
            Assert.AreEqual(0, document.invalidFrameCount, "Invalid frames must be rejected and counted.");
            Assert.Greater(document.samples.Count, 5);
            Assert.GreaterOrEqual(document.postureSegmentCount, 3,
                "The metric time series must preserve both posture changes and the return transition.");
            Assert.AreEqual(2, document.postureTransitionCount,
                "The metric summary must count both observed seated/standing transitions.");
            Assert.AreEqual(4, document.postureBoundaryFrameCount,
                "Each observed posture transition should mark its first valid left and right samples.");
            Assert.Greater(document.leftSeated.sampleCount, 0, "Left seated-posture samples are missing.");
            Assert.Greater(document.leftStanding.sampleCount, 0, "Left standing-posture samples are missing.");
            Assert.Greater(document.rightSeated.sampleCount, 0, "Right seated-posture samples are missing.");
            Assert.Greater(document.rightStanding.sampleCount, 0, "Right standing-posture samples are missing.");
            Assert.AreEqual(2, nonTargetReport.observations.Count);
            Assert.AreEqual(3, nonTargetReport.schemaVersion);
            Assert.IsTrue(AllNonTargetMetricsFinite(nonTargetReport),
                "Single-side input produced a non-finite non-target arm displacement observation.");
            Assert.Greater(document.left.elbowPoleContinuityPairCount, 0,
                "Left arm runtime must produce consecutive nonsingular elbow-pole observations.");
            Assert.Greater(document.right.elbowPoleContinuityPairCount, 0,
                "Right arm runtime must produce consecutive nonsingular elbow-pole observations.");
            Assert.AreEqual(0, document.left.elbowPoleDirectionFlipCount,
                "The small left target excursion should not reverse the observed elbow pole within a posture segment.");
            Assert.AreEqual(0, document.right.elbowPoleDirectionFlipCount,
                "The small right target excursion should not reverse the observed elbow pole within a posture segment.");
            Assert.AreEqual(document.left.sampleCount, document.left.elbowPoleSampleCount);
            Assert.AreEqual(document.right.sampleCount, document.right.elbowPoleSampleCount);
            Assert.Greater(document.configuredMaximumJointSpeedDegPerSecond, 0f);
            Assert.Greater(document.configuredMaximumJointAccelerationDegPerSecondSquared, 0f);
            for (int i = 0; i < document.samples.Count; i++)
            {
                UpperLimbRuntimeMetricsRecorder.MotionSample sample = document.samples[i];
                Assert.LessOrEqual(sample.maximumAbsJointSpeedDegS,
                    document.configuredMaximumJointSpeedDegPerSecond + 0.1f,
                    sample.side + " applied joint speed exceeded its configured software limit.");
                Assert.LessOrEqual(sample.maximumAbsJointAccelerationDegS2,
                    document.configuredMaximumJointAccelerationDegPerSecondSquared + 1f,
                    sample.side + " applied joint acceleration exceeded its configured software limit.");
            }
            Assert.IsTrue(AllMetricsFinite(document), "The exported metric session contains NaN or Infinity.");
            AssertKinematicStepContinuity(document, "Left");
            AssertKinematicStepContinuity(document, "Right");

            // This is a same-frame software-transform coherence tolerance, not a
            // clinical ROM or human-motion threshold.
            const float maximumSameFrameTransformDriftM = 0.005f;
            int checkedBoundarySamples = 0;
            for (int i = 0; i < document.samples.Count; i++)
            {
                UpperLimbRuntimeMetricsRecorder.MotionSample sample = document.samples[i];
                if (!sample.postureBoundarySample)
                    continue;
                checkedBoundarySamples++;
                Assert.LessOrEqual(sample.postPublishShoulderDisplacementM,
                    maximumSameFrameTransformDriftM,
                    sample.side + " shoulder moved after its posture-boundary motion frame was published.");
                Assert.LessOrEqual(sample.postPublishElbowDisplacementM,
                    maximumSameFrameTransformDriftM,
                    sample.side + " elbow moved after its posture-boundary motion frame was published.");
                Assert.LessOrEqual(sample.postPublishWristDisplacementM,
                    maximumSameFrameTransformDriftM,
                    sample.side + " wrist moved after its posture-boundary motion frame was published.");
            }
            Assert.AreEqual(4, checkedBoundarySamples,
                "Same-frame transform coherence must be checked for both sides across both posture transitions.");

            Assert.AreEqual(7, document.schemaVersion);
            string evidenceDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R84"));
            Directory.CreateDirectory(evidenceDirectory);
            string evidencePath = Path.Combine(evidenceDirectory, "runtime-metrics.json");
            Assert.IsTrue(recorder.WriteJson(evidencePath, out string writeError), writeError);
            Assert.IsTrue(File.Exists(evidencePath));
            Assert.Greater(new FileInfo(evidencePath).Length, 1000);
            string nonTargetPath = Path.Combine(evidenceDirectory, "non-target-motion.json");
            File.WriteAllText(nonTargetPath, JsonUtility.ToJson(nonTargetReport, true));
            Assert.IsTrue(File.Exists(nonTargetPath));
            Assert.Greater(new FileInfo(nonTargetPath).Length, 1000);
        }

        static ArmTransformSnapshot CaptureArm(
            FullBodyPoseController body, BilateralUpperLimbController controller, SeatedHandSide side)
        {
            Transform shoulder = side == SeatedHandSide.Left ? body.leftUpperArm : body.rightUpperArm;
            Transform elbow = side == SeatedHandSide.Left ? body.leftElbow : body.rightElbow;
            Transform wrist = side == SeatedHandSide.Left ? body.leftWrist : body.rightWrist;
            Transform bodySpace = body.bodySpace ? body.bodySpace : body.transform;
            return new ArmTransformSnapshot
            {
                shoulderWorldM = shoulder.position,
                elbowWorldM = elbow.position,
                wristWorldM = wrist.position,
                shoulderWorldRotation = shoulder.rotation,
                elbowWorldRotation = elbow.rotation,
                wristWorldRotation = wrist.rotation,
                shoulderBodyM = bodySpace.InverseTransformPoint(shoulder.position),
                elbowBodyM = bodySpace.InverseTransformPoint(elbow.position),
                wristBodyM = bodySpace.InverseTransformPoint(wrist.position),
                shoulderBodyRotation = Quaternion.Inverse(bodySpace.rotation) * shoulder.rotation,
                elbowBodyRotation = Quaternion.Inverse(bodySpace.rotation) * elbow.rotation,
                wristBodyRotation = Quaternion.Inverse(bodySpace.rotation) * wrist.rotation,
                jointAngles = side == SeatedHandSide.Left ? controller.LeftCurrent : controller.RightCurrent
            };
        }

        static NonTargetMotionObservation MeasureNonTargetMotion(
            SeatedHandSide drivenSide, SeatedHandSide nonTargetSide, FullBodyPoseController body,
            ArmTransformSnapshot start, ArmTransformSnapshot end,
            float startTimeS, float endTimeS)
        {
            return new NonTargetMotionObservation
            {
                drivenSide = drivenSide.ToString(),
                measuredNonTargetSide = nonTargetSide.ToString(),
                inputSource = "UpperLimbTaskLabDriver software spatial target",
                seatedPosture = body.Seated,
                bodyPoseName = body.CurrentPoseName,
                startTimeS = startTimeS,
                endTimeS = endTimeS,
                start = start,
                end = end,
                shoulderDisplacementM = Vector3.Distance(start.shoulderWorldM, end.shoulderWorldM),
                elbowDisplacementM = Vector3.Distance(start.elbowWorldM, end.elbowWorldM),
                wristDisplacementM = Vector3.Distance(start.wristWorldM, end.wristWorldM),
                shoulderRotationChangeDeg = Quaternion.Angle(start.shoulderWorldRotation, end.shoulderWorldRotation),
                elbowRotationChangeDeg = Quaternion.Angle(start.elbowWorldRotation, end.elbowWorldRotation),
                wristRotationChangeDeg = Quaternion.Angle(start.wristWorldRotation, end.wristWorldRotation),
                shoulderBodyDisplacementM = Vector3.Distance(start.shoulderBodyM, end.shoulderBodyM),
                elbowBodyDisplacementM = Vector3.Distance(start.elbowBodyM, end.elbowBodyM),
                wristBodyDisplacementM = Vector3.Distance(start.wristBodyM, end.wristBodyM),
                shoulderBodyRotationChangeDeg = Quaternion.Angle(start.shoulderBodyRotation, end.shoulderBodyRotation),
                elbowBodyRotationChangeDeg = Quaternion.Angle(start.elbowBodyRotation, end.elbowBodyRotation),
                wristBodyRotationChangeDeg = Quaternion.Angle(start.wristBodyRotation, end.wristBodyRotation),
                maximumJointAngleChangeDeg = MaximumJointAngleDifference(start.jointAngles, end.jointAngles)
            };
        }

        static float MaximumJointAngleDifference(UpperLimbJointAngles a, UpperLimbJointAngles b)
        {
            float maximum = 0f;
            for (int i = 0; i < 10; i++)
                maximum = Mathf.Max(maximum, Mathf.Abs(a.Get(i) - b.Get(i)));
            return maximum;
        }

        static bool AllNonTargetMetricsFinite(NonTargetMotionReport report)
        {
            for (int i = 0; i < report.observations.Count; i++)
            {
                NonTargetMotionObservation sample = report.observations[i];
                if (!UpperLimbMetricMath.IsFinite(sample.startTimeS) ||
                    !UpperLimbMetricMath.IsFinite(sample.endTimeS) ||
                    !UpperLimbMetricMath.IsFinite(sample.shoulderDisplacementM) ||
                    !UpperLimbMetricMath.IsFinite(sample.elbowDisplacementM) ||
                    !UpperLimbMetricMath.IsFinite(sample.wristDisplacementM) ||
                    !UpperLimbMetricMath.IsFinite(sample.shoulderRotationChangeDeg) ||
                    !UpperLimbMetricMath.IsFinite(sample.elbowRotationChangeDeg) ||
                    !UpperLimbMetricMath.IsFinite(sample.wristRotationChangeDeg) ||
                    !UpperLimbMetricMath.IsFinite(sample.shoulderBodyDisplacementM) ||
                    !UpperLimbMetricMath.IsFinite(sample.elbowBodyDisplacementM) ||
                    !UpperLimbMetricMath.IsFinite(sample.wristBodyDisplacementM) ||
                    !UpperLimbMetricMath.IsFinite(sample.shoulderBodyRotationChangeDeg) ||
                    !UpperLimbMetricMath.IsFinite(sample.elbowBodyRotationChangeDeg) ||
                    !UpperLimbMetricMath.IsFinite(sample.wristBodyRotationChangeDeg) ||
                    !UpperLimbMetricMath.IsFinite(sample.maximumJointAngleChangeDeg) ||
                    !UpperLimbMetricMath.IsFinite(sample.maximumAllowedRotationChangeDeg) ||
                    sample.maximumAllowedRotationChangeDeg <= 0f ||
                    !UpperLimbMetricMath.IsFinite(sample.start.shoulderWorldM) ||
                    !UpperLimbMetricMath.IsFinite(sample.start.elbowWorldM) ||
                    !UpperLimbMetricMath.IsFinite(sample.start.wristWorldM) ||
                    !UpperLimbMetricMath.IsFinite(sample.end.shoulderWorldM) ||
                    !UpperLimbMetricMath.IsFinite(sample.end.elbowWorldM) ||
                    !UpperLimbMetricMath.IsFinite(sample.end.wristWorldM) ||
                    !UpperLimbMetricMath.IsFinite(sample.start.shoulderWorldRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.start.elbowWorldRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.start.wristWorldRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.start.shoulderBodyM) ||
                    !UpperLimbMetricMath.IsFinite(sample.start.elbowBodyM) ||
                    !UpperLimbMetricMath.IsFinite(sample.start.wristBodyM) ||
                    !UpperLimbMetricMath.IsFinite(sample.start.shoulderBodyRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.start.elbowBodyRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.start.wristBodyRotation) ||
                    !sample.start.jointAngles.IsFinite ||
                    !UpperLimbMetricMath.IsFinite(sample.end.shoulderWorldRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.end.elbowWorldRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.end.wristWorldRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.end.shoulderBodyM) ||
                    !UpperLimbMetricMath.IsFinite(sample.end.elbowBodyM) ||
                    !UpperLimbMetricMath.IsFinite(sample.end.wristBodyM) ||
                    !UpperLimbMetricMath.IsFinite(sample.end.shoulderBodyRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.end.elbowBodyRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.end.wristBodyRotation) ||
                    !sample.end.jointAngles.IsFinite)
                    return false;
            }
            return true;
        }

        static bool AllMetricsFinite(UpperLimbRuntimeMetricsRecorder.SessionDocument document)
        {
            for (int i = 0; i < document.samples.Count; i++)
            {
                UpperLimbRuntimeMetricsRecorder.MotionSample sample = document.samples[i];
                if (!UpperLimbMetricMath.IsFinite(sample.shoulderPositionResidualM) ||
                    string.IsNullOrWhiteSpace(sample.bodyPoseName) || sample.postureSegmentIndex < 0 ||
                    !UpperLimbMetricMath.IsFinite(sample.actualShoulderWorldRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.actualElbowWorldRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.actualWristWorldRotation) ||
                    !UpperLimbMetricMath.IsFinite(sample.actualShoulderBodySpaceM) ||
                    !UpperLimbMetricMath.IsFinite(sample.actualElbowBodySpaceM) ||
                    !UpperLimbMetricMath.IsFinite(sample.actualWristBodySpaceM) ||
                    !UpperLimbMetricMath.IsFinite(sample.bodySpaceWorldPositionM) ||
                    !UpperLimbMetricMath.IsFinite(sample.bodySpaceWorldRotation) ||
                    !sample.jointAnglesDeg.IsFinite || !sample.jointVelocityDegS.IsFinite ||
                    !sample.jointAccelerationDegS2.IsFinite ||
                    !UpperLimbMetricMath.IsFinite(sample.maximumAbsJointSpeedDegS) ||
                    !UpperLimbMetricMath.IsFinite(sample.maximumAbsJointAccelerationDegS2) ||
                    !UpperLimbMetricMath.IsFinite(sample.publishedShoulderWorldM) ||
                    !UpperLimbMetricMath.IsFinite(sample.publishedElbowWorldM) ||
                    !UpperLimbMetricMath.IsFinite(sample.publishedWristWorldM) ||
                    !UpperLimbMetricMath.IsFinite(sample.postPublishShoulderDisplacementM) ||
                    !UpperLimbMetricMath.IsFinite(sample.postPublishElbowDisplacementM) ||
                    !UpperLimbMetricMath.IsFinite(sample.postPublishWristDisplacementM) ||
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

        static void AssertKinematicStepContinuity(
            UpperLimbRuntimeMetricsRecorder.SessionDocument document, string side)
        {
            var samples = new List<UpperLimbRuntimeMetricsRecorder.MotionSample>();
            for (int i = 0; i < document.samples.Count; i++)
                if (document.samples[i].side == side)
                    samples.Add(document.samples[i]);
            samples.Sort((a, b) => a.timestampS.CompareTo(b.timestampS));

            // Bound transform travel by the measured change in applied joint
            // angles and the calibrated arm link lengths. This is a software
            // kinematic closure check, not a clinical speed or ROM threshold.
            const float numericPositionToleranceM = 0.001f;
            const float numericRotationToleranceDeg = 0.5f;
            int checkedPairs = 0;
            for (int i = 1; i < samples.Count; i++)
            {
                UpperLimbRuntimeMetricsRecorder.MotionSample previous = samples[i - 1];
                UpperLimbRuntimeMetricsRecorder.MotionSample current = samples[i];
                double deltaTime = current.timestampS - previous.timestampS;
                if (!(deltaTime > 0d)) continue;

                float angularTravelDeg = 0f;
                for (int dof = 0; dof < 10; dof++)
                    angularTravelDeg += Mathf.Abs(Mathf.DeltaAngle(
                        previous.jointAnglesDeg.Get(dof), current.jointAnglesDeg.Get(dof)));
                float linkReachM = current.calibratedUpperArmLengthM + current.calibratedForearmLengthM;
                float maximumWristStepM = angularTravelDeg * Mathf.Deg2Rad * linkReachM +
                                          numericPositionToleranceM;
                float observedWristStepM = Vector3.Distance(
                    previous.actualWristBodySpaceM, current.actualWristBodySpaceM);
                Assert.LessOrEqual(observedWristStepM, maximumWristStepM,
                    side + " wrist position moved farther than the admitted joint-angle travel can explain " +
                    "between timestamps " + previous.timestampS.ToString("F6") + " and " +
                    current.timestampS.ToString("F6") + ".");

                AssertRotationTravelBound(side, "shoulder", previous, current,
                    previous.actualShoulderWorldRotation, current.actualShoulderWorldRotation,
                    angularTravelDeg, numericRotationToleranceDeg);
                AssertRotationTravelBound(side, "elbow", previous, current,
                    previous.actualElbowWorldRotation, current.actualElbowWorldRotation,
                    angularTravelDeg, numericRotationToleranceDeg);
                AssertRotationTravelBound(side, "wrist", previous, current,
                    previous.actualWristWorldRotation, current.actualWristWorldRotation,
                    angularTravelDeg, numericRotationToleranceDeg);
                checkedPairs++;
            }
            Assert.Greater(checkedPairs, 0, side + " continuity check did not evaluate any consecutive frames.");
        }

        static void AssertRotationTravelBound(
            string side, string joint,
            UpperLimbRuntimeMetricsRecorder.MotionSample previous,
            UpperLimbRuntimeMetricsRecorder.MotionSample current,
            Quaternion previousWorldRotation, Quaternion currentWorldRotation,
            float maximumJointAngularTravelDeg, float numericToleranceDeg)
        {
            Quaternion previousBodyRotation =
                Quaternion.Inverse(previous.bodySpaceWorldRotation) * previousWorldRotation;
            Quaternion currentBodyRotation =
                Quaternion.Inverse(current.bodySpaceWorldRotation) * currentWorldRotation;
            float observedAngularTravelDeg = Quaternion.Angle(previousBodyRotation, currentBodyRotation);
            Assert.LessOrEqual(observedAngularTravelDeg,
                maximumJointAngularTravelDeg + numericToleranceDeg,
                side + " " + joint + " rotation changed farther than the admitted joint-angle travel can explain " +
                "between timestamps " + previous.timestampS.ToString("F6") + " and " +
                current.timestampS.ToString("F6") + ".");
        }

        static IEnumerator WaitForBothSidesSettled(BilateralUpperLimbController controller, int maxFrames)
        {
            const float maximumJointErrorDeg = 0.01f;
            const float maximumJointSpeedDegPerSecond = 0.05f;
            const int requiredStableFrames = 3;
            int stableFrames = 0;
            for (int frame = 0; frame < maxFrames; frame++)
            {
                bool leftStable = IsSettled(controller.LeftCurrent, controller.leftTarget,
                    controller.LeftFrame.jointVelocityDegS, maximumJointErrorDeg,
                    maximumJointSpeedDegPerSecond);
                bool rightStable = IsSettled(controller.RightCurrent, controller.rightTarget,
                    controller.RightFrame.jointVelocityDegS, maximumJointErrorDeg,
                    maximumJointSpeedDegPerSecond);
                if (leftStable && rightStable)
                {
                    stableFrames++;
                    if (stableFrames >= requiredStableFrames) yield break;
                }
                else
                {
                    stableFrames = 0;
                }
                yield return null;
            }
            Assert.Fail("Both arms did not remain settled at their configured software targets.");
        }

        static bool IsSettled(
            UpperLimbJointAngles current, UpperLimbJointAngles goal,
            UpperLimbJointAngles velocity, float maximumErrorDeg,
            float maximumSpeedDegPerSecond)
        {
            for (int i = 0; i < 10; i++)
            {
                if (Mathf.Abs(current.Get(i) - goal.Get(i)) > maximumErrorDeg ||
                    Mathf.Abs(velocity.Get(i)) > maximumSpeedDegPerSecond)
                    return false;
            }
            return true;
        }
    }
}
