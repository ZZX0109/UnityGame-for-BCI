#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class UpperLimbR59InputFrameIntegrationTests
    {
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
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
            Vector3 leftWristBefore = leftWrist.position;
            Vector3 rightWristBefore = rightWrist.position;
            UpperLimbArmGeometry geometry = default;
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(SeatedHandSide.Left, out geometry));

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
            for (int i = 0; i < 24; i++) yield return null;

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

            WriteRuntimeEvidence(leftWristMoveM, rightOppositeWristDriftM,
                upperLengthErrorM, forearmLengthErrorM, motion, handSample);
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
                Application.dataPath, "..", "evidence", "R59", "traces"));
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

        static void WriteRuntimeEvidence(
            float leftWristMoveM, float oppositeWristDriftM,
            float upperLengthErrorM, float forearmLengthErrorM,
            UpperLimbMotionFrame motion, UpperLimbHandPoseProvider.Sample handSample)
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
                leftHandSourceCategory = handSample.sourceCategory,
                outputAngleUnit = motion.canonicalAngleUnit,
                outputRadiansConversionResidual = Mathf.Abs(
                    motion.finalOutputAnglesRad.shoulderFlexionRad -
                    motion.finalOutputAngles.shoulderFlexionDeg * Mathf.Deg2Rad),
                inputFrameStatus = motion.inputFrameStatus.ToString()
            };
            string directory = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "evidence", "R59"));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "runtime-evidence.json"),
                JsonUtility.ToJson(evidence, true));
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
        public string leftHandSourceCategory;
        public string outputAngleUnit;
        public float outputRadiansConversionResidual;
        public string inputFrameStatus;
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
