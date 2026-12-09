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
    /// <summary>Checks one stale Game04 arm stream while the opposite arm remains live.</summary>
    public sealed class Game04RightTrackingLossIsolationPlayModeTests
    {
        const string ArmOnlyMeshPath = "Assets/VirtualHand/Models/FullBody/Generated/Human_Body_UpperLimbArmOnlyShoulderCut.asset";
        const string UpperLimbLabScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const string ArmMeshName = "Human_Body_UpperLimbArmOnlyShoulderCut";
        const double SilenceLimitS = 0.22d;
        const float PositionToleranceM = 0.001f;

        [UnityTest]
        public IEnumerator RightTrackingLossHoldsRightBonesWhileLeftArmContinuesAndRecovers()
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
            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));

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
            Vector3 rightWristStart = body.rightWrist.position;
            Vector3 leftWristStart = body.leftWrist.position;
            const double refreshS = 0.04d;
            const int preLossRefreshCount = 8;
            const int postLossRefreshCount = 12;
            const int recoveryRefreshCount = 10;
            const float maximumSpeedDegS = 36f;
            const float maximumAccelerationDegS2 = 120f;

            try
            {
                Time.captureDeltaTime = 0f;
                bodyRenderer.sharedMesh = armOnlyMesh;
                for (int i = 0; i < renderers.Length; i++)
                    renderers[i].enabled = renderers[i] == bodyRenderer || IsUnderElenaHand(renderers[i].transform);
                for (int i = 0; i < animators.Length; i++) animators[i].enabled = false;
                controller.preventProxyPenetration = false;
                controller.maximumJointSpeedDegPerSecond = maximumSpeedDegS;
                controller.maximumJointAccelerationDegPerSecondSquared = maximumAccelerationDegS2;
                AssertOnlyArmRenderersEnabled(renderers);

                UpperLimbJointAngles rightTarget = controller.RightCurrent;
                rightTarget.shoulderFlexionDeg += 24f;
                rightTarget.elbowFlexionDeg += 12f;
                UpperLimbJointAngles leftTarget = controller.LeftCurrent;
                leftTarget.shoulderFlexionDeg += 30f;
                leftTarget.shoulderAbductionDeg -= 7f;
                leftTarget.elbowFlexionDeg += 14f;
                leftTarget.forearmPronationDeg -= 10f;
                UpperLimbJointAngles recoveredRightTarget = rightTarget;
                recoveredRightTarget.shoulderAbductionDeg += 7f;

                var receipts = new List<UpperLimbInputFrameReceipt>();
                controller.InputFrameReceiptProduced += receipts.Add;
                long rightRevision = 1;
                long leftRevision = 1;
                double rightTimestampS = 0.1d;
                double leftTimestampS = 0.1d;
                List<string> trace = new List<string>(preLossRefreshCount + postLossRefreshCount + recoveryRefreshCount + 1);
                float maximumFkResidualM = 0f;
                float maximumSegmentResidualM = 0f;
                float maximumRightHeldWristDriftM = 0f;
                bool staleCaptured = false;
                UpperLimbJointAngles heldRightAngles = default;
                Vector3 heldElbow = default;
                Vector3 heldWrist = default;
                Quaternion heldUpperRotation = default;
                Quaternion heldElbowRotation = default;
                Quaternion heldWristRotation = default;
                Vector3 leftWristAtStale = default;

                try
                {
                    Submit(controller, SeatedHandSide.Right, "game04-loss-right", "game04-loss-clock-right",
                        rightRevision, rightTimestampS, rightTarget);
                    Submit(controller, SeatedHandSide.Left, "game04-live-left", "game04-live-clock-left",
                        leftRevision, leftTimestampS, leftTarget);

                    for (int i = 0; i < preLossRefreshCount; i++)
                    {
                        yield return new WaitForSecondsRealtime((float)refreshS);
                        rightRevision++;
                        leftRevision++;
                        rightTimestampS += refreshS;
                        leftTimestampS += refreshS;
                        Submit(controller, SeatedHandSide.Right, "game04-loss-right", "game04-loss-clock-right",
                            rightRevision, rightTimestampS, rightTarget);
                        Submit(controller, SeatedHandSide.Left, "game04-live-left", "game04-live-clock-left",
                            leftRevision, leftTimestampS, leftTarget);
                        AppendSample(controller, body, bodyAnchor, rightGeometry, leftGeometry,
                            "both_fresh", i, rightWristStart, leftWristStart, trace,
                            ref maximumFkResidualM, ref maximumSegmentResidualM);
                    }

                    Assert.That(Vector3.Distance(rightWristStart, body.rightWrist.position), Is.GreaterThan(0.005f));
                    Assert.That(Vector3.Distance(leftWristStart, body.leftWrist.position), Is.GreaterThan(0.005f));

                    for (int i = 0; i < postLossRefreshCount; i++)
                    {
                        yield return new WaitForSecondsRealtime((float)refreshS);
                        leftRevision++;
                        leftTimestampS += refreshS;
                        Submit(controller, SeatedHandSide.Left, "game04-live-left", "game04-live-clock-left",
                            leftRevision, leftTimestampS, leftTarget);

                        Assert.IsTrue(controller.TryGetJointInputStreamState(
                            SeatedHandSide.Right, out UpperLimbInputStreamSnapshot rightState));
                        if (rightState.stale && !staleCaptured)
                        {
                            staleCaptured = true;
                            heldRightAngles = controller.RightCurrent;
                            heldElbow = body.rightElbow.position;
                            heldWrist = body.rightWrist.position;
                            heldUpperRotation = body.rightUpperArm.rotation;
                            heldElbowRotation = body.rightElbow.rotation;
                            heldWristRotation = body.rightWrist.rotation;
                            leftWristAtStale = body.leftWrist.position;
                        }

                        if (staleCaptured)
                        {
                            Assert.IsTrue(rightState.stale);
                            Assert.That(MaxJointAngleDifference(heldRightAngles, controller.RightCurrent), Is.LessThan(0.001f));
                            Assert.That(Vector3.Distance(heldElbow, body.rightElbow.position), Is.LessThanOrEqualTo(PositionToleranceM));
                            Assert.That(Vector3.Distance(heldWrist, body.rightWrist.position), Is.LessThanOrEqualTo(PositionToleranceM));
                            maximumRightHeldWristDriftM = Mathf.Max(maximumRightHeldWristDriftM,
                                Vector3.Distance(heldWrist, body.rightWrist.position));
                            Assert.That(Quaternion.Angle(heldUpperRotation, body.rightUpperArm.rotation), Is.LessThanOrEqualTo(0.05f));
                            Assert.That(Quaternion.Angle(heldElbowRotation, body.rightElbow.rotation), Is.LessThanOrEqualTo(0.05f));
                            Assert.That(Quaternion.Angle(heldWristRotation, body.rightWrist.rotation), Is.LessThanOrEqualTo(0.05f));
                            Assert.IsTrue(controller.TryGetMotionFrame(
                                SeatedHandSide.Right, out UpperLimbMotionFrame heldMotion));
                            Assert.AreEqual(UpperLimbInputFrameStatus.StaleHeld, heldMotion.inputFrameStatus);
                            Assert.That(MaximumAbsolute(heldMotion.jointVelocityDegS), Is.LessThan(0.001f));
                            Assert.IsTrue(controller.TryGetJointInputStreamState(
                                SeatedHandSide.Left, out UpperLimbInputStreamSnapshot leftState));
                            Assert.IsFalse(leftState.stale);
                        }

                        AppendSample(controller, body, bodyAnchor, rightGeometry, leftGeometry,
                            staleCaptured ? "right_held_left_live" : "right_silence_left_live",
                            preLossRefreshCount + i, rightWristStart, leftWristStart, trace,
                            ref maximumFkResidualM, ref maximumSegmentResidualM);
                    }

                    Assert.IsTrue(staleCaptured, "The right input stream did not enter stale hold.");
                    Assert.IsTrue(receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.TrackingLost &&
                        r.frame.side == SeatedHandSide.Right));
                    float leftMovementWhileRightHeldM = Vector3.Distance(leftWristAtStale, body.leftWrist.position);
                    Assert.That(leftMovementWhileRightHeldM, Is.GreaterThan(0.005f));

                    for (int i = 0; i < recoveryRefreshCount; i++)
                    {
                        yield return new WaitForSecondsRealtime((float)refreshS);
                        rightRevision++;
                        leftRevision++;
                        rightTimestampS += refreshS;
                        leftTimestampS += refreshS;
                        Submit(controller, SeatedHandSide.Right, "game04-loss-right", "game04-loss-clock-right",
                            rightRevision, rightTimestampS, recoveredRightTarget);
                        Submit(controller, SeatedHandSide.Left, "game04-live-left", "game04-live-clock-left",
                            leftRevision, leftTimestampS, leftTarget);
                        Assert.IsTrue(controller.TryGetJointInputStreamState(
                            SeatedHandSide.Right, out UpperLimbInputStreamSnapshot recoveredState));
                        Assert.IsFalse(recoveredState.stale);
                        Assert.IsTrue(controller.TryGetMotionFrame(
                            SeatedHandSide.Left, out UpperLimbMotionFrame leftMotion));
                        Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, leftMotion.inputFrameStatus);
                        AppendSample(controller, body, bodyAnchor, rightGeometry, leftGeometry,
                            "right_recovered_both_live", preLossRefreshCount + postLossRefreshCount + i,
                            rightWristStart, leftWristStart, trace,
                            ref maximumFkResidualM, ref maximumSegmentResidualM);
                    }

                    yield return null;
                    Assert.IsTrue(controller.TryGetMotionFrame(
                        SeatedHandSide.Right, out UpperLimbMotionFrame rightRecoveredMotion));
                    Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, rightRecoveredMotion.inputFrameStatus);
                    Assert.IsTrue(rightRecoveredMotion.hasFreshSourceInput);
                    Assert.AreEqual(UpperLimbInputProvenance.Simulated, rightRecoveredMotion.provenance);
                    Assert.IsTrue(receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.TrackingRecovered &&
                        r.frame.side == SeatedHandSide.Right));
                    float rightMovementAfterRecoveryM = Vector3.Distance(heldWrist, body.rightWrist.position);
                    Assert.That(rightMovementAfterRecoveryM, Is.GreaterThan(0.005f));
                    Assert.IsTrue(controller.TryGetJointInputStreamState(
                        SeatedHandSide.Left, out UpperLimbInputStreamSnapshot leftFinalState));
                    Assert.IsFalse(leftFinalState.stale);
                    Assert.IsTrue(controller.TryGetMotionFrame(
                        SeatedHandSide.Left, out UpperLimbMotionFrame leftFinalMotion));
                    Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, leftFinalMotion.inputFrameStatus);
                    Assert.AreEqual(leftRevision, leftFinalMotion.sourceRevision);

                    float bodyAnchorDriftM = Vector3.Distance(anchorPosition, bodyAnchor.position);
                    float bodyAnchorRotationDriftDeg = Quaternion.Angle(anchorRotation, bodyAnchor.rotation);
                    Assert.That(bodyAnchorDriftM, Is.LessThanOrEqualTo(PositionToleranceM));
                    Assert.That(bodyAnchorRotationDriftDeg, Is.LessThanOrEqualTo(0.05f));

                    string directory = Path.GetFullPath(Path.Combine(Application.dataPath,
                        "..", "evidence", "SHARED-MOTION-R8"));
                    Directory.CreateDirectory(directory);
                    string json = "{\n" +
                        "  \"evidenceType\": \"Unity simulated Game04 right-side tracking loss isolation and arm bone readback\",\n" +
                        "  \"scope\": \"arm-only bare skin and hands; right stream stale/held while left stream continues; then right recovers; body space fixed\",\n" +
                        "  \"sourceProvenance\": \"Simulated\",\n" +
                        "  \"traceSampleCount\": " + trace.Count.ToString(CultureInfo.InvariantCulture) + ",\n" +
                        "  \"maximumRightHeldWristDriftM\": " + Number(maximumRightHeldWristDriftM) + ",\n" +
                        "  \"rightRecoveredWristMovementM\": " + Number(rightMovementAfterRecoveryM) + ",\n" +
                        "  \"leftMovementWhileRightHeldM\": " + Number(leftMovementWhileRightHeldM) + ",\n" +
                        "  \"maximumFkResidualM\": " + Number(maximumFkResidualM) + ",\n" +
                        "  \"maximumSegmentLengthResidualM\": " + Number(maximumSegmentResidualM) + ",\n" +
                        "  \"fixedBodyAnchorDriftM\": " + Number(bodyAnchorDriftM) + ",\n" +
                        "  \"fixedBodyAnchorRotationDriftDeg\": " + Number(bodyAnchorRotationDriftDeg) + ",\n" +
                        "  \"trackingLostReceipt\": true,\n  \"trackingRecoveredReceipt\": true,\n" +
                        "  \"samples\": [\n" + string.Join(",\n", trace.ToArray()) + "\n  ]\n}\n";
                    File.WriteAllText(Path.Combine(directory, "game04-right-loss-isolation-runtime.json"), json);
                    Debug.LogFormat("Game04 per-side stale isolation: held-right drift={0:F9} m, " +
                        "left movement during right hold={1:F6} m, right recovery movement={2:F6} m, " +
                        "max FK residual={3:F9} m, max segment residual={4:F9} m, anchor drift={5:F9} m.",
                        maximumRightHeldWristDriftM,
                        leftMovementWhileRightHeldM, rightMovementAfterRecoveryM,
                        maximumFkResidualM, maximumSegmentResidualM, bodyAnchorDriftM);
                }
                finally
                {
                    controller.InputFrameReceiptProduced -= receipts.Add;
                }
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

        static void Submit(BilateralUpperLimbController controller,
            SeatedHandSide side, string sourceId, string clockId,
            long revision, double timestampS, UpperLimbJointAngles angles)
        {
            UpperLimbJointInputFrame frame = CreateFrame(side, sourceId, clockId,
                revision, timestampS, angles);
            Assert.IsTrue(controller.TrySetJointInputFrame(frame, SilenceLimitS,
                out _, out bool wasClamped), controller.LastAdmissionError);
            Assert.IsFalse(wasClamped);
        }

        static UpperLimbJointInputFrame CreateFrame(SeatedHandSide side,
            string sourceId, string clockId, long revision, double timestampS,
            UpperLimbJointAngles angles) => new UpperLimbJointInputFrame
            {
                recordType = UpperLimbJointInputFrame.RecordTypeValue,
                schemaVersion = UpperLimbJointInputFrame.CurrentSchemaVersion,
                bodyFrame = UpperLimbJointInputFrame.CanonicalBodyFrame,
                angleUnit = "rad",
                elbowFlexionConventionVersion = 1,
                jointIdentitySchema = UpperLimbJointInputFrame.CanonicalJointIdentitySchema,
                side = side,
                epoch = 1,
                revision = revision,
                timestampS = timestampS,
                clockId = clockId,
                provenance = UpperLimbInputProvenance.Simulated,
                sourceId = sourceId,
                jointAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(angles)
            };

        static void AppendSample(BilateralUpperLimbController controller,
            FullBodyPoseController body, Transform bodyAnchor,
            UpperLimbArmGeometry rightGeometry, UpperLimbArmGeometry leftGeometry,
            string phase, int index, Vector3 rightStart, Vector3 leftStart,
            List<string> trace, ref float maximumFkResidualM,
            ref float maximumSegmentResidualM)
        {
            Assert.IsTrue(controller.TryGetMotionFrame(
                SeatedHandSide.Right, out UpperLimbMotionFrame rightMotion));
            Assert.IsTrue(controller.TryGetMotionFrame(
                SeatedHandSide.Left, out UpperLimbMotionFrame leftMotion));
            Assert.IsTrue(UpperLimbKinematics.TryForward(rightGeometry,
                rightMotion.finalOutputAngles, controller.romProfile,
                out UpperLimbKinematicPose rightPose, out _));
            Assert.IsTrue(UpperLimbKinematics.TryForward(leftGeometry,
                leftMotion.finalOutputAngles, controller.romProfile,
                out UpperLimbKinematicPose leftPose, out _));
            Vector3 rightElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, body.rightElbow.position);
            Vector3 rightWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, body.rightWrist.position);
            Vector3 leftElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, body.leftElbow.position);
            Vector3 leftWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, body.leftWrist.position);
            float rightResidual = Mathf.Max(Vector3.Distance(rightElbowBody, rightPose.elbowPositionBodyM),
                Vector3.Distance(rightWristBody, rightPose.wristPositionBodyM));
            float leftResidual = Mathf.Max(Vector3.Distance(leftElbowBody, leftPose.elbowPositionBodyM),
                Vector3.Distance(leftWristBody, leftPose.wristPositionBodyM));
            float segmentResidual = Mathf.Max(
                Mathf.Abs(Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position) - rightGeometry.upperArmLengthM),
                Mathf.Max(Mathf.Abs(Vector3.Distance(body.rightElbow.position, body.rightWrist.position) - rightGeometry.forearmLengthM),
                Mathf.Max(Mathf.Abs(Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position) - leftGeometry.upperArmLengthM),
                    Mathf.Abs(Vector3.Distance(body.leftElbow.position, body.leftWrist.position) - leftGeometry.forearmLengthM))));
            maximumFkResidualM = Mathf.Max(maximumFkResidualM, Mathf.Max(rightResidual, leftResidual));
            maximumSegmentResidualM = Mathf.Max(maximumSegmentResidualM, segmentResidual);
            Assert.That(rightResidual, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(leftResidual, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(segmentResidual, Is.LessThanOrEqualTo(PositionToleranceM));
            trace.Add("    {\"index\":" + index.ToString(CultureInfo.InvariantCulture) +
                ",\"phase\":\"" + phase + "\",\"rightStatus\":\"" + rightMotion.inputFrameStatus +
                "\",\"leftStatus\":\"" + leftMotion.inputFrameStatus +
                "\",\"rightRevision\":" + rightMotion.sourceRevision.ToString(CultureInfo.InvariantCulture) +
                ",\"leftRevision\":" + leftMotion.sourceRevision.ToString(CultureInfo.InvariantCulture) +
                ",\"rightWristBodyM\":" + VectorJson(rightWristBody) +
                ",\"leftWristBodyM\":" + VectorJson(leftWristBody) +
                ",\"rightWristMovementM\":" + Number(Vector3.Distance(rightStart, body.rightWrist.position)) +
                ",\"leftWristMovementM\":" + Number(Vector3.Distance(leftStart, body.leftWrist.position)) +
                ",\"rightMaxSpeedDegS\":" + Number(MaximumAbsolute(rightMotion.jointVelocityDegS)) +
                ",\"leftMaxSpeedDegS\":" + Number(MaximumAbsolute(leftMotion.jointVelocityDegS)) +
                ",\"rightFkResidualM\":" + Number(rightResidual) +
                ",\"leftFkResidualM\":" + Number(leftResidual) + "}");
        }

        static float MaximumAbsolute(UpperLimbJointAngles values)
        {
            float maximum = 0f;
            for (int i = 0; i < 10; i++) maximum = Mathf.Max(maximum, Mathf.Abs(values.Get(i)));
            return maximum;
        }

        static float MaxJointAngleDifference(UpperLimbJointAngles a, UpperLimbJointAngles b)
        {
            float maximum = 0f;
            for (int i = 0; i < 10; i++) maximum = Mathf.Max(maximum, Mathf.Abs(a.Get(i) - b.Get(i)));
            return maximum;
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
                bool isArm = renderer is SkinnedMeshRenderer skin &&
                    skin.sharedMesh && skin.sharedMesh.name == ArmMeshName;
                bool isHand = IsUnderElenaHand(renderer.transform);
                Assert.IsTrue(isArm || isHand,
                    "Only bare arm skin and Elena hands may render: " + renderer.name);
                if (isArm) armSkinCount++;
                if (isHand) handCount++;
            }
            Assert.AreEqual(1, armSkinCount);
            Assert.That(handCount, Is.GreaterThanOrEqualTo(2));
        }

        static bool IsUnderElenaHand(Transform transform)
        {
            for (Transform current = transform; current != null; current = current.parent)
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
