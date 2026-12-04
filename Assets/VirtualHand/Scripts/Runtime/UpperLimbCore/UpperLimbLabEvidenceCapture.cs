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
                smoke.passed = smoke.targetsAccepted && smoke.leftHandInputAccepted &&
                    smoke.rightHandInputAccepted && smoke.leftReachedTarget && smoke.rightReachedTarget &&
                    smoke.leftProvenance == UpperLimbInputProvenance.Simulated &&
                    smoke.rightProvenance == UpperLimbInputProvenance.Simulated &&
                    !smoke.leftHasMeasuredInput && !smoke.rightHasMeasuredInput;
                WriteSmokeResult(smoke);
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
        }
    }
}
