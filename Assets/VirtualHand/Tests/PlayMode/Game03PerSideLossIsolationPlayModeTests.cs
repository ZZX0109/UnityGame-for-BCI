#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>Checks that one stale arm stream cannot block the other arm.</summary>
    public sealed class Game03PerSideLossIsolationPlayModeTests
    {
        const string ArmOnlyPrefabPath = "Assets/StreetCrossing/Resources/UpperLimbArmOnly.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const double SilenceLimitS = 0.22d;
        const float PositionToleranceM = 0.001f;

        GameObject _root;
        FullBodyPoseController _body;
        BilateralUpperLimbController _controller;
        float _previousCaptureDelta;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 0f;
            GameObject armPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmOnlyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(armPrefab, "The Game03 arm-only prefab is required.");
            Assert.IsNotNull(handsPrefab, "The Elena hands prefab is required.");

            _root = new GameObject("Game03 per-side loss isolation arm-only test");
            GameObject armInstance = Object.Instantiate(armPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            _body = armInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            Assert.IsNotNull(_body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            router.providers = new IHandPoseProvider[]
            {
                handsInstance.AddComponent<R59InactiveHandPoseProvider>()
            };

            _controller = _root.AddComponent<BilateralUpperLimbController>();
            _controller.bodyController = _body;
            _controller.handHost = host;
            _controller.bodySpace = _body.bodySpace ? _body.bodySpace : _body.transform;
            _controller.trackingOrigin = handsInstance.transform;
            _controller.applyNaturalSeatedPoseOnStart = true;
            _controller.preventProxyPenetration = false;
            _controller.maximumJointSpeedDegPerSecond = 36f;
            _controller.maximumJointAccelerationDegPerSecondSquared = 120f;
            yield return null;
            yield return null;
            Assert.IsTrue(_controller.IsReady, _controller.LastAdmissionError);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = _previousCaptureDelta;
            if (_root) Object.Destroy(_root);
            yield return null;
            _root = null;
            _body = null;
            _controller = null;
        }

        [UnityTest]
        public IEnumerator LeftTrackingLossHoldsLeftBonesWhileRightArmContinuesAndRecovers()
        {
            const double refreshS = 0.04d;
            const int preLossRefreshCount = 8;
            const int postLossRefreshCount = 12;
            const int recoveryRefreshCount = 10;

            Assert.IsTrue(_body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(
                SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            Transform bodyAnchor = _controller.bodySpace ? _controller.bodySpace : _body.transform;
            Vector3 anchorPosition = bodyAnchor.position;
            Quaternion anchorRotation = bodyAnchor.rotation;
            Vector3 leftWristStart = _body.leftWrist.position;
            Vector3 rightWristStart = _body.rightWrist.position;

            UpperLimbJointAngles leftTarget = _controller.LeftCurrent;
            leftTarget.shoulderFlexionDeg += 24f;
            leftTarget.elbowFlexionDeg += 12f;
            UpperLimbJointAngles rightTarget = _controller.RightCurrent;
            rightTarget.shoulderFlexionDeg += 30f;
            rightTarget.shoulderAbductionDeg -= 7f;
            rightTarget.elbowFlexionDeg += 14f;
            rightTarget.forearmPronationDeg -= 10f;
            UpperLimbJointAngles recoveredLeftTarget = leftTarget;
            recoveredLeftTarget.shoulderAbductionDeg += 7f;

            var receipts = new List<UpperLimbInputFrameReceipt>();
            _controller.InputFrameReceiptProduced += receipts.Add;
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
                Submit(_controller, SeatedHandSide.Left, "game03-loss-left", "game03-loss-clock-left",
                    leftRevision, leftTimestampS, leftTarget);
                Submit(_controller, SeatedHandSide.Right, "game03-live-right", "game03-live-clock-right",
                    rightRevision, rightTimestampS, rightTarget);

                for (int i = 0; i < preLossRefreshCount; i++)
                {
                    yield return new WaitForSecondsRealtime((float)refreshS);
                    leftRevision++;
                    rightRevision++;
                    leftTimestampS += refreshS;
                    rightTimestampS += refreshS;
                    Submit(_controller, SeatedHandSide.Left, "game03-loss-left", "game03-loss-clock-left",
                        leftRevision, leftTimestampS, leftTarget);
                    Submit(_controller, SeatedHandSide.Right, "game03-live-right", "game03-live-clock-right",
                        rightRevision, rightTimestampS, rightTarget);
                    AppendSample(_controller, _body, bodyAnchor, leftGeometry, rightGeometry,
                        "both_fresh", i, leftWristStart, rightWristStart, trace,
                        ref maximumFkResidualM, ref maximumSegmentResidualM);
                }

                Assert.That(Vector3.Distance(leftWristStart, _body.leftWrist.position), Is.GreaterThan(0.005f));
                Assert.That(Vector3.Distance(rightWristStart, _body.rightWrist.position), Is.GreaterThan(0.005f));

                for (int i = 0; i < postLossRefreshCount; i++)
                {
                    yield return new WaitForSecondsRealtime((float)refreshS);
                    rightRevision++;
                    rightTimestampS += refreshS;
                    Submit(_controller, SeatedHandSide.Right, "game03-live-right", "game03-live-clock-right",
                        rightRevision, rightTimestampS, rightTarget);

                    Assert.IsTrue(_controller.TryGetJointInputStreamState(
                        SeatedHandSide.Left, out UpperLimbInputStreamSnapshot leftState));
                    if (leftState.stale && !staleCaptured)
                    {
                        staleCaptured = true;
                        heldLeftAngles = _controller.LeftCurrent;
                        heldElbow = _body.leftElbow.position;
                        heldWrist = _body.leftWrist.position;
                        heldUpperRotation = _body.leftUpperArm.rotation;
                        heldElbowRotation = _body.leftElbow.rotation;
                        heldWristRotation = _body.leftWrist.rotation;
                        rightWristAtStale = _body.rightWrist.position;
                    }

                    if (staleCaptured)
                    {
                        Assert.IsTrue(leftState.stale);
                        Assert.That(MaxJointAngleDifference(heldLeftAngles, _controller.LeftCurrent),
                            Is.LessThan(0.001f));
                        Assert.That(Vector3.Distance(heldElbow, _body.leftElbow.position),
                            Is.LessThanOrEqualTo(PositionToleranceM));
                        Assert.That(Vector3.Distance(heldWrist, _body.leftWrist.position),
                            Is.LessThanOrEqualTo(PositionToleranceM));
                        maximumLeftHeldWristDriftM = Mathf.Max(maximumLeftHeldWristDriftM,
                            Vector3.Distance(heldWrist, _body.leftWrist.position));
                        Assert.That(Quaternion.Angle(heldUpperRotation, _body.leftUpperArm.rotation),
                            Is.LessThanOrEqualTo(0.05f));
                        Assert.That(Quaternion.Angle(heldElbowRotation, _body.leftElbow.rotation),
                            Is.LessThanOrEqualTo(0.05f));
                        Assert.That(Quaternion.Angle(heldWristRotation, _body.leftWrist.rotation),
                            Is.LessThanOrEqualTo(0.05f));
                        Assert.IsTrue(_controller.TryGetMotionFrame(
                            SeatedHandSide.Left, out UpperLimbMotionFrame heldMotion));
                        Assert.AreEqual(UpperLimbInputFrameStatus.StaleHeld, heldMotion.inputFrameStatus);
                        Assert.That(MaximumAbsolute(heldMotion.jointVelocityDegS), Is.LessThan(0.001f));
                        Assert.IsTrue(_controller.TryGetJointInputStreamState(
                            SeatedHandSide.Right, out UpperLimbInputStreamSnapshot rightState));
                        Assert.IsFalse(rightState.stale, "The right input stream must remain fresh.");
                    }

                    AppendSample(_controller, _body, bodyAnchor, leftGeometry, rightGeometry,
                        staleCaptured ? "left_held_right_live" : "left_silence_right_live",
                        preLossRefreshCount + i, leftWristStart, rightWristStart, trace,
                        ref maximumFkResidualM, ref maximumSegmentResidualM);
                }

                Assert.IsTrue(staleCaptured, "The left input stream did not enter stale hold.");
                Assert.IsTrue(receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.TrackingLost &&
                    r.frame.side == SeatedHandSide.Left));
                float rightMovementWhileLeftHeldM = Vector3.Distance(rightWristAtStale, _body.rightWrist.position);
                Assert.That(rightMovementWhileLeftHeldM, Is.GreaterThan(0.005f),
                    "The right arm must keep moving after left-side tracking loss.");

                for (int i = 0; i < recoveryRefreshCount; i++)
                {
                    yield return new WaitForSecondsRealtime((float)refreshS);
                    leftRevision++;
                    rightRevision++;
                    leftTimestampS += refreshS;
                    rightTimestampS += refreshS;
                    Submit(_controller, SeatedHandSide.Left, "game03-loss-left", "game03-loss-clock-left",
                        leftRevision, leftTimestampS, recoveredLeftTarget);
                    Submit(_controller, SeatedHandSide.Right, "game03-live-right", "game03-live-clock-right",
                        rightRevision, rightTimestampS, rightTarget);
                    Assert.IsTrue(_controller.TryGetJointInputStreamState(
                        SeatedHandSide.Left, out UpperLimbInputStreamSnapshot recoveredState));
                    Assert.IsFalse(recoveredState.stale);
                    Assert.IsTrue(_controller.TryGetMotionFrame(
                        SeatedHandSide.Right, out UpperLimbMotionFrame rightMotion));
                    Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, rightMotion.inputFrameStatus);
                    AppendSample(_controller, _body, bodyAnchor, leftGeometry, rightGeometry,
                        "left_recovered_both_live", preLossRefreshCount + postLossRefreshCount + i,
                        leftWristStart, rightWristStart, trace,
                        ref maximumFkResidualM, ref maximumSegmentResidualM);
                }

                yield return null;
                Assert.IsTrue(_controller.TryGetMotionFrame(
                    SeatedHandSide.Left, out UpperLimbMotionFrame leftRecoveredMotion));
                Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, leftRecoveredMotion.inputFrameStatus);
                Assert.IsTrue(leftRecoveredMotion.hasFreshSourceInput);
                Assert.AreEqual(UpperLimbInputProvenance.Simulated, leftRecoveredMotion.provenance);
                Assert.IsTrue(receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.TrackingRecovered &&
                    r.frame.side == SeatedHandSide.Left));
                float leftMovementAfterRecoveryM = Vector3.Distance(heldWrist, _body.leftWrist.position);
                Assert.That(leftMovementAfterRecoveryM, Is.GreaterThan(0.005f));
                Assert.IsTrue(_controller.TryGetJointInputStreamState(
                    SeatedHandSide.Right, out UpperLimbInputStreamSnapshot rightFinalState));
                Assert.IsFalse(rightFinalState.stale);
                Assert.IsTrue(_controller.TryGetMotionFrame(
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
                    "  \"evidenceType\": \"Unity simulated Game03 per-side tracking loss isolation and arm bone readback\",\n" +
                    "  \"scope\": \"arm-only; left stream stale/held while right stream continues; then left recovers; body space fixed\",\n" +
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
                File.WriteAllText(Path.Combine(directory, "game03-per-side-loss-isolation-runtime.json"), json);
                Debug.LogFormat("Game03 per-side stale isolation: held-left drift={0:F9} m, " +
                    "right movement during left hold={1:F6} m, left recovery movement={2:F6} m, " +
                    "max FK residual={3:F9} m, max segment residual={4:F9} m, anchor drift={5:F9} m.",
                    maximumLeftHeldWristDriftM,
                    rightMovementWhileLeftHeldM, leftMovementAfterRecoveryM,
                    maximumFkResidualM, maximumSegmentResidualM, bodyAnchorDriftM);
            }
            finally
            {
                _controller.InputFrameReceiptProduced -= receipts.Add;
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
    }
}
#endif
