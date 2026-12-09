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
    public sealed class Game04PerSideLossIsolationPlayModeTests
    {
        const string ArmOnlyMeshPath = "Assets/VirtualHand/Models/FullBody/Generated/Human_Body_UpperLimbArmOnlyShoulderCut.asset";
        const string UpperLimbLabScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const string ArmMeshName = "Human_Body_UpperLimbArmOnlyShoulderCut";
        const double SilenceLimitS = 0.22d;
        const float PositionToleranceM = 0.001f;

        [UnityTest]
        public IEnumerator LeftTrackingLossHoldsLeftBonesWhileRightArmContinuesAndRecovers()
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
                SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));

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

                UpperLimbJointAngles leftTarget = controller.LeftCurrent;
                leftTarget.shoulderFlexionDeg += 24f;
                leftTarget.elbowFlexionDeg += 12f;
                UpperLimbJointAngles rightTarget = controller.RightCurrent;
                rightTarget.shoulderFlexionDeg += 30f;
                rightTarget.shoulderAbductionDeg -= 7f;
                rightTarget.elbowFlexionDeg += 14f;
                rightTarget.forearmPronationDeg -= 10f;
                UpperLimbJointAngles recoveredLeftTarget = leftTarget;
                recoveredLeftTarget.shoulderAbductionDeg += 7f;

                var receipts = new List<UpperLimbInputFrameReceipt>();
                controller.InputFrameReceiptProduced += receipts.Add;
                long leftRevision = 1;
                long rightRevision = 1;
                double leftTimestampS = 0.1d;
                double rightTimestampS = 0.1d;
                List<string> trace = new List<string>(preLossRefreshCount + postLossRefreshCount + recoveryRefreshCount + 1);
                float maximumFkResidualM = 0f;
                float maximumSegmentResidualM = 0f;
                float maximumLeftHeldWristDriftM = 0f;
                bool staleCaptured = false;
                UpperLimbJointAngles heldLeftAngles = default;
                Vector3 heldElbow = default;
                Vector3 heldWrist = default;
                Quaternion heldUpperRotation = default;
                Quaternion heldElbowRotation = default;
                Quaternion heldWristRotation = default;
                Vector3 rightWristAtStale = default;

                try
                {
                    Submit(controller, SeatedHandSide.Left, "game04-loss-left", "game04-loss-clock-left",
                        leftRevision, leftTimestampS, leftTarget);
                    Submit(controller, SeatedHandSide.Right, "game04-live-right", "game04-live-clock-right",
                        rightRevision, rightTimestampS, rightTarget);

                    for (int i = 0; i < preLossRefreshCount; i++)
                    {
                        yield return new WaitForSecondsRealtime((float)refreshS);
                        leftRevision++;
                        rightRevision++;
                        leftTimestampS += refreshS;
                        rightTimestampS += refreshS;
                        Submit(controller, SeatedHandSide.Left, "game04-loss-left", "game04-loss-clock-left",
                            leftRevision, leftTimestampS, leftTarget);
                        Submit(controller, SeatedHandSide.Right, "game04-live-right", "game04-live-clock-right",
                            rightRevision, rightTimestampS, rightTarget);
                        AppendSample(controller, body, bodyAnchor, leftGeometry, rightGeometry,
                            "both_fresh", i, leftWristStart, rightWristStart, trace,
                            ref maximumFkResidualM, ref maximumSegmentResidualM);
                    }

                    Assert.That(Vector3.Distance(leftWristStart, body.leftWrist.position), Is.GreaterThan(0.005f));
                    Assert.That(Vector3.Distance(rightWristStart, body.rightWrist.position), Is.GreaterThan(0.005f));

                    for (int i = 0; i < postLossRefreshCount; i++)
                    {
                        yield return new WaitForSecondsRealtime((float)refreshS);
                        rightRevision++;
                        rightTimestampS += refreshS;
                        Submit(controller, SeatedHandSide.Right, "game04-live-right", "game04-live-clock-right",
                            rightRevision, rightTimestampS, rightTarget);

                        Assert.IsTrue(controller.TryGetJointInputStreamState(
                            SeatedHandSide.Left, out UpperLimbInputStreamSnapshot leftState));
                        if (leftState.stale && !staleCaptured)
                        {
                            staleCaptured = true;
                            heldLeftAngles = controller.LeftCurrent;
                            heldElbow = body.leftElbow.position;
                            heldWrist = body.leftWrist.position;
                            heldUpperRotation = body.leftUpperArm.rotation;
                            heldElbowRotation = body.leftElbow.rotation;
                            heldWristRotation = body.leftWrist.rotation;
                            rightWristAtStale = body.rightWrist.position;
                        }

                        if (staleCaptured)
                        {
                            Assert.IsTrue(leftState.stale);
                            Assert.That(MaxJointAngleDifference(heldLeftAngles, controller.LeftCurrent), Is.LessThan(0.001f));
                            Assert.That(Vector3.Distance(heldElbow, body.leftElbow.position), Is.LessThanOrEqualTo(PositionToleranceM));
                            Assert.That(Vector3.Distance(heldWrist, body.leftWrist.position), Is.LessThanOrEqualTo(PositionToleranceM));
                            maximumLeftHeldWristDriftM = Mathf.Max(maximumLeftHeldWristDriftM,
                                Vector3.Distance(heldWrist, body.leftWrist.position));
                            Assert.That(Quaternion.Angle(heldUpperRotation, body.leftUpperArm.rotation), Is.LessThanOrEqualTo(0.05f));
                            Assert.That(Quaternion.Angle(heldElbowRotation, body.leftElbow.rotation), Is.LessThanOrEqualTo(0.05f));
                            Assert.That(Quaternion.Angle(heldWristRotation, body.leftWrist.rotation), Is.LessThanOrEqualTo(0.05f));
                            Assert.IsTrue(controller.TryGetMotionFrame(
                                SeatedHandSide.Left, out UpperLimbMotionFrame heldMotion));
                            Assert.AreEqual(UpperLimbInputFrameStatus.StaleHeld, heldMotion.inputFrameStatus);
                            Assert.That(MaximumAbsolute(heldMotion.jointVelocityDegS), Is.LessThan(0.001f));
                            Assert.IsTrue(controller.TryGetJointInputStreamState(
                                SeatedHandSide.Right, out UpperLimbInputStreamSnapshot rightState));
                            Assert.IsFalse(rightState.stale);
                        }

                        AppendSample(controller, body, bodyAnchor, leftGeometry, rightGeometry,
                            staleCaptured ? "left_held_right_live" : "left_silence_right_live",
                            preLossRefreshCount + i, leftWristStart, rightWristStart, trace,
                            ref maximumFkResidualM, ref maximumSegmentResidualM);
                    }

                    Assert.IsTrue(staleCaptured, "The left input stream did not enter stale hold.");
                    Assert.IsTrue(receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.TrackingLost &&
                        r.frame.side == SeatedHandSide.Left));
                    float rightMovementWhileLeftHeldM = Vector3.Distance(rightWristAtStale, body.rightWrist.position);
                    Assert.That(rightMovementWhileLeftHeldM, Is.GreaterThan(0.005f));

                    for (int i = 0; i < recoveryRefreshCount; i++)
                    {
                        yield return new WaitForSecondsRealtime((float)refreshS);
                        leftRevision++;
                        rightRevision++;
                        leftTimestampS += refreshS;
                        rightTimestampS += refreshS;
                        Submit(controller, SeatedHandSide.Left, "game04-loss-left", "game04-loss-clock-left",
                            leftRevision, leftTimestampS, recoveredLeftTarget);
                        Submit(controller, SeatedHandSide.Right, "game04-live-right", "game04-live-clock-right",
                            rightRevision, rightTimestampS, rightTarget);
                        Assert.IsTrue(controller.TryGetJointInputStreamState(
                            SeatedHandSide.Left, out UpperLimbInputStreamSnapshot recoveredState));
                        Assert.IsFalse(recoveredState.stale);
                        Assert.IsTrue(controller.TryGetMotionFrame(
                            SeatedHandSide.Right, out UpperLimbMotionFrame rightMotion));
                        Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, rightMotion.inputFrameStatus);
                        AppendSample(controller, body, bodyAnchor, leftGeometry, rightGeometry,
                            "left_recovered_both_live", preLossRefreshCount + postLossRefreshCount + i,
                            leftWristStart, rightWristStart, trace,
                            ref maximumFkResidualM, ref maximumSegmentResidualM);
                    }

                    yield return null;
                    Assert.IsTrue(controller.TryGetMotionFrame(
                        SeatedHandSide.Left, out UpperLimbMotionFrame leftRecoveredMotion));
                    Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, leftRecoveredMotion.inputFrameStatus);
                    Assert.IsTrue(leftRecoveredMotion.hasFreshSourceInput);
                    Assert.AreEqual(UpperLimbInputProvenance.Simulated, leftRecoveredMotion.provenance);
                    Assert.IsTrue(receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.TrackingRecovered &&
                        r.frame.side == SeatedHandSide.Left));
                    float leftMovementAfterRecoveryM = Vector3.Distance(heldWrist, body.leftWrist.position);
                    Assert.That(leftMovementAfterRecoveryM, Is.GreaterThan(0.005f));
                    Assert.IsTrue(controller.TryGetJointInputStreamState(
                        SeatedHandSide.Right, out UpperLimbInputStreamSnapshot rightFinalState));
                    Assert.IsFalse(rightFinalState.stale);
                    Assert.IsTrue(controller.TryGetMotionFrame(
                        SeatedHandSide.Right, out UpperLimbMotionFrame rightFinalMotion));
                    Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, rightFinalMotion.inputFrameStatus);
                    Assert.AreEqual(rightRevision, rightFinalMotion.sourceRevision);

                    float bodyAnchorDriftM = Vector3.Distance(anchorPosition, bodyAnchor.position);
                    float bodyAnchorRotationDriftDeg = Quaternion.Angle(anchorRotation, bodyAnchor.rotation);
                    Assert.That(bodyAnchorDriftM, Is.LessThanOrEqualTo(PositionToleranceM));
                    Assert.That(bodyAnchorRotationDriftDeg, Is.LessThanOrEqualTo(0.05f));

                    string directory = Path.GetFullPath(Path.Combine(Application.dataPath,
                        "..", "evidence", "SHARED-MOTION-R7"));
                    Directory.CreateDirectory(directory);
                    string json = "{\n" +
                        "  \"evidenceType\": \"Unity simulated Game04 per-side tracking loss isolation and arm bone readback\",\n" +
                        "  \"scope\": \"arm-only bare skin and hands; left stream stale/held while right stream continues; then left recovers; body space fixed\",\n" +
                        "  \"sourceProvenance\": \"Simulated\",\n" +
                        "  \"traceSampleCount\": " + trace.Count.ToString(CultureInfo.InvariantCulture) + ",\n" +
                        "  \"maximumLeftHeldWristDriftM\": " + Number(maximumLeftHeldWristDriftM) + ",\n" +
                        "  \"leftRecoveredWristMovementM\": " + Number(leftMovementAfterRecoveryM) + ",\n" +
                        "  \"rightMovementWhileLeftHeldM\": " + Number(rightMovementWhileLeftHeldM) + ",\n" +
                        "  \"maximumFkResidualM\": " + Number(maximumFkResidualM) + ",\n" +
                        "  \"maximumSegmentLengthResidualM\": " + Number(maximumSegmentResidualM) + ",\n" +
                        "  \"fixedBodyAnchorDriftM\": " + Number(bodyAnchorDriftM) + ",\n" +
                        "  \"fixedBodyAnchorRotationDriftDeg\": " + Number(bodyAnchorRotationDriftDeg) + ",\n" +
                        "  \"trackingLostReceipt\": true,\n  \"trackingRecoveredReceipt\": true,\n" +
                        "  \"samples\": [\n" + string.Join(",\n", trace.ToArray()) + "\n  ]\n}\n";
                    File.WriteAllText(Path.Combine(directory, "game04-per-side-loss-isolation-runtime.json"), json);
                    Debug.LogFormat("Game04 per-side stale isolation: held-left drift={0:F9} m, " +
                        "right movement during left hold={1:F6} m, left recovery movement={2:F6} m, " +
                        "max FK residual={3:F9} m, max segment residual={4:F9} m, anchor drift={5:F9} m.",
                        maximumLeftHeldWristDriftM,
                        rightMovementWhileLeftHeldM, leftMovementAfterRecoveryM,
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
            UpperLimbArmGeometry leftGeometry, UpperLimbArmGeometry rightGeometry,
            string phase, int index, Vector3 leftStart, Vector3 rightStart,
            List<string> trace, ref float maximumFkResidualM,
            ref float maximumSegmentResidualM)
        {
            Assert.IsTrue(controller.TryGetMotionFrame(
                SeatedHandSide.Left, out UpperLimbMotionFrame leftMotion));
            Assert.IsTrue(controller.TryGetMotionFrame(
                SeatedHandSide.Right, out UpperLimbMotionFrame rightMotion));
            Assert.IsTrue(UpperLimbKinematics.TryForward(leftGeometry,
                leftMotion.finalOutputAngles, controller.romProfile,
                out UpperLimbKinematicPose leftPose, out _));
            Assert.IsTrue(UpperLimbKinematics.TryForward(rightGeometry,
                rightMotion.finalOutputAngles, controller.romProfile,
                out UpperLimbKinematicPose rightPose, out _));
            Vector3 leftElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, body.leftElbow.position);
            Vector3 leftWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, body.leftWrist.position);
            Vector3 rightElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, body.rightElbow.position);
            Vector3 rightWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor, body.rightWrist.position);
            float leftResidual = Mathf.Max(Vector3.Distance(leftElbowBody, leftPose.elbowPositionBodyM),
                Vector3.Distance(leftWristBody, leftPose.wristPositionBodyM));
            float rightResidual = Mathf.Max(Vector3.Distance(rightElbowBody, rightPose.elbowPositionBodyM),
                Vector3.Distance(rightWristBody, rightPose.wristPositionBodyM));
            float segmentResidual = Mathf.Max(
                Mathf.Abs(Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position) - leftGeometry.upperArmLengthM),
                Mathf.Max(Mathf.Abs(Vector3.Distance(body.leftElbow.position, body.leftWrist.position) - leftGeometry.forearmLengthM),
                Mathf.Max(Mathf.Abs(Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position) - rightGeometry.upperArmLengthM),
                    Mathf.Abs(Vector3.Distance(body.rightElbow.position, body.rightWrist.position) - rightGeometry.forearmLengthM))));
            maximumFkResidualM = Mathf.Max(maximumFkResidualM, Mathf.Max(leftResidual, rightResidual));
            maximumSegmentResidualM = Mathf.Max(maximumSegmentResidualM, segmentResidual);
            Assert.That(leftResidual, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(rightResidual, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(segmentResidual, Is.LessThanOrEqualTo(PositionToleranceM));
            trace.Add("    {\"index\":" + index.ToString(CultureInfo.InvariantCulture) +
                ",\"phase\":\"" + phase + "\",\"leftStatus\":\"" + leftMotion.inputFrameStatus +
                "\",\"rightStatus\":\"" + rightMotion.inputFrameStatus +
                "\",\"leftRevision\":" + leftMotion.sourceRevision.ToString(CultureInfo.InvariantCulture) +
                ",\"rightRevision\":" + rightMotion.sourceRevision.ToString(CultureInfo.InvariantCulture) +
                ",\"leftWristBodyM\":" + VectorJson(leftWristBody) +
                ",\"rightWristBodyM\":" + VectorJson(rightWristBody) +
                ",\"leftWristMovementM\":" + Number(Vector3.Distance(leftStart, body.leftWrist.position)) +
                ",\"rightWristMovementM\":" + Number(Vector3.Distance(rightStart, body.rightWrist.position)) +
                ",\"leftMaxSpeedDegS\":" + Number(MaximumAbsolute(leftMotion.jointVelocityDegS)) +
                ",\"rightMaxSpeedDegS\":" + Number(MaximumAbsolute(rightMotion.jointVelocityDegS)) +
                ",\"leftFkResidualM\":" + Number(leftResidual) +
                ",\"rightFkResidualM\":" + Number(rightResidual) + "}");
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
