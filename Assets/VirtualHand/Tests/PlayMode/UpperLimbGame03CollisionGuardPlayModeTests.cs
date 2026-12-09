using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Rig;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// Runs Game03's existing adapter against its arm-only prefab and a static
    /// metric trunk proxy. The proxy is geometric test data, not a Unity collider
    /// and not a model of human tissue contact.
    /// </summary>
    public sealed class UpperLimbGame03CollisionGuardPlayModeTests
    {
        const string ArmOnlyPrefabPath = "Assets/StreetCrossing/Resources/UpperLimbArmOnly.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string EvidencePath = "evidence/GAME03-ARM-ONLY-R1/game03-collision-path-runtime.json";
        const string InterArmEvidencePath = "evidence/GAME03-ARM-ONLY-R1/game03-interarm-crossing-runtime.json";
        const string IndependenceEvidencePath = "evidence/ARM-INDEPENDENT-MOTION-R1/game03-bilateral-collision-independence-runtime.json";
        static readonly float[] CandidateDeltas = { -60f, -45f, -30f, -15f, 15f, 30f, 45f, 60f };
        static readonly float[] CrossingDeltas = { -120f, -90f, -60f, -45f, -30f, -15f, 15f, 30f, 45f, 60f, 90f, 120f };

        GameObject _root;
        float _previousCaptureDelta;
        bool _captureDeltaChanged;

        [UnityTest]
        public IEnumerator ArmOnlyGame03AdapterLimitsUnsafePathsAndRecoversOnBothSides()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 30f;
            _captureDeltaChanged = true;

            GameObject armPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmOnlyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(armPrefab, "The extracted Game03 arm-only prefab is required.");
            Assert.IsNotNull(handsPrefab, "The existing Elena hand system is required.");

            _root = new GameObject("Game03 arm-only collision-adapter test");
            GameObject bodyInstance = Object.Instantiate(armPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            FullBodyPoseController body = bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            Assert.IsNotNull(body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);

            R59InactiveHandPoseProvider sentinel = handsInstance.AddComponent<R59InactiveHandPoseProvider>();
            router.providers = new IHandPoseProvider[] { sentinel };

            BilateralUpperLimbController controller = _root.AddComponent<BilateralUpperLimbController>();
            controller.bodyController = body;
            controller.handHost = host;
            controller.bodySpace = body.bodySpace ? body.bodySpace : body.transform;
            controller.trackingOrigin = handsInstance.transform;
            controller.applyNaturalSeatedPoseOnStart = true;
            controller.preventProxyPenetration = true;
            controller.maximumJointSpeedDegPerSecond = 1000f;
            controller.maximumJointAccelerationDegPerSecondSquared = 10000f;

            Transform bodySpace = controller.bodySpace;
            Vector3 lowerProxyPosition = bodySpace.position + bodySpace.rotation * new Vector3(0f, 0.16f, 0f);
            Vector3 upperProxyPosition = bodySpace.position + bodySpace.rotation * new Vector3(0f, 0.86f, 0f);
            GameObject lowerProxy = new GameObject("Static metric trunk proxy lower landmark");
            GameObject upperProxy = new GameObject("Static metric trunk proxy upper landmark");
            lowerProxy.transform.SetParent(_root.transform, true);
            upperProxy.transform.SetParent(_root.transform, true);
            lowerProxy.transform.position = lowerProxyPosition;
            upperProxy.transform.position = upperProxyPosition;
            controller.trunkCollisionLower = lowerProxy.transform;
            controller.trunkCollisionUpper = upperProxy.transform;

            yield return null;
            yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);
            Assert.That(controller.CollisionGuardUnavailable, Is.False,
                "The arm-only adapter must resolve its configured static proxy and arm geometry.");

            Vector3 bodyAnchorPosition = bodySpace.position;
            Quaternion bodyAnchorRotation = bodySpace.rotation;
            Vector3 lowerProxyStart = lowerProxy.transform.position;
            Vector3 upperProxyStart = upperProxy.transform.position;
            Vector3 leftWristStart = body.leftWrist.position;
            Vector3 rightWristStart = body.rightWrist.position;
            var events = new List<UpperLimbControlEvent>();
            var sideReports = new List<Game03CollisionSideReport>();
            var traceReport = new Game03CollisionPathEvidence
            {
                evidenceType = "Unity simulated Game03 arm-only adapter collision-path readback",
                armScope = "bilateral arms only; bodySpace and trunk proxy landmarks remain static",
                collisionModel = UpperLimbCollisionEvaluator.ModelId,
                collisionAuthority = "metric geometric capsule proxy only; not Unity physics and not tissue contact",
                simulatedSoftwareOnly = true,
                trunkProxyLowerBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, lowerProxy.transform.position),
                trunkProxyUpperBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, upperProxy.transform.position),
                trunkProxyRadiusM = controller.trunkCollisionRadiusM
            };
            controller.ControlEventProduced += events.Add;

            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                SeatedHandSide oppositeSide = side == SeatedHandSide.Left
                    ? SeatedHandSide.Right : SeatedHandSide.Left;
                Transform armUpper = side == SeatedHandSide.Left ? body.leftUpperArm : body.rightUpperArm;
                Transform armElbow = side == SeatedHandSide.Left ? body.leftElbow : body.rightElbow;
                Transform armWrist = side == SeatedHandSide.Left ? body.leftWrist : body.rightWrist;
                Transform oppositeWrist = oppositeSide == SeatedHandSide.Left
                    ? body.leftWrist : body.rightWrist;
                UpperLimbJointAngles startLeft = controller.LeftCurrent;
                UpperLimbJointAngles startRight = controller.RightCurrent;
                UpperLimbJointAngles startAngles = side == SeatedHandSide.Left ? startLeft : startRight;
                Vector3 oppositeWristStart = oppositeWrist.position;

                Assert.That(body.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry), Is.True,
                    body.LastUpperLimbAxisCalibrationError);
                Assert.That(body.TryGetUpperLimbGeometry(oppositeSide,
                    out UpperLimbArmGeometry oppositeGeometry), Is.True,
                    body.LastUpperLimbAxisCalibrationError);
                Assert.That(UpperLimbKinematics.TryForward(geometry, startAngles,
                    controller.romProfile, out UpperLimbKinematicPose startPose, out _), Is.True);
                UpperLimbJointAngles oppositeStartAngles = oppositeSide == SeatedHandSide.Left
                    ? startLeft : startRight;
                Assert.That(UpperLimbKinematics.TryForward(oppositeGeometry, oppositeStartAngles,
                    controller.romProfile, out UpperLimbKinematicPose oppositeStartPose, out _), Is.True);

                UpperLimbCollisionEvaluation baseline = EvaluateProxy(
                    controller, bodySpace, startPose, oppositeStartPose);
                Assert.That(baseline.IsEvaluated, Is.True);
                Assert.That(TryFindNearestUnsafeTarget(controller, bodySpace, side,
                    geometry, startAngles, oppositeStartPose, baseline,
                    out UpperLimbJointAngles unsafeTarget,
                    out UpperLimbCollisionEvaluation unsafeEvaluation,
                    out UpperLimbJointAngles nearestTarget,
                    out float nearestTargetClearance), Is.True,
                    side + " has no reachable target that worsens the configured trunk proxy clearance. " +
                    "baseline=" + baseline.minimumClearanceM.ToString("F6", CultureInfo.InvariantCulture) +
                    "m, nearest=" + nearestTargetClearance.ToString("F6", CultureInfo.InvariantCulture) +
                    "m at [" + AnglesText(nearestTarget) + "]; proxy=" +
                    VectorText(UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, lowerProxy.transform.position)) +
                    ".." + VectorText(UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, upperProxy.transform.position)));

                int eventStart = events.Count;
                Assert.That(controller.TrySetJointAngles(side, unsafeTarget,
                    out UpperLimbJointAngles accepted, out bool clamped), Is.True,
                    controller.LastAdmissionError);
                Assert.That(clamped, Is.False);
                Assert.That(accepted.ApproximatelyEquals(unsafeTarget, 0.001f), Is.True);

                var report = new Game03CollisionSideReport
                {
                    side = side.ToString(),
                    baselineStatus = baseline.status.ToString(),
                    baselineClearanceM = baseline.minimumClearanceM,
                    requestedTargetStatus = unsafeEvaluation.status.ToString(),
                    requestedTargetClearanceM = unsafeEvaluation.minimumClearanceM,
                    minimumObservedClearanceM = float.PositiveInfinity
                };
                var continuity = new WristArmContinuity(
                    geometry.forearmLengthM, geometry.upperArmLengthM);
                var invariants = new WristArmInvariantHarness();
                bool sawLimited = false;
                UpperLimbMotionFrame limitedFrame = default;
                UpperLimbJointAngles previousLimitedAngles = default;
                bool hasPreviousLimitedAngles = false;
                for (int sampleIndex = 0; sampleIndex < 120; sampleIndex++)
                {
                    yield return null;
                    for (int eventIndex = eventStart; eventIndex < events.Count; eventIndex++)
                        sawLimited |= events[eventIndex].eventKind == UpperLimbControlEventKind.CollisionMotionLimited &&
                                      events[eventIndex].side == side;

                    Assert.That(controller.TryGetMotionFrame(side, out UpperLimbMotionFrame frame), Is.True);
                    limitedFrame = frame;
                    Assert.That(frame.hasCollisionEvaluation, Is.True);
                    Assert.That(frame.collisionEvaluationModel,
                        Is.EqualTo(UpperLimbCollisionEvaluator.ModelId));
                    report.minimumObservedClearanceM = Mathf.Min(
                        report.minimumObservedClearanceM, frame.collisionMinimumClearanceM);
                    if (baseline.status == UpperLimbCollisionStatus.Penetration)
                        Assert.That(frame.collisionMinimumClearanceM,
                            Is.GreaterThanOrEqualTo(baseline.minimumClearanceM - 0.0001f),
                            side + " proxy penetration must not worsen beyond its initial pose.");
                    else
                        Assert.That(frame.collisionStatus,
                            Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration),
                            side + " crossed the configured proxy penetration threshold.");

                    Assert.That(UpperLimbKinematics.TryForward(geometry, frame.finalOutputAngles,
                        controller.romProfile, out UpperLimbKinematicPose expected, out _), Is.True);
                    Vector3 shoulderBody = UpperLimbCoordinateFrames.WorldToBodyPosition(
                        bodySpace, armUpper.position);
                    Vector3 elbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(
                        bodySpace, armElbow.position);
                    Vector3 wristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(
                        bodySpace, armWrist.position);
                    float fkPositionResidual = Mathf.Max(
                        Vector3.Distance(shoulderBody, expected.shoulderPositionBodyM),
                        Mathf.Max(Vector3.Distance(elbowBody, expected.elbowPositionBodyM),
                            Vector3.Distance(wristBody, expected.wristPositionBodyM)));
                    float fkRotationResidual = Mathf.Max(
                        Quaternion.Angle(bodySpace.rotation * expected.clavicleRotationBody,
                            armUpper.parent.rotation),
                        Mathf.Max(Quaternion.Angle(bodySpace.rotation * expected.upperArmRotationBody,
                                armUpper.rotation),
                            Mathf.Max(Quaternion.Angle(bodySpace.rotation * expected.forearmRotationBody,
                                    armElbow.rotation),
                                Quaternion.Angle(bodySpace.rotation * expected.wristRotationBody,
                                    armWrist.rotation))));
                    float segmentLengthResidual = Mathf.Max(
                        Mathf.Abs(Vector3.Distance(armUpper.position, armElbow.position) -
                            geometry.upperArmLengthM),
                        Mathf.Abs(Vector3.Distance(armElbow.position, armWrist.position) -
                            geometry.forearmLengthM));
                    Assert.That(fkPositionResidual, Is.LessThan(0.001f));
                    Assert.That(fkRotationResidual, Is.LessThan(0.05f));
                    Assert.That(segmentLengthResidual, Is.LessThan(0.001f));

                    WristArmContinuity.Evaluation continuityResult = continuity.Evaluate(
                        shoulderBody, elbowBody, wristBody);
                    Assert.That(continuityResult.Verdict,
                        Is.EqualTo(WristArmContinuity.Verdict.Continuous),
                        side + " actual bones failed WristArmContinuity.");
                    Vector3 bendNormal = Vector3.Cross(elbowBody - shoulderBody, wristBody - elbowBody);
                    if (bendNormal.sqrMagnitude < 1e-10f)
                        bendNormal = side == SeatedHandSide.Left ? Vector3.left : Vector3.right;
                    WristArmInvariantHarness.Verdict invariantResult = invariants.Push(
                        new WristArmInvariantHarness.Frame
                        {
                            Shoulder = shoulderBody,
                            Elbow = elbowBody,
                            Wrist = wristBody,
                            SolvedWrist = expected.wristPositionBodyM,
                            BendNormal = bendNormal.normalized,
                            LeftHanded = side == SeatedHandSide.Left
                        });
                    Assert.That(invariantResult.Ok, Is.True,
                        side + " actual bones failed WristArmInvariantHarness: " +
                        invariantResult.Code + " " + invariantResult.Detail);

                    float oppositeDrift = Vector3.Distance(oppositeWristStart, oppositeWrist.position);
                    report.maximumFkPositionResidualM = Mathf.Max(report.maximumFkPositionResidualM,
                        fkPositionResidual);
                    report.maximumFkRotationResidualDeg = Mathf.Max(report.maximumFkRotationResidualDeg,
                        fkRotationResidual);
                    report.maximumSegmentLengthResidualM = Mathf.Max(report.maximumSegmentLengthResidualM,
                        segmentLengthResidual);
                    report.maximumOppositeWristDriftM = Mathf.Max(report.maximumOppositeWristDriftM,
                        oppositeDrift);
                    report.readbackSampleCount++;
                    report.samples.Add(new Game03CollisionTraceSample
                    {
                        index = sampleIndex,
                        timestampS = frame.timestampS,
                        collisionStatus = frame.collisionStatus.ToString(),
                        minimumClearanceM = frame.collisionMinimumClearanceM,
                        jointAnglesDeg = ToJointArray(frame.finalOutputAngles),
                        wristBodyM = wristBody,
                        fkPositionResidualM = fkPositionResidual,
                        fkRotationResidualDeg = fkRotationResidual,
                        segmentLengthResidualM = segmentLengthResidual,
                        oppositeWristDriftM = oppositeDrift
                    });
                    bool heldAtPreviousSample = hasPreviousLimitedAngles &&
                        frame.finalOutputAngles.ApproximatelyEquals(previousLimitedAngles, 0.01f);
                    previousLimitedAngles = frame.finalOutputAngles;
                    hasPreviousLimitedAngles = true;
                    if (sampleIndex >= 8 && heldAtPreviousSample && sawLimited)
                        break;
                }

                report.collisionLimitedEventObserved = sawLimited;
                Assert.That(sawLimited, Is.True, side + " unsafe goal did not emit CollisionMotionLimited.");
                Assert.That(report.readbackSampleCount, Is.GreaterThan(0));
                Assert.That(invariants.FrameCount, Is.EqualTo(report.readbackSampleCount));
                Assert.That(limitedFrame.finalOutputAngles.ApproximatelyEquals(unsafeTarget, 0.01f),
                    Is.False, side + " reached the requested proxy-penetrating target.");
                Assert.That(report.maximumOppositeWristDriftM, Is.LessThan(0.001f));

                Assert.That(controller.TrySetJointAngles(side, startAngles, out _, out _), Is.True,
                    controller.LastAdmissionError);
                bool sawReleased = false;
                for (int sampleIndex = 0; sampleIndex < 120; sampleIndex++)
                {
                    yield return null;
                    for (int eventIndex = eventStart; eventIndex < events.Count; eventIndex++)
                        sawReleased |= events[eventIndex].eventKind == UpperLimbControlEventKind.CollisionMotionReleased &&
                                       events[eventIndex].side == side;
                    if (controller.TryGetMotionFrame(side, out UpperLimbMotionFrame recoveryFrame))
                        Assert.That(recoveryFrame.collisionStatus,
                            Is.Not.EqualTo(UpperLimbCollisionStatus.InvalidSample));
                    if (sawReleased && (side == SeatedHandSide.Left
                            ? controller.LeftCurrent : controller.RightCurrent)
                        .ApproximatelyEquals(startAngles, 0.01f))
                        break;
                }
                Assert.That(sawReleased, Is.True,
                    side + " safe return to the starting arm pose did not release collision limiting.");
                report.collisionReleasedEventObserved = sawReleased;
                report.recoveredToSafeStartPose = (side == SeatedHandSide.Left
                    ? controller.LeftCurrent : controller.RightCurrent).ApproximatelyEquals(startAngles, 0.01f);
                Assert.That(report.recoveredToSafeStartPose, Is.True);
                Assert.That(controller.CollisionGuardUnavailable, Is.False);
                Assert.That(Vector3.Distance(oppositeWristStart, oppositeWrist.position), Is.LessThan(0.001f));
                sideReports.Add(report);
            }

            controller.ControlEventProduced -= events.Add;
            traceReport.sides = sideReports;
            traceReport.staticBodyAnchorPositionDriftM = Vector3.Distance(bodyAnchorPosition, bodySpace.position);
            traceReport.staticBodyAnchorRotationDriftDeg = Quaternion.Angle(bodyAnchorRotation, bodySpace.rotation);
            traceReport.staticProxyLowerLandmarkDriftM = Vector3.Distance(lowerProxyStart, lowerProxy.transform.position);
            traceReport.staticProxyUpperLandmarkDriftM = Vector3.Distance(upperProxyStart, upperProxy.transform.position);
            Assert.That(traceReport.staticBodyAnchorPositionDriftM, Is.LessThan(0.0001f));
            Assert.That(traceReport.staticBodyAnchorRotationDriftDeg, Is.LessThan(0.01f));
            Assert.That(traceReport.staticProxyLowerLandmarkDriftM, Is.LessThan(0.0001f));
            Assert.That(traceReport.staticProxyUpperLandmarkDriftM, Is.LessThan(0.0001f));
            Assert.That(Vector3.Distance(leftWristStart, body.leftWrist.position), Is.LessThan(0.001f));
            Assert.That(Vector3.Distance(rightWristStart, body.rightWrist.position), Is.LessThan(0.001f));
            WriteEvidence(traceReport);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ArmOnlyGame03GuardBlocksBilateralInterArmCrossingAndRecovers()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 30f;
            _captureDeltaChanged = true;

            GameObject armPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmOnlyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(armPrefab);
            Assert.IsNotNull(handsPrefab);
            _root = new GameObject("Game03 arm-only bilateral inter-arm collision test");
            GameObject bodyInstance = Object.Instantiate(armPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            FullBodyPoseController body = bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            Assert.IsNotNull(body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            R59InactiveHandPoseProvider sentinel = handsInstance.AddComponent<R59InactiveHandPoseProvider>();
            router.providers = new IHandPoseProvider[] { sentinel };

            BilateralUpperLimbController controller = _root.AddComponent<BilateralUpperLimbController>();
            controller.bodyController = body;
            controller.handHost = host;
            controller.bodySpace = body.bodySpace ? body.bodySpace : body.transform;
            controller.trackingOrigin = handsInstance.transform;
            controller.applyNaturalSeatedPoseOnStart = true;
            controller.preventProxyPenetration = true;
            controller.maximumJointSpeedDegPerSecond = 1000f;
            controller.maximumJointAccelerationDegPerSecondSquared = 10000f;

            Transform bodySpace = controller.bodySpace;
            Vector3 anchorPosition = bodySpace.position;
            Quaternion anchorRotation = bodySpace.rotation;
            var lowerProxy = new GameObject("Bilateral crossing test: remote trunk proxy lower landmark");
            var upperProxy = new GameObject("Bilateral crossing test: remote trunk proxy upper landmark");
            lowerProxy.transform.SetParent(_root.transform, true);
            upperProxy.transform.SetParent(_root.transform, true);
            lowerProxy.transform.position = bodySpace.position + bodySpace.rotation * new Vector3(6f, -0.5f, 0f);
            upperProxy.transform.position = bodySpace.position + bodySpace.rotation * new Vector3(6f, 1.5f, 0f);
            controller.trunkCollisionLower = lowerProxy.transform;
            controller.trunkCollisionUpper = upperProxy.transform;

            yield return null;
            yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);
            Assert.That(controller.CollisionGuardUnavailable, Is.False);
            Assert.That(body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                out UpperLimbArmGeometry leftGeometry), Is.True);
            Assert.That(body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                out UpperLimbArmGeometry rightGeometry), Is.True);
            UpperLimbJointAngles startLeft = controller.LeftCurrent;
            UpperLimbJointAngles startRight = controller.RightCurrent;
            Assert.That(UpperLimbKinematics.TryForward(leftGeometry, startLeft,
                controller.romProfile, out UpperLimbKinematicPose startLeftPose, out _), Is.True);
            Assert.That(UpperLimbKinematics.TryForward(rightGeometry, startRight,
                controller.romProfile, out UpperLimbKinematicPose startRightPose, out _), Is.True);
            UpperLimbCollisionEvaluation baseline = EvaluateProxy(
                controller, bodySpace, startLeftPose, startRightPose);
            Assert.That(baseline.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));

            List<Game03CrossingTargetCandidate> leftCandidates = CollectMidlineCrossingTargets(
                controller, SeatedHandSide.Left, leftGeometry, startLeft, 128);
            List<Game03CrossingTargetCandidate> rightCandidates = CollectMidlineCrossingTargets(
                controller, SeatedHandSide.Right, rightGeometry, startRight, 128);
            Assert.That(leftCandidates.Count, Is.GreaterThan(0),
                "Game03's left arm has no ROM-valid midline-crossing target in the sampled joint grid.");
            Assert.That(rightCandidates.Count, Is.GreaterThan(0),
                "Game03's right arm has no ROM-valid midline-crossing target in the sampled joint grid.");

            Assert.That(TryFindInterArmCrossingPair(controller, bodySpace,
                leftGeometry, startLeft, rightGeometry, startRight,
                leftCandidates, rightCandidates,
                out UpperLimbJointAngles targetLeft, out UpperLimbJointAngles targetRight,
                out UpperLimbKinematicPose targetLeftPose, out UpperLimbKinematicPose targetRightPose,
                out UpperLimbCollisionEvaluation firstInterArmHit, out float firstHitFraction,
                out float totalJointDistance), Is.True,
                "No sampled bilateral midline-crossing path hit the opposite-arm capsules while remaining clear of the remote trunk proxy.");
            Assert.That(firstInterArmHit.status, Is.EqualTo(UpperLimbCollisionStatus.Penetration));
            Assert.That(firstInterArmHit.evaluatedOppositeArm, Is.True);

            var evidence = new Game03InterArmCrossingEvidence
            {
                evidenceType = "Unity simulated Game03 bilateral inter-arm crossing guard readback",
                armScope = "bilateral arms only; bodySpace remains a static reference",
                collisionModel = UpperLimbCollisionEvaluator.ModelId,
                collisionAuthority = "metric geometric arm capsules only; remote trunk proxy isolates inter-arm clearance; not Unity physics or tissue contact",
                simulatedSoftwareOnly = true,
                leftTargetWristBodyM = targetLeftPose.wristPositionBodyM,
                rightTargetWristBodyM = targetRightPose.wristPositionBodyM,
                leftTargetJointAnglesDeg = ToJointArray(targetLeft),
                rightTargetJointAnglesDeg = ToJointArray(targetRight),
                leftTargetCrossesBodyMidline = Mathf.Sign(targetLeftPose.wristPositionBodyM.x) !=
                    Mathf.Sign(targetLeftPose.shoulderPositionBodyM.x),
                rightTargetCrossesBodyMidline = Mathf.Sign(targetRightPose.wristPositionBodyM.x) !=
                    Mathf.Sign(targetRightPose.shoulderPositionBodyM.x),
                requestedPathFirstInterArmHitFraction = firstHitFraction,
                requestedPathFirstInterArmClearanceM = firstInterArmHit.minimumClearanceM,
                requestedPathFirstInterArmStatus = firstInterArmHit.status.ToString(),
                totalJointDistanceDeg = totalJointDistance,
                remoteTrunkProxyLowerBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, lowerProxy.transform.position),
                remoteTrunkProxyUpperBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodySpace, upperProxy.transform.position)
            };
            Assert.That(evidence.leftTargetCrossesBodyMidline, Is.True);
            Assert.That(evidence.rightTargetCrossesBodyMidline, Is.True);

            var events = new List<UpperLimbControlEvent>();
            controller.ControlEventProduced += events.Add;
            int eventStart = events.Count;
            Assert.That(controller.TrySetBilateralJointAngles(targetLeft, targetRight,
                out bool leftClamped, out bool rightClamped), Is.True, controller.LastAdmissionError);
            Assert.That(leftClamped, Is.False);
            Assert.That(rightClamped, Is.False);

            bool sawLeftLimited = false;
            bool sawRightLimited = false;
            int stableSamples = 0;
            UpperLimbJointAngles previousLeft = startLeft;
            UpperLimbJointAngles previousRight = startRight;
            for (int i = 0; i < 360; i++)
            {
                yield return null;
                for (int eventIndex = eventStart; eventIndex < events.Count; eventIndex++)
                {
                    sawLeftLimited |= events[eventIndex].eventKind == UpperLimbControlEventKind.CollisionMotionLimited &&
                                      events[eventIndex].side == SeatedHandSide.Left;
                    sawRightLimited |= events[eventIndex].eventKind == UpperLimbControlEventKind.CollisionMotionLimited &&
                                       events[eventIndex].side == SeatedHandSide.Right;
                }

                Assert.That(controller.TryGetMotionFrame(SeatedHandSide.Left,
                    out UpperLimbMotionFrame leftFrame), Is.True);
                Assert.That(controller.TryGetMotionFrame(SeatedHandSide.Right,
                    out UpperLimbMotionFrame rightFrame), Is.True);
                UpperLimbJointAngles actualLeft = leftFrame.finalOutputAngles;
                UpperLimbJointAngles actualRight = rightFrame.finalOutputAngles;
                Assert.That(UpperLimbKinematics.TryForward(leftGeometry, actualLeft,
                    controller.romProfile, out UpperLimbKinematicPose actualLeftPose, out _), Is.True);
                Assert.That(UpperLimbKinematics.TryForward(rightGeometry, actualRight,
                    controller.romProfile, out UpperLimbKinematicPose actualRightPose, out _), Is.True);
                UpperLimbCollisionEvaluation actualLeftPair = EvaluateProxy(
                    controller, bodySpace, actualLeftPose, actualRightPose);
                UpperLimbCollisionEvaluation actualRightPair = EvaluateProxy(
                    controller, bodySpace, actualRightPose, actualLeftPose);
                UpperLimbCollisionEvaluation leftTrunkOnly = EvaluateProxy(
                    controller, bodySpace, actualLeftPose, default, false);
                UpperLimbCollisionEvaluation rightTrunkOnly = EvaluateProxy(
                    controller, bodySpace, actualRightPose, default, false);
                Assert.That(actualLeftPair.evaluatedOppositeArm && actualRightPair.evaluatedOppositeArm, Is.True);
                Assert.That(actualLeftPair.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                Assert.That(actualRightPair.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                Assert.That(leftTrunkOnly.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                Assert.That(rightTrunkOnly.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));

                float leftFk = Vector3.Distance(
                    UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, body.leftWrist.position),
                    actualLeftPose.wristPositionBodyM);
                float rightFk = Vector3.Distance(
                    UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, body.rightWrist.position),
                    actualRightPose.wristPositionBodyM);
                float leftSegment = GetSegmentLengthResidual(body, SeatedHandSide.Left, leftGeometry);
                float rightSegment = GetSegmentLengthResidual(body, SeatedHandSide.Right, rightGeometry);
                evidence.maximumFkWristResidualM = Mathf.Max(evidence.maximumFkWristResidualM, leftFk, rightFk);
                evidence.maximumSegmentLengthResidualM = Mathf.Max(
                    evidence.maximumSegmentLengthResidualM, leftSegment, rightSegment);
                evidence.minimumObservedInterArmClearanceM = Mathf.Min(
                    evidence.minimumObservedInterArmClearanceM,
                    actualLeftPair.minimumClearanceM, actualRightPair.minimumClearanceM);
                evidence.minimumObservedTrunkOnlyClearanceM = Mathf.Min(
                    evidence.minimumObservedTrunkOnlyClearanceM,
                    leftTrunkOnly.minimumClearanceM, rightTrunkOnly.minimumClearanceM);
                evidence.sampleCount++;
                evidence.samples.Add(new Game03InterArmCrossingSample
                {
                    index = i,
                    timestampS = Math.Max(leftFrame.timestampS, rightFrame.timestampS),
                    leftCollisionStatus = actualLeftPair.status.ToString(),
                    rightCollisionStatus = actualRightPair.status.ToString(),
                    minimumClearanceM = Mathf.Min(
                        actualLeftPair.minimumClearanceM, actualRightPair.minimumClearanceM),
                    leftAnglesDeg = ToJointArray(actualLeft),
                    rightAnglesDeg = ToJointArray(actualRight),
                    leftWristBodyM = actualLeftPose.wristPositionBodyM,
                    rightWristBodyM = actualRightPose.wristPositionBodyM,
                    maximumFkWristResidualM = Mathf.Max(leftFk, rightFk),
                    maximumSegmentLengthResidualM = Mathf.Max(leftSegment, rightSegment)
                });

                bool stable = actualLeft.ApproximatelyEquals(previousLeft, 0.01f) &&
                    actualRight.ApproximatelyEquals(previousRight, 0.01f);
                stableSamples = stable ? stableSamples + 1 : 0;
                previousLeft = actualLeft;
                previousRight = actualRight;
                if (sawLeftLimited && sawRightLimited && i >= 8 && stableSamples >= 3) break;
            }

            Assert.That(sawLeftLimited, Is.True, "The left half of the bilateral crossing was not limited.");
            Assert.That(sawRightLimited, Is.True, "The right half of the bilateral crossing was not limited.");
            Assert.That(previousLeft.ApproximatelyEquals(targetLeft, 0.01f), Is.False);
            Assert.That(previousRight.ApproximatelyEquals(targetRight, 0.01f), Is.False);
            Assert.That(evidence.maximumFkWristResidualM, Is.LessThan(0.001f));
            Assert.That(evidence.maximumSegmentLengthResidualM, Is.LessThan(0.001f));

            Assert.That(controller.TrySetBilateralJointAngles(startLeft, startRight,
                out leftClamped, out rightClamped), Is.True, controller.LastAdmissionError);
            bool sawLeftReleased = false;
            bool sawRightReleased = false;
            bool recovered = false;
            UpperLimbJointAngles recoveryLeft = controller.LeftCurrent;
            UpperLimbJointAngles recoveryRight = controller.RightCurrent;
            for (int i = 0; i < 360; i++)
            {
                yield return null;
                for (int eventIndex = eventStart; eventIndex < events.Count; eventIndex++)
                {
                    sawLeftReleased |= events[eventIndex].eventKind == UpperLimbControlEventKind.CollisionMotionReleased &&
                                       events[eventIndex].side == SeatedHandSide.Left;
                    sawRightReleased |= events[eventIndex].eventKind == UpperLimbControlEventKind.CollisionMotionReleased &&
                                        events[eventIndex].side == SeatedHandSide.Right;
                }
                recoveryLeft = controller.LeftCurrent;
                recoveryRight = controller.RightCurrent;
                recovered = recoveryLeft.ApproximatelyEquals(startLeft, 0.05f) &&
                    recoveryRight.ApproximatelyEquals(startRight, 0.05f);
                if (sawLeftReleased && sawRightReleased && recovered) break;
            }

            controller.ControlEventProduced -= events.Add;
            evidence.leftCollisionLimitedEventObserved = sawLeftLimited;
            evidence.rightCollisionLimitedEventObserved = sawRightLimited;
            evidence.leftCollisionReleasedEventObserved = sawLeftReleased;
            evidence.rightCollisionReleasedEventObserved = sawRightReleased;
            evidence.recoveredToSafeStartPair = recovered;
            evidence.staticAnchorPositionDriftM = Vector3.Distance(anchorPosition, bodySpace.position);
            evidence.staticAnchorRotationDriftDeg = Quaternion.Angle(anchorRotation, bodySpace.rotation);
            Assert.That(sawLeftReleased && sawRightReleased, Is.True,
                "Both sides must emit release events after the safe bilateral return.");
            Assert.That(recovered, Is.True,
                "Safe-start pair recovery did not settle. left=" + AnglesText(recoveryLeft) +
                "; right=" + AnglesText(recoveryRight));
            Assert.That(evidence.staticAnchorPositionDriftM, Is.LessThan(0.001f));
            Assert.That(evidence.staticAnchorRotationDriftDeg, Is.LessThan(0.05f));
            WriteInterArmEvidence(evidence);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ArmOnlyGame03BilateralCollisionConstraintLeavesOppositeArmMoving()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 30f;
            _captureDeltaChanged = true;

            GameObject armPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmOnlyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(armPrefab);
            Assert.IsNotNull(handsPrefab);
            _root = new GameObject("Game03 arm-only bilateral collision independence test");
            GameObject bodyInstance = Object.Instantiate(armPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            FullBodyPoseController body = bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            Assert.IsNotNull(body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            R59InactiveHandPoseProvider sentinel = handsInstance.AddComponent<R59InactiveHandPoseProvider>();
            router.providers = new IHandPoseProvider[] { sentinel };

            BilateralUpperLimbController controller = _root.AddComponent<BilateralUpperLimbController>();
            controller.bodyController = body;
            controller.handHost = host;
            controller.bodySpace = body.bodySpace ? body.bodySpace : body.transform;
            controller.trackingOrigin = handsInstance.transform;
            controller.applyNaturalSeatedPoseOnStart = true;
            controller.preventProxyPenetration = true;
            controller.maximumJointSpeedDegPerSecond = 1000f;
            controller.maximumJointAccelerationDegPerSecondSquared = 10000f;

            Transform bodySpace = controller.bodySpace;
            GameObject lowerProxy = new GameObject("Static metric trunk proxy lower landmark");
            GameObject upperProxy = new GameObject("Static metric trunk proxy upper landmark");
            lowerProxy.transform.SetParent(_root.transform, true);
            upperProxy.transform.SetParent(_root.transform, true);
            lowerProxy.transform.position = bodySpace.position + bodySpace.rotation * new Vector3(0f, 0.16f, 0f);
            upperProxy.transform.position = bodySpace.position + bodySpace.rotation * new Vector3(0f, 0.86f, 0f);
            controller.trunkCollisionLower = lowerProxy.transform;
            controller.trunkCollisionUpper = upperProxy.transform;

            yield return null;
            yield return null;
            Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);
            Assert.That(controller.CollisionGuardUnavailable, Is.False);
            Vector3 anchorStart = bodySpace.position;
            Quaternion anchorRotationStart = bodySpace.rotation;
            Vector3 lowerProxyStart = lowerProxy.transform.position;
            Vector3 upperProxyStart = upperProxy.transform.position;
            Vector3 leftWristStart = body.leftWrist.position;
            Vector3 rightWristStart = body.rightWrist.position;
            Assert.That(body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                out UpperLimbArmGeometry leftGeometry), Is.True, body.LastUpperLimbAxisCalibrationError);
            Assert.That(body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                out UpperLimbArmGeometry rightGeometry), Is.True, body.LastUpperLimbAxisCalibrationError);
            UpperLimbJointAngles startLeft = controller.LeftCurrent;
            UpperLimbJointAngles startRight = controller.RightCurrent;
            Assert.That(UpperLimbKinematics.TryForward(leftGeometry, startLeft,
                controller.romProfile, out UpperLimbKinematicPose startLeftPose, out _), Is.True);
            Assert.That(UpperLimbKinematics.TryForward(rightGeometry, startRight,
                controller.romProfile, out UpperLimbKinematicPose startRightPose, out _), Is.True);
            UpperLimbCollisionEvaluation leftBaseline = EvaluateProxy(
                controller, bodySpace, startLeftPose, startRightPose);
            UpperLimbCollisionEvaluation rightBaseline = EvaluateProxy(
                controller, bodySpace, startRightPose, startLeftPose);
            UpperLimbCollisionEvaluation rightTrunkBaseline = EvaluateProxy(
                controller, bodySpace, startRightPose, default, false);
            Assert.That(leftBaseline.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
            Assert.That(rightBaseline.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
            Assert.That(TryFindSafeMovingTarget(controller, bodySpace,
                leftGeometry, rightGeometry, startLeft, startRight,
                out UpperLimbJointAngles leftSafeTarget), Is.True,
                "The left arm needs a small, collision-safe target with measurable wrist travel.");
            Assert.That(TryFindDeepestTrunkUnsafeTarget(controller, bodySpace,
                rightGeometry, startRight, rightTrunkBaseline,
                out UpperLimbJointAngles rightUnsafeTarget,
                out UpperLimbCollisionEvaluation rightUnsafeEvaluation), Is.True,
                "The fixed trunk proxy needs a reachable unsafe target for the right arm.");

            var events = new List<UpperLimbControlEvent>();
            controller.ControlEventProduced += events.Add;
            var evidence = new Game03BilateralIndependenceEvidence
            {
                safeMovingTarget = leftSafeTarget,
                trunkLimitedTarget = rightUnsafeTarget,
                requestedRightClearanceM = rightUnsafeEvaluation.minimumClearanceM
            };
            Assert.That(controller.TrySetBilateralJointAngles(leftSafeTarget, rightUnsafeTarget,
                out bool leftClamped, out bool rightClamped), Is.True, controller.LastAdmissionError);
            Assert.That(leftClamped || rightClamped, Is.False);

            for (int sample = 0; sample < 180; sample++)
            {
                yield return null;
                Assert.That(controller.TryGetMotionFrame(SeatedHandSide.Left,
                    out UpperLimbMotionFrame leftFrame), Is.True);
                Assert.That(controller.TryGetMotionFrame(SeatedHandSide.Right,
                    out UpperLimbMotionFrame rightFrame), Is.True);
                Assert.That(leftFrame.hasCollisionEvaluation && leftFrame.isValid, Is.True);
                Assert.That(rightFrame.hasCollisionEvaluation && rightFrame.isValid, Is.True);
                Assert.That(leftFrame.collisionStatus, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                Assert.That(rightFrame.collisionStatus, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                Assert.That(UpperLimbKinematics.TryForward(leftGeometry, leftFrame.finalOutputAngles,
                    controller.romProfile, out UpperLimbKinematicPose actualLeftPose, out _), Is.True);
                Assert.That(UpperLimbKinematics.TryForward(rightGeometry, rightFrame.finalOutputAngles,
                    controller.romProfile, out UpperLimbKinematicPose actualRightPose, out _), Is.True);
                UpperLimbCollisionEvaluation actualLeft = EvaluateProxy(
                    controller, bodySpace, actualLeftPose, actualRightPose);
                UpperLimbCollisionEvaluation actualRight = EvaluateProxy(
                    controller, bodySpace, actualRightPose, actualLeftPose);
                Assert.That(actualLeft.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                Assert.That(actualRight.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                evidence.minimumLeftClearanceM = Mathf.Min(
                    evidence.minimumLeftClearanceM, actualLeft.minimumClearanceM);
                evidence.minimumRightClearanceM = Mathf.Min(
                    evidence.minimumRightClearanceM, actualRight.minimumClearanceM);
                evidence.maximumFkWristResidualM = Mathf.Max(
                    evidence.maximumFkWristResidualM,
                    Vector3.Distance(UpperLimbCoordinateFrames.WorldToBodyPosition(
                        bodySpace, body.leftWrist.position), actualLeftPose.wristPositionBodyM),
                    Vector3.Distance(UpperLimbCoordinateFrames.WorldToBodyPosition(
                        bodySpace, body.rightWrist.position), actualRightPose.wristPositionBodyM));
                evidence.maximumSegmentLengthResidualM = Mathf.Max(
                    evidence.maximumSegmentLengthResidualM,
                    SegmentResidual(body.leftUpperArm, body.leftElbow, leftGeometry.upperArmLengthM),
                    SegmentResidual(body.leftElbow, body.leftWrist, leftGeometry.forearmLengthM),
                    SegmentResidual(body.rightUpperArm, body.rightElbow, rightGeometry.upperArmLengthM),
                    SegmentResidual(body.rightElbow, body.rightWrist, rightGeometry.forearmLengthM));
                evidence.sampleCount++;

                bool leftReached = controller.LeftCurrent.ApproximatelyEquals(leftSafeTarget, 0.5f);
                bool rightLimited = HasControlEvent(events, 0,
                    UpperLimbControlEventKind.CollisionMotionLimited, SeatedHandSide.Right);
                if (sample >= 10 && leftReached && rightLimited) break;
            }

            evidence.finalLeftAngles = controller.LeftCurrent;
            evidence.finalRightAngles = controller.RightCurrent;
            evidence.safeSideReachedTarget = controller.LeftCurrent.ApproximatelyEquals(leftSafeTarget, 0.5f);
            evidence.safeSideCollisionLimited = HasControlEvent(events, 0,
                UpperLimbControlEventKind.CollisionMotionLimited, SeatedHandSide.Left);
            evidence.constrainedSideCollisionLimited = HasControlEvent(events, 0,
                UpperLimbControlEventKind.CollisionMotionLimited, SeatedHandSide.Right);
            evidence.constrainedSideReachedUnsafeTarget = controller.RightCurrent.ApproximatelyEquals(
                rightUnsafeTarget, 0.5f);
            evidence.rightTargetResidualDeg = MaxJointAngleDifference(
                controller.RightCurrent, rightUnsafeTarget);
            evidence.leftWristTravelM = Vector3.Distance(leftWristStart, body.leftWrist.position);
            evidence.rightWristTravelM = Vector3.Distance(rightWristStart, body.rightWrist.position);
            evidence.staticAnchorDriftM = Vector3.Distance(anchorStart, bodySpace.position);
            evidence.staticAnchorDriftDeg = Quaternion.Angle(anchorRotationStart, bodySpace.rotation);
            WriteIndependenceEvidence(evidence);

            Assert.That(evidence.safeSideReachedTarget, Is.True,
                "The left arm's safe target must remain fully reachable while right is trunk-limited.");
            Assert.That(evidence.safeSideCollisionLimited, Is.False,
                "An isolated right trunk constraint must not emit a left collision-limit event.");
            Assert.That(evidence.constrainedSideCollisionLimited, Is.True,
                "The right arm must emit CollisionMotionLimited for its unsafe trunk path.");
            Assert.That(evidence.constrainedSideReachedUnsafeTarget, Is.False,
                "The right arm must not reach its proxy-penetrating target.");
            Assert.That(evidence.rightTargetResidualDeg, Is.GreaterThan(1f));
            Assert.That(evidence.leftWristTravelM, Is.GreaterThan(0.02f));
            Assert.That(evidence.sampleCount, Is.GreaterThan(0));
            Assert.That(evidence.minimumLeftClearanceM,
                Is.GreaterThanOrEqualTo(-controller.collisionPenetrationToleranceM - 0.001f));
            Assert.That(evidence.minimumRightClearanceM,
                Is.GreaterThanOrEqualTo(-controller.collisionPenetrationToleranceM - 0.001f));
            Assert.That(evidence.maximumFkWristResidualM, Is.LessThan(0.001f));
            Assert.That(evidence.maximumSegmentLengthResidualM, Is.LessThan(0.001f));
            Assert.That(evidence.staticAnchorDriftM, Is.LessThan(0.0001f));
            Assert.That(evidence.staticAnchorDriftDeg, Is.LessThan(0.01f));
            Assert.That(Vector3.Distance(lowerProxyStart, lowerProxy.transform.position), Is.LessThan(0.0001f));
            Assert.That(Vector3.Distance(upperProxyStart, upperProxy.transform.position), Is.LessThan(0.0001f));
            controller.ControlEventProduced -= events.Add;
            yield return null;
        }
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_captureDeltaChanged)
            {
                Time.captureDeltaTime = _previousCaptureDelta;
                _captureDeltaChanged = false;
            }
            if (_root) Object.Destroy(_root);
            yield return null;
            _root = null;
        }

        static bool TryFindSafeMovingTarget(
            BilateralUpperLimbController controller, Transform bodySpace,
            UpperLimbArmGeometry leftGeometry, UpperLimbArmGeometry rightGeometry,
            UpperLimbJointAngles startLeft, UpperLimbJointAngles startRight,
            out UpperLimbJointAngles target)
        {
            target = startLeft;
            float bestDistance = float.PositiveInfinity;
            bool found = false;
            float[] deltas = { -15f, 15f, -20f, 20f, -30f, 30f };
            if (!UpperLimbKinematics.TryForward(leftGeometry, startLeft,
                    controller.romProfile, out UpperLimbKinematicPose startPose, out _) ||
                !UpperLimbKinematics.TryForward(rightGeometry, startRight,
                    controller.romProfile, out UpperLimbKinematicPose rightPose, out _))
                return false;
            for (int joint = 0; joint < 4; joint++)
            for (int i = 0; i < deltas.Length; i++)
            {
                UpperLimbJointAngles requested = startLeft;
                if (joint == 0) requested.shoulderFlexionDeg += deltas[i];
                else if (joint == 1) requested.shoulderAbductionDeg += deltas[i];
                else if (joint == 2) requested.shoulderRotationDeg += deltas[i];
                else requested.elbowFlexionDeg += deltas[i];
                UpperLimbJointAngles candidate = controller.romProfile.Clamp(requested, out bool clamped);
                if (clamped || !UpperLimbKinematics.TryForward(leftGeometry, candidate,
                        controller.romProfile, out UpperLimbKinematicPose candidatePose, out _))
                    continue;
                UpperLimbCollisionEvaluation left = EvaluateProxy(
                    controller, bodySpace, candidatePose, rightPose);
                UpperLimbCollisionEvaluation right = EvaluateProxy(
                    controller, bodySpace, rightPose, candidatePose);
                if (left.status == UpperLimbCollisionStatus.Penetration ||
                    right.status == UpperLimbCollisionStatus.Penetration ||
                    Vector3.Distance(startPose.wristPositionBodyM, candidatePose.wristPositionBodyM) < 0.02f)
                    continue;
                float distance = MaxJointAngleDifference(candidate, startLeft);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                target = candidate;
                found = true;
            }
            return found;
        }

        static bool TryFindDeepestTrunkUnsafeTarget(
            BilateralUpperLimbController controller, Transform bodySpace,
            UpperLimbArmGeometry geometry, UpperLimbJointAngles start,
            UpperLimbCollisionEvaluation baseline,
            out UpperLimbJointAngles target, out UpperLimbCollisionEvaluation targetEvaluation)
        {
            target = start;
            targetEvaluation = UpperLimbCollisionEvaluation.NotEvaluated;
            float deepestClearance = float.PositiveInfinity;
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
                    controller, bodySpace, pose, default, false);
                if (evaluation.status != UpperLimbCollisionStatus.Penetration ||
                    (baseline.status == UpperLimbCollisionStatus.Penetration &&
                     evaluation.minimumClearanceM >= baseline.minimumClearanceM - 0.0001f) ||
                    evaluation.minimumClearanceM >= deepestClearance)
                    continue;
                deepestClearance = evaluation.minimumClearanceM;
                target = candidate;
                targetEvaluation = evaluation;
                found = true;
            }
            return found;
        }

        static bool HasControlEvent(
            List<UpperLimbControlEvent> events, int startIndex,
            UpperLimbControlEventKind kind, SeatedHandSide side)
        {
            for (int i = Mathf.Max(0, startIndex); i < events.Count; i++)
                if (events[i].eventKind == kind && events[i].side == side)
                    return true;
            return false;
        }

        static float MaxJointAngleDifference(UpperLimbJointAngles a, UpperLimbJointAngles b)
        {
            float maximum = 0f;
            for (int joint = 0; joint < 10; joint++)
                maximum = Mathf.Max(maximum, Mathf.Abs(a.Get(joint) - b.Get(joint)));
            return maximum;
        }

        static float SegmentResidual(Transform start, Transform end, float expectedLengthM) =>
            Mathf.Abs(Vector3.Distance(start.position, end.position) - expectedLengthM);

        static void WriteIndependenceEvidence(Game03BilateralIndependenceEvidence evidence)
        {
            string outputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", IndependenceEvidencePath));
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllText(outputPath, JsonUtility.ToJson(evidence, true));
            Debug.Log("[Game03BilateralCollisionIndependence] Runtime evidence saved: " + outputPath);
        }

        static bool TryFindNearestUnsafeTarget(
            BilateralUpperLimbController controller, Transform bodySpace, SeatedHandSide side,
            UpperLimbArmGeometry geometry, UpperLimbJointAngles start,
            UpperLimbKinematicPose oppositePose, UpperLimbCollisionEvaluation baseline,
            out UpperLimbJointAngles target, out UpperLimbCollisionEvaluation targetEvaluation,
            out UpperLimbJointAngles nearestTarget, out float nearestTargetClearance)
        {
            target = start;
            targetEvaluation = UpperLimbCollisionEvaluation.NotEvaluated;
            nearestTarget = start;
            nearestTargetClearance = float.PositiveInfinity;
            float nearestDistance = float.PositiveInfinity;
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
                        controller.romProfile, out UpperLimbKinematicPose candidatePose, out _))
                    continue;

                UpperLimbCollisionEvaluation evaluation = EvaluateProxy(
                    controller, bodySpace, candidatePose, oppositePose);
                if (evaluation.minimumClearanceM < nearestTargetClearance)
                {
                    nearestTargetClearance = evaluation.minimumClearanceM;
                    nearestTarget = candidate;
                }
                bool unsafeRelativeToBaseline = baseline.status == UpperLimbCollisionStatus.Penetration
                    ? evaluation.minimumClearanceM < baseline.minimumClearanceM - 0.0001f
                    : evaluation.status == UpperLimbCollisionStatus.Penetration;
                if (!unsafeRelativeToBaseline)
                    continue;

                float distance = Mathf.Abs(candidate.shoulderFlexionDeg - start.shoulderFlexionDeg) +
                    Mathf.Abs(candidate.shoulderAbductionDeg - start.shoulderAbductionDeg) +
                    Mathf.Abs(candidate.shoulderRotationDeg - start.shoulderRotationDeg) +
                    Mathf.Abs(candidate.elbowFlexionDeg - start.elbowFlexionDeg);
                if (distance >= nearestDistance)
                    continue;
                nearestDistance = distance;
                target = candidate;
                targetEvaluation = evaluation;
                found = true;
            }
            return found;
        }

        static List<Game03CrossingTargetCandidate> CollectMidlineCrossingTargets(
            BilateralUpperLimbController controller, SeatedHandSide side,
            UpperLimbArmGeometry geometry, UpperLimbJointAngles start, int maximumCount)
        {
            var candidates = new List<Game03CrossingTargetCandidate>();
            if (!UpperLimbKinematics.TryForward(geometry, start,
                    controller.romProfile, out UpperLimbKinematicPose startPose, out _))
                return candidates;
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
                        controller.romProfile, out UpperLimbKinematicPose pose, out _) ||
                    Mathf.Sign(pose.wristPositionBodyM.x) == shoulderSide)
                    continue;

                float distance = Mathf.Abs(candidate.shoulderFlexionDeg - start.shoulderFlexionDeg) +
                    Mathf.Abs(candidate.shoulderAbductionDeg - start.shoulderAbductionDeg) +
                    Mathf.Abs(candidate.shoulderRotationDeg - start.shoulderRotationDeg) +
                    Mathf.Abs(candidate.elbowFlexionDeg - start.elbowFlexionDeg);
                candidates.Add(new Game03CrossingTargetCandidate
                {
                    angles = candidate,
                    pose = pose,
                    jointDistanceDeg = distance
                });
            }

            candidates.Sort((a, b) => a.jointDistanceDeg.CompareTo(b.jointDistanceDeg));
            if (candidates.Count > maximumCount)
                candidates.RemoveRange(maximumCount, candidates.Count - maximumCount);
            return candidates;
        }

        static bool TryFindInterArmCrossingPair(
            BilateralUpperLimbController controller, Transform bodySpace,
            UpperLimbArmGeometry leftGeometry, UpperLimbJointAngles startLeft,
            UpperLimbArmGeometry rightGeometry, UpperLimbJointAngles startRight,
            List<Game03CrossingTargetCandidate> leftCandidates,
            List<Game03CrossingTargetCandidate> rightCandidates,
            out UpperLimbJointAngles targetLeft, out UpperLimbJointAngles targetRight,
            out UpperLimbKinematicPose targetLeftPose, out UpperLimbKinematicPose targetRightPose,
            out UpperLimbCollisionEvaluation firstInterArmHit,
            out float firstHitFraction, out float totalJointDistance)
        {
            targetLeft = startLeft;
            targetRight = startRight;
            targetLeftPose = default;
            targetRightPose = default;
            firstInterArmHit = UpperLimbCollisionEvaluation.NotEvaluated;
            firstHitFraction = 0f;
            totalJointDistance = float.PositiveInfinity;
            bool found = false;

            foreach (Game03CrossingTargetCandidate left in leftCandidates)
            foreach (Game03CrossingTargetCandidate right in rightCandidates)
            {
                float distance = left.jointDistanceDeg + right.jointDistanceDeg;
                if (distance >= totalJointDistance)
                    continue;

                bool trunkStayedSafe = true;
                bool foundInterArmHit = false;
                UpperLimbCollisionEvaluation collisionAtHit = UpperLimbCollisionEvaluation.NotEvaluated;
                float hitFraction = 0f;
                const int pathSamples = 24;
                for (int sample = 1; sample <= pathSamples; sample++)
                {
                    float fraction = (float)sample / pathSamples;
                    UpperLimbJointAngles leftAngles = InterpolateAngles(startLeft, left.angles, fraction);
                    UpperLimbJointAngles rightAngles = InterpolateAngles(startRight, right.angles, fraction);
                    if (!UpperLimbKinematics.TryForward(leftGeometry, leftAngles,
                            controller.romProfile, out UpperLimbKinematicPose leftPose, out _) ||
                        !UpperLimbKinematics.TryForward(rightGeometry, rightAngles,
                            controller.romProfile, out UpperLimbKinematicPose rightPose, out _))
                    {
                        trunkStayedSafe = false;
                        break;
                    }

                    UpperLimbCollisionEvaluation leftTrunkOnly = EvaluateProxy(
                        controller, bodySpace, leftPose, default, false);
                    UpperLimbCollisionEvaluation rightTrunkOnly = EvaluateProxy(
                        controller, bodySpace, rightPose, default, false);
                    if (leftTrunkOnly.status == UpperLimbCollisionStatus.Penetration ||
                        rightTrunkOnly.status == UpperLimbCollisionStatus.Penetration)
                    {
                        trunkStayedSafe = false;
                        break;
                    }

                    UpperLimbCollisionEvaluation leftPair = EvaluateProxy(
                        controller, bodySpace, leftPose, rightPose);
                    UpperLimbCollisionEvaluation rightPair = EvaluateProxy(
                        controller, bodySpace, rightPose, leftPose);
                    if (leftPair.status == UpperLimbCollisionStatus.Penetration ||
                        rightPair.status == UpperLimbCollisionStatus.Penetration)
                    {
                        collisionAtHit = leftPair.status == UpperLimbCollisionStatus.Penetration
                            ? leftPair : rightPair;
                        foundInterArmHit = collisionAtHit.evaluatedOppositeArm;
                        hitFraction = fraction;
                        break;
                    }
                }

                if (!trunkStayedSafe || !foundInterArmHit)
                    continue;
                targetLeft = left.angles;
                targetRight = right.angles;
                targetLeftPose = left.pose;
                targetRightPose = right.pose;
                firstInterArmHit = collisionAtHit;
                firstHitFraction = hitFraction;
                totalJointDistance = distance;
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

        static float GetSegmentLengthResidual(
            FullBodyPoseController body, SeatedHandSide side, UpperLimbArmGeometry geometry)
        {
            Transform upper = side == SeatedHandSide.Left ? body.leftUpperArm : body.rightUpperArm;
            Transform elbow = side == SeatedHandSide.Left ? body.leftElbow : body.rightElbow;
            Transform wrist = side == SeatedHandSide.Left ? body.leftWrist : body.rightWrist;
            return Mathf.Max(
                Mathf.Abs(Vector3.Distance(upper.position, elbow.position) - geometry.upperArmLengthM),
                Mathf.Abs(Vector3.Distance(elbow.position, wrist.position) - geometry.forearmLengthM));
        }

        sealed class Game03CrossingTargetCandidate
        {
            public UpperLimbJointAngles angles;
            public UpperLimbKinematicPose pose;
            public float jointDistanceDeg;
        }
        static UpperLimbCollisionEvaluation EvaluateProxy(
            BilateralUpperLimbController controller, Transform bodySpace,
            UpperLimbKinematicPose armPose, UpperLimbKinematicPose oppositePose,
            bool hasOppositeArm = true)
        {
            Vector3 trunkStartBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, controller.trunkCollisionLower.position);
            Vector3 trunkEndBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, controller.trunkCollisionUpper.position);
            // The evaluator returns clearance for the requested side's capsule chain.
            return UpperLimbCollisionEvaluator.Evaluate(
                armPose, controller.upperArmCollisionRadiusM, controller.forearmCollisionRadiusM,
                trunkStartBodyM, trunkEndBodyM, controller.trunkCollisionRadiusM,
                oppositePose, hasOppositeArm, controller.collisionContactMarginM,
                controller.collisionPenetrationToleranceM);
        }

        static void WriteInterArmEvidence(Game03InterArmCrossingEvidence evidence)
        {
            string outputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", InterArmEvidencePath));
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllText(outputPath, JsonUtility.ToJson(evidence, true));
            Debug.Log("[Game03ArmOnlyInterArmCollision] Runtime evidence saved: " + outputPath);
        }

        static float[] ToJointArray(UpperLimbJointAngles angles)
        {
            var values = new float[10];
            for (int i = 0; i < values.Length; i++) values[i] = angles.Get(i);
            return values;
        }

        static string AnglesText(UpperLimbJointAngles angles)
        {
            var values = new string[10];
            for (int i = 0; i < values.Length; i++)
                values[i] = angles.Get(i).ToString("F2", CultureInfo.InvariantCulture);
            return string.Join(",", values);
        }

        static string VectorText(Vector3 value) =>
            "(" + value.x.ToString("F3", CultureInfo.InvariantCulture) + "," +
            value.y.ToString("F3", CultureInfo.InvariantCulture) + "," +
            value.z.ToString("F3", CultureInfo.InvariantCulture) + ")";

        static void WriteEvidence(Game03CollisionPathEvidence evidence)
        {
            string outputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", EvidencePath));
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllText(outputPath, JsonUtility.ToJson(evidence, true));
            Debug.Log("[Game03ArmOnlyCollision] Runtime evidence saved: " + outputPath);
        }
    }

    [Serializable]
    public sealed class Game03CollisionPathEvidence
    {
        public int schemaVersion = 1;
        public string evidenceType;
        public string armScope;
        public string collisionModel;
        public string collisionAuthority;
        public bool simulatedSoftwareOnly;
        public Vector3 trunkProxyLowerBodyM;
        public Vector3 trunkProxyUpperBodyM;
        public float trunkProxyRadiusM;
        public List<Game03CollisionSideReport> sides = new List<Game03CollisionSideReport>();
        public float staticBodyAnchorPositionDriftM;
        public float staticBodyAnchorRotationDriftDeg;
        public float staticProxyLowerLandmarkDriftM;
        public float staticProxyUpperLandmarkDriftM;
    }

    [Serializable]
    public sealed class Game03CollisionSideReport
    {
        public string side;
        public string baselineStatus;
        public float baselineClearanceM;
        public string requestedTargetStatus;
        public float requestedTargetClearanceM;
        public float minimumObservedClearanceM;
        public bool collisionLimitedEventObserved;
        public bool collisionReleasedEventObserved;
        public bool recoveredToSafeStartPose;
        public float maximumFkPositionResidualM;
        public float maximumFkRotationResidualDeg;
        public float maximumSegmentLengthResidualM;
        public float maximumOppositeWristDriftM;
        public int readbackSampleCount;
        public List<Game03CollisionTraceSample> samples = new List<Game03CollisionTraceSample>();
    }

    [Serializable]
    public sealed class Game03CollisionTraceSample
    {
        public int index;
        public double timestampS;
        public string collisionStatus;
        public float minimumClearanceM;
        public float[] jointAnglesDeg;
        public Vector3 wristBodyM;
        public float fkPositionResidualM;
        public float fkRotationResidualDeg;
        public float segmentLengthResidualM;
        public float oppositeWristDriftM;
    }

    [Serializable]
    public sealed class Game03BilateralIndependenceEvidence
    {
        public int schemaVersion = 1;
        public string evidenceType = "game03_bilateral_collision_independence_readback";
        public string armScope = "bilateral arms and hands; bodySpace and trunk proxy fixed";
        public string collisionModel = UpperLimbCollisionEvaluator.ModelId;
        public string collisionAuthority = "metric geometric capsule proxy only; not Unity Collider contact or tissue contact";
        public bool simulatedSoftwareOnly = true;
        public UpperLimbJointAngles safeMovingTarget;
        public UpperLimbJointAngles trunkLimitedTarget;
        public UpperLimbJointAngles finalLeftAngles;
        public UpperLimbJointAngles finalRightAngles;
        public float requestedRightClearanceM;
        public float rightTargetResidualDeg;
        public float minimumLeftClearanceM = float.PositiveInfinity;
        public float minimumRightClearanceM = float.PositiveInfinity;
        public bool safeSideReachedTarget;
        public bool safeSideCollisionLimited;
        public bool constrainedSideCollisionLimited;
        public bool constrainedSideReachedUnsafeTarget;
        public int sampleCount;
        public float leftWristTravelM;
        public float rightWristTravelM;
        public float maximumFkWristResidualM;
        public float maximumSegmentLengthResidualM;
        public float staticAnchorDriftM;
        public float staticAnchorDriftDeg;
    }

    [Serializable]
    public sealed class Game03InterArmCrossingEvidence
    {
        public int schemaVersion = 1;
        public string evidenceType;
        public string armScope;
        public string collisionModel;
        public string collisionAuthority;
        public bool simulatedSoftwareOnly;
        public Vector3 leftTargetWristBodyM;
        public Vector3 rightTargetWristBodyM;
        public float[] leftTargetJointAnglesDeg;
        public float[] rightTargetJointAnglesDeg;
        public bool leftTargetCrossesBodyMidline;
        public bool rightTargetCrossesBodyMidline;
        public float requestedPathFirstInterArmHitFraction;
        public float requestedPathFirstInterArmClearanceM;
        public string requestedPathFirstInterArmStatus;
        public float totalJointDistanceDeg;
        public Vector3 remoteTrunkProxyLowerBodyM;
        public Vector3 remoteTrunkProxyUpperBodyM;
        public bool leftCollisionLimitedEventObserved;
        public bool rightCollisionLimitedEventObserved;
        public bool leftCollisionReleasedEventObserved;
        public bool rightCollisionReleasedEventObserved;
        public bool recoveredToSafeStartPair;
        public float minimumObservedInterArmClearanceM = float.PositiveInfinity;
        public float minimumObservedTrunkOnlyClearanceM = float.PositiveInfinity;
        public float maximumFkWristResidualM;
        public float maximumSegmentLengthResidualM;
        public float staticAnchorPositionDriftM;
        public float staticAnchorRotationDriftDeg;
        public int sampleCount;
        public List<Game03InterArmCrossingSample> samples = new List<Game03InterArmCrossingSample>();
    }

    [Serializable]
    public sealed class Game03InterArmCrossingSample
    {
        public int index;
        public double timestampS;
        public string leftCollisionStatus;
        public string rightCollisionStatus;
        public float minimumClearanceM;
        public float[] leftAnglesDeg;
        public float[] rightAnglesDeg;
        public Vector3 leftWristBodyM;
        public Vector3 rightWristBodyM;
        public float maximumFkWristResidualM;
        public float maximumSegmentLengthResidualM;
    }
}
