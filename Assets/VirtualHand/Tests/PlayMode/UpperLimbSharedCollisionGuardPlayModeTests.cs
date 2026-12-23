using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Rig;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// Exercises the Game04 adapter against its configured metric capsule proxy.
    /// The proxy is geometric evidence only and does not represent tissue contact.
    /// </summary>
    public sealed class UpperLimbSharedCollisionGuardPlayModeTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const string EvidencePath = "evidence/ARM-ONLY-R1/game04-collision-path-runtime.json";
        const string InterArmEvidencePath = "evidence/ARM-ONLY-R1/game04-interarm-crossing-runtime.json";
        static readonly float[] CandidateDeltas = { -60f, -45f, -30f, -15f, 15f, 30f, 45f, 60f };
        static readonly float[] CrossingDeltas = { -120f, -90f, -60f, -45f, -30f, -15f, 15f, 30f, 45f, 60f, 90f, 120f };

        [UnityTest]
        public IEnumerator SharedGuardLimitsUnsafeBilateralPathsAndReleasesWhenTargetsRecover()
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
            Assert.That(controller, Is.Not.Null, "The saved Game04 arm lab has no bilateral arm adapter.");
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);
            Assert.That(controller.preventProxyPenetration, Is.True,
                "The test requires Game04's geometric proxy guard to be enabled.");
            Assert.That(controller.CollisionGuardUnavailable, Is.False,
                "The saved arm lab must provide valid trunk anchors and calibrated arm geometry.");

            FullBodyPoseController body = controller.bodyController;
            Assert.That(body, Is.Not.Null);
            Transform bodyAnchor = controller.bodySpace ? controller.bodySpace : body.transform;
            Transform bodySpace = controller.bodySpace ? controller.bodySpace : body.transform;
            Vector3 anchorPosition = bodyAnchor.position;
            Quaternion anchorRotation = bodyAnchor.rotation;
            var events = new List<UpperLimbControlEvent>();
            var report = new CollisionPathRuntimeReport
            {
                evidenceType = "Unity simulated Game04 bilateral arm collision-path readback",
                collisionModel = UpperLimbCollisionEvaluator.ModelId,
                collisionAuthority = "metric geometric capsule proxy only; not Unity physics and not tissue contact",
                simulatedSoftwareOnly = true,
                scene = ScenePath
            };
            controller.ControlEventProduced += events.Add;

            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                UpperLimbJointAngles startLeft = controller.LeftCurrent;
                UpperLimbJointAngles startRight = controller.RightCurrent;
                SeatedHandSide otherSide = side == SeatedHandSide.Left
                    ? SeatedHandSide.Right : SeatedHandSide.Left;
                Transform otherWrist = otherSide == SeatedHandSide.Left
                    ? body.leftWrist : body.rightWrist;
                Vector3 otherWristStart = otherWrist.position;
                Transform upperArm = side == SeatedHandSide.Left
                    ? body.leftUpperArm : body.rightUpperArm;
                Transform elbow = side == SeatedHandSide.Left
                    ? body.leftElbow : body.rightElbow;
                Transform wrist = side == SeatedHandSide.Left
                    ? body.leftWrist : body.rightWrist;

                Assert.That(body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry armGeometry), Is.True);
                var continuity = new WristArmContinuity(
                    armGeometry.forearmLengthM, armGeometry.upperArmLengthM);
                var invariantHarness = new WristArmInvariantHarness();
                Assert.That(body.TryGetUpperLimbGeometry(otherSide, out UpperLimbArmGeometry otherGeometry), Is.True);
                Assert.That(UpperLimbKinematics.TryForward(armGeometry,
                    side == SeatedHandSide.Left ? startLeft : startRight,
                    controller.romProfile, out UpperLimbKinematicPose startArmPose, out _), Is.True);
                Assert.That(UpperLimbKinematics.TryForward(otherGeometry,
                    otherSide == SeatedHandSide.Left ? startLeft : startRight,
                    controller.romProfile, out UpperLimbKinematicPose startOtherPose, out _), Is.True);

                UpperLimbCollisionEvaluation baseline = EvaluateProxy(
                    controller, startArmPose, startOtherPose);
                Assert.That(baseline.IsEvaluated, Is.True);
                Assert.That(baseline.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration),
                    "The test must begin from a proxy-safe pose.");
                Assert.That(TryFindNearestPenetratingTarget(
                    controller, side, armGeometry,
                    side == SeatedHandSide.Left ? startLeft : startRight,
                    startOtherPose, out UpperLimbJointAngles unsafeTarget,
                    out UpperLimbCollisionEvaluation unsafeEvaluation,
                    out float targetJointDistanceDeg), Is.True,
                    side + " had no reachable penetration sample in the arm ROM scan.");
                Assert.That(unsafeEvaluation.status,
                    Is.EqualTo(UpperLimbCollisionStatus.Penetration));
                Assert.That(unsafeTarget.IsFinite, Is.True);

                int eventStartIndex = events.Count;
                Assert.That(controller.TrySetJointAngles(side, unsafeTarget,
                    out UpperLimbJointAngles accepted, out bool wasClamped), Is.True,
                    controller.LastAdmissionError);
                Assert.That(wasClamped, Is.False);
                Assert.That(accepted.ApproximatelyEquals(unsafeTarget, 0.001f), Is.True);

                bool sawLimitEvent = false;
                float minimumObservedClearanceM = float.PositiveInfinity;
                float maximumFkWristResidualM = 0f;
                float maximumSegmentLengthErrorM = 0f;
                float maximumOppositeWristDriftM = 0f;
                float maximumElbowInteriorAngleDeg = 0f;
                int continuityReadbackCount = 0;
                UpperLimbMotionFrame limitedFrame = default;
                for (int i = 0; i < 120; i++)
                {
                    yield return null;
                    for (int eventIndex = eventStartIndex; eventIndex < events.Count; eventIndex++)
                        sawLimitEvent |= events[eventIndex].eventKind == UpperLimbControlEventKind.CollisionMotionLimited &&
                                         events[eventIndex].side == side;

                    if (controller.TryGetMotionFrame(side, out UpperLimbMotionFrame frame))
                    {
                        limitedFrame = frame;
                        Assert.That(frame.hasCollisionEvaluation, Is.True);
                        Assert.That(frame.collisionEvaluationModel,
                            Is.EqualTo(UpperLimbCollisionEvaluator.ModelId));
                        Assert.That(frame.collisionStatus,
                            Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration),
                            side + " crossed the configured proxy penetration threshold.");
                        minimumObservedClearanceM = Mathf.Min(
                            minimumObservedClearanceM, frame.collisionMinimumClearanceM);
                        if (frame.hasKinematicReferencePose)
                        {
                            Vector3 shoulderBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                                bodySpace, upperArm.position);
                            Vector3 elbowBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                                bodySpace, elbow.position);
                            Vector3 wristBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                                bodySpace, wrist.position);
                            maximumFkWristResidualM = Mathf.Max(maximumFkWristResidualM,
                                Vector3.Distance(frame.wristPositionBodyM,
                                    frame.kinematicWristPositionBodyM));
                            maximumSegmentLengthErrorM = Mathf.Max(maximumSegmentLengthErrorM,
                                Mathf.Abs(Vector3.Distance(upperArm.position, elbow.position) -
                                    armGeometry.upperArmLengthM),
                                Mathf.Abs(Vector3.Distance(elbow.position, wrist.position) -
                                    armGeometry.forearmLengthM));

                            WristArmContinuity.Evaluation continuityResult = continuity.Evaluate(
                                shoulderBodyM, elbowBodyM, wristBodyM);
                            Assert.That(continuityResult.Verdict,
                                Is.EqualTo(WristArmContinuity.Verdict.Continuous),
                                side + " actual bone readback failed WristArmContinuity: " +
                                continuityResult.Verdict);
                            maximumElbowInteriorAngleDeg = Mathf.Max(maximumElbowInteriorAngleDeg,
                                continuityResult.ElbowInteriorAngleDegrees);
                            Assert.That(UpperLimbKinematics.TryForward(armGeometry,
                                frame.finalOutputAngles, controller.romProfile,
                                out UpperLimbKinematicPose readbackReference, out _), Is.True);
                            Vector3 bendNormal = Vector3.Cross(
                                elbowBodyM - shoulderBodyM, wristBodyM - elbowBodyM);
                            if (bendNormal.sqrMagnitude < 1e-10f)
                                bendNormal = side == SeatedHandSide.Left ? Vector3.left : Vector3.right;
                            WristArmInvariantHarness.Verdict invariantResult = invariantHarness.Push(
                                new WristArmInvariantHarness.Frame
                                {
                                    Shoulder = shoulderBodyM,
                                    Elbow = elbowBodyM,
                                    Wrist = wristBodyM,
                                    SolvedWrist = readbackReference.wristPositionBodyM,
                                    BendNormal = bendNormal.normalized,
                                    LeftHanded = side == SeatedHandSide.Left
                                });
                            Assert.That(invariantResult.Ok, Is.True,
                                side + " actual bone readback failed WristArmInvariantHarness: " +
                                invariantResult.Code + " " + invariantResult.Detail);
                            continuityReadbackCount++;
                        }
                    }
                    maximumOppositeWristDriftM = Mathf.Max(maximumOppositeWristDriftM,
                        Vector3.Distance(otherWristStart, otherWrist.position));
                    Assert.That(controller.CollisionGuardUnavailable, Is.False);
                    Assert.That(Vector3.Distance(anchorPosition, bodyAnchor.position), Is.LessThan(0.001f));
                }
                Assert.That(sawLimitEvent, Is.True,
                    side + " unsafe goal did not emit CollisionMotionLimited.");
                Assert.That(controller.CollisionMotionLimited, Is.True);
                Assert.That(limitedFrame.finalOutputAngles.ApproximatelyEquals(unsafeTarget, 0.01f), Is.False,
                    "The actual arm pose must stop short of the unsafe requested target.");
                Assert.That(minimumObservedClearanceM,
                    Is.GreaterThanOrEqualTo(-controller.collisionPenetrationToleranceM - 0.0001f));
                Assert.That(continuityReadbackCount, Is.GreaterThan(0));
                Assert.That(invariantHarness.FrameCount, Is.EqualTo(continuityReadbackCount));

                UpperLimbJointAngles safeRecoveryTarget = side == SeatedHandSide.Left
                    ? controller.LeftCurrent : controller.RightCurrent;
                Assert.That(controller.TrySetJointAngles(side, safeRecoveryTarget,
                    out _, out _), Is.True, controller.LastAdmissionError);
                bool sawReleaseEvent = false;
                for (int i = 0; i < 60 && !sawReleaseEvent; i++)
                {
                    yield return null;
                    for (int eventIndex = eventStartIndex; eventIndex < events.Count; eventIndex++)
                        sawReleaseEvent |= events[eventIndex].eventKind == UpperLimbControlEventKind.CollisionMotionReleased &&
                                           events[eventIndex].side == side;
                    Assert.That(controller.TryGetMotionFrame(side, out UpperLimbMotionFrame frame), Is.True);
                    Assert.That(frame.collisionStatus,
                        Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                }
                Assert.That(sawReleaseEvent, Is.True,
                    side + " safe target did not release the collision-limited state.");
                Assert.That(controller.CollisionMotionLimited, Is.False);

                report.sides.Add(new CollisionSideRuntimeResult
                {
                    side = side.ToString(),
                    startingClearanceM = baseline.minimumClearanceM,
                    unsafeTargetClearanceM = unsafeEvaluation.minimumClearanceM,
                    unsafeTargetJointDistanceDeg = targetJointDistanceDeg,
                    minimumObservedClearanceM = minimumObservedClearanceM,
                    collisionLimitedEventObserved = sawLimitEvent,
                    collisionReleasedEventObserved = sawReleaseEvent,
                    maximumFkWristResidualM = maximumFkWristResidualM,
                    maximumSegmentLengthErrorM = maximumSegmentLengthErrorM,
                    maximumElbowInteriorAngleDeg = maximumElbowInteriorAngleDeg,
                    continuityReadbackCount = continuityReadbackCount,
                    wristArmContinuityPassed = true,
                    wristArmInvariantHarnessPassed = true,
                    maximumOppositeWristDriftM = maximumOppositeWristDriftM,
                    finalCollisionStatus = limitedFrame.collisionStatus.ToString()
                });
                Assert.That(maximumOppositeWristDriftM, Is.LessThan(0.001f),
                    side + " collision limiting moved the opposite wrist.");
            }

            controller.ControlEventProduced -= events.Add;
            report.staticAnchorPositionDriftM = Vector3.Distance(anchorPosition, bodyAnchor.position);
            report.staticAnchorRotationDriftDeg = Quaternion.Angle(anchorRotation, bodyAnchor.rotation);
            Assert.That(report.staticAnchorPositionDriftM, Is.LessThan(0.001f));
            Assert.That(report.staticAnchorRotationDriftDeg, Is.LessThan(0.05f));
            WriteReport(report);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SharedGuardBlocksInterArmOnlyMidlineCrossingAndRecovers()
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
            Assert.That(controller, Is.Not.Null);
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);
            Assert.That(controller.preventProxyPenetration, Is.True);
            controller.maximumJointSpeedDegPerSecond = 1000f;
            controller.maximumJointAccelerationDegPerSecondSquared = 10000f;

            FullBodyPoseController body = controller.bodyController;
            Transform bodySpace = controller.bodySpace ? controller.bodySpace : body.transform;
            Vector3 anchorPosition = bodySpace.position;
            Quaternion anchorRotation = bodySpace.rotation;
            Transform leftWrist = body.leftWrist;
            Transform rightWrist = body.rightWrist;
            Vector3 leftWristStart = leftWrist.position;
            Vector3 rightWristStart = rightWrist.position;

            var lowerProxy = new GameObject("Inter-arm test: remote trunk proxy lower landmark");
            var upperProxy = new GameObject("Inter-arm test: remote trunk proxy upper landmark");
            lowerProxy.transform.position = bodySpace.position + bodySpace.rotation * new Vector3(6f, -0.5f, 0f);
            upperProxy.transform.position = bodySpace.position + bodySpace.rotation * new Vector3(6f, 1.5f, 0f);
            controller.trunkCollisionLower = lowerProxy.transform;
            controller.trunkCollisionUpper = upperProxy.transform;
            yield return null;
            Assert.That(controller.CollisionGuardUnavailable, Is.False);

            SeatedHandSide activeSide = SeatedHandSide.Left;
            SeatedHandSide oppositeSide = SeatedHandSide.Right;
            UpperLimbArmGeometry activeGeometry = default;
            UpperLimbArmGeometry oppositeGeometry = default;
            UpperLimbJointAngles startAngles = default;
            UpperLimbJointAngles oppositeStartAngles = default;
            UpperLimbJointAngles targetAngles = default;
            UpperLimbKinematicPose targetPose = default;
            UpperLimbCollisionEvaluation firstInterArmHit = UpperLimbCollisionEvaluation.NotEvaluated;
            float firstInterArmHitFraction = 0f;
            float targetDistanceDeg = float.PositiveInfinity;
            bool targetFound = false;

            foreach (SeatedHandSide candidateSide in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                SeatedHandSide candidateOpposite = candidateSide == SeatedHandSide.Left
                    ? SeatedHandSide.Right : SeatedHandSide.Left;
                UpperLimbJointAngles candidateStart = candidateSide == SeatedHandSide.Left
                    ? controller.LeftCurrent : controller.RightCurrent;
                UpperLimbJointAngles candidateOppositeStart = candidateOpposite == SeatedHandSide.Left
                    ? controller.LeftCurrent : controller.RightCurrent;
                Assert.That(body.TryGetUpperLimbGeometry(candidateSide, out UpperLimbArmGeometry candidateGeometry), Is.True);
                Assert.That(body.TryGetUpperLimbGeometry(candidateOpposite, out UpperLimbArmGeometry candidateOppositeGeometry), Is.True);
                Assert.That(UpperLimbKinematics.TryForward(candidateGeometry, candidateStart,
                    controller.romProfile, out UpperLimbKinematicPose candidateStartPose, out _), Is.True);
                Assert.That(UpperLimbKinematics.TryForward(candidateOppositeGeometry, candidateOppositeStart,
                    controller.romProfile, out UpperLimbKinematicPose candidateOppositePose, out _), Is.True);

                UpperLimbCollisionEvaluation baseline = EvaluateProxy(
                    controller, candidateStartPose, candidateOppositePose);
                Assert.That(baseline.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration),
                    "The inter-arm crossing test must begin from a proxy-safe pair of arm poses.");
                Assert.That(TryFindInterArmCrossingTarget(controller, candidateSide,
                    candidateGeometry, candidateStart, candidateOppositePose,
                    out UpperLimbJointAngles candidateTarget,
                    out UpperLimbKinematicPose candidateTargetPose,
                    out UpperLimbCollisionEvaluation candidateHit,
                    out float candidateHitFraction,
                    out float candidateDistance), Is.True,
                    "No reachable midline-crossing path collided with the opposite arm while remaining clear of the remote trunk proxy.");

                activeSide = candidateSide;
                oppositeSide = candidateOpposite;
                activeGeometry = candidateGeometry;
                oppositeGeometry = candidateOppositeGeometry;
                startAngles = candidateStart;
                oppositeStartAngles = candidateOppositeStart;
                targetAngles = candidateTarget;
                targetPose = candidateTargetPose;
                firstInterArmHit = candidateHit;
                firstInterArmHitFraction = candidateHitFraction;
                targetDistanceDeg = candidateDistance;
                targetFound = true;
                break;
            }
            Assert.That(targetFound, Is.True);
            Assert.That(firstInterArmHit.status, Is.EqualTo(UpperLimbCollisionStatus.Penetration));
            Assert.That(firstInterArmHit.evaluatedOppositeArm, Is.True);

            var evidence = new InterArmCrossingRuntimeEvidence
            {
                evidenceType = "Unity simulated Game04 inter-arm midline crossing guard readback",
                armScope = "bilateral arms only; bodySpace remains a static reference",
                collisionModel = UpperLimbCollisionEvaluator.ModelId,
                collisionAuthority = "metric geometric arm capsules only; remote trunk proxy isolates inter-arm clearance; not Unity physics or tissue contact",
                simulatedSoftwareOnly = true,
                activeSide = activeSide.ToString(),
                targetWristBodyM = targetPose.wristPositionBodyM,
                targetJointAnglesDeg = ToJointArray(targetAngles),
                targetCrossesBodyMidline = Mathf.Sign(targetPose.wristPositionBodyM.x) !=
                    Mathf.Sign(targetPose.shoulderPositionBodyM.x),
                requestedPathFirstInterArmHitFraction = firstInterArmHitFraction,
                requestedPathFirstInterArmClearanceM = firstInterArmHit.minimumClearanceM,
                requestedPathFirstInterArmStatus = firstInterArmHit.status.ToString(),
                targetJointDistanceDeg = targetDistanceDeg,
                remoteTrunkProxyLowerBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, lowerProxy.transform.position),
                remoteTrunkProxyUpperBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, upperProxy.transform.position)
            };
            Assert.That(evidence.targetCrossesBodyMidline, Is.True,
                "The selected arm-only target must place its wrist across the body's X=0 midline.");

            var events = new List<UpperLimbControlEvent>();
            controller.ControlEventProduced += events.Add;
            int eventStartIndex = events.Count;
            Assert.That(controller.TrySetJointAngles(activeSide, targetAngles,
                out UpperLimbJointAngles accepted, out bool wasClamped), Is.True,
                controller.LastAdmissionError);
            Assert.That(wasClamped, Is.False);
            Assert.That(accepted.ApproximatelyEquals(targetAngles, 0.001f), Is.True);

            Transform activeWrist = activeSide == SeatedHandSide.Left ? leftWrist : rightWrist;
            Transform oppositeWrist = oppositeSide == SeatedHandSide.Left ? leftWrist : rightWrist;
            Vector3 oppositeWristStart = oppositeWrist.position;
            bool sawLimited = false;
            int stableSamples = 0;
            UpperLimbJointAngles previousAngles = startAngles;
            for (int i = 0; i < 360; i++)
            {
                yield return null;
                for (int eventIndex = eventStartIndex; eventIndex < events.Count; eventIndex++)
                    sawLimited |= events[eventIndex].eventKind == UpperLimbControlEventKind.CollisionMotionLimited &&
                                  events[eventIndex].side == activeSide;

                Assert.That(controller.TryGetMotionFrame(activeSide, out UpperLimbMotionFrame frame), Is.True);
                UpperLimbJointAngles actualActive = frame.finalOutputAngles;
                UpperLimbJointAngles actualOpposite = oppositeSide == SeatedHandSide.Left
                    ? controller.LeftCurrent : controller.RightCurrent;
                Assert.That(UpperLimbKinematics.TryForward(activeGeometry, actualActive,
                    controller.romProfile, out UpperLimbKinematicPose actualActivePose, out _), Is.True);
                Assert.That(UpperLimbKinematics.TryForward(oppositeGeometry, actualOpposite,
                    controller.romProfile, out UpperLimbKinematicPose actualOppositePose, out _), Is.True);

                UpperLimbCollisionEvaluation actualPair = EvaluateProxy(
                    controller, actualActivePose, actualOppositePose);
                UpperLimbCollisionEvaluation actualTrunkOnly = EvaluateProxy(
                    controller, actualActivePose, default, false);
                Assert.That(actualPair.evaluatedOppositeArm, Is.True);
                Assert.That(actualPair.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration),
                    "The runtime pose crossed the opposite-arm proxy penetration threshold.");
                Assert.That(actualTrunkOnly.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration),
                    "The remote trunk proxy must remain outside the path; this case isolates arm-to-arm clearance.");

                float fkResidual = Vector3.Distance(
                    UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, activeWrist.position),
                    actualActivePose.wristPositionBodyM);
                float segmentResidual = Mathf.Max(
                    Mathf.Abs(Vector3.Distance(
                        (activeSide == SeatedHandSide.Left ? body.leftUpperArm : body.rightUpperArm).position,
                        (activeSide == SeatedHandSide.Left ? body.leftElbow : body.rightElbow).position) -
                        activeGeometry.upperArmLengthM),
                    Mathf.Abs(Vector3.Distance(
                        (activeSide == SeatedHandSide.Left ? body.leftElbow : body.rightElbow).position,
                        activeWrist.position) - activeGeometry.forearmLengthM));
                evidence.maximumFkWristResidualM = Mathf.Max(evidence.maximumFkWristResidualM, fkResidual);
                evidence.maximumSegmentLengthResidualM = Mathf.Max(
                    evidence.maximumSegmentLengthResidualM, segmentResidual);
                evidence.minimumObservedInterArmClearanceM = Mathf.Min(
                    evidence.minimumObservedInterArmClearanceM, actualPair.minimumClearanceM);
                evidence.minimumObservedTrunkOnlyClearanceM = Mathf.Min(
                    evidence.minimumObservedTrunkOnlyClearanceM, actualTrunkOnly.minimumClearanceM);
                evidence.maximumOppositeWristDriftM = Mathf.Max(evidence.maximumOppositeWristDriftM,
                    Vector3.Distance(oppositeWristStart, oppositeWrist.position));
                evidence.sampleCount++;
                evidence.samples.Add(new InterArmCrossingRuntimeSample
                {
                    index = i,
                    timestampS = frame.timestampS,
                    collisionStatus = actualPair.status.ToString(),
                    minimumClearanceM = actualPair.minimumClearanceM,
                    activeAnglesDeg = ToJointArray(actualActive),
                    activeWristBodyM = actualActivePose.wristPositionBodyM,
                    fkWristResidualM = fkResidual,
                    segmentLengthResidualM = segmentResidual
                });

                bool stable = actualActive.ApproximatelyEquals(previousAngles, 0.01f);
                stableSamples = stable ? stableSamples + 1 : 0;
                previousAngles = actualActive;
                if (sawLimited && i >= 8 && stableSamples >= 3) break;
            }

            Assert.That(sawLimited, Is.True, "The inter-arm crossing path did not emit CollisionMotionLimited.");
            Assert.That(evidence.sampleCount, Is.GreaterThan(0));
            Assert.That(previousAngles.ApproximatelyEquals(targetAngles, 0.01f), Is.False,
                "The controller reached the requested pose through the opposite-arm capsule.");
            Assert.That(evidence.maximumOppositeWristDriftM, Is.LessThan(0.001f));
            Assert.That(evidence.maximumFkWristResidualM, Is.LessThan(0.001f));
            Assert.That(evidence.maximumSegmentLengthResidualM, Is.LessThan(0.001f));

            Assert.That(controller.TrySetJointAngles(activeSide, startAngles, out _, out _), Is.True,
                controller.LastAdmissionError);
            bool sawReleased = false;
            bool recovered = false;
            UpperLimbJointAngles recoveryFinalAngles = activeSide == SeatedHandSide.Left
                ? controller.LeftCurrent : controller.RightCurrent;
            for (int i = 0; i < 360; i++)
            {
                yield return null;
                for (int eventIndex = eventStartIndex; eventIndex < events.Count; eventIndex++)
                    sawReleased |= events[eventIndex].eventKind == UpperLimbControlEventKind.CollisionMotionReleased &&
                                   events[eventIndex].side == activeSide;
                UpperLimbJointAngles current = activeSide == SeatedHandSide.Left
                    ? controller.LeftCurrent : controller.RightCurrent;
                recoveryFinalAngles = current;
                recovered = current.ApproximatelyEquals(startAngles, 0.05f);
                if (sawReleased && recovered) break;
            }
            controller.ControlEventProduced -= events.Add;
            evidence.collisionLimitedEventObserved = sawLimited;
            evidence.collisionReleasedEventObserved = sawReleased;
            evidence.recoveredToSafeStartPose = recovered;
            evidence.staticAnchorPositionDriftM = Vector3.Distance(anchorPosition, bodySpace.position);
            evidence.staticAnchorRotationDriftDeg = Quaternion.Angle(anchorRotation, bodySpace.rotation);
            var eventSummary = new List<string>();
            for (int i = 0; i < events.Count; i++)
                eventSummary.Add(events[i].side + ":" + events[i].eventKind + ":" + events[i].reason);
            Assert.That(sawReleased, Is.True,
                "No collision-release event. limitedState=" + controller.CollisionMotionLimited +
                "; recovered=" + recovered + "; start=" + AnglesText(startAngles) +
                "; final=" + AnglesText(recoveryFinalAngles) +
                "; events=" + string.Join(" | ", eventSummary.ToArray()));
            Assert.That(recovered, Is.True,
                "Safe-start recovery did not settle. start=" + AnglesText(startAngles) +
                "; final=" + AnglesText(recoveryFinalAngles) +
                "; limited=" + sawLimited + "; released=" + sawReleased);
            Assert.That(evidence.staticAnchorPositionDriftM, Is.LessThan(0.001f));
            Assert.That(evidence.staticAnchorRotationDriftDeg, Is.LessThan(0.05f));

            WriteInterArmEvidence(evidence);
            UnityEngine.Object.Destroy(lowerProxy);
            UnityEngine.Object.Destroy(upperProxy);
            yield return null;
        }

        static bool TryFindInterArmCrossingTarget(
            BilateralUpperLimbController controller, SeatedHandSide side,
            UpperLimbArmGeometry geometry, UpperLimbJointAngles start,
            UpperLimbKinematicPose oppositePose, out UpperLimbJointAngles target,
            out UpperLimbKinematicPose targetPose,
            out UpperLimbCollisionEvaluation firstInterArmHit,
            out float firstInterArmHitFraction, out float targetDistanceDeg)
        {
            target = start;
            targetPose = default;
            firstInterArmHit = UpperLimbCollisionEvaluation.NotEvaluated;
            firstInterArmHitFraction = 0f;
            targetDistanceDeg = float.PositiveInfinity;
            bool found = false;
            Assert.That(UpperLimbKinematics.TryForward(geometry, start,
                controller.romProfile, out UpperLimbKinematicPose startPose, out _), Is.True);
            float shoulderSide = Mathf.Sign(startPose.shoulderPositionBodyM.x);
            if (Mathf.Abs(startPose.shoulderPositionBodyM.x) < 0.001f)
                shoulderSide = side == SeatedHandSide.Left ? -1f : 1f;

            for (int flex = 0; flex < CrossingDeltas.Length; flex++)
            for (int abduct = 0; abduct < CrossingDeltas.Length; abduct++)
            for (int rotate = 0; rotate < CrossingDeltas.Length; rotate++)
            for (int elbow = 0; elbow < CrossingDeltas.Length; elbow++)
            {
                UpperLimbJointAngles requested = start;
                requested.shoulderFlexionDeg += CrossingDeltas[flex];
                requested.shoulderAbductionDeg += CrossingDeltas[abduct];
                requested.shoulderRotationDeg += CrossingDeltas[rotate];
                requested.elbowFlexionDeg += CrossingDeltas[elbow];
                UpperLimbJointAngles candidate = controller.romProfile.Clamp(requested, out bool clamped);
                if (clamped || !UpperLimbKinematics.TryForward(geometry, candidate,
                        controller.romProfile, out UpperLimbKinematicPose candidatePose, out _) ||
                    Mathf.Sign(candidatePose.wristPositionBodyM.x) == shoulderSide)
                    continue;

                float distance = Mathf.Abs(candidate.shoulderFlexionDeg - start.shoulderFlexionDeg) +
                    Mathf.Abs(candidate.shoulderAbductionDeg - start.shoulderAbductionDeg) +
                    Mathf.Abs(candidate.shoulderRotationDeg - start.shoulderRotationDeg) +
                    Mathf.Abs(candidate.elbowFlexionDeg - start.elbowFlexionDeg);
                if (distance >= targetDistanceDeg)
                    continue;

                bool trunkStayedSafe = true;
                bool foundInterArmHit = false;
                UpperLimbCollisionEvaluation candidateHit = UpperLimbCollisionEvaluation.NotEvaluated;
                float candidateHitFraction = 0f;
                const int pathSamples = 24;
                for (int sample = 1; sample <= pathSamples; sample++)
                {
                    float fraction = (float)sample / pathSamples;
                    UpperLimbJointAngles pathAngles = InterpolateAngles(start, candidate, fraction);
                    if (!UpperLimbKinematics.TryForward(geometry, pathAngles,
                            controller.romProfile, out UpperLimbKinematicPose pathPose, out _))
                    {
                        trunkStayedSafe = false;
                        break;
                    }
                    UpperLimbCollisionEvaluation trunkOnly = EvaluateProxy(
                        controller, pathPose, default, false);
                    if (trunkOnly.status == UpperLimbCollisionStatus.Penetration)
                    {
                        trunkStayedSafe = false;
                        break;
                    }
                    UpperLimbCollisionEvaluation paired = EvaluateProxy(
                        controller, pathPose, oppositePose);
                    if (paired.status == UpperLimbCollisionStatus.Penetration)
                    {
                        if (paired.evaluatedOppositeArm)
                        {
                            foundInterArmHit = true;
                            candidateHit = paired;
                            candidateHitFraction = fraction;
                        }
                        break;
                    }
                }
                if (!trunkStayedSafe || !foundInterArmHit)
                    continue;

                target = candidate;
                targetPose = candidatePose;
                firstInterArmHit = candidateHit;
                firstInterArmHitFraction = candidateHitFraction;
                targetDistanceDeg = distance;
                found = true;
            }
            return found;
        }

        static UpperLimbJointAngles InterpolateAngles(
            UpperLimbJointAngles start, UpperLimbJointAngles end, float fraction)
        {
            UpperLimbJointAngles result = default;
            for (int i = 0; i < 10; i++)
                result = result.With(i, Mathf.Lerp(start.Get(i), end.Get(i), fraction));
            return result;
        }

        static string AnglesText(UpperLimbJointAngles angles)
        {
            var values = new string[10];
            for (int i = 0; i < values.Length; i++)
                values[i] = angles.Get(i).ToString("F4");
            return string.Join(",", values);
        }

        static bool TryFindNearestPenetratingTarget(
            BilateralUpperLimbController controller, SeatedHandSide side,
            UpperLimbArmGeometry geometry, UpperLimbJointAngles start,
            UpperLimbKinematicPose otherPose,
            out UpperLimbJointAngles target,
            out UpperLimbCollisionEvaluation targetEvaluation,
            out float targetJointDistanceDeg)
        {
            target = start;
            targetEvaluation = UpperLimbCollisionEvaluation.NotEvaluated;
            targetJointDistanceDeg = float.PositiveInfinity;
            bool found = false;
            for (int flex = 0; flex < CandidateDeltas.Length; flex++)
            for (int abduct = 0; abduct < CandidateDeltas.Length; abduct++)
            for (int rotate = 0; rotate < CandidateDeltas.Length; rotate++)
            for (int elbow = 0; elbow < CandidateDeltas.Length; elbow++)
            {
                UpperLimbJointAngles requested = start;
                requested.shoulderFlexionDeg += CandidateDeltas[flex];
                requested.shoulderAbductionDeg += CandidateDeltas[abduct];
                requested.shoulderRotationDeg += CandidateDeltas[rotate];
                requested.elbowFlexionDeg += CandidateDeltas[elbow];
                UpperLimbJointAngles candidate = controller.romProfile.Clamp(requested, out bool clamped);
                if (clamped || !UpperLimbKinematics.TryForward(geometry, candidate,
                        controller.romProfile, out UpperLimbKinematicPose pose, out _))
                    continue;

                UpperLimbCollisionEvaluation evaluation = EvaluateProxy(
                    controller, pose, otherPose);
                if (evaluation.status != UpperLimbCollisionStatus.Penetration)
                    continue;
                float distance = Mathf.Abs(candidate.shoulderFlexionDeg - start.shoulderFlexionDeg) +
                    Mathf.Abs(candidate.shoulderAbductionDeg - start.shoulderAbductionDeg) +
                    Mathf.Abs(candidate.shoulderRotationDeg - start.shoulderRotationDeg) +
                    Mathf.Abs(candidate.elbowFlexionDeg - start.elbowFlexionDeg);
                if (distance >= targetJointDistanceDeg)
                    continue;
                target = candidate;
                targetEvaluation = evaluation;
                targetJointDistanceDeg = distance;
                found = true;
            }
            return found;
        }

        static UpperLimbCollisionEvaluation EvaluateProxy(
            BilateralUpperLimbController controller,
            UpperLimbKinematicPose arm, UpperLimbKinematicPose otherArm,
            bool hasOppositeArm = true)
        {
            Vector3 trunkStartBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                controller.bodySpace, controller.trunkCollisionLower.position);
            Vector3 trunkEndBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                controller.bodySpace, controller.trunkCollisionUpper.position);
            return UpperLimbCollisionEvaluator.Evaluate(
                arm, controller.upperArmCollisionRadiusM, controller.forearmCollisionRadiusM,
                trunkStartBodyM, trunkEndBodyM, controller.trunkCollisionRadiusM,
                otherArm, hasOppositeArm, controller.collisionContactMarginM,
                controller.collisionPenetrationToleranceM);
        }

        static float[] ToJointArray(UpperLimbJointAngles angles)
        {
            var values = new float[10];
            for (int i = 0; i < values.Length; i++) values[i] = angles.Get(i);
            return values;
        }

        static void WriteInterArmEvidence(InterArmCrossingRuntimeEvidence evidence)
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", InterArmEvidencePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(evidence, true));
            Debug.Log("[UpperLimbInterArmCollision] Runtime evidence saved: " + path);
        }

        static void WriteReport(CollisionPathRuntimeReport report)
        {
            string outputPath = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", EvidencePath));
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllText(outputPath, JsonUtility.ToJson(report, true));
            Debug.Log("[UpperLimbSharedCollisionGuard] Runtime evidence saved: " + outputPath);
        }
    }

    [Serializable]
    public sealed class CollisionPathRuntimeReport
    {
        public int schemaVersion = 1;
        public string evidenceType;
        public string scene;
        public string collisionModel;
        public string collisionAuthority;
        public bool simulatedSoftwareOnly;
        public List<CollisionSideRuntimeResult> sides = new List<CollisionSideRuntimeResult>();
        public float staticAnchorPositionDriftM;
        public float staticAnchorRotationDriftDeg;
    }

    [Serializable]
    public sealed class CollisionSideRuntimeResult
    {
        public string side;
        public float startingClearanceM;
        public float unsafeTargetClearanceM;
        public float unsafeTargetJointDistanceDeg;
        public float minimumObservedClearanceM;
        public bool collisionLimitedEventObserved;
        public bool collisionReleasedEventObserved;
        public float maximumFkWristResidualM;
        public float maximumSegmentLengthErrorM;
        public float maximumElbowInteriorAngleDeg;
        public int continuityReadbackCount;
        public bool wristArmContinuityPassed;
        public bool wristArmInvariantHarnessPassed;
        public float maximumOppositeWristDriftM;
        public string finalCollisionStatus;
    }

    [Serializable]
    public sealed class InterArmCrossingRuntimeEvidence
    {
        public int schemaVersion = 1;
        public string evidenceType;
        public string armScope;
        public string collisionModel;
        public string collisionAuthority;
        public bool simulatedSoftwareOnly;
        public string activeSide;
        public Vector3 targetWristBodyM;
        public float[] targetJointAnglesDeg;
        public bool targetCrossesBodyMidline;
        public float requestedPathFirstInterArmHitFraction;
        public float requestedPathFirstInterArmClearanceM;
        public string requestedPathFirstInterArmStatus;
        public float targetJointDistanceDeg;
        public Vector3 remoteTrunkProxyLowerBodyM;
        public Vector3 remoteTrunkProxyUpperBodyM;
        public bool collisionLimitedEventObserved;
        public bool collisionReleasedEventObserved;
        public bool recoveredToSafeStartPose;
        public float minimumObservedInterArmClearanceM = float.PositiveInfinity;
        public float minimumObservedTrunkOnlyClearanceM = float.PositiveInfinity;
        public float maximumFkWristResidualM;
        public float maximumSegmentLengthResidualM;
        public float maximumOppositeWristDriftM;
        public float staticAnchorPositionDriftM;
        public float staticAnchorRotationDriftDeg;
        public int sampleCount;
        public List<InterArmCrossingRuntimeSample> samples =
            new List<InterArmCrossingRuntimeSample>();
    }

    [Serializable]
    public sealed class InterArmCrossingRuntimeSample
    {
        public int index;
        public double timestampS;
        public string collisionStatus;
        public float minimumClearanceM;
        public float[] activeAnglesDeg;
        public Vector3 activeWristBodyM;
        public float fkWristResidualM;
        public float segmentLengthResidualM;
    }
}
