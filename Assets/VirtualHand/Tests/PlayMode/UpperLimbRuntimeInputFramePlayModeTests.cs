using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class UpperLimbRuntimeInputFramePlayModeTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const double SilenceS = 0.2d;

        readonly List<UpperLimbInputFrameReceipt> _receipts = new List<UpperLimbInputFrameReceipt>();
        UpperLimbTraceRecorder _recorder;
        string _previousEvidenceDirectory;
        string _evidenceDirectory;
        bool _evidenceDirectoryChanged;
        bool _preserveTrace;

        [UnityTest]
        public IEnumerator JointFramesDriveSavedRigWithIndependentSourcesStaleHoldAndRecovery()
        {
            SetTestEvidenceDirectory();
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && !controller; i++)
            {
                controller = UnityEngine.Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller) yield return null;
            }
            Assert.That(controller, Is.Not.Null);
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);

            FullBodyPoseController body = controller.bodyController;
            Assert.That(body, Is.Not.Null);
            StopSceneRecorder(controller);
            Assert.That(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry geometry), Is.True);
            Vector3 leftWristBefore = body.leftWrist.position;
            Vector3 rightWristBefore = body.rightWrist.position;
            controller.InputFrameReceiptProduced += _receipts.Add;

            UpperLimbJointAngles target = controller.LeftCurrent;
            target.shoulderFlexionDeg += 14f;
            target.elbowFlexionDeg += 8f;
            UpperLimbJointInputFrame frame = CreateFrame(
                SeatedHandSide.Left, "game04-left-sim", "game04-test-clock", 1, 1, 0.1d, target);
            Assert.That(controller.TrySetJointInputFrame(frame, SilenceS,
                out UpperLimbJointAngles accepted, out _), Is.True, controller.LastAdmissionError);
            Assert.That(accepted.IsFinite, Is.True);

            long revision = 1;
            double timestampS = 0.1d;
            for (int i = 0; i < 10; i++)
            {
                yield return null;
                if (i % 3 != 2) continue;
                revision++;
                timestampS += 0.1d;
                frame = CreateFrame(SeatedHandSide.Left, "game04-left-sim",
                    "game04-test-clock", 1, revision, timestampS, target);
                Assert.That(controller.TrySetJointInputFrame(frame, SilenceS, out _, out _),
                    Is.True, controller.LastAdmissionError);
            }

            Assert.That(controller.TryGetMotionFrame(
                SeatedHandSide.Left, out UpperLimbMotionFrame freshFrame), Is.True);
            Assert.That(freshFrame.schemaVersion, Is.EqualTo(5));
            Assert.That(freshFrame.hasSourceInputFrame, Is.True);
            Assert.That(freshFrame.hasFreshSourceInput, Is.True);
            Assert.That(freshFrame.inputFrameStatus, Is.EqualTo(UpperLimbInputFrameStatus.Fresh));
            Assert.That(freshFrame.sourceId, Is.EqualTo("game04-left-sim"));
            Assert.That(freshFrame.sourceClockId, Is.EqualTo("game04-test-clock"));
            Assert.That(freshFrame.sourceEpoch, Is.EqualTo(1));
            Assert.That(freshFrame.sourceRevision, Is.EqualTo(revision));
            Assert.That(freshFrame.sourceTimestampS, Is.EqualTo(timestampS));
            Assert.That(freshFrame.provenance, Is.EqualTo(UpperLimbInputProvenance.Simulated));

            float leftWristMoveM = Vector3.Distance(leftWristBefore, body.leftWrist.position);
            float rightOppositeWristDriftM = Vector3.Distance(rightWristBefore, body.rightWrist.position);
            float upperArmLengthErrorM = Mathf.Abs(
                Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position) - geometry.upperArmLengthM);
            float forearmLengthErrorM = Mathf.Abs(
                Vector3.Distance(body.leftElbow.position, body.leftWrist.position) - geometry.forearmLengthM);
            Assert.That(leftWristMoveM, Is.GreaterThan(0.001f));
            Assert.That(rightOppositeWristDriftM, Is.LessThan(0.001f));
            Assert.That(upperArmLengthErrorM, Is.LessThan(0.001f));
            Assert.That(forearmLengthErrorM, Is.LessThan(0.001f));

            yield return new WaitForSecondsRealtime(0.24f);
            Assert.That(controller.TryGetJointInputStreamState(
                SeatedHandSide.Left, out UpperLimbInputStreamSnapshot staleState), Is.True);
            Assert.That(staleState.stale, Is.True);
            Assert.That(controller.TryGetMotionFrame(
                SeatedHandSide.Left, out UpperLimbMotionFrame staleFrame), Is.True);
            Assert.That(staleFrame.inputFrameStatus, Is.EqualTo(UpperLimbInputFrameStatus.StaleHeld));
            Assert.That(staleFrame.hasFreshSourceInput, Is.False);

            revision++;
            timestampS += 0.1d;
            frame = CreateFrame(SeatedHandSide.Left, "game04-left-sim",
                "game04-test-clock", 1, revision, timestampS, target);
            Assert.That(controller.TrySetJointInputFrame(frame, SilenceS, out _, out _),
                Is.True, controller.LastAdmissionError);
            yield return null;
            Assert.That(controller.TryGetMotionFrame(
                SeatedHandSide.Left, out UpperLimbMotionFrame recoveredFrame), Is.True);
            Assert.That(recoveredFrame.inputFrameStatus, Is.EqualTo(UpperLimbInputFrameStatus.Fresh));
            Assert.That(recoveredFrame.hasFreshSourceInput, Is.True);

            Assert.That(controller.TrySetJointAngles(SeatedHandSide.Left,
                controller.LeftCurrent, out _, out _), Is.True);
            Assert.That(controller.TryGetJointInputStreamState(
                SeatedHandSide.Left, out UpperLimbInputStreamSnapshot endedState), Is.True);
            Assert.That(endedState.requireNewEpoch, Is.True);
            revision++;
            timestampS += 0.1d;
            UpperLimbJointInputFrame sameEpoch = CreateFrame(
                SeatedHandSide.Left, "game04-left-sim", "game04-test-clock",
                1, revision, timestampS, target);
            Assert.That(controller.TrySetJointInputFrame(sameEpoch, SilenceS, out _, out _), Is.False);
            UpperLimbJointInputFrame nextEpoch = CreateFrame(
                SeatedHandSide.Left, "game04-left-sim", "game04-test-clock",
                2, 1, 0.1d, target);
            Assert.That(controller.TrySetJointInputFrame(nextEpoch, SilenceS, out _, out _),
                Is.True, controller.LastAdmissionError);

            Assert.That(_receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.TrackingLost), Is.True);
            Assert.That(_receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.TrackingRecovered), Is.True);
            Assert.That(_receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.StreamEnded), Is.True);
            Assert.That(_receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.Rejected), Is.True);
            Assert.That(_receipts.Exists(r => r.receiptKind == UpperLimbInputFrameReceiptKind.SourceChanged), Is.True);
            TestContext.WriteLine(
                $"leftWristMoveM={leftWristMoveM:R}; rightDriftM={rightOppositeWristDriftM:R}; " +
                $"upperArmLengthErrorM={upperArmLengthErrorM:R}; forearmLengthErrorM={forearmLengthErrorM:R}");
        }

        [UnityTest]
        public IEnumerator RejectedWristTargetsKeepTheLastJointStreamActive()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            var controller = UnityEngine.Object.FindObjectOfType<BilateralUpperLimbController>();
            Assert.That(controller, Is.Not.Null);
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);
            StopSceneRecorder(controller);

            const SeatedHandSide side = SeatedHandSide.Left;
            var frame = CreateFrame(side, "joint-stream-test", "joint-stream-clock", 1, 1, 0.1d,
                controller.LeftCurrent);
            Assert.That(controller.TrySetJointInputFrame(frame, 1d, out _, out _), Is.True,
                controller.LastAdmissionError);
            Assert.That(controller.HasActiveJointControlSource(side), Is.True);
            var priorTarget = controller.leftTarget;
            Assert.That(controller.bodyController.TryGetUpperLimbGeometry(side, out var geometry), Is.True);
            Vector3 unreachable = geometry.shoulderPositionBodyM + Vector3.forward * 2f;

            Assert.That(controller.TrySetWristTarget(side, unreachable, Quaternion.identity, out var bodyResult),
                Is.False);
            Assert.That(bodyResult.status, Is.EqualTo(UpperLimbIkStatus.PositionClamped));
            Assert.That(controller.HasActiveJointControlSource(side), Is.True);
            Assert.That(controller.leftTarget.ApproximatelyEquals(priorTarget, .001f), Is.True);

            Transform bodySpace = controller.bodySpace;
            Vector3 world = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, unreachable);
            Assert.That(controller.TrySetWristTargetWorld(side, world, bodySpace.rotation,
                UpperLimbInputProvenance.KinematicInference, "wrist-target-test", out var worldResult), Is.False);
            Assert.That(worldResult.status, Is.EqualTo(UpperLimbIkStatus.PositionClamped));
            Assert.That(controller.HasActiveJointControlSource(side), Is.True);
            Assert.That(controller.leftTarget.ApproximatelyEquals(priorTarget, .001f), Is.True);
        }

        [UnityTest]
        public IEnumerator ArmJointSourceChangeKeepsAuthorizedHandGrantActive()
        {
            SetTestEvidenceDirectory();
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && !controller; i++)
            {
                controller = UnityEngine.Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller) yield return null;
            }
            Assert.That(controller, Is.Not.Null);
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);
            StopSceneRecorder(controller);

            HandRigDriver leftDriver = controller.handHost.GetHand(SeatedHandSide.Left);
            Assert.That(leftDriver, Is.Not.Null);
            leftDriver.CacheBones();
            float[] fistControls = PoseLibrary.FistPose(leftDriver);
            Assert.That(controller.TrySetHandControls(SeatedHandSide.Left, fistControls), Is.True);
            yield return null;
            yield return null;
            Assert.That(controller.LeftHandInputAccepted, Is.True);

            Assert.That(controller.handHost.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Left, out var handBefore), Is.True);
            Assert.That(controller.handHost.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Right, out var otherHandBefore), Is.True);
            Assert.That(handBefore.Active, Is.True, "The initial left hand grant was not active.");
            Assert.That(otherHandBefore.Active, Is.True, "The independent right hand grant was not active.");
            Assert.That(handBefore.SourceId, Is.EqualTo(controller.sourceId));
            Assert.That(otherHandBefore.SourceId, Is.EqualTo(controller.sourceId));

            controller.InputFrameReceiptProduced += _receipts.Add;
            UpperLimbJointAngles target = controller.LeftCurrent;
            target.shoulderFlexionDeg += 4f;
            target.elbowFlexionDeg += 3f;
            double timestampS = Time.realtimeSinceStartupAsDouble;
            UpperLimbJointInputFrame firstSource = CreateFrame(
                SeatedHandSide.Left, "arm-source-a", "arm-test-clock",
                1, 1, timestampS, target);
            Assert.That(controller.TrySetJointInputFrame(
                firstSource, SilenceS, out _, out _), Is.True, controller.LastAdmissionError);
            yield return null;

            timestampS += 0.05d;
            UpperLimbJointInputFrame changedSource = CreateFrame(
                SeatedHandSide.Left, "arm-source-b", "arm-test-clock",
                2, 1, timestampS, target);
            Assert.That(controller.TrySetJointInputFrame(
                changedSource, SilenceS, out _, out _), Is.True, controller.LastAdmissionError);
            yield return null;
            yield return null;

            Assert.That(controller.TryGetMotionFrame(
                SeatedHandSide.Left, out UpperLimbMotionFrame frame), Is.True);
            Assert.That(frame.sourceId, Is.EqualTo("arm-source-b"));
            Assert.That(frame.sourceEpoch, Is.EqualTo(2));
            Assert.That(controller.LeftHandInputAccepted, Is.True,
                "The arm source switch interrupted the separate authorized hand route.");

            Assert.That(controller.handHost.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Left, out var handAfter), Is.True);
            Assert.That(controller.handHost.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Right, out var otherHandAfter), Is.True);
            Assert.That(handAfter.Active, Is.True);
            Assert.That(handAfter.Source, Is.EqualTo(handBefore.Source));
            Assert.That(handAfter.SourceId, Is.EqualTo(handBefore.SourceId));
            Assert.That(handAfter.Revision, Is.GreaterThan(handBefore.Revision));
            Assert.That(handAfter.ProductionWrites, Is.GreaterThan(handBefore.ProductionWrites));
            Assert.That(handAfter.ComposedControls20, Is.Not.Null);
            Assert.That(handAfter.ComposedControls20.Length, Is.EqualTo(20));
            Assert.That(otherHandAfter.Active, Is.True);
            Assert.That(otherHandAfter.Source, Is.EqualTo(otherHandBefore.Source));
            Assert.That(otherHandAfter.SourceId, Is.EqualTo(otherHandBefore.SourceId));
            Assert.That(otherHandAfter.Revision, Is.GreaterThan(otherHandBefore.Revision));

            Assert.That(_receipts.Exists(
                receipt => receipt.receiptKind == UpperLimbInputFrameReceiptKind.SourceChanged), Is.True);
        }
        [UnityTest]
        public IEnumerator RecorderKeepsReceiptsJsonSafeAndReplaySkipsThem()
        {
            SetTestEvidenceDirectory();
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && !controller; i++)
            {
                controller = UnityEngine.Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller) yield return null;
            }
            Assert.That(controller, Is.Not.Null);
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);
            StopSceneRecorder(controller);
            _recorder = controller.GetComponent<UpperLimbTraceRecorder>();
            if (!_recorder)
                _recorder = controller.gameObject.AddComponent<UpperLimbTraceRecorder>();
            _recorder.controller = controller;
            _recorder.recordOnStart = false;
            Assert.That(_recorder.StartRecording(out string startError), Is.True, startError);

            UpperLimbJointAngles target = controller.LeftCurrent;
            target.shoulderFlexionDeg += 6f;
            UpperLimbJointInputFrame validFrame = CreateFrame(
                SeatedHandSide.Left, "game04-recorder-test", "game04-recorder-clock",
                1, 1, 0.1d, target);
            Assert.That(controller.TrySetJointInputFrame(validFrame, SilenceS, out _, out _),
                Is.True, controller.LastAdmissionError);
            for (int i = 0; i < 4; i++) yield return null;

            UpperLimbJointInputFrame invalidFrame = validFrame;
            invalidFrame.revision = 2;
            invalidFrame.timestampS = 0.2d;
            invalidFrame.jointAnglesRad.wristFlexionRad = float.NaN;
            Assert.That(controller.TrySetJointInputFrame(invalidFrame, SilenceS, out _, out _), Is.False);
            for (int i = 0; i < 3; i++) yield return null;

            _recorder.StopRecording();
            string tracePath = _recorder.FilePath;
            Assert.That(File.Exists(tracePath), Is.True, tracePath);
            string trace = File.ReadAllText(tracePath);
            StringAssert.Contains("\"recordType\":\"upper_limb_input_frame_receipt\"", trace);
            StringAssert.Contains("\"rawValue\":\"NaN\"", trace);
            StringAssert.DoesNotContain(":NaN", trace);

            UpperLimbReplayPlayer replay = controller.GetComponent<UpperLimbReplayPlayer>();
            if (!replay) replay = controller.gameObject.AddComponent<UpperLimbReplayPlayer>();
            replay.controller = controller;
            Assert.That(replay.TryLoadJsonl(trace, out string replayError), Is.True, replayError);
            Assert.That(replay.FrameCount, Is.GreaterThan(0));
            Assert.That(tracePath, Does.StartWith(_evidenceDirectory));
            _preserveTrace = true;
        }

        [TearDown]
        public void TearDown()
        {
            if (_recorder)
            {
                string path = _recorder.FilePath;
                if (_recorder.IsRecording) _recorder.StopRecording();
                if (!_preserveTrace && IsInsideEvidenceDirectory(path) && File.Exists(path))
                    File.Delete(path);
            }
            _recorder = null;
            if (_evidenceDirectoryChanged)
            {
                Environment.SetEnvironmentVariable(
                    "NEURALIFE_UPPER_LIMB_EVIDENCE_DIR", _previousEvidenceDirectory);
                _evidenceDirectoryChanged = false;
            }
        }

        void SetTestEvidenceDirectory()
        {
            _previousEvidenceDirectory = Environment.GetEnvironmentVariable(
                "NEURALIFE_UPPER_LIMB_EVIDENCE_DIR");
            _evidenceDirectory = Path.GetFullPath(Path.Combine(
                Directory.GetCurrentDirectory(), "evidence/B7/shared-runtime-r1/game04-traces"));
            Directory.CreateDirectory(_evidenceDirectory);
            Environment.SetEnvironmentVariable(
                "NEURALIFE_UPPER_LIMB_EVIDENCE_DIR", _evidenceDirectory);
            _evidenceDirectoryChanged = true;
        }

        void StopSceneRecorder(BilateralUpperLimbController controller)
        {
            _recorder = controller.GetComponent<UpperLimbTraceRecorder>();
            if (!_recorder) return;
            _recorder.recordOnStart = false;
            if (!_recorder.IsRecording) return;
            string automaticTracePath = _recorder.FilePath;
            _recorder.StopRecording();
            if (IsInsideEvidenceDirectory(automaticTracePath) && File.Exists(automaticTracePath))
                File.Delete(automaticTracePath);
        }

        bool IsInsideEvidenceDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(_evidenceDirectory))
                return false;
            string fullPath = Path.GetFullPath(path);
            string prefix = _evidenceDirectory.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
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
    }
}
