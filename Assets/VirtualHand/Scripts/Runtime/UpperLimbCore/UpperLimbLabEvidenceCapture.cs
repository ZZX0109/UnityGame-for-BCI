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

        public bool captureOnCommandLine = true;

        IEnumerator Start()
        {
            bool capture = captureOnCommandLine && HasFlag(CaptureFlag);
            bool motionSmoke = captureOnCommandLine && HasFlag(MotionSmokeFlag);
            if (Application.isBatchMode || (!capture && !motionSmoke))
                yield break;

            BilateralUpperLimbController controller = FindObjectOfType<BilateralUpperLimbController>();
            float readyDeadline = Time.realtimeSinceStartup + 5f;
            while (controller &&
                   (!controller.IsReady || !controller.LeftHandInputAccepted || !controller.RightHandInputAccepted) &&
                   Time.realtimeSinceStartup < readyDeadline)
                yield return null;

            LabMotionSmokeResult smoke = new LabMotionSmokeResult
            {
                schemaVersion = 1,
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

                smoke.motionFramesAreV2 = leftHasFrame && rightHasFrame &&
                    leftFrame.schemaVersion == 2 && rightFrame.schemaVersion == 2 &&
                    leftFrame.recordType == "upper_limb_motion_frame" &&
                    rightFrame.recordType == "upper_limb_motion_frame";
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
                    smoke.leftProvenance == UpperLimbInputProvenance.Simulated &&
                    smoke.rightProvenance == UpperLimbInputProvenance.Simulated &&
                    !smoke.leftHasMeasuredInput && !smoke.rightHasMeasuredInput &&
                    smoke.motionFramesAreV2 && smoke.bodyWorldGeometryRecorded &&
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

                string folder = Path.Combine(Application.persistentDataPath, "NeuralifeUpperLimb");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, "upper-limb-lab-runtime.png");
                ScreenCapture.CaptureScreenshot(path);
                Debug.Log("[UpperLimbLabEvidenceCapture] Screenshot requested: " + path);
            }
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
            for (int dof = 0; dof < 7; dof++)
            {
                float speed = frame.jointVelocityDegS.Get(dof);
                if (!IsFinite(speed) || Mathf.Abs(speed) > 1f)
                    return false;
            }
            return true;
        }

        static void WriteSmokeResult(LabMotionSmokeResult result)
        {
            string folder = Path.Combine(Application.persistentDataPath, "NeuralifeUpperLimb");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "upper-limb-motion-smoke.json");
            File.WriteAllText(path, JsonUtility.ToJson(result, true));
            Debug.Log("[UpperLimbLabEvidenceCapture] Motion smoke " +
                      (result.passed ? "passed" : "failed") + ": " + path);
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
            public bool motionFramesAreV2;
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
    }
}
