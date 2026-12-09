#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Rig;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class UpperLimbR59InputFrameIntegrationTests
    {
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string EvidenceDirectoryName = "PROVENANCE-R1";
        const string EvidenceRunDirectoryName = "shared-core-r1";
        const string RuntimeEvidenceFileName = "input-frame-runtime-evidence-current.json";
        const string EvidenceEnvironmentVariable = "NEURALIFE_UPPER_LIMB_EVIDENCE_DIR";

        GameObject _root;
        FullBodyPoseController _body;
        BilateralUpperLimbController _controller;
        HandInputRouter _router;
        ControllerHandPair _handPair;
        UpperLimbHandPoseProvider _handProvider;
        UpperLimbTraceRecorder _recorder;
        float _previousCaptureDelta;
        string _previousEvidenceDirectory;
        bool _captureDeltaChanged;
        bool _evidenceDirectoryChanged;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 30f;
            _captureDeltaChanged = true;

            GameObject bodyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BodyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(bodyPrefab, "The saved clean Game03 full-body prefab is missing.");
            Assert.IsNotNull(handsPrefab, "The saved Elena first-person hands prefab is missing.");

            _root = new GameObject("R59 versioned input-frame integration test");
            GameObject bodyInstance = Object.Instantiate(bodyPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            _body = bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            _router = handsInstance.GetComponent<HandInputRouter>();
            _handPair = handsInstance.GetComponent<ControllerHandPair>();
            Assert.IsNotNull(_body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(_router);
            Assert.IsNotNull(_handPair);

            var sentinel = handsInstance.AddComponent<R59InactiveHandPoseProvider>();
            _router.providers = new IHandPoseProvider[] { sentinel };

            _controller = _root.AddComponent<BilateralUpperLimbController>();
            _controller.bodyController = _body;
            _controller.handHost = host;
            _controller.bodySpace = _body.bodySpace ? _body.bodySpace : _body.transform;
            _controller.trackingOrigin = handsInstance.transform;
            _controller.applyNaturalSeatedPoseOnStart = true;
            _controller.preventProxyPenetration = false;
            _controller.maximumJointSpeedDegPerSecond = 1000f;
            _controller.maximumJointAccelerationDegPerSecondSquared = 10000f;

            yield return null;
            yield return null;
            Assert.IsTrue(_controller.IsReady, _controller.LastAdmissionError);
            _handProvider = handsInstance.GetComponent<UpperLimbHandPoseProvider>();
            Assert.IsNotNull(_handProvider);
        }

        [UnityTest]
        public IEnumerator SensorMeasuredRadianFrameDrivesSavedRigAndKeepsPerSideMetadata()
        {
            Transform leftWrist = _body.leftWrist;
            Transform rightWrist = _body.rightWrist;
            Transform leftUpper = _body.leftUpperArm;
            Transform leftElbow = _body.leftElbow;
            Transform bodySpace = _controller.bodySpace ? _controller.bodySpace : _body.transform;
            Vector3 bodySpacePositionBefore = bodySpace.position;
            Quaternion bodySpaceRotationBefore = bodySpace.rotation;
            Vector3 leftWristBefore = leftWrist.position;
            Vector3 rightWristBefore = rightWrist.position;
            UpperLimbArmGeometry geometry = default;
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(SeatedHandSide.Left, out geometry));
            var continuity = new WristArmContinuity(
                geometry.forearmLengthM, geometry.upperArmLengthM);
            var invariantHarness = new WristArmInvariantHarness();
            float maximumElbowInteriorAngleDeg = 0f;
            float maximumFkWristResidualM = 0f;
            int continuityReadbackCount = 0;

            UpperLimbJointAngles requested = _controller.LeftCurrent;
            requested.shoulderFlexionDeg += 18f;
            requested.shoulderAbductionDeg += 8f;
            requested.elbowFlexionDeg += 10f;
            requested.forearmPronationDeg += 18f;
            requested.wristFlexionDeg += 12f;
            requested.wristDeviationDeg += 5f;
            UpperLimbJointInputFrame input = MakeFrame(
                SeatedHandSide.Left, "stereo-left-01", "stereo-clock-left",
                UpperLimbInputProvenance.SensorMeasured, 4, 7, 100.25d, requested);
            input.hasConfidence = true;
            input.confidence = 0.78f;

            var receipts = new List<UpperLimbInputFrameReceipt>();
            _controller.InputFrameReceiptProduced += receipts.Add;
            Assert.IsTrue(_controller.TrySetJointInputFrame(
                input, 5d, out UpperLimbJointAngles accepted, out bool wasClamped),
                _controller.LastAdmissionError);
            Assert.IsFalse(wasClamped);
            Assert.That(accepted.shoulderFlexionDeg, Is.EqualTo(requested.shoulderFlexionDeg).Within(0.001f));

            float[] controls = OpenHandControls();
            controls[4] = 0.84f;
            Assert.IsTrue(_controller.TrySetHandControls(SeatedHandSide.Left, controls));
            for (int i = 0; i < 24; i++)
            {
                yield return null;
                if (!_controller.TryGetMotionFrame(SeatedHandSide.Left,
                        out UpperLimbMotionFrame readback) || !readback.hasKinematicReferencePose)
                    continue;

                Vector3 shoulderBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, leftUpper.position);
                Vector3 elbowBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, leftElbow.position);
                Vector3 wristBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, leftWrist.position);
                WristArmContinuity.Evaluation continuityResult = continuity.Evaluate(
                    shoulderBodyM, elbowBodyM, wristBodyM);
                Assert.AreEqual(WristArmContinuity.Verdict.Continuous,
                    continuityResult.Verdict, "Actual Game03 bones failed WristArmContinuity.");
                maximumElbowInteriorAngleDeg = Mathf.Max(maximumElbowInteriorAngleDeg,
                    continuityResult.ElbowInteriorAngleDegrees);

                Assert.IsTrue(UpperLimbKinematics.TryForward(geometry,
                    readback.finalOutputAngles, _controller.romProfile,
                    out UpperLimbKinematicPose solvedPose, out _));
                maximumFkWristResidualM = Mathf.Max(maximumFkWristResidualM,
                    Vector3.Distance(wristBodyM, solvedPose.wristPositionBodyM));
                Vector3 bendNormal = Vector3.Cross(
                    elbowBodyM - shoulderBodyM, wristBodyM - elbowBodyM);
                if (bendNormal.sqrMagnitude < 1e-10f)
                    bendNormal = Vector3.left;
                WristArmInvariantHarness.Verdict harnessResult = invariantHarness.Push(
                    new WristArmInvariantHarness.Frame
                    {
                        Shoulder = shoulderBodyM,
                        Elbow = elbowBodyM,
                        Wrist = wristBodyM,
                        SolvedWrist = solvedPose.wristPositionBodyM,
                        BendNormal = bendNormal.normalized,
                        LeftHanded = true
                    });
                Assert.IsTrue(harnessResult.Ok,
                    "Actual Game03 bones failed WristArmInvariantHarness: " +
                    harnessResult.Code + " " + harnessResult.Detail);
                continuityReadbackCount++;
            }
            Assert.That(continuityReadbackCount, Is.GreaterThan(0),
                "No real-bone readbacks reached the continuity validators.");
            Assert.AreEqual(continuityReadbackCount, invariantHarness.FrameCount);

            float leftWristMoveM = Vector3.Distance(leftWrist.position, leftWristBefore);
            float rightOppositeWristDriftM = Vector3.Distance(rightWrist.position, rightWristBefore);
            float upperLengthErrorM = Mathf.Abs(
                Vector3.Distance(leftUpper.position, leftElbow.position) - geometry.upperArmLengthM);
            float forearmLengthErrorM = Mathf.Abs(
                Vector3.Distance(leftElbow.position, leftWrist.position) - geometry.forearmLengthM);
            Assert.That(leftWristMoveM, Is.GreaterThan(0.01f));
            Assert.That(rightOppositeWristDriftM, Is.LessThan(0.001f));
            Assert.That(upperLengthErrorM, Is.LessThan(0.001f));
            Assert.That(forearmLengthErrorM, Is.LessThan(0.001f));
            Assert.That(Vector3.Distance(bodySpacePositionBefore, bodySpace.position), Is.LessThan(0.0001f));
            Assert.That(Quaternion.Angle(bodySpaceRotationBefore, bodySpace.rotation), Is.LessThan(0.01f));

            Assert.IsTrue(_controller.TryGetMotionFrame(SeatedHandSide.Left, out UpperLimbMotionFrame motion));
            Assert.AreEqual(5, motion.schemaVersion);
            Assert.AreEqual("rad", motion.angleUnit);
            Assert.AreEqual("rad", motion.canonicalAngleUnit);
            Assert.AreEqual("deg", motion.legacyAngleUnit);
            Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, motion.inputFrameStatus);
            Assert.IsTrue(motion.hasFreshSourceInput);
            Assert.IsTrue(motion.hasMeasuredInput);
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, motion.provenance);
            Assert.AreEqual(input.sourceId, motion.sourceId);
            Assert.AreEqual(input.clockId, motion.sourceClockId);
            Assert.AreEqual(input.epoch, motion.sourceEpoch);
            Assert.AreEqual(input.revision, motion.sourceRevision);
            Assert.AreEqual(input.timestampS, motion.sourceTimestampS);
            Assert.That(motion.sourceArrivalAgeS, Is.GreaterThanOrEqualTo(0d));
            Assert.That(motion.finalOutputAnglesRad.shoulderFlexionRad,
                Is.EqualTo(motion.finalOutputAngles.shoulderFlexionDeg * Mathf.Deg2Rad).Within(0.00001f));

            Assert.IsTrue(_handProvider.TryGetSample(SeatedHandSide.Left,
                out UpperLimbHandPoseProvider.Sample handSample));
            Assert.IsTrue(handSample.isValid);
            Assert.AreEqual("device_measured", handSample.sourceCategory);
            Assert.AreEqual(input.sourceId, handSample.sourceId);
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, handSample.provenance);
            Assert.AreSame(_handProvider, _router.ActiveProviderLeft);
            Assert.AreNotSame(_handProvider, _router.ActiveProviderRight);
            Assert.That(Vector3.Distance(_handPair.leftWrist.transform.position, leftWrist.position),
                Is.LessThan(0.001f));
            Assert.IsTrue(receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.Accepted &&
                                               r.frame.sourceId == input.sourceId &&
                                               r.frame.timestampS == input.timestampS));

            string runtimeScreenshotPath = CaptureRuntimeScreenshot(
                "input-frame-left-arm-runtime.png");
            WriteRuntimeEvidence(leftWristMoveM, rightOppositeWristDriftM,
                upperLengthErrorM, forearmLengthErrorM, motion, handSample,
                continuityReadbackCount, maximumElbowInteriorAngleDeg, maximumFkWristResidualM,
                runtimeScreenshotPath);
        }

        [UnityTest]
        public IEnumerator PredictedWristEndpointUsesExistingArmWriterAndKeepsSourceProvenance()
        {
            Transform wrist = _body.leftWrist;
            Transform elbow = _body.leftElbow;
            Transform upperArm = _body.leftUpperArm;
            Transform rightWrist = _body.rightWrist;
            Transform bodySpace = _controller.bodySpace ? _controller.bodySpace : _body.transform;
            Vector3 bodyAnchorPosition = bodySpace.position;
            Quaternion bodyAnchorRotation = bodySpace.rotation;
            Vector3 rightWristStart = rightWrist.position;
            Vector3 wristStart = wrist.position;
            Vector3 elbowStart = elbow.position;
            Quaternion upperArmStart = upperArm.rotation;
            Vector3 firstTarget = wristStart + bodySpace.up * 0.01f;
            Vector3 secondTarget = firstTarget + bodySpace.right * 0.01f;
            const string sourceId = "xr-prediction-left";

            Assert.IsTrue(_controller.enableWristPosePrediction);
            Assert.IsTrue(_controller.TrySetWristTargetWorld(
                SeatedHandSide.Left, firstTarget, wrist.rotation,
                UpperLimbInputProvenance.SensorMeasured, sourceId, out _),
                _controller.LastAdmissionError);
            yield return null;

            Assert.IsTrue(_controller.TrySetWristTargetWorld(
                SeatedHandSide.Left, secondTarget, wrist.rotation,
                UpperLimbInputProvenance.SensorMeasured, sourceId, out _),
                _controller.LastAdmissionError);

            UpperLimbMotionFrame frame = default;
            bool observedPrediction = false;
            for (int i = 0; i < 10; i++)
            {
                yield return null;
                if (!_controller.TryGetMotionFrame(SeatedHandSide.Left, out frame) ||
                    !frame.hasWristPosePrediction)
                    continue;
                observedPrediction = true;
                break;
            }

            Assert.IsTrue(observedPrediction, "Two same-source samples should produce a bounded wrist endpoint prediction.");
            Assert.AreEqual(6, frame.schemaVersion);
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, frame.provenance);
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, frame.originalProvenance);
            Assert.AreEqual(sourceId, frame.originalSourceId);
            Assert.AreEqual("Unity.realtimeSinceStartupAsDouble", frame.wristPosePredictionClockId);
            Assert.IsTrue(frame.hasFreshSourceInput);
            Assert.IsTrue(frame.hasMeasuredInput);
            Assert.That(frame.wristPosePredictionHorizonS, Is.GreaterThan(0f));
            Assert.That(frame.wristPosePredictionHorizonS, Is.LessThanOrEqualTo(0.05f));
            Assert.That(frame.wristPosePredictionSourceAgeS, Is.LessThanOrEqualTo(0.1f));
            Assert.That(Vector3.Dot(frame.requestedWristWorldM - secondTarget, bodySpace.right),
                Is.GreaterThan(0.001f), "The predicted wrist target must lead the latest measured sample.");
            UpperLimbMotionFrame predictionFrame = frame;
            Assert.That(Vector3.Distance(bodyAnchorPosition, bodySpace.position), Is.LessThan(0.0001f));
            Assert.That(Quaternion.Angle(bodyAnchorRotation, bodySpace.rotation), Is.LessThan(0.01f));
            Assert.That(Vector3.Distance(rightWristStart, rightWrist.position), Is.LessThan(0.002f),
                "Left wrist prediction must leave the right arm independent.");

            Assert.IsTrue(_body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry geometry));
            float upperLengthResidualM = Mathf.Abs(
                Vector3.Distance(upperArm.position, elbow.position) - geometry.upperArmLengthM);
            float forearmLengthResidualM = Mathf.Abs(
                Vector3.Distance(elbow.position, wrist.position) - geometry.forearmLengthM);
            float elbowMovementM = Vector3.Distance(elbowStart, elbow.position);
            float upperRotationChangeDeg = Quaternion.Angle(upperArmStart, upperArm.rotation);
            Assert.That(upperLengthResidualM, Is.LessThan(0.001f));
            Assert.That(forearmLengthResidualM, Is.LessThan(0.001f));
            Assert.IsTrue(Vector3.Distance(wristStart, wrist.position) > 0.001f ||
                elbowMovementM > 0.001f || upperRotationChangeDeg > 0.25f,
                "The predicted endpoint must flow through the existing shoulder/elbow/wrist writer.");
            TestContext.WriteLine(
                $"predictionHorizonS={frame.wristPosePredictionHorizonS:F4}; " +
                $"sourceAgeS={frame.wristPosePredictionSourceAgeS:F4}; " +
                $"leadAlongInputM={Vector3.Dot(frame.requestedWristWorldM - secondTarget, bodySpace.right):F5}; " +
                $"upperLengthResidualM={upperLengthResidualM:F7}; " +
                $"forearmLengthResidualM={forearmLengthResidualM:F7}; " +
                $"leftBoneWriter={_body.GetType().Name}; source={frame.originalSourceId}");

            yield return new WaitForSecondsRealtime(0.12f);
            UpperLimbMotionFrame fallbackFrame = default;
            bool predictionStoppedAtSampleAgeLimit = false;
            float staleFallbackResidualM = float.PositiveInfinity;
            for (int i = 0; i < 10; i++)
            {
                yield return null;
                if (!_controller.TryGetMotionFrame(SeatedHandSide.Left, out fallbackFrame) ||
                    fallbackFrame.hasWristPosePrediction)
                    continue;
                staleFallbackResidualM = Vector3.Distance(
                    fallbackFrame.requestedWristWorldM, secondTarget);
                if (staleFallbackResidualM <= 0.001f)
                {
                    predictionStoppedAtSampleAgeLimit = true;
                    break;
                }
            }
            Assert.IsTrue(predictionStoppedAtSampleAgeLimit,
                "Prediction must stop after the sample-age bound and return the IK target to the latest accepted wrist sample.");

            string evidenceDirectory = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "evidence", "MOTION-PREDICTION-R2"));
            Directory.CreateDirectory(evidenceDirectory);
            string evidenceJson = "{\n" +
                "  \"evidenceType\": \"Game03 wrist prediction and saved rig readback\",\n" +
                "  \"scope\": \"arm-only; body-space anchor fixed\",\n" +
                "  \"input\": \"synthetic same-source SensorMeasured samples; no live XR device or patient\",\n" +
                "  \"outputProvenance\": \"" + predictionFrame.provenance + "\",\n" +
                "  \"originalProvenance\": \"" + predictionFrame.originalProvenance + "\",\n" +
                "  \"originalSourceId\": \"" + predictionFrame.originalSourceId + "\",\n" +
                "  \"sourceClockId\": \"" + predictionFrame.wristPosePredictionClockId + "\",\n" +
                "  \"predictionHorizonS\": " + Number(predictionFrame.wristPosePredictionHorizonS) + ",\n" +
                "  \"sourceAgeS\": " + Number(predictionFrame.wristPosePredictionSourceAgeS) + ",\n" +
                "  \"targetLeadM\": " + Number(Vector3.Dot(
                    predictionFrame.requestedWristWorldM - secondTarget, bodySpace.right)) + ",\n" +
                "  \"upperLengthResidualM\": " + Number(upperLengthResidualM) + ",\n" +
                "  \"forearmLengthResidualM\": " + Number(forearmLengthResidualM) + ",\n" +
                "  \"predictionStoppedAtSampleAgeLimit\": " + predictionStoppedAtSampleAgeLimit.ToString().ToLowerInvariant() + ",\n" +
                "  \"staleFallbackTargetResidualM\": " + Number(staleFallbackResidualM) + ",\n" +
                "  \"rightWristDriftM\": " + Number(Vector3.Distance(rightWristStart, rightWrist.position)) + ",\n" +
                "  \"bodyAnchorDriftM\": " + Number(Vector3.Distance(bodyAnchorPosition, bodySpace.position)) + "\n" +
                "}\n";
            File.WriteAllText(Path.Combine(evidenceDirectory,
                "game03-wrist-prediction-runtime.json"), evidenceJson);
        }

        [UnityTest]
        public IEnumerator TrackedWristInputIsRecordedAsInferredArmOutput()
        {
            Transform wrist = _body.leftWrist;
            Transform elbow = _body.leftElbow;
            Transform upperArm = _body.leftUpperArm;
            Transform rightWrist = _body.rightWrist;
            Transform bodySpace = _controller.bodySpace ? _controller.bodySpace : _body.transform;
            Vector3 bodySpacePositionStart = bodySpace.position;
            Quaternion bodySpaceRotationStart = bodySpace.rotation;
            Vector3 rightWristStart = rightWrist.position;
            Vector3 wristBefore = wrist.position;
            Vector3 elbowBefore = elbow.position;
            Quaternion upperArmRotationBefore = upperArm.rotation;
            Vector3 up = _controller.bodySpace ? _controller.bodySpace.up : Vector3.up;
            Vector3 targetWorld = wristBefore + up * 0.02f;
            Quaternion targetRotationWorld = wrist.rotation;

            Assert.IsTrue(_controller.TrySetWristTargetWorld(
                SeatedHandSide.Left, targetWorld, targetRotationWorld,
                UpperLimbInputProvenance.SensorMeasured, "xr-left-wrist", out _),
                _controller.LastAdmissionError);

            UpperLimbMotionFrame frame = default;
            bool freshMeasuredWrist = false;
            for (int i = 0; i < 30; i++)
            {
                yield return null;
                if (!_controller.TryGetMotionFrame(SeatedHandSide.Left, out frame) ||
                    frame.inputFrameStatus != UpperLimbInputFrameStatus.Fresh)
                    continue;
                freshMeasuredWrist = true;
                break;
            }

            Assert.IsTrue(freshMeasuredWrist, "The submitted wrist sample did not reach a fresh motion frame.");
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, frame.provenance,
                "The shoulder/elbow/wrist angles solved from a measured wrist pose are inferred outputs.");
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, frame.originalProvenance);
            Assert.IsTrue(frame.hasOriginalInputMetadata);
            Assert.AreEqual("Neuralife.BilateralUpperLimbController.XRWristIK", frame.sourceId);
            Assert.AreEqual("xr-left-wrist", frame.originalSourceId);
            Assert.IsTrue(frame.hasFreshSourceInput);
            Assert.IsTrue(frame.hasMeasuredInput,
                "The trace should retain that the fresh wrist target itself came from a measured device.");
            Assert.That(Vector3.Distance(wristBefore, wrist.position), Is.GreaterThan(0.005f));
            float elbowMoveM = Vector3.Distance(elbowBefore, elbow.position);
            float upperArmRotationChangeDeg = Quaternion.Angle(upperArmRotationBefore, upperArm.rotation);
            Assert.IsTrue(elbowMoveM > 0.001f || upperArmRotationChangeDeg > 0.25f,
                "A wrist target must drive the existing shoulder/elbow bone chain through IK.");
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(SeatedHandSide.Left, out UpperLimbArmGeometry geometry));
            float upperArmLengthErrorM = Mathf.Abs(
                Vector3.Distance(upperArm.position, elbow.position) - geometry.upperArmLengthM);
            float forearmLengthErrorM = Mathf.Abs(
                Vector3.Distance(elbow.position, wrist.position) - geometry.forearmLengthM);
            float wristTargetResidualM = Vector3.Distance(targetWorld, wrist.position);
            Assert.That(upperArmLengthErrorM, Is.LessThan(0.001f));
            Assert.That(forearmLengthErrorM, Is.LessThan(0.001f));
            TestContext.WriteLine(
                $"wristTargetResidualM={wristTargetResidualM:F6}; elbowMoveM={elbowMoveM:F6}; " +
                $"upperArmRotationChangeDeg={upperArmRotationChangeDeg:F4}; " +
                $"upperArmLengthErrorM={upperArmLengthErrorM:F7}; forearmLengthErrorM={forearmLengthErrorM:F7}; " +
                $"armOutputProvenance={frame.provenance}; wristInputProvenance={frame.originalProvenance}; " +
                $"wristInputFresh={frame.hasFreshSourceInput}; measured={frame.hasMeasuredInput}");

            yield return new WaitForSecondsRealtime(0.25f);
            bool markedStale = false;
            for (int i = 0; i < 15; i++)
            {
                yield return null;
                if (_controller.TryGetMotionFrame(SeatedHandSide.Left, out frame) &&
                    frame.inputFrameStatus == UpperLimbInputFrameStatus.StaleHeld)
                {
                    markedStale = true;
                    break;
                }
            }
            Assert.IsTrue(markedStale, "The wrist input did not age into a stale-held state.");
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, frame.provenance);
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, frame.originalProvenance);
            Assert.IsFalse(frame.hasFreshSourceInput);
            Assert.IsFalse(frame.hasMeasuredInput,
                "A stale measured wrist sample must not remain marked as a current measurement.");

            UpperLimbJointAngles frozenAngles = _controller.LeftCurrent;
            Vector3 frozenElbow = elbow.position;
            Vector3 frozenWrist = wrist.position;
            Quaternion frozenUpperRotation = upperArm.rotation;
            Quaternion frozenElbowRotation = elbow.rotation;
            Quaternion frozenWristRotation = wrist.rotation;
            var recoveryTrace = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                yield return null;
                Assert.That(_controller.LeftCurrent.ApproximatelyEquals(frozenAngles, 0.001f), Is.True,
                    "Loss of the measured wrist stream must stop the arm at its current joint pose.");
                Assert.That(Vector3.Distance(elbow.position, frozenElbow), Is.LessThan(0.001f));
                Assert.That(Vector3.Distance(wrist.position, frozenWrist), Is.LessThan(0.001f));
                Assert.That(Quaternion.Angle(upperArm.rotation, frozenUpperRotation), Is.LessThan(0.05f));
                Assert.That(Quaternion.Angle(elbow.rotation, frozenElbowRotation), Is.LessThan(0.05f));
                Assert.That(Quaternion.Angle(wrist.rotation, frozenWristRotation), Is.LessThan(0.05f));
                Assert.That(Vector3.Distance(rightWrist.position, rightWristStart), Is.LessThan(0.001f),
                    "Left-side tracking loss must not change the right arm.");
                Assert.That(Vector3.Distance(bodySpace.position, bodySpacePositionStart), Is.LessThan(0.0001f));
                Assert.That(Quaternion.Angle(bodySpace.rotation, bodySpaceRotationStart), Is.LessThan(0.01f));
                Assert.IsTrue(_controller.TryGetMotionFrame(SeatedHandSide.Left, out frame));
                Assert.AreEqual(UpperLimbInputFrameStatus.StaleHeld, frame.inputFrameStatus);
                Assert.That(frame.continuityRmsDegS, Is.LessThan(0.001f),
                    "The stale arm must clear joint velocity when it freezes.");
            }
            Vector3 frozenElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, frozenElbow);
            Vector3 frozenWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, frozenWrist);
            recoveryTrace.Add("    {\"phase\": \"tracking_lost_stop\", \"timestampS\": " +
                Number(frame.timestampS) + ", \"inputStatus\": \"" + frame.inputFrameStatus +
                "\", \"shoulderFlexionRad\": " +
                Number(UpperLimbJointAnglesRadians.FromDegrees(frozenAngles).shoulderFlexionRad) +
                ", \"maxJointSpeedDegS\": " + Number(MaximumAbsolute(frame.jointVelocityDegS)) +
                ", \"elbowBodyM\": " + VectorJson(frozenElbowBody) +
                ", \"wristBodyM\": " + VectorJson(frozenWristBody) + " }");

            // This test fixture normally uses captureDeltaTime for deterministic
            // frame sampling. Compare kinematic rate limits against realtime
            // timestamps only after returning Unity to its normal time source.
            Time.captureDeltaTime = 0f;
            targetWorld = wrist.position + up * 0.01f;
            targetRotationWorld = wrist.rotation;
            _controller.maximumJointSpeedDegPerSecond = 24f;
            _controller.maximumJointAccelerationDegPerSecondSquared = 720f;
            Assert.IsTrue(_controller.TrySetWristTargetWorld(
                SeatedHandSide.Left, targetWorld, wrist.rotation,
                UpperLimbInputProvenance.DeviceEstimate, "imu-wrist-estimate", out _),
                _controller.LastAdmissionError);

            bool freshDeviceEstimate = false;
            float maximumRecoverySpeedDegS = 0f;
            float maximumRecoveryAccelerationDegS2 = 0f;
            float maximumFkWristResidualM = 0f;
            float maximumFkRotationResidualDeg = 0f;
            float maximumSegmentLengthResidualM = 0f;
            float recoveryWristMovementM = 0f;
            float maximumObservedFiniteDifferenceSpeedDegS = 0f;
            bool hasPreviousRecoverySample = false;
            double previousRecoveryTimestampS = 0d;
            UpperLimbJointAngles previousRecoveryAngles = default;
            for (int i = 0; i < 12; i++)
            {
                if (i > 0)
                    Assert.IsTrue(_controller.TrySetWristTargetWorld(
                        SeatedHandSide.Left, targetWorld, targetRotationWorld,
                        UpperLimbInputProvenance.DeviceEstimate, "imu-wrist-estimate", out _),
                        _controller.LastAdmissionError);
                if (i == 0) yield return null;
                else yield return new WaitForSecondsRealtime(0.02f);
                if (!_controller.TryGetMotionFrame(SeatedHandSide.Left, out frame) ||
                    frame.inputFrameStatus != UpperLimbInputFrameStatus.Fresh)
                    continue;
                freshDeviceEstimate = true;

                float sampleDeltaS = 0f;
                float observedFiniteDifferenceSpeedDegS = 0f;
                if (hasPreviousRecoverySample)
                {
                    sampleDeltaS = (float)(frame.timestampS - previousRecoveryTimestampS);
                    Assert.That(sampleDeltaS, Is.GreaterThan(0f),
                        "Recovery motion-frame timestamps must advance monotonically.");
                    for (int joint = 0; joint < 10; joint++)
                        observedFiniteDifferenceSpeedDegS = Mathf.Max(
                            observedFiniteDifferenceSpeedDegS,
                            Mathf.Abs(frame.finalOutputAngles.Get(joint) -
                                previousRecoveryAngles.Get(joint)) / sampleDeltaS);
                    maximumObservedFiniteDifferenceSpeedDegS = Mathf.Max(
                        maximumObservedFiniteDifferenceSpeedDegS,
                        observedFiniteDifferenceSpeedDegS);
                    Assert.That(observedFiniteDifferenceSpeedDegS, Is.LessThanOrEqualTo(
                        _controller.maximumJointSpeedDegPerSecond + 1f),
                        "Bone-driving joint output exceeded the speed bound when measured against the motion-frame clock.");
                }

                float maxSpeed = 0f;
                float maxAcceleration = 0f;
                for (int joint = 0; joint < 10; joint++)
                {
                    maxSpeed = Mathf.Max(maxSpeed, Mathf.Abs(frame.jointVelocityDegS.Get(joint)));
                    maxAcceleration = Mathf.Max(maxAcceleration,
                        Mathf.Abs(frame.jointAccelerationDegS2.Get(joint)));
                }
                maximumRecoverySpeedDegS = Mathf.Max(maximumRecoverySpeedDegS, maxSpeed);
                maximumRecoveryAccelerationDegS2 = Mathf.Max(maximumRecoveryAccelerationDegS2, maxAcceleration);
                Assert.That(maxSpeed, Is.LessThanOrEqualTo(
                    _controller.maximumJointSpeedDegPerSecond + 0.1f),
                    "Tracked-wrist recovery exceeded the configured arm speed limit.");
                Assert.That(maxAcceleration, Is.LessThanOrEqualTo(
                    _controller.maximumJointAccelerationDegPerSecondSquared + 0.1f),
                    "Tracked-wrist recovery exceeded the configured arm acceleration limit.");

                Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, frame.finalOutputAngles,
                    _controller.romProfile, out UpperLimbKinematicPose recoveryPose, out bool recoveryClamped));
                Assert.IsFalse(recoveryClamped);
                Vector3 elbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, elbow.position);
                Vector3 wristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, wrist.position);
                float wristResidual = Vector3.Distance(wristBody, recoveryPose.wristPositionBodyM);
                float segmentLengthResidual = Mathf.Max(
                    Mathf.Abs(Vector3.Distance(upperArm.position, elbow.position) - geometry.upperArmLengthM),
                    Mathf.Abs(Vector3.Distance(elbow.position, wrist.position) - geometry.forearmLengthM));
                float rotationResidual = Mathf.Max(
                    Quaternion.Angle(bodySpace.rotation * recoveryPose.clavicleRotationBody,
                        upperArm.parent.rotation),
                    Mathf.Max(Quaternion.Angle(bodySpace.rotation * recoveryPose.upperArmRotationBody,
                            upperArm.rotation),
                        Mathf.Max(Quaternion.Angle(bodySpace.rotation * recoveryPose.forearmRotationBody,
                                elbow.rotation),
                            Quaternion.Angle(bodySpace.rotation * recoveryPose.wristRotationBody,
                                wrist.rotation))));
                Assert.That(wristResidual, Is.LessThan(0.001f),
                    "Recovered output must match the actual Game03 wrist bone through FK.");
                Assert.That(segmentLengthResidual, Is.LessThan(0.001f));
                Assert.That(rotationResidual, Is.LessThan(0.05f));
                Assert.That(Vector3.Distance(rightWrist.position, rightWristStart), Is.LessThan(0.001f));
                Assert.That(Vector3.Distance(bodySpace.position, bodySpacePositionStart), Is.LessThan(0.0001f));
                Assert.That(Quaternion.Angle(bodySpace.rotation, bodySpaceRotationStart), Is.LessThan(0.01f));

                maximumFkWristResidualM = Mathf.Max(maximumFkWristResidualM, wristResidual);
                maximumFkRotationResidualDeg = Mathf.Max(maximumFkRotationResidualDeg, rotationResidual);
                maximumSegmentLengthResidualM = Mathf.Max(maximumSegmentLengthResidualM, segmentLengthResidual);
                recoveryWristMovementM = Vector3.Distance(wrist.position, frozenWrist);
                recoveryTrace.Add("    {\"phase\": \"recovery\", \"index\": " + recoveryTrace.Count +
                    ", \"timestampS\": " + Number(frame.timestampS) +
                    ", \"sampleDeltaS\": " + Number(sampleDeltaS) +
                    ", \"inputStatus\": \"" + frame.inputFrameStatus + "\", \"sourceRevision\": " + frame.sourceRevision +
                    ", \"shoulderFlexionRad\": " + Number(frame.finalOutputAnglesRad.shoulderFlexionRad) +
                    ", \"maxJointSpeedDegS\": " + Number(maxSpeed) +
                    ", \"maxJointAccelerationDegS2\": " + Number(maxAcceleration) +
                    ", \"observedFiniteDifferenceSpeedDegS\": " + Number(observedFiniteDifferenceSpeedDegS) +
                    ", \"actualElbowBodyM\": " + VectorJson(elbowBody) +
                    ", \"actualWristBodyM\": " + VectorJson(wristBody) +
                    ", \"wristFkResidualM\": " + Number(wristResidual) +
                    ", \"boneRotationResidualDeg\": " + Number(rotationResidual) +
                    ", \"segmentLengthResidualM\": " + Number(segmentLengthResidual) +
                    ", \"rightWristDriftM\": " + Number(Vector3.Distance(rightWrist.position, rightWristStart)) + " }");
                previousRecoveryTimestampS = frame.timestampS;
                previousRecoveryAngles = frame.finalOutputAngles;
                hasPreviousRecoverySample = true;
            }
            Assert.IsTrue(freshDeviceEstimate, "The device-estimated wrist target did not reach a fresh frame.");
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, frame.provenance);
            Assert.AreEqual(UpperLimbInputProvenance.DeviceEstimate, frame.originalProvenance);
            Assert.AreEqual("Neuralife.BilateralUpperLimbController.XRWristIK", frame.sourceId);
            Assert.AreEqual("imu-wrist-estimate", frame.originalSourceId);
            Assert.IsTrue(frame.hasFreshSourceInput);
            Assert.IsFalse(frame.hasMeasuredInput,
                "A device estimate must never be reported as a measured device sample.");
            Assert.That(recoveryTrace.Count, Is.GreaterThan(0));
            Assert.That(maximumRecoverySpeedDegS, Is.GreaterThan(0.1f),
                "The recovery trace must include the bounded acceleration ramp, not only its settled pose.");
            Assert.That(maximumRecoveryAccelerationDegS2, Is.GreaterThan(0.1f),
                "The recovery trace must include an acceleration sample.");
            Assert.That(maximumObservedFiniteDifferenceSpeedDegS, Is.GreaterThan(0.1f),
                "The actual motion-frame trajectory must include a measurable bounded speed.");
            Assert.That(recoveryWristMovementM, Is.GreaterThan(0.001f),
                "The fresh wrist estimate must restart arm motion from the frozen pose.");
            WriteInputLossRecoveryEvidence(recoveryTrace, frozenAngles,
                maximumRecoverySpeedDegS, maximumRecoveryAccelerationDegS2,
                maximumFkWristResidualM, maximumFkRotationResidualDeg,
                maximumSegmentLengthResidualM, recoveryWristMovementM,
                maximumObservedFiniteDifferenceSpeedDegS);
        }

        [UnityTest]
        public IEnumerator JointFrameKeepsArmOwnershipWhenItsOwnHandProviderIsActive()
        {
            UpperLimbJointAngles requested = _controller.LeftCurrent;
            requested.shoulderFlexionDeg += 12f;
            requested.elbowFlexionDeg += 6f;
            UpperLimbJointInputFrame input = MakeFrame(
                SeatedHandSide.Left, "stereo-left-live", "clock-left-live",
                UpperLimbInputProvenance.SensorMeasured, 1, 1,
                Time.realtimeSinceStartupAsDouble, requested);
            Assert.IsTrue(_controller.TrySetJointInputFrame(
                input, 0.2d, out _, out _), _controller.LastAdmissionError);
            Assert.IsTrue(_controller.TrySetHandControls(
                SeatedHandSide.Left, OpenHandControls()), _controller.LastAdmissionError);

            UpperLimbMotionFrame frame = default;
            bool freshJointFrame = false;
            for (int i = 0; i < 20; i++)
            {
                yield return null;
                if (_controller.TryGetMotionFrame(SeatedHandSide.Left, out frame) &&
                    frame.inputFrameStatus == UpperLimbInputFrameStatus.Fresh)
                {
                    freshJointFrame = true;
                    break;
                }
            }
            Assert.IsTrue(freshJointFrame, "The joint frame did not remain fresh after hand controls activated.");
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, frame.provenance);
            Assert.AreEqual("stereo-left-live", frame.sourceId);
            Assert.IsTrue(frame.hasMeasuredInput);
            Assert.AreSame(_handProvider, _router.ActiveProviderLeft,
                "The self-published hand provider must be active for this feedback-loop check.");

            yield return new WaitForSecondsRealtime(0.25f);
            bool markedStale = false;
            for (int i = 0; i < 20; i++)
            {
                yield return null;
                if (_controller.TryGetMotionFrame(SeatedHandSide.Left, out frame) &&
                    frame.inputFrameStatus == UpperLimbInputFrameStatus.StaleHeld)
                {
                    markedStale = true;
                    break;
                }
            }
            Assert.IsTrue(markedStale, "The joint source did not enter its configured stale-held state.");
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, frame.provenance);
            Assert.AreEqual("stereo-left-live", frame.sourceId);
            Assert.IsFalse(frame.hasFreshSourceInput);
            Assert.IsFalse(frame.hasMeasuredInput);

            for (int i = 0; i < 5; i++) yield return null;
            Assert.IsTrue(_controller.TryGetMotionFrame(SeatedHandSide.Left, out frame));
            Assert.AreEqual(UpperLimbInputFrameStatus.StaleHeld, frame.inputFrameStatus,
                "The controller's own hand sample must not refresh a stale joint source as a wrist measurement.");
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, frame.provenance);
            Assert.IsFalse(frame.hasFreshSourceInput);
            Assert.IsFalse(frame.hasMeasuredInput);
        }

        [UnityTest]
        public IEnumerator BilateralFramesRemainIndependentAndSourceSwitchCancelsOnlyItsOwnHand()
        {
            Transform leftWrist = _body.leftWrist;
            Transform rightWrist = _body.rightWrist;
            Vector3 leftBefore = leftWrist.position;
            Vector3 rightBefore = rightWrist.position;

            UpperLimbJointAngles leftRequested = _controller.LeftCurrent;
            leftRequested.shoulderFlexionDeg += 14f;
            UpperLimbJointAngles rightRequested = _controller.RightCurrent;
            rightRequested.shoulderAbductionDeg += 16f;
            UpperLimbJointInputFrame leftInput = MakeFrame(
                SeatedHandSide.Left, "camera-left-A", "clock-left-A",
                UpperLimbInputProvenance.SensorMeasured, 1, 1, 0d, leftRequested);
            UpperLimbJointInputFrame rightInput = MakeFrame(
                SeatedHandSide.Right, "imu-right-B", "clock-right-B",
                UpperLimbInputProvenance.DeviceEstimate, 9, 1, 0d, rightRequested);

            Assert.IsTrue(_controller.TrySetJointInputFrame(leftInput, 1d, out _, out _),
                _controller.LastAdmissionError);
            Assert.IsTrue(_controller.TrySetJointInputFrame(rightInput, 1d, out _, out _),
                _controller.LastAdmissionError);

            float[] leftControls = OpenHandControls();
            leftControls[0] = 0.88f;
            float[] rightControls = OpenHandControls();
            rightControls[5] = 0.76f;
            Assert.IsTrue(_controller.TrySetHandControls(SeatedHandSide.Left, leftControls));
            Assert.IsTrue(_controller.TrySetHandControls(SeatedHandSide.Right, rightControls));
            yield return null;
            yield return null;

            Assert.IsTrue(_controller.TryGetMotionFrame(SeatedHandSide.Left, out UpperLimbMotionFrame leftFrame));
            Assert.IsTrue(_controller.TryGetMotionFrame(SeatedHandSide.Right, out UpperLimbMotionFrame rightFrame));
            Assert.AreEqual("camera-left-A", leftFrame.sourceId);
            Assert.AreEqual("clock-left-A", leftFrame.sourceClockId);
            Assert.AreEqual(1, leftFrame.sourceEpoch);
            Assert.AreEqual(1, leftFrame.sourceRevision);
            Assert.AreEqual("imu-right-B", rightFrame.sourceId);
            Assert.AreEqual("clock-right-B", rightFrame.sourceClockId);
            Assert.AreEqual(9, rightFrame.sourceEpoch);
            Assert.AreEqual(1, rightFrame.sourceRevision);
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, leftFrame.provenance);
            Assert.AreEqual(UpperLimbInputProvenance.DeviceEstimate, rightFrame.provenance);
            Assert.IsTrue(_handProvider.TryGetSample(SeatedHandSide.Left,
                out UpperLimbHandPoseProvider.Sample leftHand));
            Assert.IsTrue(_handProvider.TryGetSample(SeatedHandSide.Right,
                out UpperLimbHandPoseProvider.Sample rightHand));
            Assert.IsTrue(leftHand.isValid);
            Assert.IsTrue(rightHand.isValid);
            Assert.That(Vector3.Distance(leftWrist.position, leftBefore), Is.GreaterThan(0.01f));
            Assert.That(Vector3.Distance(rightWrist.position, rightBefore), Is.GreaterThan(0.01f));

            UpperLimbJointAngles switchedRequest = _controller.LeftCurrent;
            switchedRequest.shoulderFlexionDeg -= 4f;
            UpperLimbJointInputFrame switchedLeft = MakeFrame(
                SeatedHandSide.Left, "camera-left-C", "clock-left-C",
                UpperLimbInputProvenance.SensorMeasured, 2, 1, 0d, switchedRequest);
            Assert.IsTrue(_controller.TrySetJointInputFrame(switchedLeft, 1d, out _, out _),
                _controller.LastAdmissionError);
            yield return null;
            Assert.IsTrue(_handProvider.TryGetSample(SeatedHandSide.Left,
                out UpperLimbHandPoseProvider.Sample cancelledLeft));
            Assert.IsTrue(_handProvider.TryGetSample(SeatedHandSide.Right,
                out UpperLimbHandPoseProvider.Sample continuedRight));
            Assert.IsTrue(cancelledLeft.isCancelled,
                "A source switch must cancel only the replaced side's held hand controls.");
            Assert.IsTrue(continuedRight.isValid);
            Assert.IsFalse(continuedRight.isCancelled);
            Assert.AreEqual("imu-right-B", continuedRight.sourceId);
        }

        [UnityTest]
        public IEnumerator InvalidAndReorderedFramesAreRecordedAndCannotOverwriteAcceptedTarget()
        {
            var receipts = new List<UpperLimbInputFrameReceipt>();
            var controlEvents = new List<UpperLimbControlEvent>();
            _controller.InputFrameReceiptProduced += receipts.Add;
            _controller.ControlEventProduced += controlEvents.Add;
            UpperLimbJointAngles requested = _controller.LeftCurrent;
            requested.shoulderFlexionDeg += 10f;
            UpperLimbJointInputFrame acceptedFrame = MakeFrame(
                SeatedHandSide.Left, "imu-left", "imu-clock-left",
                UpperLimbInputProvenance.DeviceEstimate, 10, 1, 1.0d, requested);
            Assert.IsTrue(_controller.TrySetJointInputFrame(
                acceptedFrame, 0.5d, out _, out _), _controller.LastAdmissionError);
            UpperLimbJointAngles acceptedTarget = _controller.leftTarget;
            UpperLimbJointAngles rightTarget = _controller.rightTarget;

            UpperLimbJointInputFrame duplicate = acceptedFrame;
            Assert.IsFalse(_controller.TrySetJointInputFrame(duplicate, 0.5d, out _, out _));
            UpperLimbJointInputFrame regressedTimestamp = acceptedFrame;
            regressedTimestamp.revision = 2;
            regressedTimestamp.timestampS = 0.9d;
            Assert.IsFalse(_controller.TrySetJointInputFrame(regressedTimestamp, 0.5d, out _, out _));
            UpperLimbJointInputFrame nonFinite = acceptedFrame;
            nonFinite.revision = 2;
            nonFinite.timestampS = 1.1d;
            nonFinite.jointAnglesRad.wristFlexionRad = float.NaN;
            Assert.IsFalse(_controller.TrySetJointInputFrame(nonFinite, 0.5d, out _, out _));
            UpperLimbJointInputFrame wrongUnit = acceptedFrame;
            wrongUnit.revision = 2;
            wrongUnit.timestampS = 1.1d;
            wrongUnit.angleUnit = "deg";
            Assert.IsFalse(_controller.TrySetJointInputFrame(wrongUnit, 0.5d, out _, out _));
            UpperLimbJointInputFrame switchedWithoutEpoch = acceptedFrame;
            switchedWithoutEpoch.sourceId = "camera-left";
            switchedWithoutEpoch.revision = 2;
            switchedWithoutEpoch.timestampS = 1.1d;
            Assert.IsFalse(_controller.TrySetJointInputFrame(switchedWithoutEpoch, 0.5d, out _, out _));
            UpperLimbJointInputFrame changedTimeout = acceptedFrame;
            changedTimeout.revision = 2;
            changedTimeout.timestampS = 1.1d;
            Assert.IsFalse(_controller.TrySetJointInputFrame(changedTimeout, 0.25d, out _, out _));

            Assert.That(_controller.leftTarget.shoulderFlexionDeg,
                Is.EqualTo(acceptedTarget.shoulderFlexionDeg).Within(0.0001f));
            Assert.That(_controller.rightTarget.shoulderFlexionDeg,
                Is.EqualTo(rightTarget.shoulderFlexionDeg).Within(0.0001f));

            float[] heldControls = OpenHandControls();
            heldControls[0] = 0.93f;
            Assert.IsTrue(_controller.TrySetHandControls(SeatedHandSide.Left, heldControls));
            yield return null;
            UpperLimbJointInputFrame switched = MakeFrame(
                SeatedHandSide.Left, "camera-left", "camera-clock-left",
                UpperLimbInputProvenance.SensorMeasured, 11, 1, 0.01d, requested);
            Assert.IsTrue(_controller.TrySetJointInputFrame(switched, 1d, out _, out _),
                _controller.LastAdmissionError);
            yield return null;
            Assert.IsTrue(_handProvider.TryGetSample(SeatedHandSide.Left,
                out UpperLimbHandPoseProvider.Sample cancelledHand));
            Assert.IsTrue(cancelledHand.isCancelled,
                "Switching the left source epoch must release prior held finger controls.");
            Assert.IsTrue(receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.Rejected &&
                                               r.frame.sourceId == acceptedFrame.sourceId &&
                                               r.frame.revision == acceptedFrame.revision));
            Assert.IsTrue(controlEvents.Exists(e =>
                e.eventKind == UpperLimbControlEventKind.InputFrameAccepted &&
                e.controlOwner == acceptedFrame.sourceId),
                "The first accepted frame must create one source-stream control event.");
            Assert.IsTrue(receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.SourceChanged &&
                                               r.frame.sourceId == switched.sourceId &&
                                               r.frame.epoch == switched.epoch));
            Assert.IsTrue(controlEvents.Exists(e =>
                e.eventKind == UpperLimbControlEventKind.InputFrameSourceChanged &&
                e.previousProvenance == UpperLimbInputProvenance.DeviceEstimate &&
                e.currentProvenance == UpperLimbInputProvenance.SensorMeasured),
                "A source-change control event must expose both the prior and new provenance.");
        }

        [UnityTest]
        public IEnumerator SilenceWatchdogHoldsOneSideAndFreshFrameRecoversIt()
        {
            var receipts = new List<UpperLimbInputFrameReceipt>();
            var events = new List<UpperLimbControlEvent>();
            _controller.InputFrameReceiptProduced += receipts.Add;
            _controller.ControlEventProduced += events.Add;

            Transform leftWrist = _body.leftWrist;
            Transform rightWrist = _body.rightWrist;
            Vector3 rightWristBefore = rightWrist.position;
            UpperLimbJointAngles requested = _controller.LeftCurrent;
            requested.shoulderFlexionDeg += 32f;
            requested.elbowFlexionDeg += 18f;
            UpperLimbJointInputFrame input = MakeFrame(
                SeatedHandSide.Left, "vision-left", "vision-clock-left",
                UpperLimbInputProvenance.SensorMeasured, 3, 1, 40d, requested);
            Assert.IsTrue(_controller.TrySetJointInputFrame(input, 0.3d, out _, out _),
                _controller.LastAdmissionError);
            for (int i = 0; i < 4; i++) yield return null;
            yield return new WaitForSecondsRealtime(0.35f);
            yield return null;
            yield return null;

            Assert.IsTrue(_controller.TryGetMotionFrame(SeatedHandSide.Left, out UpperLimbMotionFrame stale));
            Assert.AreEqual(UpperLimbInputFrameStatus.StaleHeld, stale.inputFrameStatus);
            Assert.IsFalse(stale.hasFreshSourceInput);
            Assert.IsFalse(stale.hasMeasuredInput,
                "A held display pose must not be mislabeled as a current sensor measurement.");
            Assert.AreEqual(input.epoch, stale.sourceEpoch);
            Assert.AreEqual(input.revision, stale.sourceRevision);
            UpperLimbJointAngles heldAngles = _controller.LeftCurrent;
            Vector3 heldWrist = leftWrist.position;
            for (int i = 0; i < 6; i++) yield return null;
            Assert.That(Mathf.Abs(_controller.LeftCurrent.shoulderFlexionDeg - heldAngles.shoulderFlexionDeg),
                Is.LessThan(0.001f));
            Assert.That(Vector3.Distance(leftWrist.position, heldWrist), Is.LessThan(0.001f));
            Assert.That(Vector3.Distance(rightWrist.position, rightWristBefore), Is.LessThan(0.001f));

            requested = heldAngles;
            requested.shoulderFlexionDeg -= 8f;
            UpperLimbJointInputFrame recovered = MakeFrame(
                SeatedHandSide.Left, "vision-left", "vision-clock-left",
                UpperLimbInputProvenance.SensorMeasured, 3, 2, 40.1d, requested);
            Assert.IsTrue(_controller.TrySetJointInputFrame(recovered, 0.3d, out _, out _),
                _controller.LastAdmissionError);
            yield return null;
            yield return null;
            Assert.IsTrue(_controller.TryGetMotionFrame(SeatedHandSide.Left, out UpperLimbMotionFrame fresh));
            Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, fresh.inputFrameStatus);
            Assert.IsTrue(fresh.hasFreshSourceInput);
            Assert.IsTrue(fresh.hasMeasuredInput);
            Assert.IsTrue(receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.TrackingLost));
            Assert.IsTrue(receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.TrackingRecovered));
            Assert.IsTrue(events.Exists(e => e.eventKind == UpperLimbControlEventKind.InputFrameTrackingLost));
            Assert.IsTrue(events.Exists(e => e.eventKind == UpperLimbControlEventKind.InputFrameTrackingRecovered));
        }

        [UnityTest]
        public IEnumerator RecorderExportsRawFramesAndReplayReadsTheMixedV5Trace()
        {
            string evidenceDirectory = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "evidence", EvidenceDirectoryName,
                EvidenceRunDirectoryName, "traces"));
            _previousEvidenceDirectory = Environment.GetEnvironmentVariable(EvidenceEnvironmentVariable);
            Environment.SetEnvironmentVariable(EvidenceEnvironmentVariable, evidenceDirectory);
            _evidenceDirectoryChanged = true;

            _recorder = _root.AddComponent<UpperLimbTraceRecorder>();
            _recorder.controller = _controller;
            _recorder.recordOnStart = false;
            Assert.IsTrue(_recorder.StartRecording(out string startError), startError);

            UpperLimbJointAngles requested = _controller.RightCurrent;
            requested.shoulderFlexionDeg += 12f;
            UpperLimbJointInputFrame input = MakeFrame(
                SeatedHandSide.Right, "imu-right-02", "imu-clock-right",
                UpperLimbInputProvenance.DeviceEstimate, 2, 15, 500.5d, requested);
            Assert.IsTrue(_controller.TrySetJointInputFrame(input, 2d, out _, out _),
                _controller.LastAdmissionError);
            UpperLimbJointInputFrame invalidInput = input;
            invalidInput.revision++;
            invalidInput.timestampS += 0.1d;
            invalidInput.jointAnglesRad.wristFlexionRad = float.NaN;
            Assert.IsFalse(_controller.TrySetJointInputFrame(invalidInput, 2d, out _, out _));
            for (int i = 0; i < 5; i++) yield return null;

            _recorder.StopRecording();
            Assert.IsFalse(_recorder.IsRecording);
            Assert.IsTrue(File.Exists(_recorder.FilePath));
            string trace = File.ReadAllText(_recorder.FilePath);
            StringAssert.Contains("upper_limb_input_frame_receipt", trace);
            StringAssert.Contains("imu-right-02", trace);
            StringAssert.Contains("\"schemaVersion\":5", trace);

            string rejectedReceiptJson = null;
            string[] traceLines = trace.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < traceLines.Length; i++)
            {
                if (traceLines[i].Contains("upper_limb_input_frame_receipt") &&
                    traceLines[i].Contains("\"revision\":16"))
                {
                    rejectedReceiptJson = traceLines[i];
                    break;
                }
            }
            Assert.IsNotNull(rejectedReceiptJson,
                "The recorder must preserve a rejection receipt for the non-finite source frame.");
            UpperLimbInputFrameReceipt rejectedReceipt =
                JsonUtility.FromJson<UpperLimbInputFrameReceipt>(rejectedReceiptJson);
            Assert.AreEqual(UpperLimbInputFrameReceiptKind.Rejected, rejectedReceipt.receiptKind);
            Assert.AreEqual(0f, rejectedReceipt.frame.jointAnglesRad.wristFlexionRad,
                "The JSON-safe frame copy must not contain an invalid numeric token.");
            bool rawNaNRecorded = false;
            if (rejectedReceipt.rawNonFiniteValues != null)
                for (int i = 0; i < rejectedReceipt.rawNonFiniteValues.Length; i++)
                    rawNaNRecorded |= rejectedReceipt.rawNonFiniteValues[i].fieldName ==
                                          "frame.jointAnglesRad.wristFlexionRad" &&
                                      rejectedReceipt.rawNonFiniteValues[i].rawValue == "NaN";
            Assert.IsTrue(rawNaNRecorded,
                "The original rejected non-finite sample must remain inspectable in the audit trace.");
            StringAssert.Contains("\"rawValue\":\"NaN\"", rejectedReceiptJson);
            StringAssert.DoesNotContain(":NaN", rejectedReceiptJson);

            UpperLimbReplayPlayer replay = _root.AddComponent<UpperLimbReplayPlayer>();
            Assert.IsTrue(replay.TryLoadJsonl(trace, out string replayError), replayError);
            Assert.Greater(replay.FrameCount, 0);
        }

        [UnityTest]
        public IEnumerator BilateralSourceFramesCommitAndRejectAsOnePair()
        {
            yield return null;
            UpperLimbJointAngles leftRequested = _controller.LeftCurrent;
            leftRequested.shoulderFlexionDeg += 6f;
            UpperLimbJointAngles rightRequested = _controller.RightCurrent;
            rightRequested.shoulderAbductionDeg += 5f;
            UpperLimbJointInputFrame leftFrame = MakeFrame(
                SeatedHandSide.Left, "bilateral-left-source", "bilateral-left-clock",
                UpperLimbInputProvenance.Simulated, 1, 1, 0.1d, leftRequested);
            UpperLimbJointInputFrame rightFrame = MakeFrame(
                SeatedHandSide.Right, "bilateral-right-source", "bilateral-right-clock",
                UpperLimbInputProvenance.Simulated, 1, 1, 0.1d, rightRequested);

            Assert.IsTrue(_controller.TrySetBilateralJointInputFrames(
                leftFrame, rightFrame, 1d, 1d,
                out UpperLimbJointAngles acceptedLeft,
                out UpperLimbJointAngles acceptedRight,
                out bool leftWasClamped, out bool rightWasClamped),
                _controller.LastAdmissionError);
            Assert.IsFalse(leftWasClamped);
            Assert.IsFalse(rightWasClamped);
            Assert.IsTrue(_controller.leftTarget.ApproximatelyEquals(acceptedLeft, 0.00001f));
            Assert.IsTrue(_controller.rightTarget.ApproximatelyEquals(acceptedRight, 0.00001f));
            Assert.IsTrue(_controller.TryGetJointInputStreamState(
                SeatedHandSide.Left, out UpperLimbInputStreamSnapshot leftState));
            Assert.IsTrue(_controller.TryGetJointInputStreamState(
                SeatedHandSide.Right, out UpperLimbInputStreamSnapshot rightState));
            Assert.IsTrue(leftState.streamActive);
            Assert.IsTrue(rightState.streamActive);
            Assert.AreEqual(1L, leftState.lastFrame.revision);
            Assert.AreEqual(1L, rightState.lastFrame.revision);

            UpperLimbJointAngles leftNextTarget = leftRequested;
            leftNextTarget.shoulderFlexionDeg += 2f;
            UpperLimbJointInputFrame leftNext = MakeFrame(
                SeatedHandSide.Left, "bilateral-left-source", "bilateral-left-clock",
                UpperLimbInputProvenance.Simulated, 1, 2, 0.2d, leftNextTarget);
            Assert.IsFalse(_controller.TrySetBilateralJointInputFrames(
                leftNext, rightFrame, 1d, 1d,
                out _, out _, out _, out _),
                "A duplicate right frame must reject the whole pair.");
            Assert.IsTrue(_controller.leftTarget.ApproximatelyEquals(acceptedLeft, 0.00001f));
            Assert.IsTrue(_controller.rightTarget.ApproximatelyEquals(acceptedRight, 0.00001f));
            Assert.IsTrue(_controller.TryGetJointInputStreamState(
                SeatedHandSide.Left, out leftState));
            Assert.IsTrue(_controller.TryGetJointInputStreamState(
                SeatedHandSide.Right, out rightState));
            Assert.AreEqual(1L, leftState.lastFrame.revision);
            Assert.AreEqual(1L, rightState.lastFrame.revision);

            UpperLimbJointAngles rightNextTarget = rightRequested;
            rightNextTarget.shoulderAbductionDeg += 2f;
            UpperLimbJointInputFrame rightNext = MakeFrame(
                SeatedHandSide.Right, "bilateral-right-source", "bilateral-right-clock",
                UpperLimbInputProvenance.Simulated, 1, 2, 0.2d, rightNextTarget);
            Assert.IsTrue(_controller.TrySetBilateralJointInputFrames(
                leftNext, rightNext, 1d, 1d,
                out acceptedLeft, out acceptedRight,
                out leftWasClamped, out rightWasClamped),
                _controller.LastAdmissionError);
            Assert.IsFalse(leftWasClamped);
            Assert.IsFalse(rightWasClamped);
            Assert.IsTrue(_controller.leftTarget.ApproximatelyEquals(acceptedLeft, 0.00001f));
            Assert.IsTrue(_controller.rightTarget.ApproximatelyEquals(acceptedRight, 0.00001f));
            Assert.IsTrue(_controller.TryGetJointInputStreamState(
                SeatedHandSide.Left, out leftState));
            Assert.IsTrue(_controller.TryGetJointInputStreamState(
                SeatedHandSide.Right, out rightState));
            Assert.AreEqual(2L, leftState.lastFrame.revision);
            Assert.AreEqual(2L, rightState.lastFrame.revision);
        }

        [UnityTest]
        public IEnumerator BilateralJointAndWristAdmissionsRejectWithoutChangingEitherTarget()
        {
            yield return null;
            UpperLimbJointAngles leftBefore = _controller.leftTarget;
            UpperLimbJointAngles rightBefore = _controller.rightTarget;
            bool leftWristTargetBefore = _controller.HasActiveWristTarget(SeatedHandSide.Left);
            bool rightWristTargetBefore = _controller.HasActiveWristTarget(SeatedHandSide.Right);

            UpperLimbJointAngles leftCandidate = leftBefore;
            leftCandidate.shoulderFlexionDeg += 5f;
            UpperLimbJointAngles invalidRight = rightBefore;
            invalidRight.elbowFlexionDeg = float.NaN;
            Assert.IsFalse(_controller.TrySetBilateralJointAngles(
                leftCandidate, invalidRight, out _, out _));
            Assert.IsTrue(_controller.leftTarget.ApproximatelyEquals(leftBefore, 0.00001f),
                "A rejected right joint command partially committed the left target.");
            Assert.IsTrue(_controller.rightTarget.ApproximatelyEquals(rightBefore, 0.00001f),
                "A rejected bilateral joint command changed the right target.");

            Assert.IsTrue(_body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry geometry));
            UpperLimbJointAngles leftWristCandidate = _controller.LeftCurrent;
            leftWristCandidate.shoulderFlexionDeg += 4f;
            Assert.IsTrue(UpperLimbKinematics.TryForward(
                geometry, leftWristCandidate, _controller.romProfile,
                out UpperLimbKinematicPose leftPose, out _));
            bool wristPairAccepted = _controller.TrySetBilateralWristTargets(
                leftPose.wristPositionBodyM, leftPose.wristRotationBody,
                new Vector3(1000f, 1000f, 1000f), Quaternion.identity,
                out _, out UpperLimbIkResult rejectedRightResult);
            Assert.IsFalse(wristPairAccepted,
                $"An unreachable right wrist target should reject the paired command; status={rejectedRightResult.status}.");
            Assert.AreEqual(UpperLimbIkStatus.PositionClamped, rejectedRightResult.status,
                "The solver should expose that the requested endpoint was clamped to reach.");
            Assert.IsTrue(_controller.leftTarget.ApproximatelyEquals(leftBefore, 0.00001f),
                "The valid left IK solve was committed before the right wrist solve failed.");
            Assert.IsTrue(_controller.rightTarget.ApproximatelyEquals(rightBefore, 0.00001f),
                "A rejected bilateral wrist command changed the right target.");
            Assert.AreEqual(leftWristTargetBefore,
                _controller.HasActiveWristTarget(SeatedHandSide.Left));
            Assert.AreEqual(rightWristTargetBefore,
                _controller.HasActiveWristTarget(SeatedHandSide.Right));

            Assert.IsTrue(_controller.TrySetWristTarget(
                SeatedHandSide.Left, leftPose.wristPositionBodyM,
                leftPose.wristRotationBody, out _), _controller.LastAdmissionError);
            yield return null;
            UpperLimbJointAngles lastAcceptedLeft = _controller.leftTarget;
            UpperLimbJointAngles lastAcceptedRight = _controller.rightTarget;
            Transform bodySpace = _controller.bodySpace;
            var events = new List<UpperLimbControlEvent>();
            _controller.ControlEventProduced += events.Add;
            bodySpace.position += Vector3.right * 5f;
            for (int i = 0; i < 5 && !events.Exists(e =>
                     e.eventKind == UpperLimbControlEventKind.InputRejected &&
                     e.reason.Contains("outside the reachable arm workspace")); i++)
                yield return null;
            _controller.ControlEventProduced -= events.Add;
            Assert.IsTrue(_controller.leftTarget.ApproximatelyEquals(lastAcceptedLeft, 0.00001f),
                "A fixed-reference wrist target that became unreachable overwrote the last accepted left target.");
            Assert.IsTrue(_controller.rightTarget.ApproximatelyEquals(lastAcceptedRight, 0.00001f),
                "Re-solving the moved left target changed the right target.");
            Assert.IsTrue(events.Exists(e => e.eventKind == UpperLimbControlEventKind.InputRejected &&
                                            e.reason.Contains("outside the reachable arm workspace")),
                "The active target re-solve did not emit an unreachable-target rejection event.");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_recorder) _recorder.StopRecording();
            if (_evidenceDirectoryChanged)
            {
                Environment.SetEnvironmentVariable(EvidenceEnvironmentVariable, _previousEvidenceDirectory);
                _evidenceDirectoryChanged = false;
            }
            if (_captureDeltaChanged)
            {
                Time.captureDeltaTime = _previousCaptureDelta;
                _captureDeltaChanged = false;
            }
            if (_root) Object.Destroy(_root);
            yield return null;
            _root = null;
        }

        static UpperLimbJointInputFrame MakeFrame(
            SeatedHandSide side, string sourceId, string clockId,
            UpperLimbInputProvenance provenance, long epoch, long revision,
            double timestampS, UpperLimbJointAngles degrees)
        {
            return new UpperLimbJointInputFrame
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
                provenance = provenance,
                sourceId = sourceId,
                originalProvenance = UpperLimbInputProvenance.Unknown,
                originalSourceId = string.Empty,
                jointAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(degrees)
            };
        }

        static float[] OpenHandControls()
        {
            var result = new float[20];
            result[3] = result[7] = result[11] = result[15] = result[19] = 0.5f;
            return result;
        }

        string CaptureRuntimeScreenshot(string fileName)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return string.Empty;

            const int width = 1280;
            const int height = 720;
            Transform bodySpace = _controller.bodySpace;
            Renderer[] subjectRenderers = _root.GetComponentsInChildren<Renderer>(false);
            bool hasSubjectBounds = false;
            Bounds subjectBounds = default;
            foreach (Renderer subjectRenderer in subjectRenderers)
            {
                if (!subjectRenderer || !subjectRenderer.enabled)
                    continue;
                if (!hasSubjectBounds)
                {
                    subjectBounds = subjectRenderer.bounds;
                    hasSubjectBounds = true;
                }
                else
                {
                    subjectBounds.Encapsulate(subjectRenderer.bounds);
                }
            }
            Assert.IsTrue(hasSubjectBounds,
                "The saved body and hands produced no visible renderer bounds.");

            Vector3 viewCenter = subjectBounds.center - bodySpace.up * 0.12f;
            GameObject cameraObject = new GameObject("Shared upper-limb input-frame evidence camera");
            GameObject lightObject = new GameObject("Shared upper-limb input-frame evidence light");
            var camera = cameraObject.AddComponent<Camera>();
            var light = lightObject.AddComponent<Light>();
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.08f, 0.10f, 0.14f, 1f);
                camera.fieldOfView = 40f;
                camera.aspect = width / (float)height;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 20f;
                camera.cullingMask = ~0;
                camera.targetTexture = renderTexture;
                float verticalDistance = subjectBounds.extents.y /
                    Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
                float horizontalDistance = subjectBounds.extents.x /
                    (Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f) * camera.aspect);
                float cameraDistance = Mathf.Max(2.7f, verticalDistance, horizontalDistance) * 1.12f;
                camera.transform.position = viewCenter + bodySpace.rotation *
                    new Vector3(1.3f, 0.45f, cameraDistance);
                camera.transform.rotation = Quaternion.LookRotation(
                    viewCenter - camera.transform.position, bodySpace.up);

                light.type = LightType.Directional;
                light.intensity = 1.25f;
                light.transform.rotation = Quaternion.LookRotation(-bodySpace.forward, bodySpace.up);

                camera.Render();
                RenderTexture.active = renderTexture;
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                image.Apply(false, false);

                Color32 background = image.GetPixel(0, 0);
                Color32[] pixels = image.GetPixels32();
                int foregroundSamples = 0;
                for (int i = 0; i < pixels.Length; i += 64)
                {
                    Color32 pixel = pixels[i];
                    if (Mathf.Abs(pixel.r - background.r) > 12 ||
                        Mathf.Abs(pixel.g - background.g) > 12 ||
                        Mathf.Abs(pixel.b - background.b) > 12)
                        foregroundSamples++;
                }
                Assert.That(foregroundSamples, Is.GreaterThan(100),
                    "The runtime camera rendered only its clear color; the saved body was not visible.");

                string directory = Path.GetFullPath(Path.Combine(
                    Application.dataPath, "..", "evidence", EvidenceDirectoryName,
                    EvidenceRunDirectoryName, "visuals"));
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory, fileName), image.EncodeToPNG());
                return Path.Combine("evidence", EvidenceDirectoryName,
                    EvidenceRunDirectoryName, "visuals", fileName)
                    .Replace('\\', '/');
            }
            finally
            {
                RenderTexture.active = previousActive;
                camera.targetTexture = null;
                renderTexture.Release();
                if (image) Object.DestroyImmediate(image);
                Object.DestroyImmediate(renderTexture);
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(lightObject);
            }
        }

        static void WriteInputLossRecoveryEvidence(List<string> samples,
            UpperLimbJointAngles frozenAngles, float maximumSpeedDegS,
            float maximumAccelerationDegS2, float maximumFkWristResidualM,
            float maximumFkRotationResidualDeg, float maximumSegmentLengthResidualM,
            float recoveryWristMovementM, float maximumObservedFiniteDifferenceSpeedDegS)
        {
            string directory = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "evidence", "GAME03-ARM-ONLY-R1"));
            Directory.CreateDirectory(directory);
            string json = "{\n" +
                "  \"evidenceType\": \"Unity simulated Game03 arm input-loss and recovery bone trace\",\n" +
                "  \"armScope\": \"bilateral arms only; torso is a fixed coordinate reference\",\n" +
                "  \"frozenJointAnglesDeg\": " + AnglesJson(frozenAngles) + ",\n" +
                "  \"recoveryWristMovementM\": " + Number(recoveryWristMovementM) + ",\n" +
                "  \"maximumRecoveryJointSpeedDegS\": " + Number(maximumSpeedDegS) + ",\n" +
                "  \"maximumRecoveryJointAccelerationDegS2\": " + Number(maximumAccelerationDegS2) + ",\n" +
                "  \"maximumObservedFiniteDifferenceSpeedDegS\": " + Number(maximumObservedFiniteDifferenceSpeedDegS) + ",\n" +
                "  \"maximumFkWristResidualM\": " + Number(maximumFkWristResidualM) + ",\n" +
                "  \"maximumFkBoneRotationResidualDeg\": " + Number(maximumFkRotationResidualDeg) + ",\n" +
                "  \"maximumSegmentLengthResidualM\": " + Number(maximumSegmentLengthResidualM) + ",\n" +
                "  \"sampleCount\": " + samples.Count + ",\n" +
                "  \"samples\": [\n" + string.Join(",\n", samples.ToArray()) + "\n  ]\n}\n";
            File.WriteAllText(Path.Combine(directory,
                "game03-input-loss-recovery-bone-trace.json"), json);
        }

        static string AnglesJson(UpperLimbJointAngles angles)
        {
            string[] values = new string[10];
            for (int i = 0; i < values.Length; i++) values[i] = Number(angles.Get(i));
            return "[" + string.Join(", ", values) + "]";
        }

        static float MaximumAbsolute(UpperLimbJointAngles angles)
        {
            float maximum = 0f;
            for (int i = 0; i < 10; i++) maximum = Mathf.Max(maximum, Mathf.Abs(angles.Get(i)));
            return maximum;
        }

        static string VectorJson(Vector3 value) =>
            "[" + Number(value.x) + ", " + Number(value.y) + ", " + Number(value.z) + "]";

        static string Number(float value) => value.ToString("F9", CultureInfo.InvariantCulture);
        static string Number(double value) => value.ToString("F9", CultureInfo.InvariantCulture);

        static void WriteRuntimeEvidence(
            float leftWristMoveM, float oppositeWristDriftM,
            float upperLengthErrorM, float forearmLengthErrorM,
            UpperLimbMotionFrame motion, UpperLimbHandPoseProvider.Sample handSample,
            int continuityReadbackCount, float maximumElbowInteriorAngleDeg,
            float maximumFkWristResidualM,
            string runtimeScreenshotPath)
        {
            var evidence = new UpperLimbR59RuntimeEvidence
            {
                schemaVersion = 1,
                baselineCommit = "a0bd69fd40bf8a6930a974717d0377c1678ff527",
                simulatedSoftwareOnly = true,
                inputSourceId = motion.sourceId,
                inputClockId = motion.sourceClockId,
                inputProvenance = motion.provenance.ToString(),
                sourceEpoch = motion.sourceEpoch,
                sourceRevision = motion.sourceRevision,
                sourceTimestampS = motion.sourceTimestampS,
                leftWristMoveM = leftWristMoveM,
                rightOppositeWristDriftM = oppositeWristDriftM,
                upperArmLengthErrorM = upperLengthErrorM,
                forearmLengthErrorM = forearmLengthErrorM,
                continuityReadbackCount = continuityReadbackCount,
                maximumElbowInteriorAngleDeg = maximumElbowInteriorAngleDeg,
                maximumFkWristResidualM = maximumFkWristResidualM,
                wristArmContinuityPassed = true,
                wristArmInvariantHarnessPassed = true,
                leftHandSourceCategory = handSample.sourceCategory,
                outputAngleUnit = motion.canonicalAngleUnit,
                outputRadiansConversionResidual = Mathf.Abs(
                    motion.finalOutputAnglesRad.shoulderFlexionRad -
                    motion.finalOutputAngles.shoulderFlexionDeg * Mathf.Deg2Rad),
                inputFrameStatus = motion.inputFrameStatus.ToString(),
                runtimeScreenshotPath = runtimeScreenshotPath
            };
            string directory = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "evidence", EvidenceDirectoryName,
                EvidenceRunDirectoryName));
            Directory.CreateDirectory(directory);
            string outputPath = Path.Combine(directory, RuntimeEvidenceFileName);
            File.WriteAllText(outputPath, JsonUtility.ToJson(evidence, true));
            Debug.Log("[UpperLimbR59] Runtime evidence saved: " + outputPath +
                "; screenshot: " + runtimeScreenshotPath);
        }
    }

    [Serializable]
    public sealed class UpperLimbR59RuntimeEvidence
    {
        public int schemaVersion;
        public string baselineCommit;
        public bool simulatedSoftwareOnly;
        public string inputSourceId;
        public string inputClockId;
        public string inputProvenance;
        public long sourceEpoch;
        public long sourceRevision;
        public double sourceTimestampS;
        public float leftWristMoveM;
        public float rightOppositeWristDriftM;
        public float upperArmLengthErrorM;
        public float forearmLengthErrorM;
        public int continuityReadbackCount;
        public float maximumElbowInteriorAngleDeg;
        public float maximumFkWristResidualM;
        public bool wristArmContinuityPassed;
        public bool wristArmInvariantHarnessPassed;
        public string leftHandSourceCategory;
        public string outputAngleUnit;
        public float outputRadiansConversionResidual;
        public string inputFrameStatus;
        public string runtimeScreenshotPath;
    }

    public sealed class R59InactiveHandPoseProvider : MonoBehaviour, IHandPoseProvider
    {
        public string ProviderName => "R59 preservation sentinel";
        public bool IsActive => false;
        public string SourceCategory => "manual";
        public float[] GetPose(SeatedHandSide side) => null;
        public bool TryGetWrist(SeatedHandSide side, out Vector3 worldPosition, out Quaternion worldRotation)
        {
            worldPosition = Vector3.zero;
            worldRotation = Quaternion.identity;
            return false;
        }
    }
}
#endif
