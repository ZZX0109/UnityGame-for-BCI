using System.Collections;
using System.Globalization;
using System.IO;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>Checks measured wrist input stays distinct from inferred arm-joint output.</summary>
    public sealed class Game04WristProvenancePlayModeTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const string ArmOnlyMeshPath = "Assets/VirtualHand/Models/FullBody/Generated/Human_Body_UpperLimbArmOnlyShoulderCut.asset";
        const string ArmMeshName = "Human_Body_UpperLimbArmOnlyShoulderCut";
        const float PositionToleranceM = 0.001f;

        [UnityTest]
        public IEnumerator WristSourceAndInferredJointProvenanceStayDistinct()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && !controller; i++)
            {
                controller = Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller) yield return null;
            }
            Assert.IsNotNull(controller, "The saved Game04 bilateral arm adapter was not found.");
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.IsTrue(controller.IsReady, controller.LastAdmissionError);

            FullBodyPoseController body = controller.bodyController;
            Assert.IsNotNull(body);
            SkinnedMeshRenderer bodyRenderer = FindBodyRenderer(body.gameObject);
            Mesh armOnlyMesh = AssetDatabase.LoadAssetAtPath<Mesh>(ArmOnlyMeshPath);
            Assert.IsNotNull(bodyRenderer);
            Assert.IsNotNull(armOnlyMesh);
            Assert.AreEqual(ArmMeshName, armOnlyMesh.name);
            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Transform bodyAnchor = controller.bodySpace ? controller.bodySpace : body.transform;
            Vector3 anchorPosition = bodyAnchor.position;
            Quaternion anchorRotation = bodyAnchor.rotation;
            Vector3 wristStart = body.leftWrist.position;
            Mesh originalMesh = bodyRenderer.sharedMesh;
            Renderer[] renderers = body.GetComponentsInChildren<Renderer>(true);
            bool[] rendererEnabled = new bool[renderers.Length];
            for (int i = 0; i < renderers.Length; i++) rendererEnabled[i] = renderers[i].enabled;
            Animator[] animators = body.GetComponentsInChildren<Animator>(true);
            bool[] animatorEnabled = new bool[animators.Length];
            for (int i = 0; i < animators.Length; i++) animatorEnabled[i] = animators[i].enabled;
            bool previousCollisionGuard = controller.preventProxyPenetration;
            const string sourceId = "Game04.WristProvenanceProbe";

            try
            {
                bodyRenderer.sharedMesh = armOnlyMesh;
                for (int i = 0; i < renderers.Length; i++)
                    renderers[i].enabled = renderers[i] == bodyRenderer || IsUnderElenaHand(renderers[i].transform);
                for (int i = 0; i < animators.Length; i++) animators[i].enabled = false;
                controller.preventProxyPenetration = false;
                Assert.IsTrue(controller.wristPosePredictionOptions.IsValid,
                    "The saved production scene must receive valid defaults for newly added wrist-prediction settings.");
                controller.enableWristPosePrediction = true;
                controller.wristPosePredictionOptions = UpperLimbWristPosePredictionOptions.Default;
                controller.CancelMotion();
                Vector3 wristTarget = wristStart + bodyAnchor.forward * 0.01f;
                Assert.IsTrue(controller.TrySetWristTargetWorld(
                    SeatedHandSide.Left, wristTarget, body.leftWrist.rotation,
                    UpperLimbInputProvenance.SensorMeasured, sourceId, out _),
                    controller.LastAdmissionError);

                yield return null;
                yield return null;

                Assert.IsTrue(controller.TryGetMotionFrame(
                    SeatedHandSide.Left, out UpperLimbMotionFrame frame));
                Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, frame.provenance,
                    "Shoulder, elbow, and forearm angles solved from a wrist target are inferred.");
                Assert.IsTrue(frame.hasOriginalInputMetadata);
                Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, frame.originalProvenance,
                    "The measured wrist source must remain recorded separately from inferred joints.");
                Assert.AreEqual(sourceId, frame.originalSourceId);
                Assert.AreNotEqual(sourceId, frame.sourceId,
                    "The inferred joint solution must not be attributed directly to the wrist source.");
                Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, frame.inputFrameStatus);
                Assert.IsTrue(frame.hasFreshSourceInput);
                Assert.IsTrue(frame.hasMeasuredInput);
                Assert.IsTrue(frame.hasEndEffectorTarget);
                bool sensorHadMeasuredContribution = frame.hasMeasuredInput;

                Vector3 secondMeasuredTarget = wristTarget + bodyAnchor.right * 0.01f;
                Assert.IsTrue(controller.TrySetWristTargetWorld(
                    SeatedHandSide.Left, secondMeasuredTarget, body.leftWrist.rotation,
                    UpperLimbInputProvenance.SensorMeasured, sourceId, out _),
                    controller.LastAdmissionError);
                yield return null;
                Assert.IsTrue(controller.TryGetMotionFrame(
                    SeatedHandSide.Left, out frame));
                Assert.AreEqual(6, frame.schemaVersion);
                Assert.IsTrue(frame.hasWristPosePrediction,
                    "Two fresh same-source wrist samples should exercise the bounded predictor.");
                Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, frame.provenance);
                Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, frame.originalProvenance);
                Assert.AreEqual(sourceId, frame.originalSourceId);
                Assert.AreEqual("Unity.realtimeSinceStartupAsDouble", frame.wristPosePredictionClockId);
                Assert.That(frame.wristPosePredictionHorizonS, Is.GreaterThan(0f));
                Assert.That(frame.wristPosePredictionHorizonS, Is.LessThanOrEqualTo(0.05f));
                Assert.That(frame.wristPosePredictionSourceAgeS, Is.LessThanOrEqualTo(0.1f));
                float sensorPredictionLeadM = Vector3.Dot(
                    frame.requestedWristWorldM - secondMeasuredTarget, bodyAnchor.right);
                Assert.That(sensorPredictionLeadM, Is.GreaterThan(0.001f));
                UpperLimbMotionFrame sensorPredictionFrame = frame;
                bool sensorPredictionWasObserved = frame.hasWristPosePrediction;
                Assert.IsTrue(body.TryGetUpperLimbGeometry(
                    SeatedHandSide.Left, out UpperLimbArmGeometry predictionGeometry));
                float predictionUpperLengthResidualM = Mathf.Abs(
                    Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position) -
                    predictionGeometry.upperArmLengthM);
                float predictionForearmLengthResidualM = Mathf.Abs(
                    Vector3.Distance(body.leftElbow.position, body.leftWrist.position) -
                    predictionGeometry.forearmLengthM);
                float predictionBoneMovementM = Vector3.Distance(wristStart, body.leftWrist.position);
                Assert.That(predictionUpperLengthResidualM, Is.LessThan(0.001f));
                Assert.That(predictionForearmLengthResidualM, Is.LessThan(0.001f));
                Assert.That(predictionBoneMovementM, Is.GreaterThan(0f),
                    "The predicted target must be consumed by the existing Game04 arm bone writer.");
                Assert.That(Vector3.Distance(anchorPosition, bodyAnchor.position), Is.LessThanOrEqualTo(PositionToleranceM));

                yield return new WaitForSecondsRealtime(0.12f);
                bool sensorPredictionStoppedAtSampleAgeLimit = false;
                float sensorFallbackResidualM = float.PositiveInfinity;
                for (int i = 0; i < 10; i++)
                {
                    if (!controller.TryGetMotionFrame(SeatedHandSide.Left, out frame) ||
                        frame.hasWristPosePrediction)
                    {
                        yield return null;
                        continue;
                    }
                    sensorFallbackResidualM = Vector3.Distance(
                        frame.requestedWristWorldM, secondMeasuredTarget);
                    if (sensorFallbackResidualM <= PositionToleranceM)
                    {
                        sensorPredictionStoppedAtSampleAgeLimit = true;
                        break;
                    }
                    yield return null;
                }
                Assert.IsTrue(sensorPredictionStoppedAtSampleAgeLimit,
                    "Game04 must stop extrapolating after the sample-age limit and return to the latest accepted wrist target.");

                const string estimateSourceId = "Game04.WristDeviceEstimateProbe";
                Vector3 estimateTarget = secondMeasuredTarget + bodyAnchor.right * 0.005f;
                Assert.IsTrue(controller.TrySetWristTargetWorld(
                    SeatedHandSide.Left, estimateTarget, body.leftWrist.rotation,
                    UpperLimbInputProvenance.DeviceEstimate, estimateSourceId, out _),
                    controller.LastAdmissionError);
                yield return null;
                yield return null;
                Assert.IsTrue(controller.TryGetMotionFrame(
                    SeatedHandSide.Left, out frame));
                Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, frame.provenance);
                Assert.AreEqual(UpperLimbInputProvenance.DeviceEstimate, frame.originalProvenance);
                Assert.AreEqual(estimateSourceId, frame.originalSourceId);
                Assert.IsFalse(frame.hasMeasuredInput,
                    "A device-estimated wrist position must not be reported as sensor-measured input.");
                Assert.IsTrue(frame.hasFreshSourceInput);
                UpperLimbMotionFrame deviceEstimateFrame = frame;
                bool deviceEstimateWasNotMeasured = !frame.hasMeasuredInput;

                Assert.IsTrue(controller.TrySetJointAngles(
                    SeatedHandSide.Left, controller.LeftCurrent, out _, out _), controller.LastAdmissionError);
                yield return null;
                Assert.IsTrue(controller.TryGetMotionFrame(
                    SeatedHandSide.Left, out frame));
                Assert.AreEqual(controller.inputProvenance, frame.provenance);
                Assert.AreEqual(controller.sourceId, frame.sourceId);
                Assert.AreNotEqual(estimateSourceId, frame.originalSourceId);
                Assert.IsFalse(frame.hasEndEffectorTarget,
                    "A direct joint command must replace the wrist-target IK owner.");
                Assert.IsFalse(frame.hasMeasuredInput);
                Assert.That(Vector3.Distance(anchorPosition, bodyAnchor.position),
                    Is.LessThanOrEqualTo(PositionToleranceM));
                Assert.That(Quaternion.Angle(anchorRotation, bodyAnchor.rotation), Is.LessThanOrEqualTo(0.05f));
                Assert.That(Vector3.Distance(body.leftWrist.position, wristStart), Is.GreaterThan(0f));
                Assert.IsTrue(UpperLimbKinematics.TryForward(
                    leftGeometry, frame.jointAngles, controller.romProfile,
                    out UpperLimbKinematicPose fkPose, out _));
                float fkResidualM = Vector3.Distance(
                    fkPose.wristPositionBodyM,
                    UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, body.leftWrist.position));
                Assert.That(fkResidualM, Is.LessThanOrEqualTo(PositionToleranceM));

                string directory = Path.GetFullPath(Path.Combine(Application.dataPath,
                    "..", "evidence", "MOTION-PREDICTION-R2"));
                Directory.CreateDirectory(directory);
                string json = "{\n" +
                    "  \"evidenceType\": \"Game04 simulated wrist provenance and arm bone readback\",\n" +
                    "  \"scope\": \"arm-only; body-space anchor fixed\",\n" +
                    "  \"testInput\": \"simulated software probes exercise SensorMeasured and DeviceEstimate provenance; no live device or patient data\",\n" +
                    "  \"deviceEstimateArmJointProvenance\": \"" + deviceEstimateFrame.provenance + "\",\n" +
                    "  \"deviceEstimateOriginalWristProvenance\": \"" + deviceEstimateFrame.originalProvenance + "\",\n" +
                    "  \"inferredSourceId\": \"" + deviceEstimateFrame.sourceId + "\",\n" +
                    "  \"originalWristSourceId\": \"" + deviceEstimateFrame.originalSourceId + "\",\n" +
                    "  \"sensorMeasuredProbeHadMeasuredContribution\": " + sensorHadMeasuredContribution.ToString().ToLowerInvariant() + ",\n" +
                    "  \"deviceEstimateWasNotMarkedMeasured\": " + deviceEstimateWasNotMeasured.ToString().ToLowerInvariant() + ",\n" +
                    "  \"directJointCommandClearedWristMetadata\": " + (!frame.hasEndEffectorTarget && frame.originalSourceId != estimateSourceId).ToString().ToLowerInvariant() + ",\n" +
                    "  \"finalArmJointProvenance\": \"" + frame.provenance + "\",\n" +
                    "  \"deviceEstimateInputFrameStatus\": \"" + deviceEstimateFrame.inputFrameStatus + "\",\n" +
                    "  \"deviceEstimateHasMeasuredInputContribution\": " + deviceEstimateFrame.hasMeasuredInput.ToString().ToLowerInvariant() + ",\n" +
                    "  \"sensorWristPredictionObserved\": " + sensorPredictionWasObserved.ToString().ToLowerInvariant() + ",\n" +
                    "  \"sensorPredictionHorizonS\": " + Number(sensorPredictionFrame.wristPosePredictionHorizonS) + ",\n" +
                    "  \"sensorPredictionSourceAgeS\": " + Number(sensorPredictionFrame.wristPosePredictionSourceAgeS) + ",\n" +
                    "  \"sensorPredictionLeadM\": " + Number(sensorPredictionLeadM) + ",\n" +
                    "  \"sensorPredictionBoneMovementM\": " + Number(predictionBoneMovementM) + ",\n" +
                    "  \"sensorPredictionUpperLengthResidualM\": " + Number(predictionUpperLengthResidualM) + ",\n" +
                    "  \"sensorPredictionForearmLengthResidualM\": " + Number(predictionForearmLengthResidualM) + ",\n" +
                    "  \"sensorPredictionStoppedAtSampleAgeLimit\": " + sensorPredictionStoppedAtSampleAgeLimit.ToString().ToLowerInvariant() + ",\n" +
                    "  \"sensorFallbackTargetResidualM\": " + Number(sensorFallbackResidualM) + ",\n" +
                    "  \"leftWristMovementM\": " + Number(Vector3.Distance(body.leftWrist.position, wristStart)) + ",\n" +
                    "  \"maxFkResidualM\": " + Number(fkResidualM) + ",\n" +
                    "  \"fixedBodyAnchorDriftM\": " + Number(Vector3.Distance(anchorPosition, bodyAnchor.position)) + ",\n" +
                    "  \"fixedBodyAnchorRotationDriftDeg\": " + Number(Quaternion.Angle(anchorRotation, bodyAnchor.rotation)) + "\n" +
                    "}\n";
                File.WriteAllText(Path.Combine(directory, "game04-wrist-prediction-runtime.json"), json);
                Debug.LogFormat("Game04 wrist provenance: current={0}, original={1}, source={2}, originalSource={3}, FK residual={4:F9} m.",
                    frame.provenance, frame.originalProvenance, frame.sourceId, frame.originalSourceId, fkResidualM);
            }
            finally
            {
                if (controller) controller.preventProxyPenetration = previousCollisionGuard;
                for (int i = 0; i < animators.Length; i++)
                    if (animators[i]) animators[i].enabled = animatorEnabled[i];
                if (bodyRenderer) bodyRenderer.sharedMesh = originalMesh;
                for (int i = 0; i < renderers.Length; i++)
                    if (renderers[i]) renderers[i].enabled = rendererEnabled[i];
            }
        }

        static SkinnedMeshRenderer FindBodyRenderer(GameObject root)
        {
            Transform body = root.transform.Find("BodyRoot/Visuals/Body");
            return body ? body.GetComponent<SkinnedMeshRenderer>() : null;
        }

        static bool IsUnderElenaHand(Transform transform)
        {
            for (Transform current = transform; current != null; current = current.parent)
                if (current.name == "ElenaHand_L" || current.name == "ElenaHand_R") return true;
            return false;
        }

        static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    }
}
