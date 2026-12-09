#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Rig;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>Verifies the shared dynamic planner on Game04 bare-arm bones.</summary>
    public sealed class Game04SharedMotionArmOnlyPlayModeTests
    {
        const string ArmOnlyMeshPath = "Assets/VirtualHand/Models/FullBody/Generated/Human_Body_UpperLimbArmOnlyShoulderCut.asset";
        const string UpperLimbLabScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const string ArmMeshName = "Human_Body_UpperLimbArmOnlyShoulderCut";
        const float StepS = 1f / 60f;
        const float PositionToleranceM = 0.001f;

        [UnityTest]
        public IEnumerator SharedPlannerRespectsRateBoundsOnBareBilateralArmBones()
        {
            float previousCaptureDelta = Time.captureDeltaTime;
            yield return EditorSceneManager.LoadSceneInPlayMode(
                UpperLimbLabScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            StopSceneTraceRecorders();
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && !controller; i++)
            {
                controller = Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller) yield return null;
            }
            Assert.IsNotNull(controller, "The saved Game04 arm adapter was not found.");
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.IsTrue(controller.IsReady, controller.LastAdmissionError);

            FullBodyPoseController body = controller.bodyController;
            Assert.IsNotNull(body);
            SkinnedMeshRenderer bodyRenderer = FindBodyRenderer(body.gameObject);
            Mesh armOnlyMesh = AssetDatabase.LoadAssetAtPath<Mesh>(ArmOnlyMeshPath);
            Assert.IsNotNull(bodyRenderer);
            Assert.IsNotNull(armOnlyMesh);
            Assert.AreEqual(ArmMeshName, armOnlyMesh.name);
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                out UpperLimbArmGeometry rightGeometry));

            Mesh originalMesh = bodyRenderer.sharedMesh;
            Renderer[] renderers = body.GetComponentsInChildren<Renderer>(true);
            bool[] rendererEnabled = new bool[renderers.Length];
            for (int i = 0; i < renderers.Length; i++) rendererEnabled[i] = renderers[i].enabled;
            Animator[] animators = body.GetComponentsInChildren<Animator>(true);
            bool[] animatorEnabled = new bool[animators.Length];
            for (int i = 0; i < animators.Length; i++) animatorEnabled[i] = animators[i].enabled;
            bool originalCollisionGuard = controller.preventProxyPenetration;
            float originalSpeed = controller.maximumJointSpeedDegPerSecond;
            float originalAcceleration = controller.maximumJointAccelerationDegPerSecondSquared;

            Transform bodyAnchor = controller.bodySpace ? controller.bodySpace : body.transform;
            Vector3 anchorPosition = bodyAnchor.position;
            Quaternion anchorRotation = bodyAnchor.rotation;
            Vector3 leftWristStart = body.leftWrist.position;
            Vector3 rightWristStart = body.rightWrist.position;
            const float maximumSpeedDegS = 36f;
            const float maximumAccelerationDegS2 = 120f;
            const int sampleCount = 180;
            const double maximumSilenceS = 0.2d;
            float maximumObservedSpeedDegS = 0f;
            float maximumObservedAccelerationDegS2 = 0f;
            float maximumFiniteDifferenceSpeedDegS = 0f;
            float maximumFkResidualM = 0f;
            float maximumSegmentResidualM = 0f;
            List<string> samples = new List<string>(sampleCount);

            try
            {
                Time.captureDeltaTime = StepS;
                bodyRenderer.sharedMesh = armOnlyMesh;
                for (int i = 0; i < renderers.Length; i++)
                    renderers[i].enabled = renderers[i] == bodyRenderer || IsUnderElenaHand(renderers[i].transform);
                for (int i = 0; i < animators.Length; i++) animators[i].enabled = false;
                controller.preventProxyPenetration = false;
                controller.maximumJointSpeedDegPerSecond = maximumSpeedDegS;
                controller.maximumJointAccelerationDegPerSecondSquared = maximumAccelerationDegS2;
                AssertOnlyArmRenderersEnabled(renderers);

                UpperLimbJointAngles leftTarget = controller.LeftCurrent;
                leftTarget.shoulderFlexionDeg += 18f;
                leftTarget.shoulderAbductionDeg += 5f;
                leftTarget.elbowFlexionDeg += 16f;
                leftTarget.forearmPronationDeg += 12f;
                leftTarget.wristFlexionDeg += 8f;
                UpperLimbJointAngles rightTarget = controller.RightCurrent;
                rightTarget.shoulderFlexionDeg += 14f;
                rightTarget.shoulderAbductionDeg -= 5f;
                rightTarget.elbowFlexionDeg += 15f;
                rightTarget.forearmPronationDeg -= 12f;
                rightTarget.wristFlexionDeg -= 8f;
                UpperLimbJointAngles previousLeft = controller.LeftCurrent;
                UpperLimbJointAngles previousRight = controller.RightCurrent;

                for (int i = 0; i < sampleCount; i++)
                {
                    long revision = i + 1L;
                    double timestampS = (i + 1) * (double)StepS;
                    UpperLimbJointInputFrame leftInput = CreateFrame(
                        SeatedHandSide.Left, "game04-shared-motion-left", "game04-motion-clock-left",
                        1, revision, timestampS, leftTarget);
                    UpperLimbJointInputFrame rightInput = CreateFrame(
                        SeatedHandSide.Right, "game04-shared-motion-right", "game04-motion-clock-right",
                        1, revision, timestampS, rightTarget);
                    Assert.IsTrue(controller.TrySetBilateralJointInputFrames(
                        leftInput, rightInput, maximumSilenceS, maximumSilenceS,
                        out _, out _, out bool leftClamped, out bool rightClamped),
                        controller.LastAdmissionError);
                    Assert.IsFalse(leftClamped);
                    Assert.IsFalse(rightClamped);
                    yield return null;

                    Assert.IsTrue(controller.TryGetMotionFrame(
                        SeatedHandSide.Left, out UpperLimbMotionFrame leftMotion));
                    Assert.IsTrue(controller.TryGetMotionFrame(
                        SeatedHandSide.Right, out UpperLimbMotionFrame rightMotion));
                    Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, leftMotion.inputFrameStatus);
                    Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, rightMotion.inputFrameStatus);
                    Assert.AreEqual(UpperLimbInputProvenance.Simulated, leftMotion.provenance);
                    Assert.AreEqual(UpperLimbInputProvenance.Simulated, rightMotion.provenance);

                    for (int joint = 0; joint < 10; joint++)
                    {
                        float leftSpeed = Mathf.Abs(leftMotion.jointVelocityDegS.Get(joint));
                        float rightSpeed = Mathf.Abs(rightMotion.jointVelocityDegS.Get(joint));
                        float leftAccel = Mathf.Abs(leftMotion.jointAccelerationDegS2.Get(joint));
                        float rightAccel = Mathf.Abs(rightMotion.jointAccelerationDegS2.Get(joint));
                        maximumObservedSpeedDegS = Mathf.Max(maximumObservedSpeedDegS,
                            Mathf.Max(leftSpeed, rightSpeed));
                        maximumObservedAccelerationDegS2 = Mathf.Max(maximumObservedAccelerationDegS2,
                            Mathf.Max(leftAccel, rightAccel));
                        Assert.That(leftSpeed, Is.LessThanOrEqualTo(maximumSpeedDegS + 0.01f));
                        Assert.That(rightSpeed, Is.LessThanOrEqualTo(maximumSpeedDegS + 0.01f));
                        Assert.That(leftAccel, Is.LessThanOrEqualTo(maximumAccelerationDegS2 + 0.01f));
                        Assert.That(rightAccel, Is.LessThanOrEqualTo(maximumAccelerationDegS2 + 0.01f));
                    }

                    float leftFiniteDifferenceSpeed = MaximumFiniteDifferenceSpeed(
                        previousLeft, leftMotion.finalOutputAngles, StepS);
                    float rightFiniteDifferenceSpeed = MaximumFiniteDifferenceSpeed(
                        previousRight, rightMotion.finalOutputAngles, StepS);
                    float finiteDifferenceSpeed = Mathf.Max(leftFiniteDifferenceSpeed, rightFiniteDifferenceSpeed);
                    maximumFiniteDifferenceSpeedDegS = Mathf.Max(
                        maximumFiniteDifferenceSpeedDegS, finiteDifferenceSpeed);
                    Assert.That(finiteDifferenceSpeed, Is.LessThanOrEqualTo(maximumSpeedDegS + 0.01f));

                    Assert.IsTrue(UpperLimbKinematics.TryForward(leftGeometry,
                        leftMotion.finalOutputAngles, controller.romProfile,
                        out UpperLimbKinematicPose leftPose, out _));
                    Assert.IsTrue(UpperLimbKinematics.TryForward(rightGeometry,
                        rightMotion.finalOutputAngles, controller.romProfile,
                        out UpperLimbKinematicPose rightPose, out _));
                    Vector3 leftElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor,
                        body.leftElbow.position);
                    Vector3 leftWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor,
                        body.leftWrist.position);
                    Vector3 rightElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor,
                        body.rightElbow.position);
                    Vector3 rightWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor,
                        body.rightWrist.position);
                    float leftFkResidualM = Mathf.Max(
                        Vector3.Distance(leftElbowBody, leftPose.elbowPositionBodyM),
                        Vector3.Distance(leftWristBody, leftPose.wristPositionBodyM));
                    float rightFkResidualM = Mathf.Max(
                        Vector3.Distance(rightElbowBody, rightPose.elbowPositionBodyM),
                        Vector3.Distance(rightWristBody, rightPose.wristPositionBodyM));
                    float segmentResidualM = Mathf.Max(
                        Mathf.Abs(Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position) -
                            leftGeometry.upperArmLengthM),
                        Mathf.Max(
                            Mathf.Abs(Vector3.Distance(body.leftElbow.position, body.leftWrist.position) -
                                leftGeometry.forearmLengthM),
                            Mathf.Max(
                                Mathf.Abs(Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position) -
                                    rightGeometry.upperArmLengthM),
                                Mathf.Abs(Vector3.Distance(body.rightElbow.position, body.rightWrist.position) -
                                    rightGeometry.forearmLengthM))));
                    maximumFkResidualM = Mathf.Max(maximumFkResidualM,
                        Mathf.Max(leftFkResidualM, rightFkResidualM));
                    maximumSegmentResidualM = Mathf.Max(maximumSegmentResidualM, segmentResidualM);
                    Assert.That(leftFkResidualM, Is.LessThanOrEqualTo(PositionToleranceM));
                    Assert.That(rightFkResidualM, Is.LessThanOrEqualTo(PositionToleranceM));
                    Assert.That(segmentResidualM, Is.LessThanOrEqualTo(PositionToleranceM));

                    samples.Add("    {\"frame\":" + revision.ToString(CultureInfo.InvariantCulture) +
                        ",\"timeS\":" + Number(timestampS) +
                        ",\"left\":{\"anglesDeg\":" + JointJson(leftMotion.finalOutputAngles) +
                        ",\"elbowBodyM\":" + VectorJson(leftElbowBody) +
                        ",\"wristBodyM\":" + VectorJson(leftWristBody) +
                        ",\"maxJointSpeedDegS\":" + Number(MaximumAbsolute(leftMotion.jointVelocityDegS)) +
                        ",\"maxJointAccelerationDegS2\":" + Number(MaximumAbsolute(leftMotion.jointAccelerationDegS2)) +
                        ",\"fkResidualM\":" + Number(leftFkResidualM) + "}," +
                        "\"right\":{\"anglesDeg\":" + JointJson(rightMotion.finalOutputAngles) +
                        ",\"elbowBodyM\":" + VectorJson(rightElbowBody) +
                        ",\"wristBodyM\":" + VectorJson(rightWristBody) +
                        ",\"maxJointSpeedDegS\":" + Number(MaximumAbsolute(rightMotion.jointVelocityDegS)) +
                        ",\"maxJointAccelerationDegS2\":" + Number(MaximumAbsolute(rightMotion.jointAccelerationDegS2)) +
                        ",\"fkResidualM\":" + Number(rightFkResidualM) + "}}");
                    previousLeft = leftMotion.finalOutputAngles;
                    previousRight = rightMotion.finalOutputAngles;
                }

                Assert.That(MaxJointAngleDifference(leftTarget, controller.LeftCurrent), Is.LessThan(1f));
                Assert.That(MaxJointAngleDifference(rightTarget, controller.RightCurrent), Is.LessThan(1f));
                Assert.That(Vector3.Distance(leftWristStart, body.leftWrist.position), Is.GreaterThan(0.005f));
                Assert.That(Vector3.Distance(rightWristStart, body.rightWrist.position), Is.GreaterThan(0.005f));
                float anchorDriftM = Vector3.Distance(anchorPosition, bodyAnchor.position);
                float anchorRotationDriftDeg = Quaternion.Angle(anchorRotation, bodyAnchor.rotation);
                Assert.That(anchorDriftM, Is.LessThanOrEqualTo(PositionToleranceM));
                Assert.That(anchorRotationDriftDeg, Is.LessThanOrEqualTo(0.05f));

                string directory = Path.GetFullPath(Path.Combine(Application.dataPath,
                    "..", "evidence", "SHARED-MOTION-R6"));
                Directory.CreateDirectory(directory);
                string json = "{\n" +
                    "  \"evidenceType\": \"Unity simulated Game04 shared bilateral planner and bare-arm bone readback\",\n" +
                    "  \"scope\": \"bilateral shoulder-to-wrist arm chain; body space is fixed; no torso or full-body motion\",\n" +
                    "  \"sourceProvenance\": \"Simulated\",\n" +
                    "  \"sampleCount\": " + samples.Count.ToString(CultureInfo.InvariantCulture) + ",\n" +
                    "  \"maximumSpeedBoundDegS\": " + Number(maximumSpeedDegS) + ",\n" +
                    "  \"maximumObservedSpeedDegS\": " + Number(maximumObservedSpeedDegS) + ",\n" +
                    "  \"maximumFiniteDifferenceSpeedDegS\": " + Number(maximumFiniteDifferenceSpeedDegS) + ",\n" +
                    "  \"maximumAccelerationBoundDegS2\": " + Number(maximumAccelerationDegS2) + ",\n" +
                    "  \"maximumObservedAccelerationDegS2\": " + Number(maximumObservedAccelerationDegS2) + ",\n" +
                    "  \"maximumFkResidualM\": " + Number(maximumFkResidualM) + ",\n" +
                    "  \"maximumSegmentLengthResidualM\": " + Number(maximumSegmentResidualM) + ",\n" +
                    "  \"fixedBodyAnchorDriftM\": " + Number(anchorDriftM) + ",\n" +
                    "  \"fixedBodyAnchorRotationDriftDeg\": " + Number(anchorRotationDriftDeg) + ",\n" +
                    "  \"leftWristMovementM\": " + Number(Vector3.Distance(leftWristStart, body.leftWrist.position)) + ",\n" +
                    "  \"rightWristMovementM\": " + Number(Vector3.Distance(rightWristStart, body.rightWrist.position)) + ",\n" +
                    "  \"samples\": [\n" + string.Join(",\n", samples.ToArray()) + "\n  ]\n}\n";
                File.WriteAllText(Path.Combine(directory, "game04-shared-motion-arm-only-runtime.json"), json);
                Debug.LogFormat("Game04 arm-only shared motion: samples={0}, max speed={1:F4}/{2:F4} deg/s, " +
                    "max acceleration={3:F4}/{4:F4} deg/s^2, max FK residual={5:F9} m, " +
                    "max segment residual={6:F9} m, body-anchor drift={7:F9} m.",
                    samples.Count, maximumObservedSpeedDegS, maximumSpeedDegS,
                    maximumObservedAccelerationDegS2, maximumAccelerationDegS2,
                    maximumFkResidualM, maximumSegmentResidualM, anchorDriftM);
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDelta;
                controller.preventProxyPenetration = originalCollisionGuard;
                controller.maximumJointSpeedDegPerSecond = originalSpeed;
                controller.maximumJointAccelerationDegPerSecondSquared = originalAcceleration;
                if (bodyRenderer) bodyRenderer.sharedMesh = originalMesh;
                for (int i = 0; i < renderers.Length; i++)
                    if (renderers[i]) renderers[i].enabled = rendererEnabled[i];
                for (int i = 0; i < animators.Length; i++)
                    if (animators[i]) animators[i].enabled = animatorEnabled[i];
                StopSceneTraceRecorders();
            }
        }

        static UpperLimbJointInputFrame CreateFrame(
            SeatedHandSide side, string sourceId, string clockId,
            long epoch, long revision, double timestampS, UpperLimbJointAngles angles) =>
            new UpperLimbJointInputFrame
            {
                recordType = UpperLimbJointInputFrame.RecordTypeValue,
                schemaVersion = UpperLimbJointInputFrame.CurrentSchemaVersion,
                bodyFrame = UpperLimbJointInputFrame.CanonicalBodyFrame,
                angleUnit = "rad",
                elbowFlexionConventionVersion = 1,
                jointIdentitySchema = UpperLimbJointInputFrame.CanonicalJointIdentitySchema,
                side = side,
                epoch = epoch,
                revision = revision,
                timestampS = timestampS,
                clockId = clockId,
                provenance = UpperLimbInputProvenance.Simulated,
                sourceId = sourceId,
                jointAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(angles)
            };

        static float MaximumFiniteDifferenceSpeed(
            UpperLimbJointAngles previous, UpperLimbJointAngles current, float deltaTimeS)
        {
            float maximum = 0f;
            for (int joint = 0; joint < 10; joint++)
                maximum = Mathf.Max(maximum,
                    Mathf.Abs(current.Get(joint) - previous.Get(joint)) / deltaTimeS);
            return maximum;
        }

        static float MaximumAbsolute(UpperLimbJointAngles values)
        {
            float maximum = 0f;
            for (int joint = 0; joint < 10; joint++)
                maximum = Mathf.Max(maximum, Mathf.Abs(values.Get(joint)));
            return maximum;
        }

        static float MaxJointAngleDifference(UpperLimbJointAngles a, UpperLimbJointAngles b)
        {
            float maximum = 0f;
            for (int joint = 0; joint < 10; joint++)
                maximum = Mathf.Max(maximum, Mathf.Abs(a.Get(joint) - b.Get(joint)));
            return maximum;
        }

        static string JointJson(UpperLimbJointAngles values)
        {
            string[] names = { "shoulderFlexion", "shoulderAbduction", "shoulderRotation",
                "elbowFlexion", "forearmPronation", "wristFlexion", "wristDeviation",
                "clavicleProtraction", "clavicleElevation", "clavicleAxialRotation" };
            List<string> entries = new List<string>(names.Length);
            for (int i = 0; i < names.Length; i++)
                entries.Add("\"" + names[i] + "\":" + Number(values.Get(i)));
            return "{" + string.Join(",", entries.ToArray()) + "}";
        }

        static string VectorJson(Vector3 value) =>
            "[" + Number(value.x) + "," + Number(value.y) + "," + Number(value.z) + "]";

        static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

        static SkinnedMeshRenderer FindBodyRenderer(GameObject root)
        {
            Transform body = root.transform.Find("BodyRoot/Visuals/Body");
            return body ? body.GetComponent<SkinnedMeshRenderer>() : null;
        }

        static void AssertOnlyArmRenderersEnabled(Renderer[] renderers)
        {
            int armSkinCount = 0;
            int handCount = 0;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (!renderer.enabled) continue;
                bool isArmSkin = renderer is SkinnedMeshRenderer skin &&
                    skin.sharedMesh && skin.sharedMesh.name == ArmMeshName;
                bool isHand = IsUnderElenaHand(renderer.transform);
                Assert.IsTrue(isArmSkin || isHand,
                    "Only bare arm skin and hands may render: " + renderer.name);
                armSkinCount += isArmSkin ? 1 : 0;
                handCount += isHand ? 1 : 0;
            }
            Assert.AreEqual(1, armSkinCount);
            Assert.That(handCount, Is.GreaterThanOrEqualTo(2));
        }

        static bool IsUnderElenaHand(Transform transform)
        {
            for (Transform current = transform; current; current = current.parent)
                if (current.name == "ElenaHand_L" || current.name == "ElenaHand_R") return true;
            return false;
        }

        static void StopSceneTraceRecorders()
        {
            UpperLimbTraceRecorder[] recorders = Object.FindObjectsOfType<UpperLimbTraceRecorder>(true);
            for (int i = 0; i < recorders.Length; i++)
            {
                if (!recorders[i]) continue;
                recorders[i].recordOnStart = false;
                if (recorders[i].IsRecording) recorders[i].StopRecording();
            }
        }
    }
}
#endif
