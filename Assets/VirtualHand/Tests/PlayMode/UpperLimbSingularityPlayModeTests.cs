using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class UpperLimbSingularityPlayModeTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const string BaselineCommit = "b37e91da3302b8ab2c724442a2b3580a6c91436b";
        const string EvidenceDirectory = "evidence/R58";
        const float SingularBandM = 0.005f;

        [UnityTest]
        public IEnumerator ActualBoundElenaRigEntersAndRecoversFromNearExtensionWithoutBranchFlip()
        {
            yield return RunBoundSide(SeatedHandSide.Left, "left");
            yield return RunBoundSide(SeatedHandSide.Right, "right");
        }

        IEnumerator RunBoundSide(SeatedHandSide side, string sideName)
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && !controller; i++)
            {
                controller = UnityEngine.Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller) yield return null;
            }
            Assert.That(controller, Is.Not.Null, "The saved Elena lab scene did not load its controller.");
            for (int i = 0; i < 180 && !controller.IsReady; i++)
                yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);
            Assert.That(controller.SetTrunkMode(UpperLimbTrunkMode.FreeReference), Is.True);

            FullBodyPoseController body = controller.bodyController;
            Assert.That(body, Is.Not.Null);
            Assert.That(body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry), Is.True);
            Transform bodySpace = controller.bodySpace ? controller.bodySpace : body.transform;
            Transform upperArm = side == SeatedHandSide.Left ? body.leftUpperArm : body.rightUpperArm;
            Transform elbow = side == SeatedHandSide.Left ? body.leftElbow : body.rightElbow;
            Transform wrist = side == SeatedHandSide.Left ? body.leftWrist : body.rightWrist;
            Transform otherElbow = side == SeatedHandSide.Left ? body.rightElbow : body.leftElbow;
            Transform otherWrist = side == SeatedHandSide.Left ? body.rightWrist : body.leftWrist;
            Assert.That(upperArm && elbow && wrist && otherElbow && otherWrist, Is.True);
            yield return null;

            Vector3 otherElbowStartBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, otherElbow.position);
            Vector3 otherWristStartBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, otherWrist.position);
            UpperLimbJointAngles initial = side == SeatedHandSide.Left
                ? controller.LeftCurrent : controller.RightCurrent;

            float minReachRadialM = float.PositiveInfinity;
            float minReachElbowFlexionDeg = controller.romProfile.elbowFlexion.minDeg;
            float closestNonSingularAngleDeg = float.NaN;
            float closestNonSingularRadialM = float.PositiveInfinity;
            for (float angle = controller.romProfile.elbowFlexion.minDeg;
                 angle <= controller.romProfile.elbowFlexion.maxDeg + 0.0001f;
                 angle += 0.25f)
            {
                UpperLimbJointAngles candidate = initial.With(3, angle);
                if (!UpperLimbKinematics.TryForward(geometry, candidate, controller.romProfile,
                        out UpperLimbKinematicPose pose, out _))
                    continue;
                Vector3 axis = pose.wristPositionBodyM - pose.shoulderPositionBodyM;
                Vector3 radial = Vector3.ProjectOnPlane(
                    pose.elbowPositionBodyM - pose.shoulderPositionBodyM, axis);
                float radialM = radial.magnitude;
                if (radialM < minReachRadialM)
                {
                    minReachRadialM = radialM;
                    minReachElbowFlexionDeg = angle;
                }
                if (radialM >= SingularBandM && radialM < closestNonSingularRadialM)
                {
                    closestNonSingularRadialM = radialM;
                    closestNonSingularAngleDeg = angle;
                }
            }

            var evidence = new NearExtensionEvidence
            {
                schemaVersion = 1,
                sourceBaselineCommit = BaselineCommit,
                scene = ScenePath,
                side = sideName,
                provenance = "Targets generated from captured Elena arm geometry and submitted through the existing BilateralUpperLimbController; simulated software input only.",
                singularBandM = SingularBandM,
                fkMinimumElbowRadialM = minReachRadialM,
                fkMinimumElbowFlexionDeg = minReachElbowFlexionDeg,
                neighboringElbowFlexionDeg = closestNonSingularAngleDeg,
                neighboringFkElbowRadialM = closestNonSingularRadialM,
                measuredUpperArmLengthM = geometry.upperArmLengthM,
                measuredForearmLengthM = geometry.forearmLengthM,
                expectedOppositeSideDriftMaximumM = 0.0001f,
                expectedSegmentLengthDriftMaximumM = 0.001f,
                expectedActualToTargetMaximumM = 0.025f,
                expectedActualToFkMaximumM = 0.001f
            };
            if (!IsFinite(minReachRadialM) || minReachRadialM >= SingularBandM ||
                !IsFinite(closestNonSingularAngleDeg))
                evidence.failureReason = "FK ROM scan did not produce a near-extension sample and neighbor.";
            SaveEvidence(EvidenceDirectory + "/elena-near-extension-" + sideName + ".json", evidence);

            Assert.That(IsFinite(minReachRadialM), Is.True,
                sideName + " FK did not produce any finite ROM sample.");
            Assert.That(minReachRadialM, Is.LessThan(SingularBandM),
                sideName + " ROM did not contain an elbow-extension sample inside the inherited 5 mm engineering band; " +
                "minimum radial=" + minReachRadialM.ToString("F6") + " m at " +
                minReachElbowFlexionDeg.ToString("F2") + " degrees.");
            Assert.That(IsFinite(closestNonSingularAngleDeg), Is.True,
                sideName + " had no neighboring elbow configuration outside the singular band.");

            var traceLines = new List<string>();
            Action<UpperLimbMotionFrame> captureFrame = frame =>
            {
                if (frame.schemaVersion >= 4)
                    traceLines.Add(JsonUtility.ToJson(frame));
            };
            Action<UpperLimbControlEvent> captureEvent = controlEvent =>
                traceLines.Add(JsonUtility.ToJson(controlEvent));
            controller.MotionFrameProduced += captureFrame;
            controller.ControlEventProduced += captureEvent;

            double previousTimestampS = 0.0;
            Vector3 neighborApproachRadial = Vector3.zero;
            Vector3 neighborRecoveryRadial = Vector3.zero;
            float maximumSegmentLengthDriftM = 0f;
            float maximumActualToTargetM = 0f;
            float maximumActualToFkM = 0f;
            for (int step = 0; step < 3; step++)
            {
                float elbowAngle = step == 1 ? minReachElbowFlexionDeg : closestNonSingularAngleDeg;
                UpperLimbJointAngles requestedAngles = initial.With(3, elbowAngle);
                Assert.That(UpperLimbKinematics.TryForward(geometry, requestedAngles,
                    controller.romProfile, out UpperLimbKinematicPose targetPose, out _), Is.True);
                bool accepted = controller.TrySetWristTarget(
                    side, targetPose.wristPositionBodyM, targetPose.wristRotationBody,
                    out UpperLimbIkResult ikResult);
                var sample = new NearExtensionSample
                {
                    step = step,
                    stage = step == 0 ? "approach" : step == 1 ? "near_extension" : "recovery",
                    requestedElbowFlexionDeg = elbowAngle,
                    targetWristBodyM = targetPose.wristPositionBodyM,
                    commandAccepted = accepted,
                    ikStatus = ikResult.status.ToString(),
                    solvedElbowFlexionDeg = ikResult.jointAngles.elbowFlexionDeg,
                    ikIterations = ikResult.iterations,
                    ikPositionResidualM = ikResult.positionResidualM,
                    ikOrientationResidualDeg = ikResult.orientationResidualDeg,
                    ikElbowPoleResidualM = ikResult.elbowPoleResidualM
                };
                evidence.samples.Add(sample);
                evidence.commandCount++;
                if (accepted) evidence.acceptedCommandCount++;
                else
                {
                    evidence.failureReason = controller.LastAdmissionError;
                    break;
                }

                bool settled = false;
                UpperLimbMotionFrame frame = default;
                for (int frameIndex = 0; frameIndex < 1800; frameIndex++)
                {
                    yield return null;
                    settled = controller.TryGetMotionFrame(side, out frame) &&
                        frame.schemaVersion >= 4 && frame.hasKinematicReferencePose &&
                        IsSettled(frame, ikResult.jointAngles);
                    if (settled) break;
                }
                sample.settled = settled;
                if (!settled)
                {
                    evidence.failureReason = "The bound rig did not settle on the " + sample.stage +
                        " target; error='" + controller.LastAdmissionError + "'.";
                    break;
                }
                evidence.settledCommandCount++;
                sample.timestampS = frame.timestampS;
                sample.revision = frame.revision;
                if (sample.timestampS <= previousTimestampS)
                    evidence.nonMonotonicTimestampCount++;
                previousTimestampS = sample.timestampS;

                Vector3 shoulderBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, upperArm.position);
                Vector3 elbowBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, elbow.position);
                Vector3 actualWristBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, wrist.position);
                Vector3 reachAxis = actualWristBodyM - shoulderBodyM;
                Vector3 actualElbowRadial = reachAxis.sqrMagnitude > 0.000001f
                    ? Vector3.ProjectOnPlane(elbowBodyM - shoulderBodyM, reachAxis)
                    : Vector3.zero;
                sample.actualElbowRadialM = actualElbowRadial.magnitude;
                sample.actualWristBodyM = actualWristBodyM;
                sample.actualToRequestedWristM = Vector3.Distance(
                    actualWristBodyM, targetPose.wristPositionBodyM);
                sample.actualToFkWristM = Vector3.Distance(
                    actualWristBodyM, frame.kinematicWristPositionBodyM);
                sample.actualUpperArmLengthM = Vector3.Distance(shoulderBodyM, elbowBodyM);
                sample.actualForearmLengthM = Vector3.Distance(elbowBodyM, actualWristBodyM);
                sample.upperArmLengthDriftM = sample.actualUpperArmLengthM - geometry.upperArmLengthM;
                sample.forearmLengthDriftM = sample.actualForearmLengthM - geometry.forearmLengthM;
                sample.actualWristOrientationErrorDeg = Quaternion.Angle(
                    frame.wristRotationBody, targetPose.wristRotationBody);
                sample.oppositeElbowDriftM = Vector3.Distance(otherElbowStartBodyM,
                    UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, otherElbow.position));
                sample.oppositeWristDriftM = Vector3.Distance(otherWristStartBodyM,
                    UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, otherWrist.position));
                if (step == 0) neighborApproachRadial = actualElbowRadial;
                if (step == 2) neighborRecoveryRadial = actualElbowRadial;
                maximumSegmentLengthDriftM = Mathf.Max(maximumSegmentLengthDriftM,
                    Mathf.Abs(sample.upperArmLengthDriftM), Mathf.Abs(sample.forearmLengthDriftM));
                maximumActualToTargetM = Mathf.Max(maximumActualToTargetM,
                    sample.actualToRequestedWristM);
                maximumActualToFkM = Mathf.Max(maximumActualToFkM, sample.actualToFkWristM);
                evidence.maximumActualElbowRadialM = Mathf.Max(
                    evidence.maximumActualElbowRadialM, sample.actualElbowRadialM);
                evidence.maximumOppositeSideDriftM = Mathf.Max(evidence.maximumOppositeSideDriftM,
                    sample.oppositeElbowDriftM, sample.oppositeWristDriftM);

                // Editor batch mode has no end-of-frame screenshot callback.
                if (step == 1 && !Application.isBatchMode)
                {
                    string projectRoot = Directory.GetParent(Application.dataPath).FullName;
                    string screenshotPath = Path.Combine(projectRoot,
                        EvidenceDirectory.Replace('/', Path.DirectorySeparatorChar),
                        "elena-near-extension-" + sideName + ".png");
                    yield return new WaitForEndOfFrame();
                    ScreenCapture.CaptureScreenshot(screenshotPath);
                    yield return null;
                }
            }

            if (neighborApproachRadial.sqrMagnitude > 0.000001f &&
                neighborRecoveryRadial.sqrMagnitude > 0.000001f)
            {
                evidence.neighborRadialRecoveryDot = Vector3.Dot(
                    neighborApproachRadial.normalized, neighborRecoveryRadial.normalized);
                evidence.neighborRadialRecoveryAngleDeg = Vector3.Angle(
                    neighborApproachRadial, neighborRecoveryRadial);
            }
            evidence.maximumSegmentLengthDriftM = maximumSegmentLengthDriftM;
            evidence.maximumActualToRequestedWristM = maximumActualToTargetM;
            evidence.maximumActualToFkWristM = maximumActualToFkM;
            evidence.oppositeSideStayedFixed = evidence.maximumOppositeSideDriftM <
                evidence.expectedOppositeSideDriftMaximumM;
            evidence.passed = evidence.commandCount == 3 && evidence.acceptedCommandCount == 3 &&
                evidence.settledCommandCount == 3 && evidence.nonMonotonicTimestampCount == 0 &&
                evidence.samples.Count == 3 && evidence.samples[1].actualElbowRadialM < SingularBandM &&
                evidence.neighborRadialRecoveryDot > 0f && evidence.oppositeSideStayedFixed &&
                evidence.maximumSegmentLengthDriftM <= evidence.expectedSegmentLengthDriftMaximumM &&
                evidence.maximumActualToRequestedWristM <= evidence.expectedActualToTargetMaximumM &&
                evidence.maximumActualToFkWristM <= evidence.expectedActualToFkMaximumM;

            controller.MotionFrameProduced -= captureFrame;
            controller.ControlEventProduced -= captureEvent;
            SaveTrace(traceLines, EvidenceDirectory + "/elena-near-extension-" + sideName + ".ndjson");
            SaveEvidence(EvidenceDirectory + "/elena-near-extension-" + sideName + ".json", evidence);

            Assert.That(evidence.commandCount, Is.EqualTo(3), evidence.failureReason);
            Assert.That(evidence.acceptedCommandCount, Is.EqualTo(3), evidence.failureReason);
            Assert.That(evidence.settledCommandCount, Is.EqualTo(3), evidence.failureReason);
            Assert.That(evidence.samples[1].actualElbowRadialM, Is.LessThan(SingularBandM),
                sideName + " actual bound elbow did not enter the inherited 5 mm engineering band.");
            Assert.That(evidence.samples[1].solvedElbowFlexionDeg, Is.EqualTo(0f).Within(0.01f),
                sideName + " maximum-reach IK did not select the extension singularity branch.");
            Assert.That(evidence.nonMonotonicTimestampCount, Is.EqualTo(0));
            Assert.That(evidence.neighborRadialRecoveryDot, Is.GreaterThan(0f),
                sideName + " recovered on the opposite elbow branch after the near-extension target.");
            Assert.That(evidence.oppositeSideStayedFixed, Is.True,
                sideName + " near-extension targets moved the opposite arm.");
            Assert.That(evidence.maximumSegmentLengthDriftM,
                Is.LessThanOrEqualTo(evidence.expectedSegmentLengthDriftMaximumM));
            Assert.That(evidence.maximumActualToRequestedWristM,
                Is.LessThanOrEqualTo(evidence.expectedActualToTargetMaximumM));
            Assert.That(evidence.maximumActualToFkWristM,
                Is.LessThanOrEqualTo(evidence.expectedActualToFkMaximumM));
            Assert.That(evidence.passed, Is.True, evidence.failureReason);
            Assert.That(traceLines.Count, Is.GreaterThan(0),
                "The near-extension sequence emitted no motion-frame or control-event records.");
        }

        static bool IsSettled(UpperLimbMotionFrame frame, UpperLimbJointAngles target)
        {
            if (!frame.finalOutputAngles.ApproximatelyEquals(target, 1.5f))
                return false;
            for (int i = 0; i < 10; i++)
                if (Mathf.Abs(frame.jointVelocityDegS.Get(i)) > 0.5f)
                    return false;
            return true;
        }

        static void SaveTrace(List<string> traceLines, string relativePath)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string path = Path.Combine(projectRoot,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path, traceLines);
        }

        static void SaveEvidence(string relativePath, object value)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string path = Path.Combine(projectRoot,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(value, true));
        }

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        [Serializable]
        sealed class NearExtensionEvidence
        {
            public int schemaVersion;
            public string sourceBaselineCommit;
            public string scene;
            public string side;
            public string provenance;
            public float singularBandM;
            public float fkMinimumElbowRadialM;
            public float fkMinimumElbowFlexionDeg;
            public float neighboringElbowFlexionDeg;
            public float neighboringFkElbowRadialM;
            public float measuredUpperArmLengthM;
            public float measuredForearmLengthM;
            public float expectedOppositeSideDriftMaximumM;
            public float expectedSegmentLengthDriftMaximumM;
            public float expectedActualToTargetMaximumM;
            public float expectedActualToFkMaximumM;
            public int commandCount;
            public int acceptedCommandCount;
            public int settledCommandCount;
            public int nonMonotonicTimestampCount;
            public float maximumActualElbowRadialM;
            public float neighborRadialRecoveryDot;
            public float neighborRadialRecoveryAngleDeg;
            public float maximumOppositeSideDriftM;
            public float maximumSegmentLengthDriftM;
            public float maximumActualToRequestedWristM;
            public float maximumActualToFkWristM;
            public bool oppositeSideStayedFixed;
            public bool passed;
            public string failureReason;
            public List<NearExtensionSample> samples = new List<NearExtensionSample>();
        }

        [Serializable]
        sealed class NearExtensionSample
        {
            public int step;
            public string stage;
            public float requestedElbowFlexionDeg;
            public Vector3 targetWristBodyM;
            public bool commandAccepted;
            public bool settled;
            public string ikStatus;
            public float solvedElbowFlexionDeg;
            public int ikIterations;
            public float ikPositionResidualM;
            public float ikOrientationResidualDeg;
            public float ikElbowPoleResidualM;
            public double timestampS;
            public long revision;
            public Vector3 actualWristBodyM;
            public float actualElbowRadialM;
            public float actualToRequestedWristM;
            public float actualToFkWristM;
            public float actualUpperArmLengthM;
            public float actualForearmLengthM;
            public float upperArmLengthDriftM;
            public float forearmLengthDriftM;
            public float actualWristOrientationErrorDeg;
            public float oppositeElbowDriftM;
            public float oppositeWristDriftM;
        }
    }
}
