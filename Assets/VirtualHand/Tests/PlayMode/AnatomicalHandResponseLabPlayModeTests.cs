using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Control.Synergy;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Tracking;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class AnatomicalHandResponseLabPlayModeTests
    {
        const string LabScene = "Assets/VirtualHand/Experiments/AnatomicalHandControl/AnatomicalHandLab.unity";

        [UnityTest]
        public IEnumerator LabCapturesRoutedElenaResponseWithoutAddingAWriter()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                LabScene, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            var lab = UnityEngine.Object.FindObjectOfType<AnatomicalHandResponseLab>(true);
            float readyDeadline = Time.realtimeSinceStartup + 20f;
            while ((lab == null || !lab.IsReady) && Time.realtimeSinceStartup < readyDeadline)
                yield return null;

            Assert.That(lab, Is.Not.Null, "the independent lab scene contains the readback panel");
            Assert.That(lab.IsReady, Is.True, lab.Status);
            Assert.That(UnityEngine.Object.FindObjectOfType<Neuralife.VirtualHand.Experiments.PhysicalGrasp.NeuralifeDemoController>(true), Is.Null,
                "the independent scene must not enter through the DemoController mode-switch path");
            Assert.That(UnityEngine.Object.FindObjectsByType<VirtualHandHost>(FindObjectsSortMode.None).Length, Is.EqualTo(1));
            Assert.That(UnityEngine.Object.FindObjectsByType<HandInputRouter>(FindObjectsSortMode.None).Length, Is.EqualTo(1));
            Assert.That(UnityEngine.Object.FindObjectsByType<HandRigDriver>(FindObjectsSortMode.None).Length, Is.EqualTo(2));

            var host = UnityEngine.Object.FindObjectOfType<VirtualHandHost>(true);
            yield return WaitUntil(() => HasRoutedManual(host, SeatedHandSide.Left) &&
                                         HasRoutedManual(host, SeatedHandSide.Right), 5f);
            Assert.That(HasRoutedManual(host, SeatedHandSide.Left), Is.True,
                lab.Status + " | " + DescribeRoute(host, SeatedHandSide.Left));
            Assert.That(HasRoutedManual(host, SeatedHandSide.Right), Is.True,
                lab.Status + " | " + DescribeRoute(host, SeatedHandSide.Right));

            Assert.That(lab.TryCaptureBaseline(out string baselinePath), Is.True, lab.Status);
            Assert.That(File.Exists(baselinePath), Is.True);
            var baseline = JsonUtility.FromJson<AnatomicalHandResponseLab.CaptureBundle>(
                File.ReadAllText(baselinePath));
            TestContext.WriteLine("BASELINE_JSON=" + baselinePath);
            Assert.That(baseline.role, Is.EqualTo("baseline"));
            Assert.That(baseline.sides.Length, Is.EqualTo(2));
            Assert.That(baseline.sides.All(side => side.mesh.metricsValid), Is.True);

            HandRigDriver leftDriver = host.GetHand(SeatedHandSide.Left);
            HandRigDriver rightDriver = host.GetHand(SeatedHandSide.Right);
            Assert.That(lab.TryGetAppliedWristPose(SeatedHandSide.Left,
                out Vector3 leftNeutralPosition, out Quaternion leftNeutralRotation), Is.True);
            Assert.That(lab.TryGetAppliedWristPose(SeatedHandSide.Right,
                out Vector3 rightNeutralPosition, out Quaternion rightNeutralRotation), Is.True);
            Assert.That(lab.TryGetWristDraftState(SeatedHandSide.Left, out bool initialHasWrist,
                out Vector3 initialDraftPosition, out Quaternion initialDraftRotation), Is.True);
            Assert.That(initialHasWrist, Is.False);
            Assert.That(lab.TrySetWristPose(SeatedHandSide.Left,
                new Vector3(float.NaN, 0f, 0f), Quaternion.identity), Is.False,
                "non-finite wrist position must be rejected");
            Assert.That(lab.TrySetWristPose(SeatedHandSide.Left,
                leftNeutralPosition, new Quaternion(0f, 0f, 0f, 0f)), Is.False,
                "zero-length wrist quaternion must be rejected");
            Assert.That(lab.TrySetWristPose(SeatedHandSide.Left,
                leftNeutralPosition, new Quaternion(0f, float.PositiveInfinity, 0f, 1f)), Is.False,
                "non-finite wrist quaternion must be rejected");
            Assert.That(lab.TryGetWristDraftState(SeatedHandSide.Left, out bool afterInvalidHasWrist,
                out Vector3 afterInvalidPosition, out Quaternion afterInvalidRotation), Is.True);
            Assert.That(afterInvalidHasWrist, Is.EqualTo(initialHasWrist));
            Assert.That(Vector3.Distance(afterInvalidPosition, initialDraftPosition), Is.LessThan(1e-6f));
            Assert.That(Quaternion.Angle(afterInvalidRotation, initialDraftRotation), Is.LessThan(0.01f));

            float originalLeft = leftDriver.nativeProfile.openControls[0];
            float targetLeft = originalLeft < 0.5f ? 1f : 0f;
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, float.NaN), Is.False,
                "non-finite joint values must be rejected");
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, 1.1f), Is.False,
                "out-of-range normalized joint values must be rejected");
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, targetLeft), Is.True, lab.Status);
            yield return WaitUntil(() => HasAcceptedControl(lab, SeatedHandSide.Left, 0, targetLeft) &&
                                         HasRoutedManual(host, SeatedHandSide.Left), 6f);
            Assert.That(HasAcceptedControl(lab, SeatedHandSide.Left, 0, targetLeft), Is.True,
                "the Host-accepted cache must advance when the Host admits the draft");

            Vector3 leftWristTargetPosition = leftNeutralPosition + new Vector3(0.025f, -0.012f, 0.018f);
            Quaternion leftWristTargetRotation = Quaternion.Euler(9f, 17f, -6f) * leftNeutralRotation;
            Assert.That(lab.TrySetWristPose(SeatedHandSide.Left,
                leftWristTargetPosition, leftWristTargetRotation), Is.True, lab.Status);
            yield return WaitUntil(() => HasAcceptedWristPose(lab, SeatedHandSide.Left,
                                            leftWristTargetPosition, leftWristTargetRotation) &&
                                         HasAppliedWristPose(lab, SeatedHandSide.Left,
                                            leftWristTargetPosition, leftWristTargetRotation), 8f);
            Assert.That(HasAcceptedWristPose(lab, SeatedHandSide.Left,
                leftWristTargetPosition, leftWristTargetRotation), Is.True,
                "the accepted wrist lane must retain the left tracking-origin pose");
            Assert.That(HasAppliedWristPose(lab, SeatedHandSide.Left,
                leftWristTargetPosition, leftWristTargetRotation), Is.True,
                "the existing FirstPersonWrist writer must apply the left pose");
            Assert.That(lab.TryGetAppliedWristPose(SeatedHandSide.Right,
                out Vector3 rightAfterLeftPosition, out Quaternion rightAfterLeftRotation), Is.True);
            Assert.That(Vector3.Distance(rightAfterLeftPosition, rightNeutralPosition), Is.LessThan(0.001f),
                "left wrist input must not move the right wrist");
            Assert.That(Quaternion.Angle(rightAfterLeftRotation, rightNeutralRotation), Is.LessThan(0.1f),
                "left wrist input must not rotate the right wrist");
            Assert.That(Mathf.Abs(rightDriver.LastControls[0] - originalLeft), Is.LessThan(0.03f),
                "left wrist input must not change right finger controls");

            Assert.That(lab.SaveCurrentPose(SeatedHandSide.Left), Is.True, lab.Status);
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, originalLeft), Is.True, lab.Status);
            Vector3 changedLeftWristPosition = leftWristTargetPosition + new Vector3(-0.01f, 0.02f, 0.01f);
            Quaternion changedLeftWristRotation = Quaternion.Euler(-8f, 5f, 11f) * leftWristTargetRotation;
            Assert.That(lab.TrySetWristPose(SeatedHandSide.Left,
                changedLeftWristPosition, changedLeftWristRotation), Is.True, lab.Status);
            yield return WaitUntil(() => HasAcceptedControl(lab, SeatedHandSide.Left, 0, originalLeft) &&
                                         HasAcceptedWristPose(lab, SeatedHandSide.Left,
                                            changedLeftWristPosition, changedLeftWristRotation) &&
                                         HasAppliedWristPose(lab, SeatedHandSide.Left,
                                            changedLeftWristPosition, changedLeftWristRotation), 8f);
            Assert.That(lab.RestoreSavedPose(SeatedHandSide.Left), Is.True, lab.Status);
            Assert.That(lab.TryGetControl(SeatedHandSide.Left, 0, out float restoredDraft), Is.True);
            Assert.That(restoredDraft, Is.EqualTo(targetLeft).Within(0.001f));

            yield return WaitUntil(() => HasAcceptedControl(lab, SeatedHandSide.Left, 0, targetLeft) &&
                                         HasAcceptedWristPose(lab, SeatedHandSide.Left,
                                            leftWristTargetPosition, leftWristTargetRotation) &&
                                         HasAppliedWristPose(lab, SeatedHandSide.Left,
                                            leftWristTargetPosition, leftWristTargetRotation) &&
                                         Mathf.Abs(leftDriver.LastControls[0] - targetLeft) < 0.03f, 8f);
            Assert.That(Mathf.Abs(leftDriver.LastControls[0] - targetLeft), Is.LessThan(0.03f));
            Assert.That(HasAcceptedWristPose(lab, SeatedHandSide.Left,
                leftWristTargetPosition, leftWristTargetRotation), Is.True,
                "saved pose restore must restore the Host-accepted spatial wrist pose");

            Assert.That(lab.TryCapturePose(out string posePath), Is.True, lab.Status);
            Assert.That(File.Exists(posePath), Is.True);
            var pose = JsonUtility.FromJson<AnatomicalHandResponseLab.CaptureBundle>(File.ReadAllText(posePath));
            Assert.That(pose.schema, Is.EqualTo("neuralife.anatomical-hand.response.v3"));
            Assert.That(pose.role, Is.EqualTo("pose"));
            Assert.That(pose.evidenceGrade, Is.EqualTo("SOFTWARE_REAL_ELENA_SCENE"));
            Assert.That(pose.sides.Length, Is.EqualTo(2));

            var left = pose.sides.Single(side => side.side == "Left");
            var right = pose.sides.Single(side => side.side == "Right");
            Assert.That(left.input.selectedSource, Is.EqualTo(AuthorizedHandInputSource.Manual.ToString()));
            Assert.That(left.input.selectedSourceId, Is.EqualTo("anatomical-hand-lab.manual"));
            Assert.That(left.input.hasWrist, Is.True);
            Assert.That(left.input.wristSource, Is.EqualTo(AuthorizedHandInputSource.Manual.ToString()));
            Assert.That(left.input.wristSourceId, Is.EqualTo("anatomical-hand-lab.manual"));
            Assert.That(left.input.wristEpoch, Is.EqualTo(left.input.epoch));
            Assert.That(left.input.wristRevision, Is.EqualTo(left.input.revision));
            Assert.That(left.appliedWristReadbackValid, Is.True);
            Assert.That(Vector3.Distance(ReadVector3(left.appliedWristPositionM), leftWristTargetPosition),
                Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(ReadQuaternion(left.appliedWristRotationXyzw), leftWristTargetRotation),
                Is.LessThan(0.1f));
            Assert.That(left.appliedControls20[0], Is.EqualTo(targetLeft).Within(0.03f));
            Assert.That(left.bones.Any(bone => bone.angleFromBaselineDeg > 0.1f), Is.True,
                "a real Elena profile bone should report an angular response to channel 0");
            Assert.That(left.mesh.vertexCount, Is.GreaterThan(10000));
            var leftRenderer = leftDriver.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(renderer => renderer && renderer.sharedMesh != null)
                .OrderByDescending(renderer => renderer.sharedMesh.vertexCount)
                .First();
            Assert.That(left.mesh.triangleCount,
                Is.EqualTo(leftRenderer.sharedMesh.triangles.Length / 3),
                "the capture topology must match the actual Elena SkinnedMeshRenderer");
            Assert.That(left.mesh.triangleCount, Is.GreaterThan(25000));
            Assert.That(left.mesh.displacementRmsM, Is.GreaterThan(1e-6f),
                "a routed thumb control should deform the actual Elena skinned mesh");
            Assert.That(left.rawMeshSha256, Has.Length.EqualTo(64));
            Assert.That(File.Exists(Path.Combine(Path.GetDirectoryName(posePath), left.rawMeshFile)), Is.True);
            Assert.That(right.appliedControls20[0], Is.EqualTo(baseline.sides.Single(side => side.side == "Right").appliedControls20[0]).Within(0.001f),
                "left-only manual input must leave the right hand's applied channel unchanged");
            Assert.That(Mathf.Abs(rightDriver.LastControls[0] - originalLeft), Is.LessThan(0.03f),
                "left-only MANUAL control must leave right applied control unchanged");
            Assert.That(right.bones.Max(bone => bone.angleFromBaselineDeg), Is.LessThan(0.2f),
                "left-only input must not rotate the right profile bones");
            Assert.That(left.mesh.metricsValid, Is.True);
            Assert.That(right.mesh.metricsValid, Is.True);
            Assert.That(right.mesh.displacementRmsM, Is.LessThan(1e-6f),
                "left-only control must leave the right actual mesh at baseline");
            Assert.That(left.mesh.geometrySha256, Has.Length.EqualTo(64));
            TestContext.WriteLine("POSE_JSON=" + posePath);
            TestContext.WriteLine("LEFT_RAW_MESH=" + left.rawMeshFile + " SHA256=" + left.rawMeshSha256 +
                                  " vertices=" + left.mesh.vertexCount + " triangles=" + left.mesh.triangleCount +
                                  " displacementRmsM=" + left.mesh.displacementRmsM +
                                  " edgeStrainP95=" + left.mesh.edgeStrainAbsP95);
            TestContext.WriteLine("RIGHT_RAW_MESH=" + right.rawMeshFile + " SHA256=" + right.rawMeshSha256 +
                                  " vertices=" + right.mesh.vertexCount + " triangles=" + right.mesh.triangleCount +
                                  " displacementRmsM=" + right.mesh.displacementRmsM);

            Vector3 rightWristTargetPosition = rightNeutralPosition + new Vector3(-0.021f, 0.016f, 0.013f);
            Quaternion rightWristTargetRotation = Quaternion.Euler(-11f, 8f, 13f) * rightNeutralRotation;
            Assert.That(lab.TrySetWristPose(SeatedHandSide.Right,
                rightWristTargetPosition, rightWristTargetRotation), Is.True, lab.Status);
            yield return WaitUntil(() => HasAcceptedWristPose(lab, SeatedHandSide.Right,
                                            rightWristTargetPosition, rightWristTargetRotation) &&
                                         HasAppliedWristPose(lab, SeatedHandSide.Right,
                                            rightWristTargetPosition, rightWristTargetRotation), 8f);
            Assert.That(HasAppliedWristPose(lab, SeatedHandSide.Right,
                rightWristTargetPosition, rightWristTargetRotation), Is.True,
                "the right wrist must accept and apply an independent pose");
            Assert.That(lab.TryGetAppliedWristPose(SeatedHandSide.Left,
                out Vector3 leftAfterRightPosition, out Quaternion leftAfterRightRotation), Is.True);
            Assert.That(Vector3.Distance(leftAfterRightPosition, leftWristTargetPosition), Is.LessThan(0.001f),
                "right wrist input must not move the left wrist");
            Assert.That(Quaternion.Angle(leftAfterRightRotation, leftWristTargetRotation), Is.LessThan(0.1f),
                "right wrist input must not rotate the left wrist");
            Assert.That(Mathf.Abs(rightDriver.LastControls[0] - originalLeft), Is.LessThan(0.03f),
                "right wrist input must not change right finger controls");

            Assert.That(lab.TryGetAcceptedRevision(SeatedHandSide.Left, out long acceptedRevision), Is.True);
            float refusedDraft = 0.37f;
            Vector3 refusedWristPosition = leftWristTargetPosition + new Vector3(0.015f, 0.004f, -0.02f);
            Quaternion refusedWristRotation = Quaternion.Euler(4f, -12f, 6f) * leftWristTargetRotation;
            host.inputRouter.enabled = false;
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, refusedDraft), Is.True, lab.Status);
            Assert.That(lab.TrySetWristPose(SeatedHandSide.Left,
                refusedWristPosition, refusedWristRotation), Is.True, lab.Status);
            Assert.That(lab.TryGetAcceptedControl(SeatedHandSide.Left, 0, out float acceptedBeforeRefusal), Is.True);
            Assert.That(acceptedBeforeRefusal, Is.EqualTo(targetLeft).Within(0.001f),
                "editing a draft must not pre-write the Host-accepted cache");
            Assert.That(lab.TryGetAcceptedRevision(SeatedHandSide.Left, out long revisionBeforeRefusal), Is.True);
            Assert.That(revisionBeforeRefusal, Is.EqualTo(acceptedRevision));
            Assert.That(lab.TryGetAppliedControl(SeatedHandSide.Left, 0, out float appliedBeforeRefusal), Is.True);
            Assert.That(appliedBeforeRefusal, Is.EqualTo(targetLeft).Within(0.03f),
                "editing an unaccepted draft must not pre-write applied rig state");
            yield return WaitUntil(() => lab.Status.Contains("HostDisabled"), 4f);
            Assert.That(lab.Status.Contains("HostDisabled"), Is.True, lab.Status);
            Assert.That(lab.TryGetAcceptedControl(SeatedHandSide.Left, 0, out float acceptedAfterRefusal), Is.True);
            Assert.That(acceptedAfterRefusal, Is.EqualTo(targetLeft).Within(0.001f),
                "a refused frame must leave the accepted cache unchanged");
            Assert.That(lab.TryGetAcceptedRevision(SeatedHandSide.Left, out long revisionAfterRefusal), Is.True);
            Assert.That(revisionAfterRefusal, Is.EqualTo(acceptedRevision),
                "a refused frame must not advance the accepted revision");
            Assert.That(HasAcceptedWristPose(lab, SeatedHandSide.Left,
                leftWristTargetPosition, leftWristTargetRotation), Is.True,
                "a refused frame must leave the Host-accepted wrist cache unchanged");
            Assert.That(HasAppliedWristPose(lab, SeatedHandSide.Left,
                leftWristTargetPosition, leftWristTargetRotation), Is.True,
                "a refused frame must not move the applied left wrist");

            host.inputRouter.enabled = true;
            yield return WaitUntil(() => HasAcceptedControl(lab, SeatedHandSide.Left, 0, refusedDraft) &&
                                         HasAcceptedWristPose(lab, SeatedHandSide.Left,
                                            refusedWristPosition, refusedWristRotation) &&
                                         HasRoutedManual(host, SeatedHandSide.Left), 10f);
            Assert.That(HasAcceptedControl(lab, SeatedHandSide.Left, 0, refusedDraft), Is.True,
                "the retained draft must be admitted after the router recovers");
            yield return WaitUntil(() => Mathf.Abs(leftDriver.LastControls[0] - refusedDraft) < 0.03f &&
                                         HasAppliedWristPose(lab, SeatedHandSide.Left,
                                            refusedWristPosition, refusedWristRotation), 8f);
            Assert.That(Mathf.Abs(leftDriver.LastControls[0] - refusedDraft), Is.LessThan(0.03f));
            Assert.That(HasAppliedWristPose(lab, SeatedHandSide.Left,
                refusedWristPosition, refusedWristRotation), Is.True);

            yield return null;
        }

        [UnityTest]
        public IEnumerator MotionTraceCapturesRawTrackedJointFramesAndRecoveryBeforeRetarget()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                LabScene, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            var lab = UnityEngine.Object.FindObjectOfType<AnatomicalHandResponseLab>(true);
            float readyDeadline = Time.realtimeSinceStartup + 20f;
            while ((lab == null || !lab.IsReady) && Time.realtimeSinceStartup < readyDeadline)
                yield return null;
            Assert.That(lab, Is.Not.Null, "the Elena diagnostics scene must load");
            Assert.That(lab.IsReady, Is.True, lab.Status);

            var host = UnityEngine.Object.FindObjectOfType<VirtualHandHost>(true);
            Assert.That(host, Is.Not.Null);
            Assert.That(host.inputRouter, Is.Not.Null);
            yield return WaitUntil(() => HasRoutedManual(host, SeatedHandSide.Left) &&
                                         HasRoutedManual(host, SeatedHandSide.Right), 6f);
            Assert.That(HasRoutedManual(host, SeatedHandSide.Left), Is.True);
            Assert.That(HasRoutedManual(host, SeatedHandSide.Right), Is.True);
            Assert.That(lab.TryBeginMotionTrace("synthetic-joint-validity-and-recovery",
                SeatedHandSide.Left, -1, out string traceStartError), Is.True, traceStartError);

            var source = new SyntheticMotionTraceJointSource();
            host.SetTrackedSource(source);
            XRHandsPoseProvider provider = host.inputRouter.TrackedSource;
            yield return WaitUntil(() =>
            {
                HandTrackingFrame leftFrame = provider.GetFrame(SeatedHandSide.Left);
                HandTrackingFrame rightFrame = provider.GetFrame(SeatedHandSide.Right);
                return leftFrame.jointPoses != null && rightFrame.jointPoses != null &&
                       leftFrame.jointPoses.Length == TrackedJointSourceSeam.JointCount &&
                       rightFrame.jointPoses.Length == TrackedJointSourceSeam.JointCount;
            }, 5f);

            Assert.That(provider.GetFrame(SeatedHandSide.Left).jointPoses, Has.Length.EqualTo(26));
            Assert.That(provider.GetFrame(SeatedHandSide.Right).jointPoses, Has.Length.EqualTo(26));
            yield return WaitUntil(() => lab.MotionTraceFrameCount >= 3, 5f);
            int framesBeforeLoss = lab.MotionTraceFrameCount;
            source.ProduceFrames = false;
            yield return new WaitForSecondsRealtime(0.4f);
            source.SourceEpoch = 8;
            source.ProduceFrames = true;
            yield return WaitUntil(() => lab.MotionTraceFrameCount >= framesBeforeLoss + 5 &&
                                         provider.IsTypedPayloadValid(SeatedHandSide.Left) &&
                                         provider.IsTypedPayloadValid(SeatedHandSide.Right), 5f);
            yield return null;
            Assert.That(lab.TryEndMotionTrace(out string tracePath, out string traceSha256,
                out string traceEndError), Is.True, traceEndError);

            var trace = JsonUtility.FromJson<AnatomicalHandResponseLab.MotionTraceBundle>(
                File.ReadAllText(tracePath));
            Assert.That(trace.evidenceGrade, Is.EqualTo("SOFTWARE_ELENA_SCENE"),
                "the synthetic input must remain software-only evidence");
            Assert.That(trace.frames, Is.Not.Empty);
            var frame = trace.frames.Last(item =>
                item.left.trackedJointValidity26Available &&
                item.right.trackedJointValidity26Available);
            Assert.That(frame.left.trackedJointFrameAvailable, Is.True);
            Assert.That(frame.left.trackedJointFrameFresh, Is.True);
            Assert.That(frame.left.trackedJointValidityDenominator, Is.EqualTo(26));
            Assert.That(frame.left.trackedJointValidCount26, Is.EqualTo(25));
            Assert.That(frame.left.trackedJointValidityRatio, Is.EqualTo(25f / 26f).Within(1e-6f));
            Assert.That(frame.left.trackedJointValidity26, Has.Length.EqualTo(26));
            Assert.That(frame.left.trackedJointValidity26[12], Is.False);
            Assert.That(frame.left.trackedJointPoseFinite26, Has.Length.EqualTo(26));
            Assert.That(frame.left.trackedJointPoseFinite26[12], Is.True,
                "source validity and numeric pose finiteness are separate observations");
            Assert.That(frame.right.trackedJointValidityDenominator, Is.EqualTo(26));
            Assert.That(frame.right.trackedJointValidCount26, Is.EqualTo(26));
            Assert.That(frame.right.trackedJointValidityRatio, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(frame.left.trackedJointPositionsTrackingOriginSourceUnits, Has.Length.EqualTo(78));
            Assert.That(frame.left.trackedJointRotationsTrackingOriginXyzw, Has.Length.EqualTo(104));
            Assert.That(frame.left.trackedJointInputSource, Is.EqualTo("SYNTHETIC_A6_TRACE_TEST"));
            Assert.That(frame.left.trackedJointTrackingOriginId, Is.EqualTo("SYNTHETIC_TRACE_ORIGIN"));
            Assert.That(frame.left.trackedJointSourceEpochAvailable, Is.True);
            Assert.That(frame.left.trackedJointSourceEpoch, Is.EqualTo(8),
                "fresh recovery data must carry the new epoch, not a cached-frame epoch");
            Assert.That(frame.left.trackedJointSourceSequenceAvailable, Is.True);
            Assert.That(frame.left.trackedJointSourceSequence, Is.GreaterThan(0));
            Assert.That(frame.left.trackedJointTimestampAvailable, Is.True);
            Assert.That(frame.left.trackedJointTimestampClockDomain, Does.Contain("ITrackedJointSource"));
            Assert.That(frame.left.trackingRecoveryMetricAvailable, Is.True);
            Assert.That(frame.left.trackedJointValidityWindowS, Is.EqualTo(0.25d).Within(1e-9d));
            Assert.That(trace.frames.Any(item => item.left.trackingLossDetected), Is.True,
                "the trace should mark expiry after the declared valid-frame window");
            Assert.That(trace.frames.Any(item => item.left.trackingLossActive), Is.True);
            var recovery = trace.frames.Last(item => item.left.trackingRecoveryEvent).left;
            Assert.That(recovery.trackingRecoveryDurationObservedS, Is.GreaterThan(0d));
            Assert.That(recovery.trackingRecoveryDurationObservedS, Is.LessThan(0.5d));
            Assert.That(trace.coordinateAndUnitRule, Does.Contain("does not declare position units"));
            Assert.That(frame.left.sourceSequenceAvailable, Is.False,
                "the test provider has no source sequence; route revision must not be substituted");
            Assert.That(traceSha256, Has.Length.EqualTo(64));
            Assert.That(host.TryDetachTrackedSource(source), Is.True);
        }

        [UnityTest]
        public IEnumerator MotionTraceMeasuresWristLocalNonTargetBoneDisplacementOnActualElenaRigs()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                LabScene, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            var lab = UnityEngine.Object.FindObjectOfType<AnatomicalHandResponseLab>(true);
            float readyDeadline = Time.realtimeSinceStartup + 20f;
            while ((lab == null || !lab.IsReady) && Time.realtimeSinceStartup < readyDeadline)
                yield return null;
            Assert.That(lab, Is.Not.Null, "the Elena diagnostics scene must load");
            Assert.That(lab.IsReady, Is.True, lab.Status);

            var host = UnityEngine.Object.FindObjectOfType<VirtualHandHost>(true);
            Assert.That(host, Is.Not.Null);
            Assert.That(host.inputRouter, Is.Not.Null);
            Assert.That(UnityEngine.Object.FindObjectsByType<VirtualHandHost>(FindObjectsSortMode.None).Length,
                Is.EqualTo(1), "the scene must keep one authorized Host");
            Assert.That(UnityEngine.Object.FindObjectsByType<HandInputRouter>(FindObjectsSortMode.None).Length,
                Is.EqualTo(1), "the scene must keep one Router");
            Assert.That(UnityEngine.Object.FindObjectsByType<HandRigDriver>(FindObjectsSortMode.None).Length,
                Is.EqualTo(2), "the scene must use the existing left and right Elena drivers");
            yield return WaitUntil(() => HasRoutedManual(host, SeatedHandSide.Left) &&
                                         HasRoutedManual(host, SeatedHandSide.Right), 6f);
            Assert.That(HasRoutedManual(host, SeatedHandSide.Left), Is.True,
                lab.Status + " | " + DescribeRoute(host, SeatedHandSide.Left));
            Assert.That(HasRoutedManual(host, SeatedHandSide.Right), Is.True,
                lab.Status + " | " + DescribeRoute(host, SeatedHandSide.Right));

            HandRigDriver leftDriver = host.GetHand(SeatedHandSide.Left);
            HandRigDriver rightDriver = host.GetHand(SeatedHandSide.Right);
            float originalLeftControl = leftDriver.LastControls[0];
            float targetLeftControl = originalLeftControl < 0.5f ? 1f : 0f;
            float[] rightControlsBefore = (float[])rightDriver.LastControls.Clone();
            Assert.That(lab.TryGetAcceptedRevision(SeatedHandSide.Left, out long revisionBefore), Is.True);
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, float.NaN), Is.False,
                "a non-finite target must be refused before it reaches the router");
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, 1.1f), Is.False,
                "an out-of-range target must be refused before it reaches the router");
            Assert.That(lab.TryGetAcceptedRevision(SeatedHandSide.Left, out long revisionAfterRefusals), Is.True);
            Assert.That(revisionAfterRefusals, Is.EqualTo(revisionBefore),
                "negative inputs must not advance the accepted route revision");

            Assert.That(lab.TryBeginMotionTrace("single-channel-non-target-position",
                SeatedHandSide.Left, 0, out string traceStartError), Is.True, traceStartError);
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, targetLeftControl), Is.True, lab.Status);
            yield return WaitUntil(() => HasAcceptedControl(lab, SeatedHandSide.Left, 0, targetLeftControl) &&
                                         HasRoutedManual(host, SeatedHandSide.Left) &&
                                         Mathf.Abs(leftDriver.LastControls[0] - targetLeftControl) < 0.03f, 8f);
            Assert.That(Mathf.Abs(leftDriver.LastControls[0] - targetLeftControl), Is.LessThan(0.03f));
            Assert.That(ControlsNear(rightDriver.LastControls, rightControlsBefore, 0.001f), Is.True,
                "a left-only target must leave the routed right controls unchanged");
            yield return null;
            yield return null;

            Assert.That(lab.TryEndMotionTrace(out string tracePath, out string traceSha256,
                out string traceEndError), Is.True, traceEndError);
            TestContext.WriteLine("A6_NON_TARGET_POSITION_TRACE=" + tracePath);
            TestContext.WriteLine("A6_NON_TARGET_POSITION_TRACE_SHA256=" + traceSha256);
            var trace = JsonUtility.FromJson<AnatomicalHandResponseLab.MotionTraceBundle>(
                File.ReadAllText(tracePath));
            Assert.That(File.Exists(tracePath), Is.True);
            Assert.That(traceSha256, Has.Length.EqualTo(64));
            Assert.That(trace.evidenceGrade, Is.EqualTo("SOFTWARE_ELENA_SCENE"));
            Assert.That(trace.targetedSide, Is.EqualTo(SeatedHandSide.Left.ToString()));
            Assert.That(trace.targetedControlChannel, Is.EqualTo(0));
            Assert.That(trace.sides, Has.Length.EqualTo(2));
            Assert.That(trace.metricDefinitions.Any(definition =>
                definition.Contains("nonTargetBonePositionDisplacementRmsUnityUnits") &&
                definition.Contains("Unity units") && definition.Contains("actual Elena Transform readback")), Is.True);
            Assert.That(trace.metricDefinitions.Any(definition =>
                definition.Contains("boneWristLocalOriginLinearVelocityRmsUnityUnitsPerSecond") &&
                definition.Contains("wrist-relative linear motion") && definition.Contains("actual Elena Transform")), Is.True);
            Assert.That(trace.metricDefinitions.Any(definition =>
                definition.Contains("boneWristLocalOriginLinearAccelerationRmsUnityUnitsPerSecond2") &&
                definition.Contains("wrist-relative linear acceleration") && definition.Contains("actual Elena Transform")), Is.True);
            Assert.That(trace.metricDefinitions.Any(definition =>
                definition.Contains("boneLocalAngularVelocityRmsDegreesPerSecond") &&
                definition.Contains("degrees/s") && definition.Contains("parent-local") &&
                definition.Contains("actual Elena Transform")), Is.True);
            Assert.That(trace.metricDefinitions.Any(definition =>
                definition.Contains("boneLocalAngularAccelerationRmsDegreesPerSecondSquared") &&
                definition.Contains("degrees/s^2") && definition.Contains("parent-local") &&
                definition.Contains("actual Elena Transform")), Is.True);
            Assert.That(trace.metricDefinitions.Any(definition =>
                definition.Contains("acceptedInputToActualBoneReadbackLatencyS") &&
                definition.Contains("not physical sensor-capture-to-display latency")), Is.True);
            Assert.That(trace.frames, Has.Length.GreaterThanOrEqualTo(3));

            var leftLatencyEvents = trace.frames
                .Where(frame => frame.left != null &&
                    frame.left.acceptedInputToActualBoneReadbackLatencyValid)
                .Select(frame => frame.left)
                .ToArray();
            Assert.That(leftLatencyEvents, Has.Length.EqualTo(1),
                "one newly accepted route revision should be counted once");
            Assert.That(leftLatencyEvents[0].acceptedInputToActualBoneReadbackLatencyDenominator,
                Is.EqualTo(1));
            Assert.That(leftLatencyEvents[0].acceptedInputObservedRealtimeAvailable, Is.True);
            Assert.That(leftLatencyEvents[0].actualBoneReadbackAvailable, Is.True);
            Assert.That(leftLatencyEvents[0].actualBoneReadbackObservedRealtimeS,
                Is.GreaterThanOrEqualTo(leftLatencyEvents[0].acceptedInputObservedRealtimeS));
            Assert.That(leftLatencyEvents[0].acceptedInputToActualBoneReadbackLatencyS,
                Is.InRange(0d, 1d));

            var leftMetadata = trace.sides[0];
            var rightMetadata = trace.sides[1];
            Assert.That(leftMetadata.boneWristLocalPositionCoordinateFrame,
                Does.Contain("FirstPersonWrist.transform-local"));
            Assert.That(leftMetadata.controlBindings, Is.Not.Empty,
                "the trace must export the channel-to-bone mapping used to define non-targets");
            var targetBindingRoots = leftMetadata.controlBindings
                .Where(binding => binding.control == trace.targetedControlChannel)
                .Select(binding => binding.bonePath)
                .Distinct()
                .ToArray();
            Assert.That(targetBindingRoots.All(path => !string.IsNullOrEmpty(path)), Is.True,
                "every direct target binding must name an actual rig bone path");
            var expectedPositionMotionPaths = leftMetadata.bonePaths
                .Where(path => targetBindingRoots.Any(rootPath =>
                    string.Equals(path, rootPath, StringComparison.Ordinal) ||
                    (path.Length > rootPath.Length &&
                     path.StartsWith(rootPath, StringComparison.Ordinal) &&
                     path[rootPath.Length] == '/')))
                .ToArray();
            Assert.That(leftMetadata.targetBonePaths, Is.EquivalentTo(targetBindingRoots),
                "targetBonePaths must remain the directly mapped joint transforms");
            Assert.That(leftMetadata.expectedPositionMotionBonePaths,
                Is.EquivalentTo(expectedPositionMotionPaths),
                "position exclusions must include the directly mapped joint and its actual rig descendants");
            Assert.That(leftMetadata.expectedPositionMotionBonePaths.Length,
                Is.GreaterThan(leftMetadata.targetBonePaths.Length),
                "the selected thumb joint has a real articulated descendant chain");
            Assert.That(leftMetadata.baselineRouteAvailable, Is.True);
            Assert.That(leftMetadata.baselineRouteSource, Is.EqualTo("Manual"));
            Assert.That(leftMetadata.baselineRouteSourceId, Is.Not.Empty);
            Assert.That(leftMetadata.baselineRouteEpoch, Is.GreaterThanOrEqualTo(0));
            Assert.That(leftMetadata.baselineRouteRevision, Is.GreaterThanOrEqualTo(0));
            Assert.That(leftMetadata.baselineAppliedControls20Available, Is.True);
            Assert.That(leftMetadata.baselineAppliedControls20, Has.Length.EqualTo(20));
            Assert.That(leftMetadata.baselineAppliedControls20[0],
                Is.EqualTo(originalLeftControl).Within(0.001f));
            Assert.That(leftMetadata.baselineBoneLocalRotationsAvailable, Is.True);
            Assert.That(leftMetadata.baselineBoneLocalRotationCoordinateFrame,
                Does.Contain("Transform.localRotation"));
            Assert.That(leftMetadata.baselineBoneLocalRotationsXyzw,
                Has.Length.EqualTo(leftMetadata.boneCount * 4));
            Assert.That(leftMetadata.baselineBoneWristLocalPositionsUnityUnits,
                Has.Length.EqualTo(leftMetadata.boneCount * 3));
            Assert.That(leftMetadata.baselineBoneWristLocalPositionValid,
                Has.Length.EqualTo(leftMetadata.boneCount));
            Assert.That(rightMetadata.baselineAppliedControls20Available, Is.True);
            Assert.That(rightMetadata.baselineAppliedControls20, Has.Length.EqualTo(20));
            Assert.That(ControlsNear(rightMetadata.baselineAppliedControls20,
                rightControlsBefore, 0.001f), Is.True);
            Assert.That(rightMetadata.baselineBoneLocalRotationsAvailable, Is.True);
            Assert.That(rightMetadata.baselineBoneLocalRotationsXyzw,
                Has.Length.EqualTo(rightMetadata.boneCount * 4));
            Assert.That(rightMetadata.baselineBoneWristLocalPositionsUnityUnits,
                Has.Length.EqualTo(rightMetadata.boneCount * 3));
            Assert.That(rightMetadata.baselineBoneWristLocalPositionValid,
                Has.Length.EqualTo(rightMetadata.boneCount));

            var sample = trace.frames
                .Where(frame => frame.left != null && frame.right != null &&
                    frame.left.routed && frame.right.routed &&
                    frame.left.boneWristLocalPositionsAvailable && frame.right.boneWristLocalPositionsAvailable &&
                    frame.left.targetBoneRotationValid)
                .OrderByDescending(frame => frame.left.targetBoneRotationDeltaRmsDeg)
                .First();
            Assert.That(sample.left.targetBoneRotationDeltaRmsDeg, Is.GreaterThan(0.02f),
                "the selected frame must contain actual motion of the selected Elena joint");
            Assert.That(sample.left.boneWristLocalPositionValid,
                Has.Length.EqualTo(leftMetadata.boneCount));
            Assert.That(sample.left.boneWristLocalPositionsUnityUnits,
                Has.Length.EqualTo(leftMetadata.boneCount * 3));
            Assert.That(sample.left.nonTargetBonePositionDisplacementValid, Is.True);
            Assert.That(sample.left.nonTargetBonePositionDisplacementDenominator,
                Is.GreaterThan(0).And.LessThan(leftMetadata.boneCount),
                "the selected left channel's target motion chain must be excluded from the non-target denominator");
            int expectedNonTargetPositionDenominator = 0;
            int expectedMotionPositionDenominator = 0;
            double expectedNonTargetPositionSquares = 0d;
            double expectedMotionPositionSquares = 0d;
            for (int i = 0; i < leftMetadata.boneCount; i++)
            {
                if (!leftMetadata.baselineBoneWristLocalPositionValid[i] ||
                    !sample.left.boneWristLocalPositionValid[i])
                    continue;

                int offset = i * 3;
                float dx = sample.left.boneWristLocalPositionsUnityUnits[offset] -
                    leftMetadata.baselineBoneWristLocalPositionsUnityUnits[offset];
                float dy = sample.left.boneWristLocalPositionsUnityUnits[offset + 1] -
                    leftMetadata.baselineBoneWristLocalPositionsUnityUnits[offset + 1];
                float dz = sample.left.boneWristLocalPositionsUnityUnits[offset + 2] -
                    leftMetadata.baselineBoneWristLocalPositionsUnityUnits[offset + 2];
                if (float.IsNaN(dx) || float.IsInfinity(dx) ||
                    float.IsNaN(dy) || float.IsInfinity(dy) ||
                    float.IsNaN(dz) || float.IsInfinity(dz))
                    continue;

                double squaredDistance = (double)dx * dx + (double)dy * dy + (double)dz * dz;
                if (expectedPositionMotionPaths.Contains(leftMetadata.bonePaths[i]))
                {
                    expectedMotionPositionSquares += squaredDistance;
                    expectedMotionPositionDenominator++;
                }
                else
                {
                    expectedNonTargetPositionSquares += squaredDistance;
                    expectedNonTargetPositionDenominator++;
                }
            }
            Assert.That(expectedMotionPositionDenominator,
                Is.EqualTo(leftMetadata.expectedPositionMotionBonePaths.Length));
            Assert.That(expectedMotionPositionSquares, Is.GreaterThan(1e-8d),
                "the excluded target chain must show actual descendant position motion in this sample");
            Assert.That(sample.left.nonTargetBonePositionDisplacementDenominator,
                Is.EqualTo(expectedNonTargetPositionDenominator),
                "the reported denominator must match finite actual bones outside the target chain");
            float independentlyRecomputedNonTargetRms =
                (float)Math.Sqrt(expectedNonTargetPositionSquares / expectedNonTargetPositionDenominator);
            Assert.That(sample.left.nonTargetBonePositionDisplacementRmsUnityUnits,
                Is.EqualTo(independentlyRecomputedNonTargetRms).Within(1e-6f),
                "the exported RMS must be independently reproducible from baseline and current actual bone positions");
            Assert.That(float.IsNaN(sample.left.nonTargetBonePositionDisplacementRmsUnityUnits), Is.False);
            Assert.That(float.IsInfinity(sample.left.nonTargetBonePositionDisplacementRmsUnityUnits), Is.False);
            Assert.That(trace.frames.Any(frame => frame.left != null &&
                frame.left.boneWristLocalOriginLinearVelocityValid &&
                frame.left.boneWristLocalOriginLinearVelocityDenominator > 0 &&
                !float.IsNaN(frame.left.boneWristLocalOriginLinearVelocityRmsUnityUnitsPerSecond) &&
                !float.IsInfinity(frame.left.boneWristLocalOriginLinearVelocityRmsUnityUnitsPerSecond) &&
                frame.left.boneWristLocalOriginLinearVelocityRmsUnityUnitsPerSecond > 0f), Is.True,
                "the selected control must produce a measured wrist-local bone-origin velocity");
            Assert.That(trace.frames.Any(frame => frame.left != null &&
                frame.left.boneWristLocalOriginLinearAccelerationValid &&
                frame.left.boneWristLocalOriginLinearAccelerationDenominator > 0 &&
                !float.IsNaN(frame.left.boneWristLocalOriginLinearAccelerationRmsUnityUnitsPerSecond2) &&
                !float.IsInfinity(frame.left.boneWristLocalOriginLinearAccelerationRmsUnityUnitsPerSecond2)), Is.True,
                "the trace must measure bone-origin acceleration from three actual samples");
            Assert.That(trace.frames.Any(frame => frame.left != null &&
                frame.left.boneLocalAngularVelocityValid &&
                frame.left.boneLocalAngularVelocityDenominator > 0 &&
                !float.IsNaN(frame.left.boneLocalAngularVelocityRmsDegreesPerSecond) &&
                !float.IsInfinity(frame.left.boneLocalAngularVelocityRmsDegreesPerSecond) &&
                frame.left.boneLocalAngularVelocityRmsDegreesPerSecond > 0f), Is.True,
                "the selected control must produce actual parent-relative Elena angular motion");
            Assert.That(trace.frames.Any(frame => frame.left != null &&
                frame.left.boneLocalAngularAccelerationValid &&
                frame.left.boneLocalAngularAccelerationDenominator > 0 &&
                !float.IsNaN(frame.left.boneLocalAngularAccelerationRmsDegreesPerSecondSquared) &&
                !float.IsInfinity(frame.left.boneLocalAngularAccelerationRmsDegreesPerSecondSquared)), Is.True,
                "the trace must derive angular acceleration from three actual quaternion samples");
            Assert.That(sample.right.boneWristLocalPositionValid, Has.Length.EqualTo(rightMetadata.boneCount));
            Assert.That(sample.right.boneWristLocalPositionsUnityUnits,
                Has.Length.EqualTo(rightMetadata.boneCount * 3));
            Assert.That(sample.right.nonTargetBonePositionDisplacementValid, Is.True);
            Assert.That(sample.right.nonTargetBonePositionDisplacementDenominator,
                Is.EqualTo(rightMetadata.boneCount),
                "all right-side bones are non-target during a left-only channel trial");
            Assert.That(sample.right.nonTargetBonePositionDisplacementRmsUnityUnits, Is.LessThan(0.001f),
                "the routed right hand should remain at its wrist-local baseline");
        }

        [UnityTest]
        public IEnumerator ManualSynergyCoefficientsReachElenaAndKeepManualProvenance()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                LabScene, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            var lab = UnityEngine.Object.FindObjectOfType<AnatomicalHandResponseLab>(true);
            yield return WaitUntil(() => lab != null && lab.IsReady, 20f);
            Assert.That(lab, Is.Not.Null, "the anatomical scene must load the response lab");
            Assert.That(lab.IsReady, Is.True, lab.Status);
            var host = UnityEngine.Object.FindObjectOfType<VirtualHandHost>(true);
            Assert.That(host, Is.Not.Null);
            Assert.That(UnityEngine.Object.FindObjectsByType<VirtualHandHost>(FindObjectsSortMode.None).Length, Is.EqualTo(1));
            Assert.That(UnityEngine.Object.FindObjectsByType<HandInputRouter>(FindObjectsSortMode.None).Length, Is.EqualTo(1));
            Assert.That(UnityEngine.Object.FindObjectsByType<HandRigDriver>(FindObjectsSortMode.None).Length, Is.EqualTo(2));

            yield return WaitUntil(() => HasRoutedManual(host, SeatedHandSide.Left) &&
                                         HasRoutedManual(host, SeatedHandSide.Right), 6f);
            Assert.That(HasRoutedManual(host, SeatedHandSide.Left), Is.True, DescribeRoute(host, SeatedHandSide.Left));
            Assert.That(HasRoutedManual(host, SeatedHandSide.Right), Is.True, DescribeRoute(host, SeatedHandSide.Right));
            Assert.That(lab.TryCaptureBaseline(out string baselinePath), Is.True, lab.Status);
            Assert.That(File.Exists(baselinePath), Is.True);
            TestContext.WriteLine("BASELINE_JSON=" + baselinePath);

            HandRigDriver leftDriver = host.GetHand(SeatedHandSide.Left);
            HandRigDriver rightDriver = host.GetHand(SeatedHandSide.Right);
            float[] rightBefore = (float[])rightDriver.LastControls.Clone();
            Assert.That(lab.TryGetAppliedWristPose(SeatedHandSide.Left,
                out Vector3 leftWristBefore, out Quaternion leftWristRotationBefore), Is.True);
            Assert.That(lab.TryGetAppliedWristPose(SeatedHandSide.Right,
                out Vector3 rightWristBefore, out Quaternion rightWristRotationBefore), Is.True);
            Assert.That(lab.TrySetWristPose(SeatedHandSide.Left,
                leftWristBefore, leftWristRotationBefore), Is.True, lab.Status);
            yield return WaitUntil(() => HasAcceptedWristPose(lab, SeatedHandSide.Left,
                                             leftWristBefore, leftWristRotationBefore) &&
                                         HasAppliedWristPose(lab, SeatedHandSide.Left,
                                             leftWristBefore, leftWristRotationBefore) &&
                                         HasRoutedManual(host, SeatedHandSide.Left), 8f);
            Assert.That(HasAppliedWristPose(lab, SeatedHandSide.Left,
                leftWristBefore, leftWristRotationBefore), Is.True,
                "the same-frame wrist target must be accepted before recording its residual");
            Assert.That(lab.TryGetAcceptedRevision(SeatedHandSide.Left, out long revisionBefore), Is.True);

            var basis = HandSynergyBasis.Load(Resources.Load<TextAsset>("Control/H15SyntheticBasis"));
            var decoder = new HandSynergyDecoder(basis);
            float[] coefficients = { 1.8f, -1.4f, 1.3f, -1.1f };
            float[] expectedControls = decoder.Decode(coefficients, null, 0f).FinalOutput;

            float[] invalidFrame = (float[])leftDriver.LastControls.Clone();
            invalidFrame[6] = float.NaN;
            Assert.That(lab.TrySetControlFrame(SeatedHandSide.Left, new float[19]), Is.False,
                "short control frame must be rejected atomically");
            Assert.That(lab.TrySetControlFrame(SeatedHandSide.Left, invalidFrame), Is.False,
                "non-finite control frame must be rejected atomically");
            Assert.That(lab.TryApplyManualSynergyCoefficients(SeatedHandSide.Left,
                new[] { 0f, 0f, float.NaN, 0f }), Is.False, "NaN synergy input must be rejected");
            Assert.That(lab.TryApplyManualSynergyCoefficients(SeatedHandSide.Left,
                new[] { 0f, 0f, 0f }), Is.False, "wrong-rank synergy input must be rejected");
            Assert.That(lab.TryApplyManualSynergyCoefficients(SeatedHandSide.Left,
                new[] { 0f, 0f, 0f, 3.01f }), Is.False, "coefficients beyond the software bound must be rejected");
            Assert.That(lab.TryGetAcceptedRevision(SeatedHandSide.Left, out long revisionAfterRefusals), Is.True);
            Assert.That(revisionAfterRefusals, Is.EqualTo(revisionBefore),
                "refused coefficient input must not submit a Host frame");
            for (int channel = 0; channel < rightBefore.Length; channel++)
            {
                Assert.That(lab.TryGetControl(SeatedHandSide.Left, channel, out float leftDraft), Is.True);
                Assert.That(leftDraft, Is.EqualTo(leftDriver.LastControls[channel]).Within(0.001f),
                    "refused input must not partially alter left draft channel " + channel);
            }

            Assert.That(lab.TryBeginMotionTrace("manual-synergy", SeatedHandSide.Left,
                -1, out string traceStartError), Is.True, traceStartError);
            Assert.That(lab.TryApplyManualSynergyCoefficients(SeatedHandSide.Left, coefficients), Is.True, lab.Status);
            yield return WaitUntil(() => lab.TryGetAcceptedRevision(SeatedHandSide.Left, out long revision) &&
                                         revision > revisionBefore && HasRoutedManual(host, SeatedHandSide.Left), 8f);
            Assert.That(lab.TryGetAcceptedRevision(SeatedHandSide.Left, out long revisionAfter), Is.True);
            Assert.That(revisionAfter, Is.GreaterThan(revisionBefore));
            yield return WaitUntil(() => ControlsNear(leftDriver.LastControls, expectedControls, 0.002f), 8f);
            Assert.That(ControlsNear(leftDriver.LastControls, expectedControls, 0.002f), Is.True,
                "decoded coefficients must reach the existing HandRigDriver path");
            Assert.That(ControlsNear(rightDriver.LastControls, rightBefore, 0.001f), Is.True,
                "left-hand synergy input must leave the right controls unchanged");
            yield return null;
            yield return null;
            Assert.That(lab.TryEndMotionTrace(out string tracePath, out string traceSha256,
                out string traceEndError), Is.True, traceEndError);
            Assert.That(File.Exists(tracePath), Is.True);
            Assert.That(traceSha256, Has.Length.EqualTo(64));
            TestContext.WriteLine("MOTION_TRACE_JSON=" + tracePath);
            TestContext.WriteLine("MOTION_TRACE_SHA256=" + traceSha256);
            var motionTrace = JsonUtility.FromJson<AnatomicalHandResponseLab.MotionTraceBundle>(
                File.ReadAllText(tracePath));
            Assert.That(motionTrace.schema, Is.EqualTo("neuralife.anatomical-hand.motion-trace.v3"));
            Assert.That(motionTrace.evidenceGrade, Is.EqualTo("SOFTWARE_ELENA_SCENE"));
            Assert.That(motionTrace.targetedSide, Is.EqualTo("Left"));
            Assert.That(motionTrace.targetedControlChannel, Is.EqualTo(-1));
            Assert.That(motionTrace.sides, Has.Length.EqualTo(2));
            Assert.That(motionTrace.sides[0].controlBindings, Is.Not.Empty,
                "the trajectory must carry the left control-to-bone mapping");
            Assert.That(motionTrace.sides[1].controlBindings, Is.Not.Empty,
                "the trajectory must carry the right control-to-bone mapping");
            Assert.That(motionTrace.sides[1].bilateralCrossTalkBonePaths, Is.Not.Empty,
                "the trajectory must name the actual right-side bones included in the cross-talk denominator");
            Assert.That(motionTrace.frames.Length, Is.GreaterThanOrEqualTo(3));
            var lastTraceFrame = motionTrace.frames[motionTrace.frames.Length - 1];
            Assert.That(lastTraceFrame.left.routed, Is.True);
            Assert.That(lastTraceFrame.left.source, Is.EqualTo(AuthorizedHandInputSource.Manual.ToString()));
            Assert.That(lastTraceFrame.left.manualSynergyAvailable, Is.True);
            Assert.That(lastTraceFrame.left.manualSynergyCoefficients, Is.EqualTo(coefficients));
            Assert.That(lastTraceFrame.left.manualSynergyDecodedControls20Available, Is.True);
            Assert.That(ControlsNear(lastTraceFrame.left.manualSynergyDecodedControls20,
                expectedControls, 1e-6f), Is.True,
                "the trace should preserve the decoded MANUAL_SYNERGY vector before composition");
            Assert.That(lastTraceFrame.left.manualSynergyOutputErrorValid, Is.True);
            Assert.That(lastTraceFrame.left.manualSynergyOutputErrorDenominator, Is.EqualTo(20));
            Assert.That(lastTraceFrame.left.manualSynergyOutputErrorRmsNormalized, Is.LessThan(0.003f),
                "the decoded synergy target should be compared with actual HandRigDriver output");
            Assert.That(lastTraceFrame.left.wristTargetCoordinateFrame, Is.EqualTo("TRACKING_ORIGIN_LOCAL"));
            Assert.That(lastTraceFrame.left.appliedWristReadbackAvailable, Is.True);
            Assert.That(lastTraceFrame.left.wristPoseErrorAvailable, Is.True);
            Assert.That(lastTraceFrame.left.wristPoseErrorDenominator, Is.EqualTo(1));
            Assert.That(lastTraceFrame.left.wristPositionResidualTrackingOriginM, Has.Length.EqualTo(3));
            Assert.That(lastTraceFrame.left.wristPositionErrorMagnitudeM, Is.LessThan(0.001f));
            Assert.That(lastTraceFrame.left.wristRotationErrorDeg, Is.LessThan(0.1f));
            Assert.That(lastTraceFrame.left.appliedControls20, Has.Length.EqualTo(20));
            Assert.That(lastTraceFrame.left.boneLocalRotationsXyzw.Length, Is.GreaterThan(0));
            Assert.That(lastTraceFrame.left.controlErrorValid, Is.True);
            Assert.That(lastTraceFrame.left.controlErrorDenominator, Is.EqualTo(20));
            Assert.That(lastTraceFrame.right.oppositeHandControlDeviationValid, Is.True);
            Assert.That(lastTraceFrame.right.oppositeHandControlDeviationDenominator, Is.EqualTo(20));
            Assert.That(lastTraceFrame.right.oppositeHandControlDeviationRmsNormalized, Is.LessThan(0.001f));
            Assert.That(lastTraceFrame.right.oppositeHandBoneCrossTalkValid, Is.True,
                "an unchanged routed right-hand lane should expose actual bone-level cross-talk during left-hand input");
            Assert.That(lastTraceFrame.right.oppositeHandBoneCrossTalkDenominator, Is.GreaterThan(0));
            Assert.That(lastTraceFrame.right.oppositeHandBoneCrossTalkRotationRmsDeg, Is.LessThan(0.1f),
                "left-hand synergy input should leave mapped right-hand Elena bones at their trace-start rotations");
            Assert.That(lastTraceFrame.left.trackedJointValidity26Available, Is.False);
            Assert.That(lastTraceFrame.left.trackedJointSourceSequenceAvailable, Is.False,
                "manual-only input must not fabricate a tracking-source sequence");
            Assert.That(lastTraceFrame.left.sourceSequenceAvailable, Is.False,
                "router revision is not represented as a source sequence");
            Assert.That(lastTraceFrame.left.ikResultAvailable, Is.False);
            Assert.That(lab.TryGetAppliedWristPose(SeatedHandSide.Left,
                out Vector3 leftWristAfter, out Quaternion leftWristRotationAfter), Is.True);
            Assert.That(Vector3.Distance(leftWristAfter, leftWristBefore), Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(leftWristRotationAfter, leftWristRotationBefore), Is.LessThan(0.1f));
            Assert.That(lab.TryGetAppliedWristPose(SeatedHandSide.Right,
                out Vector3 rightWristAfter, out Quaternion rightWristRotationAfter), Is.True);
            Assert.That(Vector3.Distance(rightWristAfter, rightWristBefore), Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(rightWristRotationAfter, rightWristRotationBefore), Is.LessThan(0.1f));

            Assert.That(lab.TryBeginMotionTraceReplay(tracePath, new string('0', 64),
                out string badReplayHashError), Is.False,
                "a trace with a mismatched SHA256 must be refused before taking the input route");
            Assert.That(badReplayHashError, Does.Contain("SHA256"));
            Assert.That(HasRoutedManual(host, SeatedHandSide.Left) &&
                        HasRoutedManual(host, SeatedHandSide.Right), Is.True,
                "hash refusal must leave both accepted manual routes intact");
            float[] traceStartLeft = motionTrace.frames[0].left.appliedControls20;
            float[] traceStartRight = motionTrace.frames[0].right.appliedControls20;
            Assert.That(lab.TrySetControlFrame(SeatedHandSide.Left, traceStartLeft), Is.True, lab.Status);
            Assert.That(lab.TrySetControlFrame(SeatedHandSide.Right, traceStartRight), Is.True, lab.Status);
            yield return WaitUntil(() => ControlsNear(leftDriver.LastControls, traceStartLeft, 0.03f) &&
                                         ControlsNear(rightDriver.LastControls, traceStartRight, 0.03f) &&
                                         HasRoutedManual(host, SeatedHandSide.Left) &&
                                         HasRoutedManual(host, SeatedHandSide.Right), 8f);
            Assert.That(ControlsNear(leftDriver.LastControls, traceStartLeft, 0.03f) &&
                        ControlsNear(rightDriver.LastControls, traceStartRight, 0.03f), Is.True,
                "replay begins only after both Elena rigs are restored to the trace's first applied controls");
            Assert.That(lab.TryBeginMotionTrace("hashed-replay", SeatedHandSide.Left,
                -1, out string replayTraceStartError), Is.True, replayTraceStartError);
            var pacedReplayBundle = JsonUtility.FromJson<AnatomicalHandResponseLab.MotionTraceBundle>(
                JsonUtility.ToJson(motionTrace));
            Assert.That(pacedReplayBundle.frames, Has.Length.GreaterThanOrEqualTo(2));
            var sourceFrames = pacedReplayBundle.frames;
            pacedReplayBundle.frames = sourceFrames.Length >= 3
                ? new[] { sourceFrames[0], sourceFrames[sourceFrames.Length / 2], sourceFrames[sourceFrames.Length - 1] }
                : new[] { sourceFrames[0], sourceFrames[sourceFrames.Length - 1] };
            const double replayIntervalS = 0.35d;
            for (int i = 0; i < pacedReplayBundle.frames.Length; i++)
                pacedReplayBundle.frames[i].elapsedRealtimeS = i * replayIntervalS;
            string pacedReplayPath = Path.Combine(Path.GetTempPath(),
                "neuralife-paced-motion-trace-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(pacedReplayPath, JsonUtility.ToJson(pacedReplayBundle));
            string pacedReplaySha256 = ComputeSha256(File.ReadAllBytes(pacedReplayPath));
            Assert.That(lab.TryBeginMotionTraceReplay(pacedReplayPath, pacedReplaySha256,
                out string replayStartError), Is.True, replayStartError);
            yield return WaitUntil(() => lab.MotionTraceReplayFrameIndex >= 1, 3f);
            Assert.That(lab.MotionTraceReplayFrameIndex, Is.EqualTo(1),
                "the first sample should route before the scheduler considers the next timestamp");
            yield return new WaitForSecondsRealtime(0.05f);
            Assert.That(lab.MotionTraceReplayFrameIndex, Is.EqualTo(1),
                "a later sample must wait for its recorded interval instead of advancing once per Unity update");
            yield return WaitUntil(() => !lab.IsMotionTraceReplayActive, 10f);
            Assert.That(lab.IsMotionTraceReplayActive, Is.False, lab.MotionTraceReplayStatus);
            Assert.That(lab.MotionTraceReplayStatus, Does.Contain("Replay completed"),
                lab.MotionTraceReplayStatus);
            Assert.That(lab.MotionTraceReplayFrameIndex, Is.EqualTo(pacedReplayBundle.frames.Length));
            Assert.That(lab.MotionTraceReplayTimingSampleCount, Is.EqualTo(pacedReplayBundle.frames.Length));
            yield return null;
            Assert.That(lab.TryEndMotionTrace(out string replayTracePath,
                out string replayTraceSha256, out string replayTraceEndError), Is.True,
                replayTraceEndError);
            var replayTrace = JsonUtility.FromJson<AnatomicalHandResponseLab.MotionTraceBundle>(
                File.ReadAllText(replayTracePath));
            var replayedFrames = replayTrace.frames.Where(frame =>
                frame.left != null && frame.right != null && frame.left.routed && frame.right.routed &&
                frame.left.source == AuthorizedHandInputSource.Replay.ToString() &&
                frame.right.source == AuthorizedHandInputSource.Replay.ToString()).ToArray();
            Assert.That(replayedFrames.Length, Is.GreaterThan(0),
                "recorded replay samples must show both hands routed as REPLAY");
            Assert.That(replayTraceSha256, Has.Length.EqualTo(64));
            Assert.That(replayTrace.replayTimingSamples, Has.Length.EqualTo(pacedReplayBundle.frames.Length));
            Assert.That(replayTrace.replayTimingSamples.All(sample => sample.bilateralRouted), Is.True,
                "replay timing evidence must confirm both authorized routes for every recorded sample");
            Assert.That(replayTrace.replayTimingSamples[1].submitObservedRealtimeS -
                        replayTrace.replayTimingSamples[0].submitObservedRealtimeS,
                Is.GreaterThanOrEqualTo(replayIntervalS - 0.05d),
                "actual submissions must preserve the trace's scheduled frame interval within one Unity update");
            Assert.That(replayTrace.metricDefinitions.Any(definition =>
                    definition.Contains("replayTimingSamples.bilateralRouteLatenessS")), Is.True);
            Assert.That(lastTraceFrame.left.sourceLaneControls20Available, Is.True);
            Assert.That(replayedFrames[replayedFrames.Length - 1].left.sourceLaneControls20Available, Is.True);
            Assert.That(ControlsNear(replayedFrames[replayedFrames.Length - 1].left.sourceLaneControls20,
                lastTraceFrame.left.sourceLaneControls20, 1e-6f), Is.True,
                "replay must re-submit the captured authorized source-lane controls, not its already-filtered readback");
            Assert.That(ControlsNear(replayedFrames[replayedFrames.Length - 1].left.appliedControls20,
                lastTraceFrame.left.appliedControls20, 0.03f), Is.True,
                "replaying the captured applied controls must reproduce the bilateral trace endpoint");

            Assert.That(lab.TryCapturePose(out string posePath), Is.True, lab.Status);
            TestContext.WriteLine("SYNERGY_POSE_JSON=" + posePath);
            const int screenshotWidth = 1280;
            const int screenshotHeight = 720;
            Camera sceneCamera = Camera.main;
            Assert.That(sceneCamera, Is.Not.Null, "the running Elena scene must have an active view camera");
            var screenshotTarget = new RenderTexture(screenshotWidth, screenshotHeight, 24,
                RenderTextureFormat.ARGB32);
            Texture2D sceneScreenshot = null;
            var evidenceKeyObject = new GameObject("Temporary Evidence Key Light");
            var evidenceFillObject = new GameObject("Temporary Evidence Fill Light");
            Light evidenceKey = evidenceKeyObject.AddComponent<Light>();
            evidenceKey.type = LightType.Directional;
            evidenceKey.intensity = 1.2f;
            evidenceKey.shadows = LightShadows.None;
            evidenceKey.transform.rotation = Quaternion.Euler(35f, -28f, 0f);
            Light evidenceFill = evidenceFillObject.AddComponent<Light>();
            evidenceFill.type = LightType.Directional;
            evidenceFill.intensity = 0.55f;
            evidenceFill.shadows = LightShadows.None;
            evidenceFill.transform.rotation = Quaternion.Euler(20f, 145f, 0f);
            RenderTexture previousActiveTarget = RenderTexture.active;
            RenderTexture previousCameraTarget = sceneCamera.targetTexture;
            float previousCameraAspect = sceneCamera.aspect;
            float previousCameraFieldOfView = sceneCamera.fieldOfView;
            try
            {
                screenshotTarget.Create();
                sceneCamera.targetTexture = screenshotTarget;
                sceneCamera.aspect = screenshotWidth / (float)screenshotHeight;
                sceneCamera.fieldOfView = 38f;
                sceneCamera.Render();
                RenderTexture.active = screenshotTarget;
                sceneScreenshot = new Texture2D(screenshotWidth, screenshotHeight, TextureFormat.RGB24, false);
                sceneScreenshot.ReadPixels(new Rect(0f, 0f, screenshotWidth, screenshotHeight), 0, 0, false);
                sceneScreenshot.Apply(false, false);
                Color32[] pixels = sceneScreenshot.GetPixels32();
                int minLuma = 255;
                int maxLuma = 0;
                int opaquePixels = 0;
                for (int pixelIndex = 0; pixelIndex < pixels.Length; pixelIndex++)
                {
                    Color32 pixel = pixels[pixelIndex];
                    if (pixel.a == 0)
                        continue;
                    int luma = (pixel.r * 299 + pixel.g * 587 + pixel.b * 114) / 1000;
                    minLuma = Mathf.Min(minLuma, luma);
                    maxLuma = Mathf.Max(maxLuma, luma);
                    opaquePixels++;
                }

                Assert.That(sceneScreenshot.width, Is.EqualTo(screenshotWidth));
                Assert.That(sceneScreenshot.height, Is.EqualTo(screenshotHeight));
                Assert.That(opaquePixels, Is.GreaterThan(sceneScreenshot.width * sceneScreenshot.height / 4),
                    "the screenshot must contain a rendered scene rather than a blank frame");
                Assert.That(maxLuma, Is.GreaterThan(100),
                    "the scene camera capture must render the anatomy with readable lighting");
                Assert.That(maxLuma - minLuma, Is.GreaterThan(24),
                    "the screenshot must contain visible contrast");
                string screenshotPath = Path.ChangeExtension(posePath, ".png");
                File.WriteAllBytes(screenshotPath, sceneScreenshot.EncodeToPNG());
                Assert.That(File.Exists(screenshotPath), Is.True);
                TestContext.WriteLine("SCENE_SCREENSHOT_PNG=" + screenshotPath);
                TestContext.WriteLine("SCENE_SCREENSHOT_SIZE=" + sceneScreenshot.width + "x" +
                                      sceneScreenshot.height + "; luma=" + minLuma + ".." + maxLuma);
                TestContext.WriteLine("SCENE_SCREENSHOT_CAPTURE=main-camera;temporary-neutral-key-fill;fov=38");
            }
            finally
            {
                sceneCamera.targetTexture = previousCameraTarget;
                sceneCamera.aspect = previousCameraAspect;
                sceneCamera.fieldOfView = previousCameraFieldOfView;
                RenderTexture.active = previousActiveTarget;
                screenshotTarget.Release();
                UnityEngine.Object.Destroy(sceneScreenshot);
                UnityEngine.Object.Destroy(screenshotTarget);
                UnityEngine.Object.Destroy(evidenceKeyObject);
                UnityEngine.Object.Destroy(evidenceFillObject);
            }

            var pose = JsonUtility.FromJson<AnatomicalHandResponseLab.CaptureBundle>(File.ReadAllText(posePath));
            Assert.That(pose.schema, Is.EqualTo("neuralife.anatomical-hand.response.v3"));
            Assert.That(pose.evidenceGrade, Is.EqualTo("SOFTWARE_REAL_ELENA_SCENE"));
            var left = pose.sides.Single(side => side.side == "Left");
            var right = pose.sides.Single(side => side.side == "Right");
            Assert.That(left.input.selectedSource, Is.EqualTo(AuthorizedHandInputSource.Manual.ToString()));
            Assert.That(left.input.selectedSourceId, Is.EqualTo("anatomical-hand-lab.manual"));
            Assert.That(left.input.controlMode, Is.EqualTo("MANUAL_SYNERGY"));
            Assert.That(left.input.hasManualSynergyInput, Is.True);
            Assert.That(left.input.manualSynergyBasisRank, Is.EqualTo(4));
            Assert.That(left.input.manualSynergyBasisSynthetic, Is.True);
            Assert.That(left.input.manualSynergyBasisSha256, Has.Length.EqualTo(64));
            Assert.That(left.input.manualSynergyCoefficients, Is.EqualTo(coefficients));
            Assert.That(ControlsNear(left.input.composedControls20, expectedControls, 0.002f), Is.True);
            Assert.That(left.mesh.metricsValid, Is.True);
            Assert.That(left.bones.Any(bone => bone.angleFromBaselineDeg > 0.1f), Is.True,
                "the accepted synergy frame must produce a real Elena bone response");
            Assert.That(right.input.hasManualSynergyInput, Is.False);
            Assert.That(right.input.controlMode, Is.EqualTo("MANUAL_JOINT"));

            Assert.That(lab.SaveCurrentPose(SeatedHandSide.Left), Is.True, lab.Status);
            float changedJointValue = expectedControls[0] < 0.5f ? 1f : 0f;
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, changedJointValue), Is.True, lab.Status);
            yield return WaitUntil(() => HasAcceptedControl(lab, SeatedHandSide.Left, 0, changedJointValue), 8f);
            Assert.That(HasAcceptedControl(lab, SeatedHandSide.Left, 0, changedJointValue), Is.True,
                "a direct joint edit should replace the synergy input provenance after Host admission");
            Assert.That(lab.RestoreSavedPose(SeatedHandSide.Left), Is.True, lab.Status);
            yield return WaitUntil(() => HasAcceptedControl(lab, SeatedHandSide.Left, 0, expectedControls[0]) &&
                                         HasRoutedManual(host, SeatedHandSide.Left), 8f);
            Assert.That(HasAcceptedControl(lab, SeatedHandSide.Left, 0, expectedControls[0]), Is.True,
                "restored controls must be admitted by the Host");
            yield return WaitUntil(() => ControlsNear(leftDriver.LastControls, expectedControls, 0.002f), 8f);
            Assert.That(ControlsNear(leftDriver.LastControls, expectedControls, 0.002f), Is.True,
                "pose restore should restore the saved decoded controls");
            Assert.That(lab.TryCapturePose(out string restoredPosePath), Is.True, lab.Status);
            TestContext.WriteLine("RESTORED_SYNERGY_POSE_JSON=" + restoredPosePath);
            var restoredPose = JsonUtility.FromJson<AnatomicalHandResponseLab.CaptureBundle>(
                File.ReadAllText(restoredPosePath));
            var restoredLeft = restoredPose.sides.Single(side => side.side == "Left");
            Assert.That(restoredLeft.input.controlMode, Is.EqualTo("MANUAL_SYNERGY"));
            Assert.That(restoredLeft.input.manualSynergyCoefficients, Is.EqualTo(coefficients),
                "save/restore should preserve the accepted latent input receipt");
            yield return null;
        }

        static bool HasAcceptedControl(AnatomicalHandResponseLab lab, SeatedHandSide side,
                                       int controlIndex, float expected)
        {
            return lab != null && lab.TryGetAcceptedControl(side, controlIndex, out float value) &&
                   Mathf.Abs(value - expected) < 0.001f;
        }

        static bool ControlsNear(float[] actual, float[] expected, float tolerance)
        {
            if (actual == null || expected == null || actual.Length != expected.Length)
                return false;
            for (int i = 0; i < actual.Length; i++)
                if (Mathf.Abs(actual[i] - expected[i]) > tolerance)
                    return false;
            return true;
        }

        static bool HasAcceptedWristPose(AnatomicalHandResponseLab lab, SeatedHandSide side,
                                         Vector3 expectedPosition, Quaternion expectedRotation)
        {
            return lab != null &&
                   lab.TryGetAcceptedWristState(side, out bool hasWrist, out Vector3 position,
                       out Quaternion rotation, out long revision) && hasWrist && revision > 0 &&
                   IsWristPoseNear(position, rotation, expectedPosition, expectedRotation);
        }

        static bool HasAppliedWristPose(AnatomicalHandResponseLab lab, SeatedHandSide side,
                                        Vector3 expectedPosition, Quaternion expectedRotation)
        {
            return lab != null && lab.TryGetAppliedWristPose(side, out Vector3 position,
                       out Quaternion rotation) &&
                   IsWristPoseNear(position, rotation, expectedPosition, expectedRotation);
        }

        static bool IsWristPoseNear(Vector3 position, Quaternion rotation,
                                    Vector3 expectedPosition, Quaternion expectedRotation)
        {
            return Vector3.Distance(position, expectedPosition) < 0.001f &&
                   Quaternion.Angle(rotation, expectedRotation) < 0.1f;
        }

        static Vector3 ReadVector3(float[] value)
        {
            Assert.That(value, Is.Not.Null);
            Assert.That(value.Length, Is.EqualTo(3));
            return new Vector3(value[0], value[1], value[2]);
        }

        static Quaternion ReadQuaternion(float[] value)
        {
            Assert.That(value, Is.Not.Null);
            Assert.That(value.Length, Is.EqualTo(4));
            return new Quaternion(value[0], value[1], value[2], value[3]);
        }

        static bool HasRoutedManual(VirtualHandHost host, SeatedHandSide side)
        {
            return host != null && host.TryGetAuthorizedInputSnapshot(side, out var snapshot) &&
                   snapshot.Active && snapshot.Source == AuthorizedHandInputSource.Manual &&
                   snapshot.Epoch == snapshot.RoutedEpoch && snapshot.Revision == snapshot.RoutedRevision;
        }

        static string DescribeRoute(VirtualHandHost host, SeatedHandSide side)
        {
            if (host == null || !host.TryGetAuthorizedInputSnapshot(side, out var snapshot))
                return side + " snapshot unavailable";
            string[] lanes = (snapshot.Lanes ?? Array.Empty<AuthorizedHandInputLaneSnapshot>())
                .Select(lane => lane.Source + ":active=" + lane.Active + ":epoch=" + lane.Epoch +
                                ":revision=" + lane.Revision + ":routed=" +
                                lane.RoutedEpoch + "/" + lane.RoutedRevision +
                                ":accepted=" + lane.AcceptedFrames + ":rejected=" + lane.RejectedFrames)
                .ToArray();
            return side + " active=" + snapshot.Active + " source=" + snapshot.Source +
                   " sourceId=" + snapshot.SourceId + " epoch=" + snapshot.Epoch +
                   " revision=" + snapshot.Revision + " routed=" + snapshot.RoutedEpoch +
                   "/" + snapshot.RoutedRevision + " refusal=" + snapshot.LastRefusal +
                   " lanes=[" + string.Join("; ", lanes) + "]";
        }

        sealed class SyntheticMotionTraceJointSource :
            ITrackedJointEpochSource, ITrackedJointSequenceSource
        {
            double _timestamp;
            readonly long[] _sourceSequences = new long[2];

            public bool ProduceFrames = true;
            public long SourceEpoch = 7;
            public double Timestamp => _timestamp;
            public bool IsRunning => true;
            public string TrackingOriginId => "SYNTHETIC_TRACE_ORIGIN";
            public string InputSource => "SYNTHETIC_A6_TRACE_TEST";

            public long GetSourceEpoch(SeatedHandSide side) => SourceEpoch;

            public bool TryGetSourceSequence(SeatedHandSide side, out long sequence)
            {
                int sideIndex = side == SeatedHandSide.Left ? 0 :
                    side == SeatedHandSide.Right ? 1 : -1;
                sequence = sideIndex >= 0 ? _sourceSequences[sideIndex] : 0;
                return sequence > 0;
            }

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                if (!ProduceFrames)
                {
                    samples = null;
                    return false;
                }

                _timestamp += 1d / 90d;
                int sideIndex = side == SeatedHandSide.Left ? 0 : 1;
                _sourceSequences[sideIndex]++;
                samples = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
                for (int i = 0; i < samples.Length; i++)
                {
                    samples[i] = new TrackedJointSample
                    {
                        JointId = i + 1,
                        Pose = new Pose(
                            new Vector3(side == SeatedHandSide.Left ? -0.1f : 0.1f,
                                i * 0.001f, 0.3f),
                            Quaternion.identity),
                        IsValid = side != SeatedHandSide.Left || i != 12,
                    };
                }
                return true;
            }
        }

        static IEnumerator WaitUntil(Func<bool> condition, float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < deadline)
                yield return null;
        }

        static string ComputeSha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
            }
        }
    }
}
