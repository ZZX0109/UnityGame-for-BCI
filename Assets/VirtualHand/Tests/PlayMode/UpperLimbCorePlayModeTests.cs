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
        public IEnumerator SavedLabRoutesOpenXrHandsThroughSingleExistingProvider()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            XRHandsPoseProvider[] providers = Object.FindObjectsOfType<XRHandsPoseProvider>(true);
            HandInputRouter[] routers = Object.FindObjectsOfType<HandInputRouter>(true);
            VirtualHandHost[] hosts = Object.FindObjectsOfType<VirtualHandHost>(true);
            BilateralUpperLimbController[] controllers =
                Object.FindObjectsOfType<BilateralUpperLimbController>(true);
            Assert.That(providers.Length, Is.EqualTo(1));
            Assert.That(routers.Length, Is.EqualTo(1));
            Assert.That(hosts.Length, Is.EqualTo(1));
            Assert.That(controllers.Length, Is.EqualTo(1));
            Assert.That(routers[0].TrackedSource, Is.SameAs(providers[0]));
            Assert.That(hosts[0].AttachedTrackedSource, Is.SameAs(providers[0]));
            Assert.That(providers[0].TrackingOriginId, Is.EqualTo("OpenXR.LocalTrackingSpace"));
            Debug.Log($"[B5] OpenXR subsystem running={providers[0].IsRunning}; origin={providers[0].TrackingOriginId}; this structural test does not assert a physical 26-joint frame.");

            HandRigDriver[] drivers = Object.FindObjectsOfType<HandRigDriver>(true);
            Assert.That(drivers.Length, Is.EqualTo(2));
            Assert.That(System.Array.Exists(drivers, driver => driver.IsMirrored), Is.True,
                "The existing left-hand rig must remain on the shared router.");
            Assert.That(System.Array.Exists(drivers, driver => !driver.IsMirrored), Is.True,
                "The existing right-hand rig must remain on the shared router.");
            Assert.That(Object.FindObjectsOfType<FullBodyPoseController>(true).Length, Is.EqualTo(1),
                "The avatar must retain one upper-limb skeleton writer.");
        }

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

        [UnityTest]
        public IEnumerator ActualLeftAndRightWristsCrossMidlineWithoutElbowBranchFlip()
        {
            yield return RunActualMidlineCrossing(SeatedHandSide.Left, "left");
            yield return RunActualMidlineCrossing(SeatedHandSide.Right, "right");
        }

        IEnumerator RunActualMidlineCrossing(SeatedHandSide side, string sideName)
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
            if (!controller.SetTrunkMode(UpperLimbTrunkMode.FreeReference))
            {
                Assert.Fail("The live body-frame target reference could not be selected.");
                yield break;
            }

            Assert.That(body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry), Is.True);
            Transform upperArm = side == SeatedHandSide.Left ? body.leftUpperArm : body.rightUpperArm;
            Transform elbow = side == SeatedHandSide.Left ? body.leftElbow : body.rightElbow;
            Transform wrist = side == SeatedHandSide.Left ? body.leftWrist : body.rightWrist;
            Transform otherElbow = side == SeatedHandSide.Left ? body.rightElbow : body.leftElbow;
            Transform otherWrist = side == SeatedHandSide.Left ? body.rightWrist : body.leftWrist;
            Transform otherUpper = side == SeatedHandSide.Left ? body.rightUpperArm : body.leftUpperArm;
            Assert.That(upperArm && elbow && wrist && otherElbow && otherWrist && otherUpper, Is.True);

            Transform bodySpace = controller.bodySpace ? controller.bodySpace : body.transform;
            Vector3 initialWristBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, wrist.position);
            Vector3 otherElbowStartBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, otherElbow.position);
            Vector3 otherWristStartBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, otherWrist.position);
            Quaternion otherUpperStartBody = UpperLimbCoordinateFrames.WorldToBodyRotation(
                bodySpace, otherUpper.rotation);
            Quaternion otherForearmStartBody = UpperLimbCoordinateFrames.WorldToBodyRotation(
                bodySpace, otherElbow.rotation);
            float startingSideSign = side == SeatedHandSide.Left ? -1f : 1f;
            bool startsOnOwnSide = initialWristBodyM.x * startingSideSign > 0f;
            UpperLimbJointAngles startAngles = side == SeatedHandSide.Left
                ? controller.LeftCurrent : controller.RightCurrent;
            SeatedHandSide oppositeSide = side == SeatedHandSide.Left
                ? SeatedHandSide.Right : SeatedHandSide.Left;
            UpperLimbJointAngles oppositeAngles = oppositeSide == SeatedHandSide.Left
                ? controller.LeftCurrent : controller.RightCurrent;
            Assert.That(body.TryGetUpperLimbGeometry(oppositeSide,
                out UpperLimbArmGeometry oppositeGeometry), Is.True);
            Assert.That(UpperLimbKinematics.TryForward(geometry, startAngles, controller.romProfile,
                out UpperLimbKinematicPose startPose, out _), Is.True);
            Assert.That(UpperLimbKinematics.TryForward(oppositeGeometry, oppositeAngles,
                controller.romProfile, out UpperLimbKinematicPose oppositePose, out _), Is.True);
            Assert.That(TryFindCollisionSafeCrossMidlineTarget(controller, side, geometry,
                startAngles, startPose, oppositePose, out UpperLimbJointAngles crossingTarget,
                out float targetElbowRadialM), Is.True,
                sideName + " side has no sampled collision-safe cross-midline target in the configured ROM.");
            Assert.That(targetElbowRadialM, Is.GreaterThanOrEqualTo(0.005f));

            Assert.That(UpperLimbKinematics.TryForward(geometry, crossingTarget, controller.romProfile,
                out UpperLimbKinematicPose finalTargetPose, out _), Is.True);
            float finalTargetX = finalTargetPose.wristPositionBodyM.x;
            Assert.That(finalTargetX * startingSideSign, Is.LessThan(-0.02f),
                "The selected FK endpoint must finish on the opposite side of the body midline.");
            var waypoints = new List<UpperLimbJointAngles>();
            const int CrossingWaypointCount = 10;
            for (int step = 1; step <= CrossingWaypointCount; step++)
                waypoints.Add(InterpolateJointAngles(startAngles, crossingTarget,
                    step / (float)CrossingWaypointCount));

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
            yield return null;

            var evidence = new MidlineCrossingEvidence
            {
                schemaVersion = 4,
                scene = ScenePath,
                side = sideName,
                provenance = "Simulated direct joint commands follow a collision-guarded FK path on the saved Elena rig; no measured participant or device input.",
                targetReferenceFrame = UpperLimbTrunkMode.FreeReference.ToString(),
                singularRadialBandM = 0.005f,
                initialWristBodyM = initialWristBodyM,
                finalTargetXBodyM = finalTargetX,
                startsOnOwnSide = startsOnOwnSide,
                expectedOtherSidePositionHoldM = 0.0001f,
                expectedOtherSideRotationHoldDeg = 0.01f,
                expectedActualToFkMaximumM = 0.001f,
                expectedSegmentLengthMaximumDriftM = 0.001f,
                expectedReachableEndpointResidualM = 0.025f,
                expectedRequestedTargetResidualM = 0.025f,
                expectedWristOrientationResidualDeg = 8f
            };
            Vector3 previousElbowRadial = Vector3.zero;
            bool hasPreviousElbowRadial = false;
            float minimumElbowRadialM = float.PositiveInfinity;
            float minimumConsecutiveElbowRadialDot = 1f;
            double previousSettledTimestampS = double.NegativeInfinity;
            for (int waypointIndex = 0; waypointIndex < waypoints.Count; waypointIndex++)
            {
                UpperLimbJointAngles plannedJointAngles = waypoints[waypointIndex];
                Assert.That(UpperLimbKinematics.TryForward(geometry, plannedJointAngles,
                    controller.romProfile, out UpperLimbKinematicPose plannedPose, out _), Is.True);
                Vector3 targetBodyM = plannedPose.wristPositionBodyM;
                Quaternion targetRotationBody = plannedPose.wristRotationBody;
                // Replay the same joint-space path that was collision-checked. The FK wrist
                // pose below is measured against the bound bones, not sent through a second IK solve.
                bool accepted = controller.TrySetJointAngles(
                    side, plannedJointAngles, out UpperLimbJointAngles acceptedJointAngles,
                    out bool wasClamped);
                var sample = new MidlineWaypointEvidence
                {
                    waypointIndex = waypointIndex,
                    plannedJointAngles = plannedJointAngles,
                    acceptedJointAngles = acceptedJointAngles,
                    requestedWristBodyM = targetBodyM,
                    commandAccepted = accepted,
                    commandMode = "DirectJointAngles",
                    wasClamped = wasClamped
                };
                evidence.waypoints.Add(sample);
                evidence.commandCount++;
                if (accepted) evidence.acceptedCommandCount++;
                if (wasClamped) evidence.clampedWaypointCount++;
                if (!accepted)
                {
                    evidence.failureReason = controller.LastAdmissionError;
                    break;
                }

                bool settled = false;
                UpperLimbMotionFrame frame = default;
                for (int frameIndex = 0; frameIndex < 1800; frameIndex++)
                {
                    yield return null;
                    bool hasFrame = controller.TryGetMotionFrame(side, out frame) &&
                        frame.schemaVersion == 4 && frame.hasKinematicReferencePose;
                    settled = hasFrame && IsSettled(frame, acceptedJointAngles);
                    if (settled) break;
                }
                sample.settled = settled;
                sample.timestampS = frame.timestampS;
                sample.revision = frame.revision;
                sample.finalOutputAngles = frame.finalOutputAngles;
                sample.jointVelocityDegS = frame.jointVelocityDegS;
                sample.currentWristBodyM = frame.wristPositionBodyM;
                sample.framePositionResidualM = frame.positionResidualM;
                sample.collisionStatus = frame.collisionStatus.ToString();
                sample.collisionMinimumClearanceM = frame.collisionMinimumClearanceM;
                sample.isJointLimited = frame.isJointLimited;
                if (frame.collisionStatus == UpperLimbCollisionStatus.Penetration)
                    evidence.collisionPenetrationWaypointCount++;
                if (!settled)
                {
                    evidence.failureReason = "The actual bound arm did not settle on waypoint " + waypointIndex +
                        $"; revision={frame.revision}, t={frame.timestampS:F3}s, " +
                        $"targetFlexion={acceptedJointAngles.shoulderFlexionDeg:F1}deg, " +
                        $"outputFlexion={frame.finalOutputAngles.shoulderFlexionDeg:F1}deg, " +
                        $"wasClamped={wasClamped}, jointLimited={frame.isJointLimited}, " +
                        $"collision={frame.collisionStatus}, " +
                        $"clearance={frame.collisionMinimumClearanceM:F4}m, " +
                        $"wristResidual={frame.positionResidualM:F4}m, error='{controller.LastAdmissionError}'.";
                    break;
                }
                evidence.settledCommandCount++;
                if (frame.timestampS <= previousSettledTimestampS)
                    evidence.nonMonotonicSettledTimestampCount++;
                previousSettledTimestampS = frame.timestampS;

                Vector3 shoulderBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, upperArm.position);
                Vector3 elbowBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, elbow.position);
                Vector3 actualWristBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, wrist.position);
                Vector3 reachAxis = actualWristBodyM - shoulderBodyM;
                if (reachAxis.sqrMagnitude > 0.000001f)
                    reachAxis.Normalize();
                Vector3 elbowRadial = Vector3.ProjectOnPlane(elbowBodyM - shoulderBodyM, reachAxis);
                sample.shoulderBodyM = shoulderBodyM;
                sample.elbowBodyM = elbowBodyM;
                sample.actualWristBodyM = actualWristBodyM;
                sample.elbowRadialMagnitudeM = elbowRadial.magnitude;
                sample.actualToReachableEndpointResidualM = Vector3.Distance(
                    actualWristBodyM, plannedPose.wristPositionBodyM);
                sample.actualToRequestedTargetResidualM = Vector3.Distance(
                    actualWristBodyM, targetBodyM);
                sample.actualToFkWristResidualM = Vector3.Distance(
                    actualWristBodyM, frame.kinematicWristPositionBodyM);
                sample.measuredUpperArmLengthM = Vector3.Distance(shoulderBodyM, elbowBodyM);
                sample.measuredForearmLengthM = Vector3.Distance(elbowBodyM, actualWristBodyM);
                sample.upperArmLengthDriftM = sample.measuredUpperArmLengthM - geometry.upperArmLengthM;
                sample.forearmLengthDriftM = sample.measuredForearmLengthM - geometry.forearmLengthM;
                sample.actualWristOrientationErrorDeg = Quaternion.Angle(
                    frame.wristRotationBody, targetRotationBody);
                sample.oppositeElbowDriftM = Vector3.Distance(otherElbowStartBodyM,
                    UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, otherElbow.position));
                sample.oppositeWristDriftM = Vector3.Distance(otherWristStartBodyM,
                    UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, otherWrist.position));
                sample.oppositeUpperRotationDriftDeg = Quaternion.Angle(otherUpperStartBody,
                    UpperLimbCoordinateFrames.WorldToBodyRotation(bodySpace, otherUpper.rotation));
                sample.oppositeForearmRotationDriftDeg = Quaternion.Angle(otherForearmStartBody,
                    UpperLimbCoordinateFrames.WorldToBodyRotation(bodySpace, otherElbow.rotation));

                minimumElbowRadialM = Mathf.Min(minimumElbowRadialM, elbowRadial.magnitude);
                if (elbowRadial.magnitude < evidence.singularRadialBandM)
                    evidence.singularElbowRadialSampleCount++;
                else
                {
                    elbowRadial.Normalize();
                    if (hasPreviousElbowRadial)
                    {
                        float radialDot = Vector3.Dot(previousElbowRadial, elbowRadial);
                        minimumConsecutiveElbowRadialDot = Mathf.Min(
                            minimumConsecutiveElbowRadialDot, radialDot);
                        sample.elbowRadialStepDeg = Vector3.Angle(
                            previousElbowRadial, elbowRadial);
                        evidence.maximumElbowRadialStepDeg = Mathf.Max(
                            evidence.maximumElbowRadialStepDeg, sample.elbowRadialStepDeg);
                        if (radialDot < 0f)
                            evidence.elbowBranchFlipCount++;
                    }
                    previousElbowRadial = elbowRadial;
                    hasPreviousElbowRadial = true;
                }

                evidence.maximumActualToReachableEndpointResidualM = Mathf.Max(
                    evidence.maximumActualToReachableEndpointResidualM,
                    sample.actualToReachableEndpointResidualM);
                evidence.maximumActualToRequestedTargetResidualM = Mathf.Max(
                    evidence.maximumActualToRequestedTargetResidualM,
                    sample.actualToRequestedTargetResidualM);
                evidence.maximumActualToFkWristResidualM = Mathf.Max(
                    evidence.maximumActualToFkWristResidualM, sample.actualToFkWristResidualM);
                evidence.maximumAbsoluteUpperArmLengthDriftM = Mathf.Max(
                    evidence.maximumAbsoluteUpperArmLengthDriftM, Mathf.Abs(sample.upperArmLengthDriftM));
                evidence.maximumAbsoluteForearmLengthDriftM = Mathf.Max(
                    evidence.maximumAbsoluteForearmLengthDriftM, Mathf.Abs(sample.forearmLengthDriftM));
                evidence.maximumOppositeSidePositionDriftM = Mathf.Max(
                    evidence.maximumOppositeSidePositionDriftM,
                    sample.oppositeElbowDriftM, sample.oppositeWristDriftM);
                evidence.maximumOppositeSideRotationDriftDeg = Mathf.Max(
                    evidence.maximumOppositeSideRotationDriftDeg,
                    sample.oppositeUpperRotationDriftDeg, sample.oppositeForearmRotationDriftDeg);
                evidence.maximumActualWristOrientationErrorDeg = Mathf.Max(
                    evidence.maximumActualWristOrientationErrorDeg,
                    sample.actualWristOrientationErrorDeg);
                if (actualWristBodyM.x * startingSideSign < 0f)
                    evidence.actualWristCrossedMidline = true;
                evidence.finalActualOnOppositeSide = actualWristBodyM.x * startingSideSign < 0f;
                evidence.finalActualWristBodyM = actualWristBodyM;
            }

            evidence.minimumElbowRadialMagnitudeM =
                float.IsInfinity(minimumElbowRadialM) ? 0f : minimumElbowRadialM;
            evidence.minimumConsecutiveElbowRadialDot = hasPreviousElbowRadial &&
                evidence.waypoints.Count > 1 ? minimumConsecutiveElbowRadialDot : 0f;
            evidence.oppositeSideStayedFixed = evidence.maximumOppositeSidePositionDriftM <
                evidence.expectedOtherSidePositionHoldM &&
                evidence.maximumOppositeSideRotationDriftDeg < evidence.expectedOtherSideRotationHoldDeg;
            evidence.passed = evidence.startsOnOwnSide && evidence.commandCount == waypoints.Count &&
                evidence.acceptedCommandCount == waypoints.Count &&
                evidence.settledCommandCount == waypoints.Count && evidence.actualWristCrossedMidline &&
                evidence.finalActualOnOppositeSide &&
                evidence.elbowBranchFlipCount == 0 && evidence.singularElbowRadialSampleCount == 0 &&
                evidence.nonMonotonicSettledTimestampCount == 0 && evidence.oppositeSideStayedFixed &&
                evidence.clampedWaypointCount == 0 &&
                evidence.maximumActualToReachableEndpointResidualM <= evidence.expectedReachableEndpointResidualM &&
                evidence.maximumActualToRequestedTargetResidualM <= evidence.expectedRequestedTargetResidualM &&
                evidence.collisionPenetrationWaypointCount == 0 &&
                evidence.maximumActualWristOrientationErrorDeg <= evidence.expectedWristOrientationResidualDeg &&
                evidence.maximumActualToFkWristResidualM <= evidence.expectedActualToFkMaximumM &&
                evidence.maximumAbsoluteUpperArmLengthDriftM <= evidence.expectedSegmentLengthMaximumDriftM &&
                evidence.maximumAbsoluteForearmLengthDriftM <= evidence.expectedSegmentLengthMaximumDriftM;

            evidence.runtimeScreenshotPath = CaptureExternalBodyView(controller, sideName);
            controller.MotionFrameProduced -= captureFrame;
            controller.ControlEventProduced -= captureEvent;
            SaveTrace(traceLines, "evidence/B7/shared-core-r2/game04-scene-midline-" + sideName + "-v4.ndjson");
            SaveJson("evidence/B7/shared-core-r2/game04-scene-midline-" + sideName + "-runtime.json", evidence);

            Assert.That(evidence.startsOnOwnSide, Is.True,
                sideName + " wrist did not begin on its assigned side of the midline.");
            Assert.That(evidence.commandCount, Is.EqualTo(waypoints.Count), evidence.failureReason);
            Assert.That(evidence.acceptedCommandCount, Is.EqualTo(waypoints.Count), evidence.failureReason);
            Assert.That(evidence.settledCommandCount, Is.EqualTo(waypoints.Count), evidence.failureReason);
            Assert.That(evidence.actualWristCrossedMidline, Is.True,
                sideName + " actual wrist bone did not pass across body X=0.");
            Assert.That(evidence.finalActualOnOppositeSide, Is.True,
                sideName + " actual wrist did not remain across the midline at the final target.");
            Assert.That(evidence.singularElbowRadialSampleCount, Is.EqualTo(0),
                "This crossing path must remain outside the 5 mm singular band.");
            Assert.That(evidence.elbowBranchFlipCount, Is.EqualTo(0),
                sideName + " elbow radial changed bend hemisphere across the crossing path.");
            Assert.That(evidence.nonMonotonicSettledTimestampCount, Is.EqualTo(0));
            Assert.That(evidence.collisionPenetrationWaypointCount, Is.EqualTo(0),
                "The simulated crossing path must not penetrate the saved rig's collision proxies.");
            Assert.That(evidence.clampedWaypointCount, Is.EqualTo(0),
                "The selected cross-midline path must remain within the configured ROM.");
            Assert.That(evidence.oppositeSideStayedFixed, Is.True,
                "The non-target arm moved during a unilateral wrist crossing.");
            Assert.That(evidence.maximumActualToReachableEndpointResidualM,
                Is.LessThanOrEqualTo(evidence.expectedReachableEndpointResidualM));
            Assert.That(evidence.maximumActualToRequestedTargetResidualM,
                Is.LessThanOrEqualTo(evidence.expectedRequestedTargetResidualM));
            Assert.That(evidence.maximumActualWristOrientationErrorDeg,
                Is.LessThanOrEqualTo(evidence.expectedWristOrientationResidualDeg));
            Assert.That(evidence.maximumActualToFkWristResidualM,
                Is.LessThanOrEqualTo(evidence.expectedActualToFkMaximumM));
            Assert.That(evidence.maximumAbsoluteUpperArmLengthDriftM,
                Is.LessThanOrEqualTo(evidence.expectedSegmentLengthMaximumDriftM));
            Assert.That(evidence.maximumAbsoluteForearmLengthDriftM,
                Is.LessThanOrEqualTo(evidence.expectedSegmentLengthMaximumDriftM));
            Assert.That(evidence.passed, Is.True, evidence.failureReason);
            Assert.That(traceLines.Count, Is.GreaterThan(0), "The crossing scene emitted no v4 trace records.");
        }

        static bool TryFindCollisionSafeCrossMidlineTarget(
            BilateralUpperLimbController controller, SeatedHandSide side,
            UpperLimbArmGeometry geometry, UpperLimbJointAngles start,
            UpperLimbKinematicPose startPose, UpperLimbKinematicPose oppositePose,
            out UpperLimbJointAngles bestTarget, out float bestElbowRadialM)
        {
            bestTarget = start;
            bestElbowRadialM = 0f;
            if (!controller || !controller.bodyController || !controller.trunkCollisionLower ||
                !controller.trunkCollisionUpper)
                return false;

            Transform bodySpace = controller.bodySpace
                ? controller.bodySpace : controller.bodyController.transform;
            UpperLimbKinematicPose startLeftPose = side == SeatedHandSide.Left
                ? startPose : oppositePose;
            UpperLimbKinematicPose startRightPose = side == SeatedHandSide.Right
                ? startPose : oppositePose;
            EvaluateCollisionPair(controller, bodySpace, startLeftPose, startRightPose,
                out UpperLimbCollisionEvaluation startLeftEvaluation,
                out UpperLimbCollisionEvaluation startRightEvaluation);
            if (!IsEvaluatedCollision(startLeftEvaluation) || !IsEvaluatedCollision(startRightEvaluation))
                return false;

            float[] flexions = SampleRange(controller.romProfile.shoulderFlexion, start.shoulderFlexionDeg);
            float[] abductions = SampleRange(controller.romProfile.shoulderAbduction, start.shoulderAbductionDeg);
            float[] rotations = SampleRange(controller.romProfile.shoulderRotation, start.shoulderRotationDeg);
            float[] elbows = SampleRange(controller.romProfile.elbowFlexion, start.elbowFlexionDeg);
            float sideSign = side == SeatedHandSide.Left ? -1f : 1f;
            float bestScore = float.PositiveInfinity;
            bool found = false;

            for (int f = 0; f < flexions.Length; f++)
            for (int a = 0; a < abductions.Length; a++)
            for (int r = 0; r < rotations.Length; r++)
            for (int e = 0; e < elbows.Length; e++)
            {
                UpperLimbJointAngles candidate = start;
                candidate.shoulderFlexionDeg = flexions[f];
                candidate.shoulderAbductionDeg = abductions[a];
                candidate.shoulderRotationDeg = rotations[r];
                candidate.elbowFlexionDeg = elbows[e];
                if (candidate.ApproximatelyEquals(start, 0.01f) ||
                    !UpperLimbKinematics.TryForward(geometry, candidate, controller.romProfile,
                        out UpperLimbKinematicPose targetPose, out _) ||
                    targetPose.wristPositionBodyM.x * sideSign >= -0.02f)
                    continue;

                float pathMinimumElbowRadialM = float.PositiveInfinity;
                float safeFraction = UpperLimbCollisionMotionGuard.FindMaximumSafeFraction(fraction =>
                {
                    UpperLimbJointAngles moving = InterpolateJointAngles(start, candidate, fraction);
                    if (!UpperLimbKinematics.TryForward(geometry, moving, controller.romProfile,
                            out UpperLimbKinematicPose movingPose, out _))
                        return false;
                    pathMinimumElbowRadialM = Mathf.Min(pathMinimumElbowRadialM,
                        MeasureElbowRadial(movingPose));
                    UpperLimbKinematicPose leftPose = side == SeatedHandSide.Left
                        ? movingPose : oppositePose;
                    UpperLimbKinematicPose rightPose = side == SeatedHandSide.Right
                        ? movingPose : oppositePose;
                    EvaluateCollisionPair(controller, bodySpace, leftPose, rightPose,
                        out UpperLimbCollisionEvaluation leftEvaluation,
                        out UpperLimbCollisionEvaluation rightEvaluation);
                    return IsSafeRelativeToStart(leftEvaluation, startLeftEvaluation) &&
                        IsSafeRelativeToStart(rightEvaluation, startRightEvaluation);
                }, sampleCount: 48, refinementIterations: 12);

                if (safeFraction < 0.999f || pathMinimumElbowRadialM < 0.005f)
                    continue;
                float score = Mathf.Abs(candidate.shoulderFlexionDeg - start.shoulderFlexionDeg) +
                    Mathf.Abs(candidate.shoulderAbductionDeg - start.shoulderAbductionDeg) +
                    Mathf.Abs(candidate.shoulderRotationDeg - start.shoulderRotationDeg) +
                    Mathf.Abs(candidate.elbowFlexionDeg - start.elbowFlexionDeg);
                if (score >= bestScore)
                    continue;
                bestScore = score;
                bestTarget = candidate;
                bestElbowRadialM = pathMinimumElbowRadialM;
                found = true;
            }

            return found;
        }

        static void EvaluateCollisionPair(
            BilateralUpperLimbController controller, Transform bodySpace,
            UpperLimbKinematicPose leftPose, UpperLimbKinematicPose rightPose,
            out UpperLimbCollisionEvaluation left, out UpperLimbCollisionEvaluation right)
        {
            Vector3 trunkStartBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, controller.trunkCollisionLower.position);
            Vector3 trunkEndBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, controller.trunkCollisionUpper.position);
            left = UpperLimbCollisionEvaluator.Evaluate(
                leftPose, controller.upperArmCollisionRadiusM,
                controller.forearmCollisionRadiusM, trunkStartBodyM, trunkEndBodyM,
                controller.trunkCollisionRadiusM, rightPose, true,
                controller.collisionContactMarginM, controller.collisionPenetrationToleranceM);
            right = UpperLimbCollisionEvaluator.Evaluate(
                rightPose, controller.upperArmCollisionRadiusM,
                controller.forearmCollisionRadiusM, trunkStartBodyM, trunkEndBodyM,
                controller.trunkCollisionRadiusM, leftPose, true,
                controller.collisionContactMarginM, controller.collisionPenetrationToleranceM);
        }

        static bool IsSafeRelativeToStart(
            UpperLimbCollisionEvaluation candidate, UpperLimbCollisionEvaluation start)
        {
            if (!IsEvaluatedCollision(candidate))
                return false;
            if (start.status == UpperLimbCollisionStatus.Penetration)
                return candidate.minimumClearanceM >= start.minimumClearanceM - 0.0001f;
            return candidate.status != UpperLimbCollisionStatus.Penetration;
        }

        static bool IsEvaluatedCollision(UpperLimbCollisionEvaluation evaluation) =>
            evaluation.IsEvaluated && evaluation.status != UpperLimbCollisionStatus.InvalidSample;

        [UnityTest]
        public IEnumerator ActualSceneRejectsNonFiniteJointTargetThenRecoversWithoutPoseCorruption()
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
            var controlEvents = new List<UpperLimbControlEvent>();
            System.Action<UpperLimbMotionFrame> captureFrame = frame =>
            {
                if (frame.schemaVersion >= 4)
                    traceLines.Add(JsonUtility.ToJson(frame));
            };
            System.Action<UpperLimbControlEvent> captureEvent = controlEvent =>
            {
                controlEvents.Add(controlEvent);
                traceLines.Add(JsonUtility.ToJson(controlEvent));
            };
            controller.MotionFrameProduced += captureFrame;
            controller.ControlEventProduced += captureEvent;
            yield return null;

            UpperLimbJointAngles beforeRejectedInput = controller.LeftCurrent;
            Vector3 elbowBeforeRejectedInput = UpperLimbCoordinateFrames.WorldToBodyPosition(
                controller.bodySpace, body.leftElbow.position);
            Vector3 wristBeforeRejectedInput = UpperLimbCoordinateFrames.WorldToBodyPosition(
                controller.bodySpace, body.leftWrist.position);
            Quaternion upperArmBeforeRejectedInput = UpperLimbCoordinateFrames.WorldToBodyRotation(
                controller.bodySpace, body.leftUpperArm.rotation);
            Quaternion forearmBeforeRejectedInput = UpperLimbCoordinateFrames.WorldToBodyRotation(
                controller.bodySpace, body.leftElbow.rotation);
            float maximumElbowDriftM = 0f;
            float maximumWristDriftM = 0f;
            float maximumUpperArmRotationDriftDeg = 0f;
            float maximumForearmRotationDriftDeg = 0f;

            UpperLimbJointAngles invalidTarget = beforeRejectedInput;
            invalidTarget.shoulderFlexionDeg = float.NaN;
            bool invalidAccepted = controller.TrySetJointAngles(
                SeatedHandSide.Left, invalidTarget, out _, out _);

            bool remainedStableDuringRejection = true;
            for (int i = 0; i < 6; i++)
            {
                yield return null;
                float elbowDriftM = Vector3.Distance(elbowBeforeRejectedInput,
                    UpperLimbCoordinateFrames.WorldToBodyPosition(controller.bodySpace, body.leftElbow.position));
                float wristDriftM = Vector3.Distance(wristBeforeRejectedInput,
                    UpperLimbCoordinateFrames.WorldToBodyPosition(controller.bodySpace, body.leftWrist.position));
                float upperArmRotationDriftDeg = Quaternion.Angle(upperArmBeforeRejectedInput,
                    UpperLimbCoordinateFrames.WorldToBodyRotation(controller.bodySpace, body.leftUpperArm.rotation));
                float forearmRotationDriftDeg = Quaternion.Angle(forearmBeforeRejectedInput,
                    UpperLimbCoordinateFrames.WorldToBodyRotation(controller.bodySpace, body.leftElbow.rotation));
                maximumElbowDriftM = Mathf.Max(maximumElbowDriftM, elbowDriftM);
                maximumWristDriftM = Mathf.Max(maximumWristDriftM, wristDriftM);
                maximumUpperArmRotationDriftDeg = Mathf.Max(maximumUpperArmRotationDriftDeg,
                    upperArmRotationDriftDeg);
                maximumForearmRotationDriftDeg = Mathf.Max(maximumForearmRotationDriftDeg,
                    forearmRotationDriftDeg);
                remainedStableDuringRejection &=
                    elbowDriftM < 0.0001f && wristDriftM < 0.0001f &&
                    upperArmRotationDriftDeg < 0.01f && forearmRotationDriftDeg < 0.01f;
            }

            UpperLimbJointAngles validTarget = beforeRejectedInput;
            validTarget.shoulderFlexionDeg = 4f;
            bool validAccepted = controller.TrySetJointAngles(
                SeatedHandSide.Left, validTarget, out _, out _);

            UpperLimbMotionFrame recoveredFrame = default;
            bool recoveredAndSettled = false;
            for (int i = 0; i < 1200; i++)
            {
                yield return null;
                bool hasFrame = controller.TryGetMotionFrame(SeatedHandSide.Left, out recoveredFrame) &&
                    recoveredFrame.schemaVersion == 4 && recoveredFrame.hasKinematicReferencePose;
                recoveredAndSettled = hasFrame && IsSettled(recoveredFrame, validTarget);
                if (recoveredAndSettled) break;
            }

            controller.MotionFrameProduced -= captureFrame;
            controller.ControlEventProduced -= captureEvent;
            SaveTrace(traceLines, "evidence/R54/scene-recovery-v4.ndjson");

            int rejectedCount = 0;
            int recoveredCount = 0;
            float recoveredUpperArmRotationDeg = Quaternion.Angle(
                upperArmBeforeRejectedInput,
                UpperLimbCoordinateFrames.WorldToBodyRotation(controller.bodySpace, body.leftUpperArm.rotation));
            UpperLimbControlEvent rejectedEvent = default;
            UpperLimbControlEvent recoveredEvent = default;
            foreach (UpperLimbControlEvent controlEvent in controlEvents)
            {
                if (controlEvent.eventKind == UpperLimbControlEventKind.InputRejected)
                {
                    rejectedCount++;
                    rejectedEvent = controlEvent;
                }
                else if (controlEvent.eventKind == UpperLimbControlEventKind.InputRecovered)
                {
                    recoveredCount++;
                    recoveredEvent = controlEvent;
                }
            }

            SaveJson("evidence/R54/scene-recovery-runtime.json", new RecoveryEvidence
            {
                schemaVersion = 1,
                scene = ScenePath,
                provenance = "Simulated controller input; no measured participant or device input.",
                invalidInput = "left shoulderFlexionDeg = NaN",
                invalidTargetAccepted = invalidAccepted,
                poseStableDuringFaultHold = remainedStableDuringRejection,
                maximumElbowDriftM = maximumElbowDriftM,
                maximumWristDriftM = maximumWristDriftM,
                maximumUpperArmRotationDriftDeg = maximumUpperArmRotationDriftDeg,
                maximumForearmRotationDriftDeg = maximumForearmRotationDriftDeg,
                positionHoldToleranceM = 0.0001f,
                rotationHoldToleranceDeg = 0.01f,
                validRecoveryTargetShoulderFlexionDeg = validTarget.shoulderFlexionDeg,
                validTargetAccepted = validAccepted,
                recoveredAndSettled = recoveredAndSettled,
                recoveredFinalShoulderFlexionDeg = recoveredFrame.finalOutputAngles.shoulderFlexionDeg,
                recoveredUpperArmRotationDeltaDeg = recoveredUpperArmRotationDeg,
                admissionErrorCleared = string.IsNullOrEmpty(controller.LastAdmissionError),
                rejectedEventCount = rejectedCount,
                recoveredEventCount = recoveredCount,
                rejectionTimestampS = rejectedEvent.timestampS,
                recoveryTimestampS = recoveredEvent.timestampS,
                recoveryLatencyS = recoveredEvent.timestampS - rejectedEvent.timestampS,
                passed = !invalidAccepted && remainedStableDuringRejection && validAccepted &&
                    recoveredAndSettled && recoveredUpperArmRotationDeg > 0.5f &&
                    string.IsNullOrEmpty(controller.LastAdmissionError) &&
                    rejectedCount == 1 && recoveredCount == 1 &&
                    rejectedEvent.timestampS < recoveredEvent.timestampS
            });

            Assert.That(invalidAccepted, Is.False, "A NaN joint target was accepted.");
            Assert.That(remainedStableDuringRejection, Is.True,
                "A rejected target changed the actual left arm pose while input was faulted.");
            Assert.That(validAccepted, Is.True, controller.LastAdmissionError);
            Assert.That(recoveredAndSettled, Is.True,
                $"The valid post-rejection target did not settle; output={recoveredFrame.finalOutputAngles.shoulderFlexionDeg:F2}, " +
                $"target={validTarget.shoulderFlexionDeg:F2}, error='{controller.LastAdmissionError}'.");
            Assert.That(recoveredUpperArmRotationDeg, Is.GreaterThan(0.5f),
                "The accepted recovery target settled in telemetry but did not move the bound upper-arm bone.");
            Assert.That(controller.LastAdmissionError, Is.Empty,
                "The controller retained its prior rejection after accepting valid input.");
            Assert.That(rejectedCount, Is.EqualTo(1));
            Assert.That(recoveredCount, Is.EqualTo(1));
            Assert.That(rejectedEvent.side, Is.EqualTo(SeatedHandSide.Left));
            Assert.That(recoveredEvent.side, Is.EqualTo(SeatedHandSide.Left));
            Assert.That(rejectedEvent.accepted, Is.False);
            Assert.That(recoveredEvent.accepted, Is.True);
            Assert.That(double.IsNaN(rejectedEvent.timestampS) || double.IsInfinity(rejectedEvent.timestampS), Is.False);
            Assert.That(double.IsNaN(recoveredEvent.timestampS) || double.IsInfinity(recoveredEvent.timestampS), Is.False);
            Assert.That(recoveredEvent.timestampS, Is.GreaterThan(rejectedEvent.timestampS),
                "Recovery must be recorded after the rejected input.");
            Assert.That(traceLines.Count, Is.GreaterThan(0), "The recovery scene emitted no trace records.");
        }

        [UnityTest]
        public IEnumerator ActualSceneMeasuresCalibratedWristPalmSeamAfterBilateralMotion()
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

            UpperLimbJointAngles leftTarget = controller.LeftCurrent;
            UpperLimbJointAngles rightTarget = controller.RightCurrent;
            leftTarget.shoulderFlexionDeg = 8f;
            rightTarget.shoulderFlexionDeg = 8f;
            bool commandAccepted = controller.TrySetBilateralJointAngles(
                leftTarget, rightTarget, out _, out _);

            bool bothSettled = false;
            UpperLimbMotionFrame leftFrame = default;
            UpperLimbMotionFrame rightFrame = default;
            for (int i = 0; commandAccepted && i < 1200; i++)
            {
                yield return null;
                bool hasLeft = controller.TryGetMotionFrame(SeatedHandSide.Left, out leftFrame) &&
                    leftFrame.schemaVersion == 4 && leftFrame.hasKinematicReferencePose;
                bool hasRight = controller.TryGetMotionFrame(SeatedHandSide.Right, out rightFrame) &&
                    rightFrame.schemaVersion == 4 && rightFrame.hasKinematicReferencePose;
                bothSettled = hasLeft && hasRight && IsSettled(leftFrame, leftTarget) &&
                    IsSettled(rightFrame, rightTarget);
                if (bothSettled) break;
            }

            var evidence = new WristPalmPairEvidence
            {
                schemaVersion = 1,
                scene = ScenePath,
                provenance = "Simulated controller targets; no measured participant or device input.",
                positionalToleranceSource = "The serialized ElenaWristAligner tolerance on each actual hand instance.",
                rotationalToleranceSource = "10 degrees, matching the existing GLM-H06-021 MeasureAlignerChain software regression; not a clinical threshold.",
                bilateralTargetsAccepted = commandAccepted,
                bilateralTargetsSettled = bothSettled
            };
            if (commandAccepted && bothSettled)
            {
                evidence.left = MeasureWristPalmSeam(body, SeatedHandSide.Left);
                evidence.right = MeasureWristPalmSeam(body, SeatedHandSide.Right);
            }
            evidence.passed = commandAccepted && bothSettled && evidence.left != null &&
                evidence.right != null && evidence.left.passed && evidence.right.passed;
            SaveJson("evidence/R54/wrist-palm-seam-runtime.json", evidence);

            Assert.That(commandAccepted, Is.True, controller.LastAdmissionError);
            Assert.That(bothSettled, Is.True, "Both bilateral shoulder-flexion targets must settle before seam measurement.");
            Assert.That(evidence.left, Is.Not.Null, "No calibrated Elena wrist aligner was found for the left hand.");
            Assert.That(evidence.right, Is.Not.Null, "No calibrated Elena wrist aligner was found for the right hand.");
            Assert.That(evidence.left.passed, Is.True,
                evidence.left.code + " " + evidence.left.detail);
            Assert.That(evidence.right.passed, Is.True,
                evidence.right.code + " " + evidence.right.detail);
        }

        static void SaveTrace(List<string> traceLines)
        {
            SaveTrace(traceLines, "evidence/R54/scene-bilateral-motion-v4.ndjson");
        }

        static void SaveTrace(List<string> traceLines, string relativePath)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string tracePath = Path.Combine(projectRoot,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(tracePath));
            File.WriteAllLines(tracePath, traceLines);
        }

        static void SaveJson(string relativePath, object value)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string path = Path.Combine(projectRoot,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(value, true));
        }

        static string CaptureExternalBodyView(
            BilateralUpperLimbController controller, string sideName)
        {
            Assert.That(controller && controller.bodyController, Is.True);
            Transform bodySpace = controller.bodySpace
                ? controller.bodySpace : controller.bodyController.transform;
            Renderer[] renderers = controller.bodyController.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            Bounds subjectBounds = default;
            foreach (Renderer subjectRenderer in renderers)
            {
                if (!subjectRenderer || !subjectRenderer.enabled)
                    continue;
                if (!hasBounds)
                {
                    subjectBounds = subjectRenderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    subjectBounds.Encapsulate(subjectRenderer.bounds);
                }
            }
            Assert.That(hasBounds, Is.True,
                "The saved Game04 body produced no visible renderer bounds.");

            const int width = 1280;
            const int height = 720;
            var cameraObject = new GameObject("B7 shared-core evidence camera");
            var lightObject = new GameObject("B7 shared-core evidence light");
            Camera camera = cameraObject.AddComponent<Camera>();
            Light light = lightObject.AddComponent<Light>();
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                Vector3 viewCenter = subjectBounds.center - bodySpace.up * 0.12f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.08f, 0.10f, 0.14f, 1f);
                camera.fieldOfView = 40f;
                camera.aspect = width / (float)height;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 20f;
                camera.cullingMask = ~0;
                camera.targetTexture = renderTexture;
                camera.transform.position = viewCenter + bodySpace.forward * 3.2f + bodySpace.up * 0.15f;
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
                    "The diagnostic camera rendered only its clear color.");

                const string relativeDirectory = "evidence/B7/shared-core-r2/visuals";
                string projectRoot = Directory.GetParent(Application.dataPath).FullName;
                string directory = Path.Combine(projectRoot,
                    relativeDirectory.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(directory);
                string fileName = "game04-" + sideName + "-cross-midline.png";
                string path = Path.Combine(directory, fileName);
                File.WriteAllBytes(path, image.EncodeToPNG());
                return relativeDirectory + "/" + fileName;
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

        static WristPalmSeamEvidence MeasureWristPalmSeam(
            FullBodyPoseController body, SeatedHandSide side)
        {
            if (!body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry))
                return new WristPalmSeamEvidence { side = side.ToString(), code = "INVALID_GEOMETRY" };

            ElenaWristAligner aligner = null;
            foreach (ElenaWristAligner candidate in body.GetComponentsInChildren<ElenaWristAligner>(true))
                if (candidate && candidate.isLeft == (side == SeatedHandSide.Left))
                {
                    aligner = candidate;
                    break;
                }
            if (!aligner)
                return new WristPalmSeamEvidence { side = side.ToString(), code = "MISSING_ALIGNER" };

            Transform wrist = side == SeatedHandSide.Left ? body.leftWrist : body.rightWrist;
            string suffix = side == SeatedHandSide.Left ? "_l" : "_r";
            Transform bodyMiddle = FindExact(wrist, "middle_01" + suffix);
            Transform bodyIndex = FindExact(wrist, "index_01" + suffix);
            Transform handLandmark = FindFirstExact(aligner.transform,
                side == SeatedHandSide.Left ? "hand.L_02" : "hand.R_02",
                side == SeatedHandSide.Left ? "hand.R_02" : "hand.L_02");
            Transform handMiddle = FindExact(aligner.transform, "middle_01.R_025");
            Transform handIndex = FindExact(aligner.transform, "index_01.R_017");
            if (!wrist || !bodyMiddle || !bodyIndex || !handLandmark || !handMiddle || !handIndex)
                return new WristPalmSeamEvidence { side = side.ToString(), code = "MISSING_CALIBRATION_LANDMARK" };

            Transform bodySpace = body.bodySpace ? body.bodySpace : body.transform;
            Vector3 measuredWristBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, wrist.position);
            bool solverAccepted = SeatedArmSolver.TrySolve(
                geometry.shoulderPositionBodyM, measuredWristBodyM,
                geometry.upperArmLengthM, geometry.forearmLengthM,
                side, geometry.stableElbowPoleBody, out SeatedArmSolver.Solution solution) &&
                solution.IsValid && solution.IsReachable;
            if (!solverAccepted)
                return new WristPalmSeamEvidence
                {
                    side = side.ToString(),
                    code = "SOLVER_REFUSED",
                    upperArmLengthM = geometry.upperArmLengthM,
                    forearmLengthM = geometry.forearmLengthM,
                    measuredWristWorldM = wrist.position,
                    shoulderPositionBodyM = geometry.shoulderPositionBodyM,
                    measuredWristBodyM = measuredWristBodyM
                };

            float positionalToleranceM = aligner.toleranceMeters;
            const float rotationalToleranceDeg = 10f;
            bool alignerAccepted = aligner.AlignNow();
            Quaternion expectedPalmFrame = WristArmInvariantHarness.PalmFrame(
                wrist.position, bodyMiddle.position, bodyIndex.position);
            Quaternion measuredPalmFrame = WristArmInvariantHarness.PalmFrame(
                handLandmark.position, handMiddle.position, handIndex.position);
            Vector3 solvedWristWorldM = UpperLimbCoordinateFrames.BodyToWorldPosition(
                bodySpace, solution.SolvedWristPositionMeters);
            float positionalResidualM = Vector3.Distance(handLandmark.position, solvedWristWorldM);
            float rotationalResidualDeg = WristArmInvariantHarness.QuaternionAngleDeg(
                expectedPalmFrame, measuredPalmFrame);
            bool positionalOk = positionalResidualM <= positionalToleranceM;
            bool rotationalOk = rotationalResidualDeg <= rotationalToleranceDeg;
            bool passed = alignerAccepted && positionalOk && rotationalOk;
            string code = !alignerAccepted ? WristArmInvariantHarness.AlignerRefused :
                !positionalOk ? WristArmInvariantHarness.SeamDiscontinuous :
                !rotationalOk ? WristArmInvariantHarness.RotationalSeamExceeded : WristArmInvariantHarness.Ok;
            string detail = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "actual aligner chain: positional seam {0:0.0000} m (tol {1:0.0000} m), rotational seam {2:0.00} deg (tol {3:0.00} deg)",
                positionalResidualM, positionalToleranceM, rotationalResidualDeg, rotationalToleranceDeg);

            return new WristPalmSeamEvidence
            {
                side = side.ToString(),
                passed = passed,
                code = code,
                detail = detail,
                alignerAccepted = alignerAccepted,
                solverAccepted = solverAccepted,
                positionalResidualM = positionalResidualM,
                rotationalResidualDeg = rotationalResidualDeg,
                positionalToleranceM = positionalToleranceM,
                rotationalToleranceDeg = rotationalToleranceDeg,
                upperArmLengthM = geometry.upperArmLengthM,
                forearmLengthM = geometry.forearmLengthM,
                measuredWristWorldM = wrist.position,
                fittedPalmLandmarkWorldM = handLandmark.position,
                shoulderPositionBodyM = geometry.shoulderPositionBodyM,
                measuredWristBodyM = measuredWristBodyM,
                solvedWristBodyM = solution.SolvedWristPositionMeters
            };
        }

        static Transform FindExact(Transform root, string exactName)
        {
            if (!root) return null;
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == exactName) return child;
            return null;
        }

        static Transform FindFirstExact(Transform root, string firstName, string fallbackName)
        {
            Transform found = FindExact(root, firstName);
            return found ? found : FindExact(root, fallbackName);
        }

        [System.Serializable]
        sealed class WristPalmPairEvidence
        {
            public int schemaVersion;
            public string scene;
            public string provenance;
            public string positionalToleranceSource;
            public string rotationalToleranceSource;
            public bool bilateralTargetsAccepted;
            public bool bilateralTargetsSettled;
            public bool passed;
            public WristPalmSeamEvidence left;
            public WristPalmSeamEvidence right;
        }

        [System.Serializable]
        sealed class WristPalmSeamEvidence
        {
            public string side;
            public bool passed;
            public string code;
            public string detail;
            public bool solverAccepted;
            public bool alignerAccepted;
            public float positionalResidualM;
            public float rotationalResidualDeg;
            public float positionalToleranceM;
            public float rotationalToleranceDeg;
            public float upperArmLengthM;
            public float forearmLengthM;
            public Vector3 measuredWristWorldM;
            public Vector3 fittedPalmLandmarkWorldM;
            public Vector3 shoulderPositionBodyM;
            public Vector3 measuredWristBodyM;
            public Vector3 solvedWristBodyM;
        }

        [System.Serializable]
        sealed class RecoveryEvidence
        {
            public int schemaVersion;
            public string scene;
            public string provenance;
            public string invalidInput;
            public bool invalidTargetAccepted;
            public bool poseStableDuringFaultHold;
            public float maximumElbowDriftM;
            public float maximumWristDriftM;
            public float maximumUpperArmRotationDriftDeg;
            public float maximumForearmRotationDriftDeg;
            public float positionHoldToleranceM;
            public float rotationHoldToleranceDeg;
            public float validRecoveryTargetShoulderFlexionDeg;
            public bool validTargetAccepted;
            public bool recoveredAndSettled;
            public float recoveredFinalShoulderFlexionDeg;
            public float recoveredUpperArmRotationDeltaDeg;
            public bool admissionErrorCleared;
            public int rejectedEventCount;
            public int recoveredEventCount;
            public double rejectionTimestampS;
            public double recoveryTimestampS;
            public double recoveryLatencyS;
            public bool passed;
        }

        [System.Serializable]
        sealed class MidlineCrossingEvidence
        {
            public int schemaVersion;
            public string scene;
            public string side;
            public string provenance;
            public string targetReferenceFrame;
            public float singularRadialBandM;
            public Vector3 initialWristBodyM;
            public float finalTargetXBodyM;
            public Vector3 finalActualWristBodyM;
            public bool startsOnOwnSide;
            public bool actualWristCrossedMidline;
            public bool finalActualOnOppositeSide;
            public int commandCount;
            public int acceptedCommandCount;
            public int settledCommandCount;
            public int elbowBranchFlipCount;
            public int singularElbowRadialSampleCount;
            public int nonMonotonicSettledTimestampCount;
            public float minimumElbowRadialMagnitudeM;
            public float minimumConsecutiveElbowRadialDot;
            public float maximumElbowRadialStepDeg;
            public float maximumActualToReachableEndpointResidualM;
            public float maximumActualToRequestedTargetResidualM;
            public float maximumActualToFkWristResidualM;
            public float maximumAbsoluteUpperArmLengthDriftM;
            public float maximumAbsoluteForearmLengthDriftM;
            public float maximumOppositeSidePositionDriftM;
            public float maximumOppositeSideRotationDriftDeg;
            public float maximumActualWristOrientationErrorDeg;
            public float expectedOtherSidePositionHoldM;
            public float expectedOtherSideRotationHoldDeg;
            public float expectedActualToFkMaximumM;
            public float expectedSegmentLengthMaximumDriftM;
            public float expectedReachableEndpointResidualM;
            public float expectedRequestedTargetResidualM;
            public float expectedWristOrientationResidualDeg;
            public bool oppositeSideStayedFixed;
            public int collisionPenetrationWaypointCount;
            public int clampedWaypointCount;
            public bool passed;
            public string failureReason;
            public string runtimeScreenshotPath;
            public List<MidlineWaypointEvidence> waypoints = new List<MidlineWaypointEvidence>();
        }

        [System.Serializable]
        sealed class MidlineWaypointEvidence
        {
            public int waypointIndex;
            public UpperLimbJointAngles plannedJointAngles;
            public UpperLimbJointAngles acceptedJointAngles;
            public Vector3 requestedWristBodyM;
            public bool commandAccepted;
            public string commandMode;
            public bool wasClamped;
            public bool settled;
            public double timestampS;
            public long revision;
            public UpperLimbJointAngles finalOutputAngles;
            public UpperLimbJointAngles jointVelocityDegS;
            public Vector3 currentWristBodyM;
            public float framePositionResidualM;
            public string collisionStatus;
            public float collisionMinimumClearanceM;
            public bool isJointLimited;
            public Vector3 shoulderBodyM;
            public Vector3 elbowBodyM;
            public Vector3 actualWristBodyM;
            public float elbowRadialMagnitudeM;
            public float elbowRadialStepDeg;
            public float actualToReachableEndpointResidualM;
            public float actualToRequestedTargetResidualM;
            public float actualToFkWristResidualM;
            public float measuredUpperArmLengthM;
            public float measuredForearmLengthM;
            public float upperArmLengthDriftM;
            public float forearmLengthDriftM;
            public float actualWristOrientationErrorDeg;
            public float oppositeElbowDriftM;
            public float oppositeWristDriftM;
            public float oppositeUpperRotationDriftDeg;
            public float oppositeForearmRotationDriftDeg;
        }

        static void AssertVectorClose(Vector3 expected, Vector3 actual, float toleranceMeters)
        {
            Assert.That(Vector3.Distance(expected, actual), Is.LessThanOrEqualTo(toleranceMeters));
        }

        static float[] SampleRange(UpperLimbAngleRange range, float current) => new[]
        {
            range.minDeg,
            Mathf.Lerp(range.minDeg, range.maxDeg, 0.25f),
            Mathf.Lerp(range.minDeg, range.maxDeg, 0.5f),
            Mathf.Lerp(range.minDeg, range.maxDeg, 0.75f),
            range.maxDeg,
            current
        };

        static UpperLimbJointAngles InterpolateJointAngles(
            UpperLimbJointAngles start, UpperLimbJointAngles target, float fraction)
        {
            UpperLimbJointAngles result = start;
            for (int i = 0; i < 10; i++)
                result = result.With(i, Mathf.Lerp(start.Get(i), target.Get(i), fraction));
            return result;
        }

        static float MeasureElbowRadial(UpperLimbKinematicPose pose)
        {
            Vector3 reach = pose.wristPositionBodyM - pose.shoulderPositionBodyM;
            if (reach.sqrMagnitude <= 0.000001f)
                return 0f;
            reach.Normalize();
            return Vector3.ProjectOnPlane(
                pose.elbowPositionBodyM - pose.shoulderPositionBodyM, reach).magnitude;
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
