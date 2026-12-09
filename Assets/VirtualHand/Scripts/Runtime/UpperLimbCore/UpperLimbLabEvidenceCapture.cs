using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Optional one-shot screenshot for reproducible lab evidence. It is inert
    /// unless the player is launched with the explicit command-line flag.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Lab Evidence Capture")]
    [DisallowMultipleComponent]
    public sealed class UpperLimbLabEvidenceCapture : MonoBehaviour
    {
        const string CaptureFlag = "-upper-limb-screenshot";
        const string MotionSmokeFlag = "-upper-limb-motion-smoke";
        const string CollisionGuardSmokeFlag = "-upper-limb-collision-guard-smoke";
        internal const string EvidenceDirectoryVariable = "NEURALIFE_UPPER_LIMB_EVIDENCE_DIR";

        public bool captureOnCommandLine = true;

        IEnumerator Start()
        {
            bool capture = captureOnCommandLine && HasFlag(CaptureFlag);
            bool motionSmoke = captureOnCommandLine && HasFlag(MotionSmokeFlag);
            bool collisionGuardSmoke = captureOnCommandLine && HasFlag(CollisionGuardSmokeFlag);
            if (Application.isBatchMode || (!capture && !motionSmoke && !collisionGuardSmoke))
                yield break;

            BilateralUpperLimbController controller = FindObjectOfType<BilateralUpperLimbController>();
            float readyDeadline = Time.realtimeSinceStartup + 5f;
            while (controller &&
                   (!controller.IsReady || !controller.LeftHandInputAccepted || !controller.RightHandInputAccepted) &&
                   Time.realtimeSinceStartup < readyDeadline)
                yield return null;

            if (collisionGuardSmoke)
            {
                if (controller && controller.IsReady)
                    yield return RunCollisionGuardSmoke(controller);
                else
                    WriteCollisionGuardSmoke(new LabCollisionGuardSmokeResult
                    {
                        schemaVersion = 1,
                        guardUnavailable = true
                    });
                yield break;
            }

            LabMotionSmokeResult smoke = new LabMotionSmokeResult
            {
                schemaVersion = 2,
                leftHandInputAccepted = controller && controller.LeftHandInputAccepted,
                rightHandInputAccepted = controller && controller.RightHandInputAccepted,
                sourceProvenance = controller ? controller.inputProvenance : UpperLimbInputProvenance.Unknown,
                passed = false
            };

            if (motionSmoke && controller && controller.IsReady)
            {
                UpperLimbJointAngles leftTarget = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 55f, shoulderAbductionDeg = 18f,
                    shoulderRotationDeg = -10f, elbowFlexionDeg = 68f,
                    forearmPronationDeg = 12f, wristFlexionDeg = 12f, wristDeviationDeg = -8f
                };
                UpperLimbJointAngles rightTarget = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 40f, shoulderAbductionDeg = 8f,
                    shoulderRotationDeg = 10f, elbowFlexionDeg = 78f,
                    forearmPronationDeg = -12f, wristFlexionDeg = 8f, wristDeviationDeg = 8f
                };

                smoke.targetsAccepted = controller.TrySetBilateralJointAngles(
                    leftTarget, rightTarget, out _, out _);
                float targetDeadline = Time.realtimeSinceStartup + 4f;
                UpperLimbMotionFrame leftFrame = default;
                UpperLimbMotionFrame rightFrame = default;
                bool leftHasFrame = false;
                bool rightHasFrame = false;
                while (smoke.targetsAccepted && Time.realtimeSinceStartup < targetDeadline)
                {
                    leftHasFrame = controller.TryGetMotionFrame(SeatedHandSide.Left, out leftFrame);
                    rightHasFrame = controller.TryGetMotionFrame(SeatedHandSide.Right, out rightFrame);
                    if (leftHasFrame && rightHasFrame &&
                        leftFrame.jointAngles.ApproximatelyEquals(leftTarget, 1.5f) &&
                        rightFrame.jointAngles.ApproximatelyEquals(rightTarget, 1.5f))
                        break;
                    yield return null;
                }

                smoke.leftReachedTarget = leftHasFrame && leftFrame.jointAngles.ApproximatelyEquals(leftTarget, 1.5f);
                smoke.rightReachedTarget = rightHasFrame && rightFrame.jointAngles.ApproximatelyEquals(rightTarget, 1.5f);
                smoke.leftProvenance = leftHasFrame ? leftFrame.provenance : UpperLimbInputProvenance.Unknown;
                smoke.rightProvenance = rightHasFrame ? rightFrame.provenance : UpperLimbInputProvenance.Unknown;
                smoke.leftHasMeasuredInput = leftHasFrame && leftFrame.hasMeasuredInput;
                smoke.rightHasMeasuredInput = rightHasFrame && rightFrame.hasMeasuredInput;

                smoke.leftWristQuaternionTargetAccepted = TryIssueWristQuaternionTarget(
                    controller, SeatedHandSide.Left, 15f, 18f, -10f,
                    out UpperLimbJointAngles leftQuaternionTarget,
                    out Quaternion leftQuaternionStartRotation,
                    out Quaternion leftQuaternionRequestedRotation,
                    out UpperLimbWristOrientationMapResult leftQuaternionMap,
                    out UpperLimbIkResult leftQuaternionResult);
                smoke.rightWristQuaternionTargetAccepted = TryIssueWristQuaternionTarget(
                    controller, SeatedHandSide.Right, -15f, -18f, 10f,
                    out UpperLimbJointAngles rightQuaternionTarget,
                    out Quaternion rightQuaternionStartRotation,
                    out Quaternion rightQuaternionRequestedRotation,
                    out UpperLimbWristOrientationMapResult rightQuaternionMap,
                    out UpperLimbIkResult rightQuaternionResult);
                smoke.wristQuaternionTargetsAccepted =
                    smoke.leftWristQuaternionTargetAccepted &&
                    smoke.rightWristQuaternionTargetAccepted;
                smoke.leftWristQuaternionRequestedRotationBody = leftQuaternionRequestedRotation;
                smoke.rightWristQuaternionRequestedRotationBody = rightQuaternionRequestedRotation;
                smoke.leftWristQuaternionRequestedAngles = leftQuaternionTarget;
                smoke.rightWristQuaternionRequestedAngles = rightQuaternionTarget;
                smoke.leftWristQuaternionSolvedAngles = leftQuaternionResult.jointAngles;
                smoke.rightWristQuaternionSolvedAngles = rightQuaternionResult.jointAngles;
                smoke.leftWristQuaternionIkStatus = leftQuaternionResult.status;
                smoke.rightWristQuaternionIkStatus = rightQuaternionResult.status;
                smoke.leftWristQuaternionIkResidualDeg = leftQuaternionResult.orientationResidualDeg;
                smoke.rightWristQuaternionIkResidualDeg = rightQuaternionResult.orientationResidualDeg;
                smoke.leftWristQuaternionIkPositionResidualM = leftQuaternionResult.positionResidualM;
                smoke.rightWristQuaternionIkPositionResidualM = rightQuaternionResult.positionResidualM;
                smoke.leftWristQuaternionMapStatus = leftQuaternionMap.status;
                smoke.rightWristQuaternionMapStatus = rightQuaternionMap.status;
                smoke.leftWristQuaternionMapResidualDeg = leftQuaternionMap.orientationResidualDeg;
                smoke.rightWristQuaternionMapResidualDeg = rightQuaternionMap.orientationResidualDeg;
                smoke.leftWristQuaternionMappedAngles = leftQuaternionMap.jointAngles;
                smoke.rightWristQuaternionMappedAngles = rightQuaternionMap.jointAngles;
                smoke.leftWristQuaternionInputDeltaDeg = Quaternion.Angle(
                    leftQuaternionStartRotation, leftQuaternionRequestedRotation);
                smoke.rightWristQuaternionInputDeltaDeg = Quaternion.Angle(
                    rightQuaternionStartRotation, rightQuaternionRequestedRotation);

                float quaternionTargetDeadline = Time.realtimeSinceStartup + 4f;
                bool leftQuaternionSettled = false;
                bool rightQuaternionSettled = false;
                while (smoke.wristQuaternionTargetsAccepted &&
                       Time.realtimeSinceStartup < quaternionTargetDeadline)
                {
                    leftHasFrame = controller.TryGetMotionFrame(SeatedHandSide.Left, out leftFrame);
                    rightHasFrame = controller.TryGetMotionFrame(SeatedHandSide.Right, out rightFrame);
                    leftQuaternionSettled = leftHasFrame &&
                        IsMotionSettled(leftFrame, leftQuaternionResult.jointAngles);
                    rightQuaternionSettled = rightHasFrame &&
                        IsMotionSettled(rightFrame, rightQuaternionResult.jointAngles);
                    if (leftQuaternionSettled && rightQuaternionSettled)
                        break;
                    yield return null;
                }
                leftQuaternionSettled = leftQuaternionSettled ||
                    leftHasFrame && IsMotionSettled(leftFrame, leftQuaternionResult.jointAngles);
                rightQuaternionSettled = rightQuaternionSettled ||
                    rightHasFrame && IsMotionSettled(rightFrame, rightQuaternionResult.jointAngles);
                smoke.leftWristQuaternionFinalAngles = leftHasFrame
                    ? leftFrame.jointAngles : default;
                smoke.rightWristQuaternionFinalAngles = rightHasFrame
                    ? rightFrame.jointAngles : default;
                smoke.leftWristQuaternionExecutionResidualDeg = leftHasFrame && leftFrame.hasPose
                    ? Quaternion.Angle(leftQuaternionRequestedRotation, leftFrame.wristRotationBody)
                    : -1f;
                smoke.rightWristQuaternionExecutionResidualDeg = rightHasFrame && rightFrame.hasPose
                    ? Quaternion.Angle(rightQuaternionRequestedRotation, rightFrame.wristRotationBody)
                    : -1f;
                smoke.leftWristQuaternionTargetReached = smoke.leftWristQuaternionTargetAccepted &&
                    leftQuaternionSettled;
                smoke.rightWristQuaternionTargetReached = smoke.rightWristQuaternionTargetAccepted &&
                    rightQuaternionSettled;
                smoke.wristQuaternionTargetsReached =
                    smoke.leftWristQuaternionTargetReached &&
                    smoke.rightWristQuaternionTargetReached;
                smoke.wristQuaternionResultsConverged = leftQuaternionMap.IsConverged &&
                    rightQuaternionMap.IsConverged && leftQuaternionResult.IsConverged &&
                    rightQuaternionResult.IsConverged &&
                    smoke.leftWristQuaternionInputDeltaDeg >= 10f &&
                    smoke.rightWristQuaternionInputDeltaDeg >= 10f &&
                    smoke.leftWristQuaternionIkResidualDeg <= 4f &&
                    smoke.rightWristQuaternionIkResidualDeg <= 4f;
                smoke.wristQuaternionOutputMatchesIkResult = smoke.wristQuaternionTargetsReached &&
                    smoke.leftWristQuaternionFinalAngles.ApproximatelyEquals(
                        leftQuaternionResult.jointAngles, 0.75f) &&
                    smoke.rightWristQuaternionFinalAngles.ApproximatelyEquals(
                        rightQuaternionResult.jointAngles, 0.75f) &&
                    smoke.leftWristQuaternionExecutionResidualDeg >= 0f &&
                    smoke.rightWristQuaternionExecutionResidualDeg >= 0f &&
                    smoke.leftWristQuaternionExecutionResidualDeg <= 4.5f &&
                    smoke.rightWristQuaternionExecutionResidualDeg <= 4.5f;

                smoke.motionFramesAreV2 = leftHasFrame && rightHasFrame &&
                    leftFrame.schemaVersion >= 3 && rightFrame.schemaVersion >= 3 &&
                    leftFrame.recordType == "upper_limb_motion_frame" &&
                    rightFrame.recordType == "upper_limb_motion_frame";
                smoke.motionFramesAreV4 = leftHasFrame && rightHasFrame &&
                    leftFrame.schemaVersion == 4 && rightFrame.schemaVersion == 4;
                smoke.kinematicReferencePoseRecorded = smoke.motionFramesAreV4 &&
                    leftFrame.hasKinematicReferencePose && rightFrame.hasKinematicReferencePose;
                if (smoke.kinematicReferencePoseRecorded)
                {
                    smoke.leftShoulderFkPositionResidualM = Vector3.Distance(
                        leftFrame.shoulderPositionBodyM, leftFrame.kinematicShoulderPositionBodyM);
                    smoke.leftElbowFkPositionResidualM = Vector3.Distance(
                        leftFrame.elbowPositionBodyM, leftFrame.kinematicElbowPositionBodyM);
                    smoke.leftWristFkPositionResidualM = Vector3.Distance(
                        leftFrame.wristPositionBodyM, leftFrame.kinematicWristPositionBodyM);
                    smoke.leftShoulderFkRotationResidualDeg = Quaternion.Angle(
                        leftFrame.shoulderRotationBody, leftFrame.kinematicUpperArmRotationBody);
                    smoke.leftElbowFkRotationResidualDeg = Quaternion.Angle(
                        leftFrame.elbowRotationBody, leftFrame.kinematicForearmRotationBody);
                    smoke.leftWristFkRotationResidualDeg = Quaternion.Angle(
                        leftFrame.wristRotationBody, leftFrame.kinematicWristRotationBody);
                    smoke.rightShoulderFkPositionResidualM = Vector3.Distance(
                        rightFrame.shoulderPositionBodyM, rightFrame.kinematicShoulderPositionBodyM);
                    smoke.rightElbowFkPositionResidualM = Vector3.Distance(
                        rightFrame.elbowPositionBodyM, rightFrame.kinematicElbowPositionBodyM);
                    smoke.rightWristFkPositionResidualM = Vector3.Distance(
                        rightFrame.wristPositionBodyM, rightFrame.kinematicWristPositionBodyM);
                    smoke.rightShoulderFkRotationResidualDeg = Quaternion.Angle(
                        rightFrame.shoulderRotationBody, rightFrame.kinematicUpperArmRotationBody);
                    smoke.rightElbowFkRotationResidualDeg = Quaternion.Angle(
                        rightFrame.elbowRotationBody, rightFrame.kinematicForearmRotationBody);
                    smoke.rightWristFkRotationResidualDeg = Quaternion.Angle(
                        rightFrame.wristRotationBody, rightFrame.kinematicWristRotationBody);
                    smoke.leftUpperArmLengthDriftM = Vector3.Distance(
                        leftFrame.shoulderPositionBodyM, leftFrame.elbowPositionBodyM) -
                        leftFrame.calibratedUpperArmLengthM;
                    smoke.leftForearmLengthDriftM = Vector3.Distance(
                        leftFrame.elbowPositionBodyM, leftFrame.wristPositionBodyM) -
                        leftFrame.calibratedForearmLengthM;
                    smoke.rightUpperArmLengthDriftM = Vector3.Distance(
                        rightFrame.shoulderPositionBodyM, rightFrame.elbowPositionBodyM) -
                        rightFrame.calibratedUpperArmLengthM;
                    smoke.rightForearmLengthDriftM = Vector3.Distance(
                        rightFrame.elbowPositionBodyM, rightFrame.wristPositionBodyM) -
                        rightFrame.calibratedForearmLengthM;
                    smoke.leftWristHandOffsetM = Vector3.Distance(
                        leftFrame.wristPositionWorldM, leftFrame.handPositionWorldM);
                    smoke.rightWristHandOffsetM = Vector3.Distance(
                        rightFrame.wristPositionWorldM, rightFrame.handPositionWorldM);
                    smoke.leftWristHandRelativeRotationDeg = Quaternion.Angle(
                        leftFrame.wristRotationWorld, leftFrame.handRotationWorld);
                    smoke.rightWristHandRelativeRotationDeg = Quaternion.Angle(
                        rightFrame.wristRotationWorld, rightFrame.handRotationWorld);
                }
                smoke.bodyWorldGeometryRecorded = smoke.motionFramesAreV2 &&
                    leftFrame.hasPose && rightFrame.hasPose &&
                    IsFinite(leftFrame.shoulderPositionWorldM) && IsFinite(leftFrame.elbowPositionWorldM) &&
                    IsFinite(leftFrame.wristPositionWorldM) && IsFinite(rightFrame.shoulderPositionBodyM) &&
                    IsFinite(rightFrame.elbowPositionBodyM) && IsFinite(rightFrame.handPositionBodyM);
                smoke.handChannelsRecorded = smoke.motionFramesAreV2 &&
                    leftFrame.finalHandControls20 != null && leftFrame.finalHandControls20.Length == 20 &&
                    rightFrame.finalHandControls20 != null && rightFrame.finalHandControls20.Length == 20;

                bool leftGoalCommand = controller.TryReachSpatialTarget(
                    SeatedHandSide.Left, out UpperLimbIkResult leftGoalResult);
                bool rightGoalCommand = controller.TryReachSpatialTarget(
                    SeatedHandSide.Right, out UpperLimbIkResult rightGoalResult);
                float goalDeadline = Time.realtimeSinceStartup + 4f;
                bool leftGoalSettled = false;
                bool rightGoalSettled = false;
                while (leftGoalCommand && rightGoalCommand && Time.realtimeSinceStartup < goalDeadline)
                {
                    leftHasFrame = controller.TryGetMotionFrame(SeatedHandSide.Left, out leftFrame);
                    rightHasFrame = controller.TryGetMotionFrame(SeatedHandSide.Right, out rightFrame);
                    leftGoalSettled = leftHasFrame && IsMotionSettled(leftFrame, leftGoalResult.jointAngles);
                    rightGoalSettled = rightHasFrame && IsMotionSettled(rightFrame, rightGoalResult.jointAngles);
                    if (leftHasFrame && rightHasFrame && leftFrame.spatialTargetReached &&
                        rightFrame.spatialTargetReached && leftGoalSettled && rightGoalSettled)
                        break;
                    yield return null;
                }
                leftGoalSettled = leftGoalSettled ||
                    leftHasFrame && IsMotionSettled(leftFrame, leftGoalResult.jointAngles);
                rightGoalSettled = rightGoalSettled ||
                    rightHasFrame && IsMotionSettled(rightFrame, rightGoalResult.jointAngles);
                smoke.spatialTargetsConfigured = leftHasFrame && rightHasFrame &&
                    leftFrame.hasSpatialTarget && rightFrame.hasSpatialTarget;
                smoke.spatialGoalsReached = leftGoalCommand && rightGoalCommand &&
                    leftHasFrame && rightHasFrame && leftFrame.spatialTargetReached &&
                    rightFrame.spatialTargetReached;
                smoke.leftSpatialGoalSettled = leftGoalSettled;
                smoke.rightSpatialGoalSettled = rightGoalSettled;
                smoke.spatialGoalsSettled = leftGoalSettled && rightGoalSettled;
                smoke.ikResidualsRecorded = leftHasFrame && rightHasFrame &&
                    leftFrame.hasIkSolverMetrics && rightFrame.hasIkSolverMetrics &&
                    leftFrame.hasElbowPoleResidual && rightFrame.hasElbowPoleResidual &&
                    IsFinite(leftFrame.ikSolverPositionResidualM) &&
                    IsFinite(rightFrame.ikSolverPositionResidualM) &&
                    IsFinite(leftFrame.ikSolverOrientationResidualDeg) &&
                    IsFinite(rightFrame.ikSolverOrientationResidualDeg) &&
                    IsFinite(leftFrame.ikSolverElbowPoleResidualM) &&
                    IsFinite(rightFrame.ikSolverElbowPoleResidualM) &&
                    IsFinite(leftFrame.elbowPoleResidualM) &&
                    IsFinite(rightFrame.elbowPoleResidualM);
                smoke.leftIkSolverElbowPoleResidualM = leftHasFrame
                    ? leftFrame.ikSolverElbowPoleResidualM : -1f;
                smoke.rightIkSolverElbowPoleResidualM = rightHasFrame
                    ? rightFrame.ikSolverElbowPoleResidualM : -1f;
                smoke.leftExecutedElbowPoleResidualM = leftHasFrame
                    ? leftFrame.elbowPoleResidualM : -1f;
                smoke.rightExecutedElbowPoleResidualM = rightHasFrame
                    ? rightFrame.elbowPoleResidualM : -1f;
                smoke.leftCollisionStatus = leftHasFrame
                    ? leftFrame.collisionStatus : UpperLimbCollisionStatus.NotEvaluated;
                smoke.rightCollisionStatus = rightHasFrame
                    ? rightFrame.collisionStatus : UpperLimbCollisionStatus.NotEvaluated;
                smoke.leftCollisionMinimumClearanceM = leftHasFrame
                    ? leftFrame.collisionMinimumClearanceM : -1f;
                smoke.rightCollisionMinimumClearanceM = rightHasFrame
                    ? rightFrame.collisionMinimumClearanceM : -1f;
                smoke.collisionProxyEvaluated = leftHasFrame && rightHasFrame &&
                    leftFrame.hasCollisionEvaluation && rightFrame.hasCollisionEvaluation &&
                    leftFrame.collisionEvaluationModel == UpperLimbCollisionEvaluator.ModelId &&
                    rightFrame.collisionEvaluationModel == UpperLimbCollisionEvaluator.ModelId;
                smoke.collisionProxyNonPenetrating = smoke.collisionProxyEvaluated &&
                    leftFrame.collisionStatus != UpperLimbCollisionStatus.Penetration &&
                    rightFrame.collisionStatus != UpperLimbCollisionStatus.Penetration &&
                    leftFrame.collisionStatus != UpperLimbCollisionStatus.InvalidSample &&
                    rightFrame.collisionStatus != UpperLimbCollisionStatus.InvalidSample;

                bool wasPausedBeforeHandCheck = controller.MotionPaused;
                controller.PauseMotion();
                yield return null;

                leftHasFrame = controller.TryGetMotionFrame(SeatedHandSide.Left, out leftFrame);
                rightHasFrame = controller.TryGetMotionFrame(SeatedHandSide.Right, out rightFrame);
                UpperLimbJointAngles leftPoseBeforeFingerInput = controller.LeftCurrent;
                UpperLimbJointAngles rightPoseBeforeFingerInput = controller.RightCurrent;
                float[] leftHandBefore = leftHasFrame && leftFrame.finalHandControls20 != null
                    ? (float[])leftFrame.finalHandControls20.Clone() : null;
                float[] rightHandBefore = rightHasFrame && rightFrame.finalHandControls20 != null
                    ? (float[])rightFrame.finalHandControls20.Clone() : null;
                smoke.handOnlyInputAccepted = leftHandBefore != null && rightHandBefore != null;
                if (smoke.handOnlyInputAccepted)
                {
                    float changedValue = leftHandBefore[4] < 0.6f ? 0.8f : 0.2f;
                    float[] changedLeftHand = (float[])leftHandBefore.Clone();
                    changedLeftHand[4] = changedValue;
                    smoke.handOnlyInputAccepted = controller.TrySetHandControls(
                        SeatedHandSide.Left, changedLeftHand);
                    float handDeadline = Time.realtimeSinceStartup + 1f;
                    while (smoke.handOnlyInputAccepted && Time.realtimeSinceStartup < handDeadline)
                    {
                        controller.TryGetMotionFrame(SeatedHandSide.Left, out leftFrame);
                        controller.TryGetMotionFrame(SeatedHandSide.Right, out rightFrame);
                        if (leftFrame.finalHandControls20 != null &&
                            Mathf.Abs(leftFrame.finalHandControls20[4] - changedValue) < 0.001f)
                            break;
                        yield return null;
                    }
                    smoke.handOnlyInputIndependent = smoke.handOnlyInputAccepted &&
                        leftFrame.finalHandControls20 != null && rightFrame.finalHandControls20 != null &&
                        Mathf.Abs(leftFrame.finalHandControls20[4] - changedValue) < 0.001f &&
                        Mathf.Abs(rightFrame.finalHandControls20[4] - rightHandBefore[4]) < 0.001f &&
                        controller.LeftCurrent.ApproximatelyEquals(leftPoseBeforeFingerInput, 0.01f) &&
                        controller.RightCurrent.ApproximatelyEquals(rightPoseBeforeFingerInput, 0.01f);
                    controller.TrySetHandControls(SeatedHandSide.Left, leftHandBefore);
                }
                if (!wasPausedBeforeHandCheck)
                    controller.ResumeMotion();

                smoke.passed = smoke.targetsAccepted && smoke.leftHandInputAccepted &&
                    smoke.rightHandInputAccepted && smoke.leftReachedTarget && smoke.rightReachedTarget &&
                    smoke.wristQuaternionTargetsAccepted && smoke.wristQuaternionTargetsReached &&
                    smoke.wristQuaternionResultsConverged && smoke.wristQuaternionOutputMatchesIkResult &&
                    smoke.leftProvenance == UpperLimbInputProvenance.Simulated &&
                    smoke.rightProvenance == UpperLimbInputProvenance.Simulated &&
                    !smoke.leftHasMeasuredInput && !smoke.rightHasMeasuredInput &&
                    smoke.motionFramesAreV4 && smoke.kinematicReferencePoseRecorded &&
                    smoke.bodyWorldGeometryRecorded &&
                    smoke.handChannelsRecorded && smoke.spatialTargetsConfigured &&
                    smoke.spatialGoalsReached && smoke.spatialGoalsSettled &&
                    smoke.ikResidualsRecorded &&
                    smoke.collisionProxyEvaluated &&
                    smoke.collisionProxyNonPenetrating && smoke.handOnlyInputIndependent;
                WriteSmokeResult(smoke);
                UpperLimbTraceRecorder recorder = FindObjectOfType<UpperLimbTraceRecorder>();
                if (recorder)
                    recorder.StopRecording();
            }

            if (capture)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                yield return new WaitForEndOfFrame();

                string folder = ResolveEvidenceDirectory("NeuralifeUpperLimb");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, "upper-limb-lab-runtime.png");
                ScreenCapture.CaptureScreenshot(path);
                Debug.Log("[UpperLimbLabEvidenceCapture] Screenshot requested: " + path);
            }
        }

        IEnumerator RunCollisionGuardSmoke(BilateralUpperLimbController controller)
        {
            LabCollisionGuardSmokeResult result = new LabCollisionGuardSmokeResult
            {
                schemaVersion = 2,
                leftFramesNonPenetrating = true,
                rightFramesNonPenetrating = true,
                proxyFramesEvaluated = true
            };

            if (!TryFindPenetratingTarget(controller, out result.side,
                    out result.requestedTarget, out result.requestedMinimumClearanceM))
            {
                result.guardUnavailable = controller.CollisionGuardUnavailable;
                WriteCollisionGuardSmoke(result);
                yield break;
            }
            result.requestedPoseIsPenetrating = true;

            UpperLimbJointAngles initialLeft = controller.LeftCurrent;
            UpperLimbJointAngles initialRight = controller.RightCurrent;
            bool hasInitialLeft = controller.TryGetMotionFrame(
                SeatedHandSide.Left, out UpperLimbMotionFrame initialLeftFrame);
            bool hasInitialRight = controller.TryGetMotionFrame(
                SeatedHandSide.Right, out UpperLimbMotionFrame initialRightFrame);
            long lastLeftRevision = hasInitialLeft ? initialLeftFrame.revision : -1;
            long lastRightRevision = hasInitialRight ? initialRightFrame.revision : -1;

            result.targetAccepted = controller.TrySetJointAngles(result.side,
                result.requestedTarget, out _, out _);
            if (!result.targetAccepted)
            {
                result.guardUnavailable = controller.CollisionGuardUnavailable;
                WriteCollisionGuardSmoke(result);
                yield break;
            }

            bool leftLimitEvent = false;
            bool rightLimitEvent = false;
            Action<UpperLimbControlEvent> onControlEvent = controlEvent =>
            {
                if (controlEvent.eventKind != UpperLimbControlEventKind.CollisionMotionLimited)
                    return;
                if (controlEvent.side == SeatedHandSide.Left) leftLimitEvent = true;
                if (controlEvent.side == SeatedHandSide.Right) rightLimitEvent = true;
            };
            controller.ControlEventProduced += onControlEvent;

            float deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline)
            {
                bool hasLeft = controller.TryGetMotionFrame(
                    SeatedHandSide.Left, out UpperLimbMotionFrame leftFrame);
                bool hasRight = controller.TryGetMotionFrame(
                    SeatedHandSide.Right, out UpperLimbMotionFrame rightFrame);
                bool newLeftFrame = hasLeft && leftFrame.revision != lastLeftRevision;
                bool newRightFrame = hasRight && rightFrame.revision != lastRightRevision;
                if (newLeftFrame || newRightFrame)
                {
                    if (newLeftFrame) lastLeftRevision = leftFrame.revision;
                    if (newRightFrame) lastRightRevision = rightFrame.revision;
                    result.motionFramesChecked++;
                    result.proxyFramesEvaluated &= hasLeft && hasRight &&
                        leftFrame.hasCollisionEvaluation && rightFrame.hasCollisionEvaluation &&
                        leftFrame.collisionEvaluationModel == UpperLimbCollisionEvaluator.ModelId &&
                        rightFrame.collisionEvaluationModel == UpperLimbCollisionEvaluator.ModelId;
                    result.leftFramesNonPenetrating &= hasLeft &&
                        IsNonPenetratingCollision(leftFrame.collisionStatus);
                    result.rightFramesNonPenetrating &= hasRight &&
                        IsNonPenetratingCollision(rightFrame.collisionStatus);
                    result.leftFinalStatus = hasLeft ? leftFrame.collisionStatus :
                        UpperLimbCollisionStatus.NotEvaluated;
                    result.rightFinalStatus = hasRight ? rightFrame.collisionStatus :
                        UpperLimbCollisionStatus.NotEvaluated;
                    result.leftFinalClearanceM = hasLeft ? leftFrame.collisionMinimumClearanceM : -1f;
                    result.rightFinalClearanceM = hasRight ? rightFrame.collisionMinimumClearanceM : -1f;
                    result.leftFinalAngles = controller.LeftCurrent;
                    result.rightFinalAngles = controller.RightCurrent;

                    bool limitingEvent = result.side == SeatedHandSide.Left
                        ? leftLimitEvent : rightLimitEvent;
                    bool noPenetration = result.leftFramesNonPenetrating &&
                        result.rightFramesNonPenetrating;
                    if (limitingEvent && controller.CollisionMotionLimited &&
                        !controller.CollisionGuardUnavailable && noPenetration)
                    {
                        result.motionLimitedBeforePenetration = true;

                        // Allow the trace recorder to pass its configured sample interval and
                        // persist a bilateral frame pair after the limiting event.
                        yield return new WaitForSecondsRealtime(0.1f);
                        bool hasPostLimitLeft = controller.TryGetMotionFrame(
                            SeatedHandSide.Left, out UpperLimbMotionFrame postLimitLeft);
                        bool hasPostLimitRight = controller.TryGetMotionFrame(
                            SeatedHandSide.Right, out UpperLimbMotionFrame postLimitRight);
                        result.postLimitFramePairCaptured = hasPostLimitLeft && hasPostLimitRight &&
                            postLimitLeft.revision > lastLeftRevision &&
                            postLimitRight.revision > lastRightRevision &&
                            postLimitLeft.hasCollisionEvaluation && postLimitRight.hasCollisionEvaluation &&
                            postLimitLeft.collisionEvaluationModel == UpperLimbCollisionEvaluator.ModelId &&
                            postLimitRight.collisionEvaluationModel == UpperLimbCollisionEvaluator.ModelId;
                        result.proxyFramesEvaluated &= result.postLimitFramePairCaptured;
                        result.leftFramesNonPenetrating &= hasPostLimitLeft &&
                            IsNonPenetratingCollision(postLimitLeft.collisionStatus);
                        result.rightFramesNonPenetrating &= hasPostLimitRight &&
                            IsNonPenetratingCollision(postLimitRight.collisionStatus);
                        if (result.postLimitFramePairCaptured)
                            result.motionFramesChecked++;
                        result.leftFinalFrameRevision = hasPostLimitLeft ? postLimitLeft.revision : -1L;
                        result.rightFinalFrameRevision = hasPostLimitRight ? postLimitRight.revision : -1L;
                        result.leftFinalStatus = hasPostLimitLeft ? postLimitLeft.collisionStatus :
                            UpperLimbCollisionStatus.NotEvaluated;
                        result.rightFinalStatus = hasPostLimitRight ? postLimitRight.collisionStatus :
                            UpperLimbCollisionStatus.NotEvaluated;
                        result.leftFinalClearanceM = hasPostLimitLeft
                            ? postLimitLeft.collisionMinimumClearanceM : -1f;
                        result.rightFinalClearanceM = hasPostLimitRight
                            ? postLimitRight.collisionMinimumClearanceM : -1f;
                        break;
                    }
                }
                yield return null;
            }

            controller.ControlEventProduced -= onControlEvent;
            result.limitingEventObserved = result.side == SeatedHandSide.Left
                ? leftLimitEvent : rightLimitEvent;
            result.motionLimited = controller.CollisionMotionLimited;
            result.guardUnavailable |= controller.CollisionGuardUnavailable;
            result.leftFinalAngles = controller.LeftCurrent;
            result.rightFinalAngles = controller.RightCurrent;
            result.outputChanged = !initialLeft.ApproximatelyEquals(result.leftFinalAngles, 0.001f) ||
                !initialRight.ApproximatelyEquals(result.rightFinalAngles, 0.001f);
            result.passed = result.requestedPoseIsPenetrating && result.targetAccepted &&
                result.limitingEventObserved && result.motionLimitedBeforePenetration &&
                result.motionLimited && !result.guardUnavailable && result.proxyFramesEvaluated &&
                result.motionFramesChecked > 0 && result.postLimitFramePairCaptured &&
                result.leftFramesNonPenetrating &&
                result.rightFramesNonPenetrating && result.outputChanged;
            WriteCollisionGuardSmoke(result);

            UpperLimbTraceRecorder recorder = FindObjectOfType<UpperLimbTraceRecorder>();
            if (recorder) recorder.StopRecording();
        }

        static bool TryFindPenetratingTarget(
            BilateralUpperLimbController controller, out SeatedHandSide side,
            out UpperLimbJointAngles target, out float minimumClearanceM)
        {
            side = SeatedHandSide.Left;
            target = default;
            minimumClearanceM = -1f;
            if (!controller.bodyController || !controller.bodySpace ||
                !controller.trunkCollisionLower || !controller.trunkCollisionUpper ||
                !controller.bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry) ||
                !controller.bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry))
                return false;

            UpperLimbJointAngles leftStart = controller.LeftCurrent;
            UpperLimbJointAngles rightStart = controller.RightCurrent;
            if (!UpperLimbKinematics.TryForward(leftGeometry, leftStart, controller.romProfile,
                    out UpperLimbKinematicPose leftStartPose, out _) ||
                !UpperLimbKinematics.TryForward(rightGeometry, rightStart, controller.romProfile,
                    out UpperLimbKinematicPose rightStartPose, out _))
                return false;

            Vector3 trunkStartBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                controller.bodySpace, controller.trunkCollisionLower.position);
            Vector3 trunkEndBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                controller.bodySpace, controller.trunkCollisionUpper.position);
            float[] flexion = CollisionCandidateSamples(controller.romProfile.shoulderFlexion);
            float[] abduction = CollisionCandidateSamples(controller.romProfile.shoulderAbduction);
            float[] rotation = CollisionCandidateSamples(controller.romProfile.shoulderRotation);
            float[] elbow = CollisionCandidateSamples(controller.romProfile.elbowFlexion);

            for (int sideIndex = 0; sideIndex < 2; sideIndex++)
            {
                SeatedHandSide candidateSide = sideIndex == 0
                    ? SeatedHandSide.Left : SeatedHandSide.Right;
                UpperLimbArmGeometry candidateGeometry = candidateSide == SeatedHandSide.Left
                    ? leftGeometry : rightGeometry;
                UpperLimbJointAngles start = candidateSide == SeatedHandSide.Left
                    ? leftStart : rightStart;
                UpperLimbKinematicPose oppositePose = candidateSide == SeatedHandSide.Left
                    ? rightStartPose : leftStartPose;
                for (int f = 0; f < flexion.Length; f++)
                for (int a = 0; a < abduction.Length; a++)
                for (int r = 0; r < rotation.Length; r++)
                for (int e = 0; e < elbow.Length; e++)
                {
                    UpperLimbJointAngles candidate = start;
                    candidate.shoulderFlexionDeg = flexion[f];
                    candidate.shoulderAbductionDeg = abduction[a];
                    candidate.shoulderRotationDeg = rotation[r];
                    candidate.elbowFlexionDeg = elbow[e];
                    if (candidate.ApproximatelyEquals(start, 0.01f) ||
                        !UpperLimbKinematics.TryForward(candidateGeometry, candidate,
                            controller.romProfile, out UpperLimbKinematicPose candidatePose, out _))
                        continue;

                    UpperLimbCollisionEvaluation evaluation = UpperLimbCollisionEvaluator.Evaluate(
                        candidatePose, controller.upperArmCollisionRadiusM,
                        controller.forearmCollisionRadiusM, trunkStartBodyM, trunkEndBodyM,
                        controller.trunkCollisionRadiusM, oppositePose, true,
                        controller.collisionContactMarginM,
                        controller.collisionPenetrationToleranceM);
                    if (evaluation.status != UpperLimbCollisionStatus.Penetration)
                        continue;

                    side = candidateSide;
                    target = candidate;
                    minimumClearanceM = evaluation.minimumClearanceM;
                    return true;
                }
            }
            return false;
        }

        static float[] CollisionCandidateSamples(UpperLimbAngleRange range) => new[]
        {
            range.minDeg,
            Mathf.Lerp(range.minDeg, range.maxDeg, 0.25f),
            Mathf.Lerp(range.minDeg, range.maxDeg, 0.5f),
            Mathf.Lerp(range.minDeg, range.maxDeg, 0.75f),
            range.maxDeg
        };

        static bool TryIssueWristQuaternionTarget(
            BilateralUpperLimbController controller, SeatedHandSide side,
            float pronationDeltaDeg, float flexionDeltaDeg, float deviationDeltaDeg,
            out UpperLimbJointAngles requestedAngles,
            out Quaternion startingRotationBody,
            out Quaternion requestedRotationBody,
            out UpperLimbWristOrientationMapResult orientationMap,
            out UpperLimbIkResult result)
        {
            requestedAngles = default;
            startingRotationBody = Quaternion.identity;
            requestedRotationBody = Quaternion.identity;
            orientationMap = default;
            result = default;
            if (!controller || !controller.bodyController || !controller.bodySpace ||
                !controller.bodyController.TryGetUpperLimbGeometry(side,
                    out UpperLimbArmGeometry geometry))
                return false;

            UpperLimbJointAngles current = side == SeatedHandSide.Left
                ? controller.LeftCurrent : controller.RightCurrent;
            if (!UpperLimbKinematics.TryForward(geometry, current, controller.romProfile,
                    out UpperLimbKinematicPose currentPose, out bool currentWasClamped) ||
                currentWasClamped)
                return false;

            requestedAngles = current;
            requestedAngles.forearmPronationDeg += pronationDeltaDeg;
            requestedAngles.wristFlexionDeg += flexionDeltaDeg;
            requestedAngles.wristDeviationDeg += deviationDeltaDeg;
            if (!UpperLimbKinematics.TryForward(geometry, requestedAngles, controller.romProfile,
                    out UpperLimbKinematicPose requestedPose, out bool requestedWasClamped) ||
                requestedWasClamped)
                return false;

            startingRotationBody = currentPose.wristRotationBody;
            requestedRotationBody = requestedPose.wristRotationBody;
            orientationMap = UpperLimbKinematics.DecomposeWristOrientation(
                geometry, controller.romProfile, current, requestedRotationBody);
            UpperLimbTargetReferenceFrame referenceFrame = controller.GetTargetReferenceFrame();
            if (!referenceFrame.IsFinite)
                return false;

            Vector3 targetWorldM = UpperLimbCoordinateFrames.BodyToWorldPosition(
                controller.bodySpace, requestedPose.wristPositionBodyM);
            Quaternion targetWorldRotation = UpperLimbCoordinateFrames.BodyToWorldRotation(
                controller.bodySpace, requestedRotationBody);
            Vector3 targetReferenceM = referenceFrame.ToReferencePosition(targetWorldM);
            Quaternion targetReferenceRotation = referenceFrame.ToReferenceRotation(targetWorldRotation);
            return controller.TrySetWristTarget(side, targetReferenceM,
                targetReferenceRotation, out result);
        }

        static bool IsNonPenetratingCollision(UpperLimbCollisionStatus status) =>
            status == UpperLimbCollisionStatus.Clear || status == UpperLimbCollisionStatus.Contact;

        static void WriteCollisionGuardSmoke(LabCollisionGuardSmokeResult result)
        {
            string folder = ResolveEvidenceDirectory("NeuralifeUpperLimb");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "upper-limb-collision-guard-smoke.json");
            File.WriteAllText(path, JsonUtility.ToJson(result, true));
            Debug.Log("[UpperLimbLabEvidenceCapture] Collision guard smoke " +
                      (result.passed ? "passed" : "failed") + ": " + path);
        }

        static bool HasFlag(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        static bool IsFinite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static bool IsMotionSettled(UpperLimbMotionFrame frame, UpperLimbJointAngles target)
        {
            if (!frame.hasPose || !frame.jointAngles.ApproximatelyEquals(target, 0.75f))
                return false;
            for (int dof = 0; dof < 10; dof++)
            {
                float speed = frame.jointVelocityDegS.Get(dof);
                if (!IsFinite(speed) || Mathf.Abs(speed) > 1f)
                    return false;
            }
            return true;
        }

        static void WriteSmokeResult(LabMotionSmokeResult result)
        {
            string folder = ResolveEvidenceDirectory("NeuralifeUpperLimb");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "upper-limb-motion-smoke.json");
            File.WriteAllText(path, JsonUtility.ToJson(result, true));
            Debug.Log("[UpperLimbLabEvidenceCapture] Motion smoke " +
                      (result.passed ? "passed" : "failed") + ": " + path);
        }

        internal static string ResolveEvidenceDirectory(string defaultSubdirectory)
        {
            string configured = Environment.GetEnvironmentVariable(EvidenceDirectoryVariable);
            return string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(Application.persistentDataPath, defaultSubdirectory)
                : Path.GetFullPath(configured);
        }

        [Serializable]
        struct LabMotionSmokeResult
        {
            public int schemaVersion;
            public bool passed;
            public bool targetsAccepted;
            public bool leftHandInputAccepted;
            public bool rightHandInputAccepted;
            public bool leftReachedTarget;
            public bool rightReachedTarget;
            public UpperLimbInputProvenance sourceProvenance;
            public UpperLimbInputProvenance leftProvenance;
            public UpperLimbInputProvenance rightProvenance;
            public bool leftHasMeasuredInput;
            public bool rightHasMeasuredInput;
            public bool leftWristQuaternionTargetAccepted;
            public bool rightWristQuaternionTargetAccepted;
            public bool wristQuaternionTargetsAccepted;
            public bool leftWristQuaternionTargetReached;
            public bool rightWristQuaternionTargetReached;
            public bool wristQuaternionTargetsReached;
            public bool wristQuaternionResultsConverged;
            public bool wristQuaternionOutputMatchesIkResult;
            public float leftWristQuaternionInputDeltaDeg;
            public float rightWristQuaternionInputDeltaDeg;
            public float leftWristQuaternionIkResidualDeg;
            public float rightWristQuaternionIkResidualDeg;
            public float leftWristQuaternionIkPositionResidualM;
            public float rightWristQuaternionIkPositionResidualM;
            public UpperLimbWristOrientationMapStatus leftWristQuaternionMapStatus;
            public UpperLimbWristOrientationMapStatus rightWristQuaternionMapStatus;
            public float leftWristQuaternionMapResidualDeg;
            public float rightWristQuaternionMapResidualDeg;
            public UpperLimbJointAngles leftWristQuaternionMappedAngles;
            public UpperLimbJointAngles rightWristQuaternionMappedAngles;
            public float leftWristQuaternionExecutionResidualDeg;
            public float rightWristQuaternionExecutionResidualDeg;
            public Quaternion leftWristQuaternionRequestedRotationBody;
            public Quaternion rightWristQuaternionRequestedRotationBody;
            public UpperLimbJointAngles leftWristQuaternionRequestedAngles;
            public UpperLimbJointAngles rightWristQuaternionRequestedAngles;
            public UpperLimbJointAngles leftWristQuaternionSolvedAngles;
            public UpperLimbJointAngles rightWristQuaternionSolvedAngles;
            public UpperLimbJointAngles leftWristQuaternionFinalAngles;
            public UpperLimbJointAngles rightWristQuaternionFinalAngles;
            public UpperLimbIkStatus leftWristQuaternionIkStatus;
            public UpperLimbIkStatus rightWristQuaternionIkStatus;
            public bool motionFramesAreV2;
            public bool motionFramesAreV4;
            public bool kinematicReferencePoseRecorded;
            public float leftShoulderFkPositionResidualM;
            public float leftElbowFkPositionResidualM;
            public float leftWristFkPositionResidualM;
            public float leftShoulderFkRotationResidualDeg;
            public float leftElbowFkRotationResidualDeg;
            public float leftWristFkRotationResidualDeg;
            public float rightShoulderFkPositionResidualM;
            public float rightElbowFkPositionResidualM;
            public float rightWristFkPositionResidualM;
            public float rightShoulderFkRotationResidualDeg;
            public float rightElbowFkRotationResidualDeg;
            public float rightWristFkRotationResidualDeg;
            public float leftUpperArmLengthDriftM;
            public float leftForearmLengthDriftM;
            public float rightUpperArmLengthDriftM;
            public float rightForearmLengthDriftM;
            // Observed wrist-to-hand transform separation; there is no calibrated
            // attachment residual in this smoke record.
            public float leftWristHandOffsetM;
            public float rightWristHandOffsetM;
            public float leftWristHandRelativeRotationDeg;
            public float rightWristHandRelativeRotationDeg;
            public bool bodyWorldGeometryRecorded;
            public bool handChannelsRecorded;
            public bool spatialTargetsConfigured;
            public bool spatialGoalsReached;
            public bool leftSpatialGoalSettled;
            public bool rightSpatialGoalSettled;
            public bool spatialGoalsSettled;
            public bool ikResidualsRecorded;
            public float leftIkSolverElbowPoleResidualM;
            public float rightIkSolverElbowPoleResidualM;
            public float leftExecutedElbowPoleResidualM;
            public float rightExecutedElbowPoleResidualM;
            public bool collisionProxyEvaluated;
            public bool collisionProxyNonPenetrating;
            public UpperLimbCollisionStatus leftCollisionStatus;
            public UpperLimbCollisionStatus rightCollisionStatus;
            public float leftCollisionMinimumClearanceM;
            public float rightCollisionMinimumClearanceM;
            public bool handOnlyInputAccepted;
            public bool handOnlyInputIndependent;
        }

        [Serializable]
        struct LabCollisionGuardSmokeResult
        {
            public int schemaVersion;
            public bool passed;
            public bool requestedPoseIsPenetrating;
            public float requestedMinimumClearanceM;
            public SeatedHandSide side;
            public UpperLimbJointAngles requestedTarget;
            public bool targetAccepted;
            public bool limitingEventObserved;
            public bool motionLimitedBeforePenetration;
            public bool motionLimited;
            public bool guardUnavailable;
            public bool proxyFramesEvaluated;
            public int motionFramesChecked;
            public bool postLimitFramePairCaptured;
            public long leftFinalFrameRevision;
            public long rightFinalFrameRevision;
            public bool leftFramesNonPenetrating;
            public bool rightFramesNonPenetrating;
            public bool outputChanged;
            public UpperLimbCollisionStatus leftFinalStatus;
            public UpperLimbCollisionStatus rightFinalStatus;
            public float leftFinalClearanceM;
            public float rightFinalClearanceM;
            public UpperLimbJointAngles leftFinalAngles;
            public UpperLimbJointAngles rightFinalAngles;
        }
    }
}
