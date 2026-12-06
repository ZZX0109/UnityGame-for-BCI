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
    public sealed class UpperLimbCorePlayModeTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";

        [UnityTest]
        public IEnumerator ActualScenePublishesV4FkTraceForBilateralIndependentMotion()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && !controller; i++)
            {
                controller = Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller) yield return null;
            }
            Assert.That(controller, Is.Not.Null, "The saved UpperLimbLab scene did not load its controller.");

            for (int i = 0; i < 180 && !controller.IsReady; i++)
                yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);
            FullBodyPoseController body = controller.bodyController;
            Assert.That(body, Is.Not.Null);

            var traceLines = new List<string>();
            System.Action<UpperLimbMotionFrame> captureFrame = frame =>
            {
                if (frame.schemaVersion >= 4)
                    traceLines.Add(JsonUtility.ToJson(frame));
            };
            System.Action<UpperLimbControlEvent> captureEvent = controlEvent =>
                traceLines.Add(JsonUtility.ToJson(controlEvent));
            controller.MotionFrameProduced += captureFrame;
            controller.ControlEventProduced += captureEvent;
            // Record a neutral sample so the trace includes the first command change on both sides.
            yield return null;

            Vector3 rightElbowBeforeLeftCommand = UpperLimbCoordinateFrames.WorldToBodyPosition(
                controller.bodySpace, body.rightElbow.position);
            Vector3 rightWristBeforeLeftCommand = UpperLimbCoordinateFrames.WorldToBodyPosition(
                controller.bodySpace, body.rightWrist.position);
            Quaternion rightUpperRotationBeforeLeftCommand = UpperLimbCoordinateFrames.WorldToBodyRotation(
                controller.bodySpace, body.rightUpperArm.rotation);
            Quaternion rightForearmRotationBeforeLeftCommand = UpperLimbCoordinateFrames.WorldToBodyRotation(
                controller.bodySpace, body.rightElbow.rotation);
            UpperLimbJointAngles leftBeforeLeftCommand = controller.LeftCurrent;
            UpperLimbJointAngles leftTarget = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 8f
            };
            Assert.That(controller.TrySetJointAngles(SeatedHandSide.Left,
                leftTarget, out _, out _), Is.True);

            UpperLimbMotionFrame leftFrame = default;
            bool leftFramePublished = false;
            bool leftArmMoved = false;
            bool leftSettled = false;
            for (int i = 0; i < 1200; i++)
            {
                yield return null;
                leftFramePublished = controller.TryGetMotionFrame(SeatedHandSide.Left, out leftFrame) &&
                    leftFrame.schemaVersion == 4 && leftFrame.hasKinematicReferencePose;
                leftArmMoved = leftFramePublished &&
                    !leftFrame.finalOutputAngles.ApproximatelyEquals(leftBeforeLeftCommand, 0.05f);
                leftSettled = leftFramePublished && IsSettled(leftFrame, leftTarget);
                if (leftSettled) break;
            }
            Assert.That(leftSettled, Is.True,
                $"Left arm did not settle: moved={leftArmMoved}, ready={controller.IsReady}, paused={controller.MotionPaused}, " +
                $"admitted={controller.LeftHandInputAccepted}, schema={leftFrame.schemaVersion}, " +
                $"hasFk={leftFrame.hasKinematicReferencePose}, current={controller.LeftCurrent.shoulderFlexionDeg:F2}, " +
                $"frameOutput={leftFrame.finalOutputAngles.shoulderFlexionDeg:F2}, " +
                $"target={leftTarget.shoulderFlexionDeg:F2}, collision={leftFrame.collisionStatus}, " +
                $"guardLimited={controller.CollisionMotionLimited}, error='{controller.LastAdmissionError}'.");
            Assert.That(Vector3.Distance(rightElbowBeforeLeftCommand,
                UpperLimbCoordinateFrames.WorldToBodyPosition(controller.bodySpace, body.rightElbow.position)),
                Is.LessThan(0.0001f), "A left-only command moved the right elbow.");
            Assert.That(Vector3.Distance(rightWristBeforeLeftCommand,
                UpperLimbCoordinateFrames.WorldToBodyPosition(controller.bodySpace, body.rightWrist.position)),
                Is.LessThan(0.0001f), "A left-only command moved the right wrist.");
            Assert.That(Quaternion.Angle(rightUpperRotationBeforeLeftCommand,
                UpperLimbCoordinateFrames.WorldToBodyRotation(controller.bodySpace, body.rightUpperArm.rotation)),
                Is.LessThan(0.01f), "A left-only command rotated the right upper arm.");
            Assert.That(Quaternion.Angle(rightForearmRotationBeforeLeftCommand,
                UpperLimbCoordinateFrames.WorldToBodyRotation(controller.bodySpace, body.rightElbow.rotation)),
                Is.LessThan(0.01f), "A left-only command rotated the right forearm.");

            Assert.That(body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                out UpperLimbArmGeometry leftGeometry), Is.True);
            Assert.That(UpperLimbKinematics.TryForward(leftGeometry, leftFrame.finalOutputAngles,
                controller.romProfile, out UpperLimbKinematicPose leftReference, out _), Is.True);
            AssertVectorClose(leftReference.shoulderPositionBodyM,
                leftFrame.kinematicShoulderPositionBodyM, 0.0001f);
            AssertVectorClose(leftReference.elbowPositionBodyM,
                leftFrame.kinematicElbowPositionBodyM, 0.0001f);
            AssertVectorClose(leftReference.wristPositionBodyM,
                leftFrame.kinematicWristPositionBodyM, 0.0001f);
            Assert.That(leftFrame.calibratedUpperArmLengthM, Is.EqualTo(leftGeometry.upperArmLengthM).Within(0.0001f));
            Assert.That(leftFrame.calibratedForearmLengthM, Is.EqualTo(leftGeometry.forearmLengthM).Within(0.0001f));
            AssertVectorClose(leftFrame.elbowPositionBodyM,
                UpperLimbCoordinateFrames.WorldToBodyPosition(controller.bodySpace, body.leftElbow.position),
                0.0001f);
            Assert.That(IsFinite(leftFrame.wristRotationBody), Is.True);
            Assert.That(IsFinite(leftFrame.kinematicWristRotationBody), Is.True);

            Vector3 leftElbowBeforeRightCommand = UpperLimbCoordinateFrames.WorldToBodyPosition(
                controller.bodySpace, body.leftElbow.position);
            Vector3 leftWristBeforeRightCommand = UpperLimbCoordinateFrames.WorldToBodyPosition(
                controller.bodySpace, body.leftWrist.position);
            Quaternion leftUpperRotationBeforeRightCommand = UpperLimbCoordinateFrames.WorldToBodyRotation(
                controller.bodySpace, body.leftUpperArm.rotation);
            Quaternion leftForearmRotationBeforeRightCommand = UpperLimbCoordinateFrames.WorldToBodyRotation(
                controller.bodySpace, body.leftElbow.rotation);
            UpperLimbJointAngles rightBeforeRightCommand = controller.RightCurrent;
            UpperLimbJointAngles rightTarget = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 8f
            };
            Assert.That(controller.TrySetJointAngles(SeatedHandSide.Right,
                rightTarget, out _, out _), Is.True);

            UpperLimbMotionFrame rightFrame = default;
            bool rightFramePublished = false;
            bool rightArmMoved = false;
            bool rightSettled = false;
            for (int i = 0; i < 1200; i++)
            {
                yield return null;
                rightFramePublished = controller.TryGetMotionFrame(SeatedHandSide.Right, out rightFrame) &&
                    rightFrame.schemaVersion == 4 && rightFrame.hasKinematicReferencePose;
                rightArmMoved = rightFramePublished &&
                    !rightFrame.finalOutputAngles.ApproximatelyEquals(rightBeforeRightCommand, 0.05f);
                rightSettled = rightFramePublished && IsSettled(rightFrame, rightTarget);
                if (rightSettled) break;
            }
            controller.MotionFrameProduced -= captureFrame;
            controller.ControlEventProduced -= captureEvent;
            SaveTrace(traceLines);
            Assert.That(rightSettled, Is.True,
                $"Right arm did not settle: moved={rightArmMoved}, schema={rightFrame.schemaVersion}, " +
                $"hasFk={rightFrame.hasKinematicReferencePose}, " +
                $"output={rightFrame.finalOutputAngles.shoulderFlexionDeg:F2}, " +
                $"target={rightTarget.shoulderFlexionDeg:F2}, collision={rightFrame.collisionStatus}, " +
                $"guardLimited={controller.CollisionMotionLimited}.");
            Assert.That(Vector3.Distance(leftElbowBeforeRightCommand,
                UpperLimbCoordinateFrames.WorldToBodyPosition(controller.bodySpace, body.leftElbow.position)),
                Is.LessThan(0.0001f), "A right-only command moved the left elbow.");
            Assert.That(Vector3.Distance(leftWristBeforeRightCommand,
                UpperLimbCoordinateFrames.WorldToBodyPosition(controller.bodySpace, body.leftWrist.position)),
                Is.LessThan(0.0001f), "A right-only command moved the left wrist.");
            Assert.That(Quaternion.Angle(leftUpperRotationBeforeRightCommand,
                UpperLimbCoordinateFrames.WorldToBodyRotation(controller.bodySpace, body.leftUpperArm.rotation)),
                Is.LessThan(0.01f), "A right-only command rotated the left upper arm.");
            Assert.That(Quaternion.Angle(leftForearmRotationBeforeRightCommand,
                UpperLimbCoordinateFrames.WorldToBodyRotation(controller.bodySpace, body.leftElbow.rotation)),
                Is.LessThan(0.01f), "A right-only command rotated the left forearm.");

            Assert.That(rightFrame.hasKinematicReferencePose, Is.True);
            Assert.That(rightFrame.calibratedUpperArmLengthM, Is.GreaterThan(0f));
            Assert.That(rightFrame.calibratedForearmLengthM, Is.GreaterThan(0f));
            Assert.That(IsFinite(rightFrame.shoulderPositionBodyM), Is.True);
            Assert.That(IsFinite(rightFrame.elbowPositionBodyM), Is.True);
            Assert.That(IsFinite(rightFrame.wristPositionBodyM), Is.True);
            Assert.That(body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                out UpperLimbArmGeometry rightGeometry), Is.True);
            Assert.That(UpperLimbKinematics.TryForward(rightGeometry, rightFrame.finalOutputAngles,
                controller.romProfile, out UpperLimbKinematicPose rightReference, out _), Is.True);
            AssertVectorClose(rightReference.shoulderPositionBodyM,
                rightFrame.kinematicShoulderPositionBodyM, 0.0001f);
            AssertVectorClose(rightReference.elbowPositionBodyM,
                rightFrame.kinematicElbowPositionBodyM, 0.0001f);
            AssertVectorClose(rightReference.wristPositionBodyM,
                rightFrame.kinematicWristPositionBodyM, 0.0001f);
            Assert.That(rightFrame.calibratedUpperArmLengthM, Is.EqualTo(rightGeometry.upperArmLengthM).Within(0.0001f));
            Assert.That(rightFrame.calibratedForearmLengthM, Is.EqualTo(rightGeometry.forearmLengthM).Within(0.0001f));
            AssertVectorClose(rightFrame.elbowPositionBodyM,
                UpperLimbCoordinateFrames.WorldToBodyPosition(controller.bodySpace, body.rightElbow.position),
                0.0001f);

            Assert.That(traceLines.Count, Is.GreaterThan(0), "The actual scene emitted no v4 trace records.");
        }

        static void SaveTrace(List<string> traceLines)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string tracePath = Path.Combine(projectRoot, "evidence", "R53", "scene-motion-v4.ndjson");
            Directory.CreateDirectory(Path.GetDirectoryName(tracePath));
            File.WriteAllLines(tracePath, traceLines);
        }

        static void AssertVectorClose(Vector3 expected, Vector3 actual, float toleranceMeters)
        {
            Assert.That(Vector3.Distance(expected, actual), Is.LessThanOrEqualTo(toleranceMeters));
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

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
