using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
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
    /// <summary>
    /// Drives the saved Elena rig through the existing upper-limb controller and
    /// compares actual bone rotations with the FK reference pose. This is a
    /// software kinematics check, not participant or device evidence.
    /// </summary>
    public sealed class UpperLimbForearmMotionPlayModeTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const float PositionToleranceM = 0.0001f;
        const float RotationToleranceDeg = 0.05f;
        const float SegmentLengthToleranceM = 0.0005f;
        const float NonTargetRotationToleranceDeg = 0.01f;
        const int MaximumSettleFrames = 1800;

        [UnityTest]
        public IEnumerator SavedElenaRigAppliesSignedBilateralForearmPronationAndSupination()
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
            Assert.That(controller, Is.Not.Null, "Saved UpperLimbLab scene has no bilateral upper-limb controller.");
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);

            FullBodyPoseController body = controller.bodyController;
            Assert.That(body, Is.Not.Null, "The upper-limb controller is not bound to the saved full-body rig.");
            Assert.That(body.leftUpperArm && body.leftElbow && body.leftWrist, Is.True, "Left Elena arm binding is incomplete.");
            Assert.That(body.rightUpperArm && body.rightElbow && body.rightWrist, Is.True, "Right Elena arm binding is incomplete.");

            Assert.That(body.TryGetUpperLimbGeometry(SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry), Is.True);
            Assert.That(body.TryGetUpperLimbGeometry(SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry), Is.True);
            Assert.That(leftGeometry.forearmLengthM, Is.GreaterThan(0f));
            Assert.That(rightGeometry.forearmLengthM, Is.GreaterThan(0f));

            var report = new ForearmRuntimeReport
            {
                sourceR20Baseline = "a0fb6473cadd44de2255b57c502783893540dea2",
                testBaselineCommit = "f2d356c284cd36438a4aef5f933de8e74b09bb53",
                scene = ScenePath,
                rig = "Saved NeuralifeUpperLimbLab Elena full-body rig",
                provenance = "Simulated software joint targets through BilateralUpperLimbController; no participant, sensor, or device input.",
                angleUnit = "degrees",
                positionUnit = "meters",
                positionToleranceM = PositionToleranceM,
                rotationToleranceDeg = RotationToleranceDeg,
                segmentLengthToleranceM = SegmentLengthToleranceM,
                expectedPositiveInputMirror = "Left = negative local forearm-axis twist; Right = positive local forearm-axis twist, per side-mirrored FK convention."
            };
            var motionFrames = new List<string>();
            motionFrames.Add("{\"recordType\":\"test_metadata\",\"schemaVersion\":1,\"provenance\":\"simulated-software\",\"measured_participant\":false,\"measured_device\":false}");

            var neutralTarget = new UpperLimbJointAngles { elbowFlexionDeg = 90f };
            AssertAccepted(controller, SeatedHandSide.Left, neutralTarget, out _);
            AssertAccepted(controller, SeatedHandSide.Right, neutralTarget, out _);
            var leftNeutralWait = new SettledFrame();
            yield return WaitForSettled(controller, SeatedHandSide.Left, neutralTarget, leftNeutralWait);
            Assert.That(leftNeutralWait.settled, Is.True, "Left arm did not settle to the flexed neutral reference pose.");
            var rightNeutralWait = new SettledFrame();
            yield return WaitForSettled(controller, SeatedHandSide.Right, neutralTarget, rightNeutralWait);
            Assert.That(rightNeutralWait.settled, Is.True, "Right arm did not settle to the flexed neutral reference pose.");

            motionFrames.Add(JsonUtility.ToJson(leftNeutralWait.frame));
            motionFrames.Add(JsonUtility.ToJson(rightNeutralWait.frame));

            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                UpperLimbArmGeometry geometry = side == SeatedHandSide.Left ? leftGeometry : rightGeometry;
                Assert.That(UpperLimbKinematics.TryForward(geometry, neutralTarget,
                    controller.romProfile, out UpperLimbKinematicPose neutralPose, out _), Is.True);
                RigSnapshot neutralRig = CaptureRig(body, side, geometry);
                SeatedHandSide otherSide = side == SeatedHandSide.Left
                    ? SeatedHandSide.Right : SeatedHandSide.Left;
                UpperLimbArmGeometry otherGeometry = otherSide == SeatedHandSide.Left
                    ? leftGeometry : rightGeometry;
                RigSnapshot otherBefore = CaptureRig(body, otherSide, otherGeometry);

                foreach (float requestedPronationDeg in new[] { 45f, -45f })
                {
                    var requested = new UpperLimbJointAngles
                    {
                        elbowFlexionDeg = neutralTarget.elbowFlexionDeg,
                        forearmPronationDeg = requestedPronationDeg
                    };
                    AssertAccepted(controller, side, requested, out bool wasClamped);
                    Assert.That(wasClamped, Is.False,
                        $"{side} pronation target {requestedPronationDeg.ToString(CultureInfo.InvariantCulture)}° was unexpectedly ROM-clamped.");

                    var settled = new SettledFrame();
                    yield return WaitForSettled(controller, side, requested, settled);
                    Assert.That(settled.settled, Is.True,
                        $"{side} forearm failed to settle at {requestedPronationDeg}°; current={settled.frame.finalOutputAngles.forearmPronationDeg:F2}°, admission='{controller.LastAdmissionError}'.");

                    UpperLimbMotionFrame frame = settled.frame;
                    Assert.That(frame.schemaVersion, Is.EqualTo(5));
                    Assert.That(frame.angleUnit, Is.EqualTo("rad"));
                    Assert.That(frame.canonicalAngleUnit, Is.EqualTo("rad"));
                    Assert.That(frame.legacyAngleUnit, Is.EqualTo("deg"));
                    Assert.That(frame.hasKinematicReferencePose, Is.True);
                    Assert.That(frame.isValid, Is.True);
                    Assert.That(frame.hasMeasuredInput, Is.False,
                        "Software-driven validation must not be reported as measured input.");
                    Assert.That(UpperLimbKinematics.TryForward(geometry, frame.finalOutputAngles,
                        controller.romProfile, out UpperLimbKinematicPose expectedPose, out _), Is.True);

                    RigSnapshot actual = CaptureRig(body, side, geometry);
                    RigSnapshot otherAfter = CaptureRig(body, otherSide, otherGeometry);
                    float sideSign = side == SeatedHandSide.Right ? 1f : -1f;
                    float expectedSignedTwistDeg = SignedTwistDegrees(
                        neutralPose.forearmRotationBody, expectedPose.forearmRotationBody,
                        geometry.forearmLongAxisLocal);
                    float actualSignedTwistDeg = SignedTwistDegrees(
                        neutralRig.forearmRotationBody, actual.forearmRotationBody,
                        geometry.forearmLongAxisLocal);
                    float expectedMirrorSignedTwistDeg = frame.finalOutputAngles.forearmPronationDeg * sideSign;
                    float forearmFkErrorDeg = Quaternion.Angle(
                        expectedPose.forearmRotationBody, actual.forearmRotationBody);
                    float wristFkErrorDeg = Quaternion.Angle(
                        expectedPose.wristRotationBody, actual.wristRotationBody);
                    float upperArmRotationDriftDeg = Quaternion.Angle(
                        neutralRig.upperArmRotationBody, actual.upperArmRotationBody);
                    float elbowPositionDriftM = Vector3.Distance(
                        neutralRig.elbowPositionBodyM, actual.elbowPositionBodyM);
                    float wristPositionDriftM = Vector3.Distance(
                        neutralRig.wristPositionBodyM, actual.wristPositionBodyM);
                    float upperArmLengthDriftM = actual.upperArmLengthM - geometry.upperArmLengthM;
                    float forearmLengthDriftM = actual.forearmLengthM - geometry.forearmLengthM;
                    float otherElbowDriftM = Vector3.Distance(
                        otherBefore.elbowPositionBodyM, otherAfter.elbowPositionBodyM);
                    float otherWristDriftM = Vector3.Distance(
                        otherBefore.wristPositionBodyM, otherAfter.wristPositionBodyM);
                    float otherUpperRotationDriftDeg = Quaternion.Angle(
                        otherBefore.upperArmRotationBody, otherAfter.upperArmRotationBody);
                    float otherForearmRotationDriftDeg = Quaternion.Angle(
                        otherBefore.forearmRotationBody, otherAfter.forearmRotationBody);

                    var measurement = new ForearmMeasurement
                    {
                        side = side.ToString(),
                        otherSide = otherSide.ToString(),
                        requestedPronationDeg = requestedPronationDeg,
                        appliedPronationDeg = frame.finalOutputAngles.forearmPronationDeg,
                        expectedMirrorSignedTwistDeg = expectedMirrorSignedTwistDeg,
                        expectedFkSignedTwistDeg = expectedSignedTwistDeg,
                        actualBoneSignedTwistDeg = actualSignedTwistDeg,
                        forearmFkRotationErrorDeg = forearmFkErrorDeg,
                        wristFkRotationErrorDeg = wristFkErrorDeg,
                        upperArmRotationDriftDeg = upperArmRotationDriftDeg,
                        elbowPositionDriftM = elbowPositionDriftM,
                        wristPositionDriftM = wristPositionDriftM,
                        calibratedUpperArmLengthM = geometry.upperArmLengthM,
                        measuredUpperArmLengthM = actual.upperArmLengthM,
                        upperArmLengthDriftM = upperArmLengthDriftM,
                        calibratedForearmLengthM = geometry.forearmLengthM,
                        measuredForearmLengthM = actual.forearmLengthM,
                        forearmLengthDriftM = forearmLengthDriftM,
                        otherElbowDriftM = otherElbowDriftM,
                        otherWristDriftM = otherWristDriftM,
                        otherUpperRotationDriftDeg = otherUpperRotationDriftDeg,
                        otherForearmRotationDriftDeg = otherForearmRotationDriftDeg,
                        actualForearmRotationBody = actual.forearmRotationBody,
                        expectedForearmRotationBody = expectedPose.forearmRotationBody,
                        actualWristRotationBody = actual.wristRotationBody,
                        expectedWristRotationBody = expectedPose.wristRotationBody,
                        epoch = frame.epoch,
                        revision = frame.revision,
                        timestampS = frame.timestampS,
                        provenance = frame.provenance.ToString(),
                        sourceId = frame.sourceId,
                        hasMeasuredInput = frame.hasMeasuredInput
                    };
                    report.measurements.Add(measurement);
                    motionFrames.Add(JsonUtility.ToJson(frame));

                    Assert.That(Mathf.Abs(actualSignedTwistDeg - expectedMirrorSignedTwistDeg),
                        Is.LessThanOrEqualTo(RotationToleranceDeg),
                        $"{side} signed pronation convention mismatch: actual={actualSignedTwistDeg:F3}°, expected={expectedMirrorSignedTwistDeg:F3}°.");
                    Assert.That(Mathf.Abs(expectedSignedTwistDeg - expectedMirrorSignedTwistDeg),
                        Is.LessThanOrEqualTo(RotationToleranceDeg),
                        $"{side} FK mirrored pronation convention mismatch: actual={expectedSignedTwistDeg:F3}°, expected={expectedMirrorSignedTwistDeg:F3}°.");
                    Assert.That(forearmFkErrorDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));
                    Assert.That(wristFkErrorDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));
                    Assert.That(upperArmRotationDriftDeg, Is.LessThanOrEqualTo(NonTargetRotationToleranceDeg));
                    Assert.That(elbowPositionDriftM, Is.LessThanOrEqualTo(PositionToleranceM));
                    Assert.That(wristPositionDriftM, Is.LessThanOrEqualTo(PositionToleranceM));
                    Assert.That(Mathf.Abs(upperArmLengthDriftM), Is.LessThanOrEqualTo(SegmentLengthToleranceM));
                    Assert.That(Mathf.Abs(forearmLengthDriftM), Is.LessThanOrEqualTo(SegmentLengthToleranceM));
                    Assert.That(otherElbowDriftM, Is.LessThanOrEqualTo(PositionToleranceM));
                    Assert.That(otherWristDriftM, Is.LessThanOrEqualTo(PositionToleranceM));
                    Assert.That(otherUpperRotationDriftDeg, Is.LessThanOrEqualTo(NonTargetRotationToleranceDeg));
                    Assert.That(otherForearmRotationDriftDeg, Is.LessThanOrEqualTo(NonTargetRotationToleranceDeg));
                }
            }

            report.passed = report.measurements.Count == 4;
            report.savedAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            WriteEvidence(report, motionFrames);
            Assert.That(report.passed, Is.True, "The bilateral forearm runtime evidence is incomplete.");
        }

        static void AssertAccepted(BilateralUpperLimbController controller,
            SeatedHandSide side, UpperLimbJointAngles requested, out bool wasClamped)
        {
            bool accepted = controller.TrySetJointAngles(side, requested, out _, out wasClamped);
            Assert.That(accepted, Is.True, $"{side} joint target was rejected: {controller.LastAdmissionError}");
        }

        static IEnumerator WaitForSettled(BilateralUpperLimbController controller,
            SeatedHandSide side, UpperLimbJointAngles target, SettledFrame result)
        {
            for (int i = 0; i < MaximumSettleFrames; i++)
            {
                yield return null;
                if (controller.TryGetMotionFrame(side, out UpperLimbMotionFrame frame))
                {
                    result.frame = frame;
                    if (IsSettled(frame, target))
                    {
                        result.settled = true;
                        yield break;
                    }
                }
            }
        }

        static bool IsSettled(UpperLimbMotionFrame frame, UpperLimbJointAngles target)
        {
            if (!frame.finalOutputAngles.ApproximatelyEquals(target, 1.5f)) return false;
            for (int i = 0; i < 10; i++)
                if (Mathf.Abs(frame.jointVelocityDegS.Get(i)) > 0.5f) return false;
            return true;
        }

        static RigSnapshot CaptureRig(FullBodyPoseController body,
            SeatedHandSide side, UpperLimbArmGeometry geometry)
        {
            Transform upper = side == SeatedHandSide.Left ? body.leftUpperArm : body.rightUpperArm;
            Transform elbow = side == SeatedHandSide.Left ? body.leftElbow : body.rightElbow;
            Transform wrist = side == SeatedHandSide.Left ? body.leftWrist : body.rightWrist;
            Transform bodySpace = body.bodySpace ? body.bodySpace : body.transform;
            Vector3 elbowBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, elbow.position);
            Vector3 wristBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, wrist.position);
            return new RigSnapshot
            {
                elbowPositionBodyM = elbowBodyM,
                wristPositionBodyM = wristBodyM,
                upperArmRotationBody = UpperLimbCoordinateFrames.WorldToBodyRotation(bodySpace, upper.rotation),
                forearmRotationBody = UpperLimbCoordinateFrames.WorldToBodyRotation(bodySpace, elbow.rotation),
                wristRotationBody = UpperLimbCoordinateFrames.WorldToBodyRotation(bodySpace, wrist.rotation),
                upperArmLengthM = Vector3.Distance(geometry.shoulderPositionBodyM, elbowBodyM),
                forearmLengthM = Vector3.Distance(elbowBodyM, wristBodyM)
            };
        }

        static float SignedTwistDegrees(Quaternion from, Quaternion to, Vector3 localAxis)
        {
            Quaternion delta = (Quaternion.Inverse(from.normalized) * to.normalized).normalized;
            if (delta.w < 0f)
                delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
            Vector3 vector = new Vector3(delta.x, delta.y, delta.z);
            float sineHalfAngle = vector.magnitude;
            if (sineHalfAngle < 0.000001f) return 0f;
            float angleDeg = 2f * Mathf.Atan2(sineHalfAngle, Mathf.Clamp(delta.w, -1f, 1f)) * Mathf.Rad2Deg;
            float sign = Vector3.Dot(vector / sineHalfAngle, localAxis.normalized) < 0f ? -1f : 1f;
            return angleDeg * sign;
        }

        static void WriteEvidence(ForearmRuntimeReport report, List<string> motionFrames)
        {
            string root = Directory.GetParent(Application.dataPath).FullName;
            string directory = Path.Combine(root, "evidence", "R56");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "elena-forearm-pronation-r1.json"),
                JsonUtility.ToJson(report, true));
            File.WriteAllLines(Path.Combine(directory, "elena-forearm-motion-frames-r1.ndjson"), motionFrames);
        }

        sealed class SettledFrame
        {
            public bool settled;
            public UpperLimbMotionFrame frame;
        }

        struct RigSnapshot
        {
            public Vector3 elbowPositionBodyM;
            public Vector3 wristPositionBodyM;
            public Quaternion upperArmRotationBody;
            public Quaternion forearmRotationBody;
            public Quaternion wristRotationBody;
            public float upperArmLengthM;
            public float forearmLengthM;
        }

        [Serializable]
        sealed class ForearmRuntimeReport
        {
            public int schemaVersion = 1;
            public string recordType = "upper_limb_forearm_runtime_validation";
            public string sourceR20Baseline;
            public string testBaselineCommit;
            public string scene;
            public string rig;
            public string provenance;
            public string angleUnit;
            public string positionUnit;
            public string expectedPositiveInputMirror;
            public string savedAtUtc;
            public bool passed;
            public float positionToleranceM;
            public float rotationToleranceDeg;
            public float segmentLengthToleranceM;
            public List<ForearmMeasurement> measurements = new List<ForearmMeasurement>();
        }

        [Serializable]
        sealed class ForearmMeasurement
        {
            public string side;
            public string otherSide;
            public float requestedPronationDeg;
            public float appliedPronationDeg;
            public float expectedMirrorSignedTwistDeg;
            public float expectedFkSignedTwistDeg;
            public float actualBoneSignedTwistDeg;
            public float forearmFkRotationErrorDeg;
            public float wristFkRotationErrorDeg;
            public float upperArmRotationDriftDeg;
            public float elbowPositionDriftM;
            public float wristPositionDriftM;
            public float calibratedUpperArmLengthM;
            public float measuredUpperArmLengthM;
            public float upperArmLengthDriftM;
            public float calibratedForearmLengthM;
            public float measuredForearmLengthM;
            public float forearmLengthDriftM;
            public float otherElbowDriftM;
            public float otherWristDriftM;
            public float otherUpperRotationDriftDeg;
            public float otherForearmRotationDriftDeg;
            public Quaternion actualForearmRotationBody;
            public Quaternion expectedForearmRotationBody;
            public Quaternion actualWristRotationBody;
            public Quaternion expectedWristRotationBody;
            public long epoch;
            public long revision;
            public double timestampS;
            public string provenance;
            public string sourceId;
            public bool hasMeasuredInput;
        }
    }
}
