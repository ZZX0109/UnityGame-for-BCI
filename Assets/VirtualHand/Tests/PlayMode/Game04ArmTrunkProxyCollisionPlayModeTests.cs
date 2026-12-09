#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Rig;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// Verifies Game04's existing arm adapter against a fixed, metric trunk
    /// capsule proxy. The proxy is geometric test data, not Unity physics or
    /// real tissue contact. Only the bare arm mesh and hands are rendered.
    /// </summary>
    public sealed class Game04ArmTrunkProxyCollisionPlayModeTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const string ArmMeshPath = "Assets/VirtualHand/Experiments/UpperLimbCore/UpperLimbProximalBareArmPreview.asset";
        const string ArmMeshName = "UpperLimbProximalBareArmPreview";
        const string EvidencePath = "evidence/SHARED-MOTION-R10/game04-arm-trunk-proxy-collision-runtime.json";
        const string IndependenceEvidencePath = "evidence/ARM-INDEPENDENT-MOTION-R1/game04-bilateral-collision-independence-runtime.json";
        const float StepS = 1f / 60f;
        const float ResidualToleranceM = 0.001f;
        static readonly float[] CandidateDeltas = { -90f, -60f, -45f, -30f, -20f, -15f, 15f, 20f, 30f, 45f, 60f, 90f };

        [Serializable]
        sealed class CollisionEvidence
        {
            public string recordType = "game04_arm_trunk_proxy_collision_readback";
            public int schemaVersion = 1;
            public string scope = "bilateral arms and hands; bodySpace and trunk proxy fixed";
            public string collisionModel = UpperLimbCollisionEvaluator.ModelId;
            public string collisionAuthority = "metric geometric capsule proxy only; not Unity Collider contact or tissue contact";
            public string inputProvenance = "Simulated";
            public bool softwareSimulationOnly = true;
            public Vector3 trunkProxyLowerBodyM;
            public Vector3 trunkProxyUpperBodyM;
            public float trunkProxyRadiusM;
            public Vector3 bodyAnchorStartWorldM;
            public float bodyAnchorDriftM;
            public float bodyAnchorDriftDeg;
            public float lowerProxyDriftM;
            public float upperProxyDriftM;
            public List<SideCollisionEvidence> sides = new List<SideCollisionEvidence>(2);
        }

        [Serializable]
        sealed class SideCollisionEvidence
        {
            public string side;
            public float baselineTrunkClearanceM;
            public float requestedTrunkClearanceM;
            public float minimumObservedTrunkClearanceM;
            public float maximumFkResidualM;
            public float maximumSegmentLengthResidualM;
            public float maximumOppositeWristDriftM;
            public float recoveryWristResidualM;
            public bool collisionMotionLimited;
            public bool collisionMotionReleased;
            public bool recovered;
            public int readbackSamples;
            public UpperLimbJointAngles requestedTarget;
            public List<float> trunkClearanceTraceM = new List<float>();
            public List<MotionReadbackSample> motionTrace = new List<MotionReadbackSample>();
        }

        [Serializable]
        sealed class MotionReadbackSample
        {
            public int sampleIndex;
            public float timestampS;
            public UpperLimbJointAngles finalOutputAngles;
            public Vector3 elbowPositionBodyM;
            public Vector3 wristPositionBodyM;
            public float trunkClearanceM;
        }

        [Serializable]
        sealed class BilateralIndependenceEvidence
        {
            public string recordType = "game04_bilateral_collision_independence_readback";
            public int schemaVersion = 1;
            public string scope = "bilateral arms and hands; bodySpace and trunk proxy fixed";
            public string collisionModel = UpperLimbCollisionEvaluator.ModelId;
            public string collisionAuthority = "metric geometric capsule proxy only; not Unity Collider contact or tissue contact";
            public bool softwareSimulationOnly = true;
            public string safeMovingSide = "Left";
            public string trunkLimitedSide = "Right";
            public UpperLimbJointAngles safeMovingTarget;
            public UpperLimbJointAngles trunkLimitedTarget;
            public float requestedTrunkClearanceM;
            public UpperLimbJointAngles finalLeftAngles;
            public UpperLimbJointAngles finalRightAngles;
            public bool safeSideReachedTarget;
            public bool safeSideCollisionLimited;
            public bool constrainedSideCollisionLimited;
            public bool constrainedSideReachedUnsafeTarget;
            public float constrainedTargetResidualDeg;
            public int sampleCount;
            public float leftWristTravelM;
            public float rightWristTravelM;
            public float minimumLeftClearanceM = float.PositiveInfinity;
            public float minimumRightClearanceM = float.PositiveInfinity;
            public float maximumFkWristResidualM;
            public float maximumSegmentLengthResidualM;
            public float bodyAnchorDriftM;
            public float bodyAnchorDriftDeg;
        }

        [UnityTest]
        public IEnumerator ArmOnlyAdapterLimitsStaticTrunkProxyPathsAndRecoversOnBothSides()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            StopSceneTraceRecorders();
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && !controller; i++)
            {
                controller = Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller) yield return null;
            }
            Assert.IsNotNull(controller, "The saved Game04 arm adapter was not found.");

            FullBodyPoseController body = controller.bodyController;
            Assert.IsNotNull(body);
            SkinnedMeshRenderer bodyRenderer = FindBodyRenderer(body.gameObject);
            Mesh armOnlyMesh = AssetDatabase.LoadAssetAtPath<Mesh>(ArmMeshPath);
            Assert.IsNotNull(bodyRenderer);
            Assert.IsNotNull(armOnlyMesh);
            Assert.AreEqual(ArmMeshName, armOnlyMesh.name);
            Assert.IsTrue(controller.GetComponent<UpperLimbForearmSkinTwist>().IsBound);

            Renderer[] renderers = body.GetComponentsInChildren<Renderer>(true);
            bool[] rendererEnabled = new bool[renderers.Length];
            for (int i = 0; i < renderers.Length; i++) rendererEnabled[i] = renderers[i].enabled;
            Animator[] animators = body.GetComponentsInChildren<Animator>(true);
            bool[] animatorEnabled = new bool[animators.Length];
            for (int i = 0; i < animators.Length; i++) animatorEnabled[i] = animators[i].enabled;

            Mesh originalMesh = bodyRenderer.sharedMesh;
            bool originalCollisionGuard = controller.preventProxyPenetration;
            float originalSpeed = controller.maximumJointSpeedDegPerSecond;
            float originalAcceleration = controller.maximumJointAccelerationDegPerSecondSquared;
            float originalTrunkRadius = controller.trunkCollisionRadiusM;
            Transform originalTrunkLower = controller.trunkCollisionLower;
            Transform originalTrunkUpper = controller.trunkCollisionUpper;
            float previousCaptureDelta = Time.captureDeltaTime;
            Transform bodyAnchor = controller.bodySpace ? controller.bodySpace : body.transform;
            Vector3 bodyAnchorStart = bodyAnchor.position;
            Quaternion bodyAnchorRotationStart = bodyAnchor.rotation;
            Transform lowerProxy = originalTrunkLower;
            Transform upperProxy = originalTrunkUpper;
            Vector3 lowerProxyStart = lowerProxy ? lowerProxy.position : Vector3.zero;
            Vector3 upperProxyStart = upperProxy ? upperProxy.position : Vector3.zero;
            var events = new List<UpperLimbControlEvent>();
            var evidence = new CollisionEvidence
            {
                bodyAnchorStartWorldM = bodyAnchorStart
            };

            try
            {
                Time.captureDeltaTime = StepS;
                for (int i = 0; i < renderers.Length; i++)
                    renderers[i].enabled = renderers[i] == bodyRenderer ||
                        IsBareForearm(renderers[i]) || IsUnderElenaHand(renderers[i].transform);
                for (int i = 0; i < animators.Length; i++) animators[i].enabled = false;
                AssertOnlyArmRenderersEnabled(renderers);

                Assert.IsNotNull(lowerProxy, "The saved Game04 scene must bind its fixed trunk proxy lower landmark.");
                Assert.IsNotNull(upperProxy, "The saved Game04 scene must bind its fixed trunk proxy upper landmark.");
                controller.preventProxyPenetration = true;
                controller.maximumJointSpeedDegPerSecond = 1000f;
                controller.maximumJointAccelerationDegPerSecondSquared = 10000f;
                controller.ControlEventProduced += events.Add;

                for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
                Assert.IsTrue(controller.IsReady, controller.LastAdmissionError);
                Assert.IsFalse(controller.CollisionGuardUnavailable,
                    "The configured static proxy and bound arm geometry must be available.");
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                    out UpperLimbArmGeometry leftGeometry));
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                    out UpperLimbArmGeometry rightGeometry));

                UpperLimbJointAngles startLeft = controller.LeftCurrent;
                UpperLimbJointAngles startRight = controller.RightCurrent;
                Assert.IsTrue(UpperLimbKinematics.TryForward(leftGeometry, startLeft,
                    controller.romProfile, out UpperLimbKinematicPose startLeftPose, out _));
                Assert.IsTrue(UpperLimbKinematics.TryForward(rightGeometry, startRight,
                    controller.romProfile, out UpperLimbKinematicPose startRightPose, out _));

                UpperLimbCollisionEvaluation leftBaseline = EvaluateTrunkOnly(
                    controller, bodyAnchor, startLeftPose);
                UpperLimbCollisionEvaluation rightBaseline = EvaluateTrunkOnly(
                    controller, bodyAnchor, startRightPose);
                Assert.That(leftBaseline.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration),
                    "The saved proxy must begin outside the left neutral arm.");
                Assert.That(rightBaseline.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration),
                    "The saved proxy must begin outside the right neutral arm.");
                bool foundLeft = TryFindUnsafeTarget(controller, bodyAnchor,
                    SeatedHandSide.Left, leftGeometry, startLeft, leftBaseline,
                    out UpperLimbJointAngles leftUnsafeTarget,
                    out UpperLimbCollisionEvaluation leftUnsafeEvaluation);
                bool foundRight = TryFindUnsafeTarget(controller, bodyAnchor,
                    SeatedHandSide.Right, rightGeometry, startRight, rightBaseline,
                    out UpperLimbJointAngles rightUnsafeTarget,
                    out UpperLimbCollisionEvaluation rightUnsafeEvaluation);
                Assert.IsTrue(foundLeft && foundRight,
                    "The saved fixed trunk proxy must admit a reachable penetrating target on both arms. " +
                    "Clearance baseline L/R=" + leftBaseline.minimumClearanceM.ToString("F4", CultureInfo.InvariantCulture) +
                    "/" + rightBaseline.minimumClearanceM.ToString("F4", CultureInfo.InvariantCulture) + " m.");

                evidence.trunkProxyLowerBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodyAnchor, lowerProxy.position);
                evidence.trunkProxyUpperBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    bodyAnchor, upperProxy.position);
                evidence.trunkProxyRadiusM = controller.trunkCollisionRadiusM;
                var setups = new[]
                {
                    new CollisionSideSetup(SeatedHandSide.Left, leftGeometry, startLeft,
                        startLeftPose, leftBaseline, leftUnsafeTarget, leftUnsafeEvaluation,
                        body.leftUpperArm, body.leftElbow, body.leftWrist, body.rightWrist,
                        Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position),
                        Vector3.Distance(body.leftElbow.position, body.leftWrist.position)),
                    new CollisionSideSetup(SeatedHandSide.Right, rightGeometry, startRight,
                        startRightPose, rightBaseline, rightUnsafeTarget, rightUnsafeEvaluation,
                        body.rightUpperArm, body.rightElbow, body.rightWrist, body.leftWrist,
                        Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position),
                        Vector3.Distance(body.rightElbow.position, body.rightWrist.position))
                };

                foreach (CollisionSideSetup setup in setups)
                {
                    Vector3 wristStart = setup.wrist.position;
                    Vector3 oppositeWristStart = setup.oppositeWrist.position;
                    int eventStart = events.Count;
                    var sideEvidence = new SideCollisionEvidence
                    {
                        side = setup.side.ToString(),
                        baselineTrunkClearanceM = setup.baseline.minimumClearanceM,
                        requestedTrunkClearanceM = setup.unsafeEvaluation.minimumClearanceM,
                        minimumObservedTrunkClearanceM = float.PositiveInfinity,
                        requestedTarget = setup.unsafeTarget
                    };

                    Assert.IsTrue(controller.TrySetJointAngles(setup.side, setup.unsafeTarget,
                        out UpperLimbJointAngles accepted, out bool wasClamped),
                        controller.LastAdmissionError);
                    Assert.IsFalse(wasClamped);
                    Assert.IsTrue(accepted.ApproximatelyEquals(setup.unsafeTarget, 0.001f));

                    int limitedAtFrame = -1;
                    for (int frameIndex = 0; frameIndex < 240; frameIndex++)
                    {
                        yield return null;
                        ObserveFrame(controller, bodyAnchor, setup, sideEvidence);
                        if (HasEvent(events, eventStart,
                                UpperLimbControlEventKind.CollisionMotionLimited, setup.side) &&
                            limitedAtFrame < 0)
                            limitedAtFrame = frameIndex;
                        if (limitedAtFrame >= 0 && frameIndex - limitedAtFrame >= 30)
                            break;
                    }

                    sideEvidence.collisionMotionLimited = HasEvent(events, eventStart,
                        UpperLimbControlEventKind.CollisionMotionLimited, setup.side);
                    Assert.IsTrue(sideEvidence.collisionMotionLimited,
                        setup.side + " unsafe arm path did not emit CollisionMotionLimited.");
                    Assert.That(sideEvidence.readbackSamples, Is.GreaterThan(0));
                    Assert.That(sideEvidence.minimumObservedTrunkClearanceM,
                        Is.GreaterThanOrEqualTo(-controller.collisionPenetrationToleranceM - 0.001f),
                        setup.side + " arm output crossed the configured proxy penetration threshold.");
                    Assert.That(sideEvidence.maximumFkResidualM, Is.LessThan(ResidualToleranceM));
                    Assert.That(sideEvidence.maximumSegmentLengthResidualM, Is.LessThan(ResidualToleranceM));
                    sideEvidence.maximumOppositeWristDriftM = Vector3.Distance(
                        oppositeWristStart, setup.oppositeWrist.position);
                    Assert.That(sideEvidence.maximumOppositeWristDriftM, Is.LessThan(ResidualToleranceM));

                    int releaseEventStart = events.Count;
                    Assert.IsTrue(controller.TrySetJointAngles(setup.side, setup.startAngles,
                        out _, out _), controller.LastAdmissionError);
                    for (int frameIndex = 0; frameIndex < 240; frameIndex++)
                    {
                        yield return null;
                        ObserveFrame(controller, bodyAnchor, setup, sideEvidence);
                        sideEvidence.recoveryWristResidualM = Vector3.Distance(
                            setup.wrist.position, wristStart);
                        if (!controller.CollisionMotionLimited &&
                            sideEvidence.recoveryWristResidualM <= ResidualToleranceM &&
                            MaxJointAngleDifference(CurrentAngles(controller, setup.side), setup.startAngles) <= 0.05f)
                            break;
                    }

                    sideEvidence.collisionMotionReleased = HasEvent(events, releaseEventStart,
                        UpperLimbControlEventKind.CollisionMotionReleased, setup.side);
                    sideEvidence.recovered = !controller.CollisionMotionLimited &&
                        sideEvidence.recoveryWristResidualM <= ResidualToleranceM &&
                        MaxJointAngleDifference(CurrentAngles(controller, setup.side), setup.startAngles) <= 0.05f;
                    Assert.IsTrue(sideEvidence.collisionMotionReleased,
                        setup.side + " safe return did not emit CollisionMotionReleased.");
                    Assert.IsTrue(sideEvidence.recovered,
                        setup.side + " arm did not recover to its safe start pose.");
                    evidence.sides.Add(sideEvidence);
                }

                evidence.bodyAnchorDriftM = Vector3.Distance(bodyAnchorStart, bodyAnchor.position);
                evidence.bodyAnchorDriftDeg = Quaternion.Angle(bodyAnchorRotationStart, bodyAnchor.rotation);
                evidence.lowerProxyDriftM = Vector3.Distance(lowerProxyStart, lowerProxy.position);
                evidence.upperProxyDriftM = Vector3.Distance(upperProxyStart, upperProxy.position);
                Assert.That(evidence.bodyAnchorDriftM, Is.LessThan(0.0001f));
                Assert.That(evidence.bodyAnchorDriftDeg, Is.LessThan(0.01f));
                Assert.That(evidence.lowerProxyDriftM, Is.LessThan(0.0001f));
                Assert.That(evidence.upperProxyDriftM, Is.LessThan(0.0001f));
                WriteEvidence(evidence);
            }
            finally
            {
                controller.ControlEventProduced -= events.Add;
                controller.trunkCollisionLower = originalTrunkLower;
                controller.trunkCollisionUpper = originalTrunkUpper;
                controller.trunkCollisionRadiusM = originalTrunkRadius;
                controller.preventProxyPenetration = originalCollisionGuard;
                controller.maximumJointSpeedDegPerSecond = originalSpeed;
                controller.maximumJointAccelerationDegPerSecondSquared = originalAcceleration;
                if (bodyRenderer) bodyRenderer.sharedMesh = originalMesh;
                for (int i = 0; i < renderers.Length; i++)
                    if (renderers[i]) renderers[i].enabled = rendererEnabled[i];
                for (int i = 0; i < animators.Length; i++)
                    if (animators[i]) animators[i].enabled = animatorEnabled[i];
                Time.captureDeltaTime = previousCaptureDelta;
                StopSceneTraceRecorders();
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator ArmOnlyBilateralCollisionConstraintLeavesOppositeArmMoving()
        {
            float previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = StepS;
            yield return EditorSceneManager.LoadSceneInPlayMode(
                ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            StopSceneTraceRecorders();
            yield return null;

            BilateralUpperLimbController controller = null;
            for (int i = 0; i < 180 && !controller; i++)
            {
                controller = Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller) yield return null;
            }
            Assert.IsNotNull(controller, "The saved Game04 arm adapter was not found.");
            FullBodyPoseController body = controller.bodyController;
            Assert.IsNotNull(body);
            SkinnedMeshRenderer bodyRenderer = FindBodyRenderer(body.gameObject);
            Mesh armOnlyMesh = AssetDatabase.LoadAssetAtPath<Mesh>(ArmMeshPath);
            Assert.IsNotNull(bodyRenderer);
            Assert.IsNotNull(armOnlyMesh);
            Assert.IsTrue(controller.GetComponent<UpperLimbForearmSkinTwist>().IsBound);

            Renderer[] renderers = body.GetComponentsInChildren<Renderer>(true);
            bool[] rendererEnabled = new bool[renderers.Length];
            for (int i = 0; i < renderers.Length; i++) rendererEnabled[i] = renderers[i].enabled;
            Animator[] animators = body.GetComponentsInChildren<Animator>(true);
            bool[] animatorEnabled = new bool[animators.Length];
            for (int i = 0; i < animators.Length; i++) animatorEnabled[i] = animators[i].enabled;
            Mesh originalMesh = bodyRenderer.sharedMesh;
            var events = new List<UpperLimbControlEvent>();
            Transform bodyAnchor = controller.bodySpace ? controller.bodySpace : body.transform;
            Transform lowerProxy = controller.trunkCollisionLower;
            Transform upperProxy = controller.trunkCollisionUpper;
            Assert.IsNotNull(lowerProxy);
            Assert.IsNotNull(upperProxy);
            Vector3 bodyAnchorStart = bodyAnchor.position;
            Quaternion bodyAnchorRotationStart = bodyAnchor.rotation;
            Vector3 lowerProxyStart = lowerProxy.position;
            Vector3 upperProxyStart = upperProxy.position;
            Vector3 leftWristStart = body.leftWrist.position;
            Vector3 rightWristStart = body.rightWrist.position;
            float leftUpperArmLengthM = Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position);
            float leftForearmLengthM = Vector3.Distance(body.leftElbow.position, body.leftWrist.position);
            float rightUpperArmLengthM = Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position);
            float rightForearmLengthM = Vector3.Distance(body.rightElbow.position, body.rightWrist.position);

            try
            {
                for (int i = 0; i < renderers.Length; i++)
                    renderers[i].enabled = renderers[i] == bodyRenderer ||
                        IsBareForearm(renderers[i]) || IsUnderElenaHand(renderers[i].transform);
                for (int i = 0; i < animators.Length; i++) animators[i].enabled = false;
                AssertOnlyArmRenderersEnabled(renderers);
                controller.preventProxyPenetration = true;
                controller.maximumJointSpeedDegPerSecond = 1000f;
                controller.maximumJointAccelerationDegPerSecondSquared = 10000f;
                controller.ControlEventProduced += events.Add;

                for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
                Assert.IsTrue(controller.IsReady, controller.LastAdmissionError);
                Assert.IsFalse(controller.CollisionGuardUnavailable);
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                    out UpperLimbArmGeometry leftGeometry));
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                    out UpperLimbArmGeometry rightGeometry));
                UpperLimbJointAngles startLeft = controller.LeftCurrent;
                UpperLimbJointAngles startRight = controller.RightCurrent;
                Assert.IsTrue(UpperLimbKinematics.TryForward(leftGeometry, startLeft,
                    controller.romProfile, out UpperLimbKinematicPose startLeftPose, out _));
                Assert.IsTrue(UpperLimbKinematics.TryForward(rightGeometry, startRight,
                    controller.romProfile, out UpperLimbKinematicPose startRightPose, out _));

                UpperLimbCollisionEvaluation leftBaseline = EvaluateCollisionPair(
                    controller, bodyAnchor, startLeftPose, startRightPose,
                    out _, out UpperLimbCollisionEvaluation rightBaseline);
                Assert.That(leftBaseline.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                Assert.That(rightBaseline.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                Assert.IsTrue(TryFindSafeMovingTarget(controller, bodyAnchor,
                    leftGeometry, rightGeometry, startLeft, startRight,
                    out UpperLimbJointAngles leftSafeTarget),
                    "The left arm needs a small, collision-safe target with measurable wrist travel.");
                UpperLimbCollisionEvaluation rightTrunkBaseline = EvaluateTrunkOnly(
                    controller, bodyAnchor, startRightPose);
                Assert.IsTrue(TryFindDeepestUnsafeTarget(controller, bodyAnchor,
                    rightGeometry, startRight, rightTrunkBaseline,
                    out UpperLimbJointAngles rightUnsafeTarget,
                    out UpperLimbCollisionEvaluation rightUnsafeEvaluation),
                    "The fixed trunk proxy needs a reachable unsafe target for the right arm.");

                var evidence = new BilateralIndependenceEvidence
                {
                    safeMovingTarget = leftSafeTarget,
                    trunkLimitedTarget = rightUnsafeTarget,
                    requestedTrunkClearanceM = rightUnsafeEvaluation.minimumClearanceM,
                    minimumLeftClearanceM = float.PositiveInfinity,
                    minimumRightClearanceM = float.PositiveInfinity
                };
                Assert.IsTrue(controller.TrySetBilateralJointAngles(
                    leftSafeTarget, rightUnsafeTarget, out bool leftClamped, out bool rightClamped),
                    controller.LastAdmissionError);
                Assert.IsFalse(leftClamped);
                Assert.IsFalse(rightClamped);

                for (int sample = 0; sample < 360; sample++)
                {
                    yield return null;
                    Assert.IsTrue(controller.TryGetMotionFrame(SeatedHandSide.Left,
                        out UpperLimbMotionFrame leftFrame));
                    Assert.IsTrue(controller.TryGetMotionFrame(SeatedHandSide.Right,
                        out UpperLimbMotionFrame rightFrame));
                    Assert.IsTrue(leftFrame.hasCollisionEvaluation && leftFrame.isValid);
                    Assert.IsTrue(rightFrame.hasCollisionEvaluation && rightFrame.isValid);
                    Assert.That(leftFrame.collisionStatus, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                    Assert.That(rightFrame.collisionStatus, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                    Assert.IsTrue(UpperLimbKinematics.TryForward(leftGeometry,
                        leftFrame.finalOutputAngles, controller.romProfile,
                        out UpperLimbKinematicPose actualLeftPose, out _));
                    Assert.IsTrue(UpperLimbKinematics.TryForward(rightGeometry,
                        rightFrame.finalOutputAngles, controller.romProfile,
                        out UpperLimbKinematicPose actualRightPose, out _));
                    UpperLimbCollisionEvaluation actualLeft = EvaluateTrunkOnly(
                        controller, bodyAnchor, actualLeftPose);
                    UpperLimbCollisionEvaluation actualRight = EvaluateTrunkOnly(
                        controller, bodyAnchor, actualRightPose);
                    Assert.That(actualLeft.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                    Assert.That(actualRight.status, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration));
                    evidence.minimumLeftClearanceM = Mathf.Min(
                        evidence.minimumLeftClearanceM, actualLeft.minimumClearanceM);
                    evidence.minimumRightClearanceM = Mathf.Min(
                        evidence.minimumRightClearanceM, actualRight.minimumClearanceM);
                    evidence.maximumFkWristResidualM = Mathf.Max(
                        evidence.maximumFkWristResidualM,
                        Vector3.Distance(UpperLimbCoordinateFrames.WorldToBodyPosition(
                            bodyAnchor, body.leftWrist.position), actualLeftPose.wristPositionBodyM),
                        Vector3.Distance(UpperLimbCoordinateFrames.WorldToBodyPosition(
                            bodyAnchor, body.rightWrist.position), actualRightPose.wristPositionBodyM));
                    evidence.maximumSegmentLengthResidualM = Mathf.Max(
                        evidence.maximumSegmentLengthResidualM,
                        Mathf.Abs(Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position) - leftUpperArmLengthM),
                        Mathf.Abs(Vector3.Distance(body.leftElbow.position, body.leftWrist.position) - leftForearmLengthM),
                        Mathf.Abs(Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position) - rightUpperArmLengthM),
                        Mathf.Abs(Vector3.Distance(body.rightElbow.position, body.rightWrist.position) - rightForearmLengthM));
                    evidence.sampleCount++;

                    bool reachedSafeTarget = controller.LeftCurrent.ApproximatelyEquals(leftSafeTarget, 0.5f);
                    bool rightLimited = HasEvent(events, 0,
                        UpperLimbControlEventKind.CollisionMotionLimited, SeatedHandSide.Right);
                    if (sample >= 10 && reachedSafeTarget && rightLimited) break;
                }

                evidence.finalLeftAngles = controller.LeftCurrent;
                evidence.finalRightAngles = controller.RightCurrent;
                evidence.safeSideReachedTarget = controller.LeftCurrent.ApproximatelyEquals(leftSafeTarget, 0.5f);
                evidence.safeSideCollisionLimited = HasEvent(events, 0,
                    UpperLimbControlEventKind.CollisionMotionLimited, SeatedHandSide.Left);
                evidence.constrainedSideCollisionLimited = HasEvent(events, 0,
                    UpperLimbControlEventKind.CollisionMotionLimited, SeatedHandSide.Right);
                evidence.constrainedSideReachedUnsafeTarget = controller.RightCurrent.ApproximatelyEquals(
                    rightUnsafeTarget, 0.5f);
                evidence.constrainedTargetResidualDeg = MaxJointAngleDifference(
                    controller.RightCurrent, rightUnsafeTarget);
                evidence.leftWristTravelM = Vector3.Distance(leftWristStart, body.leftWrist.position);
                evidence.rightWristTravelM = Vector3.Distance(rightWristStart, body.rightWrist.position);
                evidence.bodyAnchorDriftM = Vector3.Distance(bodyAnchorStart, bodyAnchor.position);
                evidence.bodyAnchorDriftDeg = Quaternion.Angle(bodyAnchorRotationStart, bodyAnchor.rotation);

                Assert.IsTrue(evidence.safeSideReachedTarget,
                    "The left arm's safe target must remain fully reachable while right is trunk-limited.");
                Assert.IsFalse(evidence.safeSideCollisionLimited,
                    "An isolated right trunk constraint must not emit a left collision-limit event.");
                Assert.IsTrue(evidence.constrainedSideCollisionLimited,
                    "The right arm must emit CollisionMotionLimited for its unsafe trunk path.");
                Assert.IsFalse(evidence.constrainedSideReachedUnsafeTarget,
                    "The right arm must not reach its proxy-penetrating target.");
                Assert.That(evidence.constrainedTargetResidualDeg, Is.GreaterThan(1f));
                Assert.That(evidence.leftWristTravelM, Is.GreaterThan(0.02f));
                Assert.That(evidence.sampleCount, Is.GreaterThan(0));
                Assert.That(evidence.minimumLeftClearanceM,
                    Is.GreaterThanOrEqualTo(-controller.collisionPenetrationToleranceM - 0.001f));
                Assert.That(evidence.minimumRightClearanceM,
                    Is.GreaterThanOrEqualTo(-controller.collisionPenetrationToleranceM - 0.001f));
                Assert.That(evidence.maximumFkWristResidualM, Is.LessThan(ResidualToleranceM));
                Assert.That(evidence.maximumSegmentLengthResidualM, Is.LessThan(ResidualToleranceM));
                Assert.That(evidence.bodyAnchorDriftM, Is.LessThan(0.0001f));
                Assert.That(evidence.bodyAnchorDriftDeg, Is.LessThan(0.01f));
                Assert.That(Vector3.Distance(lowerProxyStart, lowerProxy.position), Is.LessThan(0.0001f));
                Assert.That(Vector3.Distance(upperProxyStart, upperProxy.position), Is.LessThan(0.0001f));
                WriteIndependenceEvidence(evidence);
                controller.ControlEventProduced -= events.Add;
            }
            finally
            {
                if (bodyRenderer) bodyRenderer.sharedMesh = originalMesh;
                for (int i = 0; i < renderers.Length; i++)
                    if (renderers[i]) renderers[i].enabled = rendererEnabled[i];
                for (int i = 0; i < animators.Length; i++)
                    if (animators[i]) animators[i].enabled = animatorEnabled[i];
                Time.captureDeltaTime = previousCaptureDelta;
                StopSceneTraceRecorders();
            }
            yield return null;
        }

        sealed class CollisionSideSetup
        {
            public readonly SeatedHandSide side;
            public readonly UpperLimbArmGeometry geometry;
            public readonly UpperLimbJointAngles startAngles;
            public readonly UpperLimbKinematicPose startPose;
            public readonly UpperLimbCollisionEvaluation baseline;
            public readonly UpperLimbJointAngles unsafeTarget;
            public readonly UpperLimbCollisionEvaluation unsafeEvaluation;
            public readonly Transform upperArm;
            public readonly Transform elbow;
            public readonly Transform wrist;
            public readonly Transform oppositeWrist;
            public readonly float upperArmLengthM;
            public readonly float forearmLengthM;

            public CollisionSideSetup(
                SeatedHandSide side, UpperLimbArmGeometry geometry,
                UpperLimbJointAngles startAngles, UpperLimbKinematicPose startPose,
                UpperLimbCollisionEvaluation baseline, UpperLimbJointAngles unsafeTarget,
                UpperLimbCollisionEvaluation unsafeEvaluation, Transform upperArm,
                Transform elbow, Transform wrist, Transform oppositeWrist,
                float upperArmLengthM, float forearmLengthM)
            {
                this.side = side;
                this.geometry = geometry;
                this.startAngles = startAngles;
                this.startPose = startPose;
                this.baseline = baseline;
                this.unsafeTarget = unsafeTarget;
                this.unsafeEvaluation = unsafeEvaluation;
                this.upperArm = upperArm;
                this.elbow = elbow;
                this.wrist = wrist;
                this.oppositeWrist = oppositeWrist;
                this.upperArmLengthM = upperArmLengthM;
                this.forearmLengthM = forearmLengthM;
            }
        }

        static bool TryFindUnsafeTarget(
            BilateralUpperLimbController controller, Transform bodyAnchor,
            SeatedHandSide side, UpperLimbArmGeometry geometry,
            UpperLimbJointAngles start, UpperLimbCollisionEvaluation baseline,
            out UpperLimbJointAngles target, out UpperLimbCollisionEvaluation targetEvaluation)
        {
            target = start;
            targetEvaluation = UpperLimbCollisionEvaluation.NotEvaluated;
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
                if (!UpperLimbKinematics.TryForward(geometry, candidate,
                        controller.romProfile, out UpperLimbKinematicPose pose, out _))
                    continue;
                if (MaxJointAngleDifference(candidate, start) < 0.01f)
                    continue;

                UpperLimbCollisionEvaluation evaluation = EvaluateTrunkOnly(controller, bodyAnchor, pose);
                if (evaluation.status != UpperLimbCollisionStatus.Penetration ||
                    (baseline.status == UpperLimbCollisionStatus.Penetration &&
                     evaluation.minimumClearanceM >= baseline.minimumClearanceM - 0.0001f))
                    continue;

                float distance = Mathf.Abs(candidate.shoulderFlexionDeg - start.shoulderFlexionDeg) +
                    Mathf.Abs(candidate.shoulderAbductionDeg - start.shoulderAbductionDeg) +
                    Mathf.Abs(candidate.shoulderRotationDeg - start.shoulderRotationDeg) +
                    Mathf.Abs(candidate.elbowFlexionDeg - start.elbowFlexionDeg);
                if (distance >= nearestDistance) continue;
                nearestDistance = distance;
                target = candidate;
                targetEvaluation = evaluation;
                found = true;
            }
            return found;
        }

        static bool TryFindDeepestUnsafeTarget(
            BilateralUpperLimbController controller, Transform bodyAnchor,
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
                UpperLimbCollisionEvaluation evaluation = EvaluateTrunkOnly(controller, bodyAnchor, pose);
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

        static bool TryFindSafeMovingTarget(
            BilateralUpperLimbController controller, Transform bodyAnchor,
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
                UpperLimbCollisionEvaluation left = EvaluateCollisionPair(
                    controller, bodyAnchor, candidatePose, rightPose,
                    out _, out UpperLimbCollisionEvaluation right);
                if (left.status == UpperLimbCollisionStatus.Penetration ||
                    right.status == UpperLimbCollisionStatus.Penetration ||
                    Vector3.Distance(startPose.wristPositionBodyM, candidatePose.wristPositionBodyM) < 0.02f)
                    continue;
                float jointDistance = MaxJointAngleDifference(candidate, startLeft);
                if (jointDistance >= bestDistance) continue;
                bestDistance = jointDistance;
                target = candidate;
                found = true;
            }
            return found;
        }

        static UpperLimbCollisionEvaluation EvaluateCollisionPair(
            BilateralUpperLimbController controller, Transform bodyAnchor,
            UpperLimbKinematicPose leftPose, UpperLimbKinematicPose rightPose,
            out UpperLimbCollisionEvaluation left, out UpperLimbCollisionEvaluation right)
        {
            Vector3 lower = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodyAnchor, controller.trunkCollisionLower.position);
            Vector3 upper = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodyAnchor, controller.trunkCollisionUpper.position);
            left = UpperLimbCollisionEvaluator.Evaluate(
                leftPose, controller.upperArmCollisionRadiusM, controller.forearmCollisionRadiusM,
                lower, upper, controller.trunkCollisionRadiusM, rightPose, true,
                controller.collisionContactMarginM, controller.collisionPenetrationToleranceM);
            right = UpperLimbCollisionEvaluator.Evaluate(
                rightPose, controller.upperArmCollisionRadiusM, controller.forearmCollisionRadiusM,
                lower, upper, controller.trunkCollisionRadiusM, leftPose, true,
                controller.collisionContactMarginM, controller.collisionPenetrationToleranceM);
            return left;
        }

        static UpperLimbCollisionEvaluation EvaluateTrunkOnly(
            BilateralUpperLimbController controller, Transform bodyAnchor,
            UpperLimbKinematicPose pose)
        {
            Vector3 lower = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodyAnchor, controller.trunkCollisionLower.position);
            Vector3 upper = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodyAnchor, controller.trunkCollisionUpper.position);
            return UpperLimbCollisionEvaluator.Evaluate(
                pose, controller.upperArmCollisionRadiusM, controller.forearmCollisionRadiusM,
                lower, upper, controller.trunkCollisionRadiusM,
                default, false, controller.collisionContactMarginM,
                controller.collisionPenetrationToleranceM);
        }

        static void ObserveFrame(
            BilateralUpperLimbController controller, Transform bodyAnchor,
            CollisionSideSetup setup, SideCollisionEvidence evidence)
        {
            if (!controller.TryGetMotionFrame(setup.side, out UpperLimbMotionFrame frame) ||
                !frame.hasCollisionEvaluation || !frame.isValid)
                return;

            Assert.That(frame.collisionStatus, Is.Not.EqualTo(UpperLimbCollisionStatus.Penetration),
                setup.side + " sampled bone output penetrated the configured capsule proxy.");
            Assert.IsTrue(UpperLimbKinematics.TryForward(setup.geometry,
                frame.finalOutputAngles, controller.romProfile,
                out UpperLimbKinematicPose pose, out _));
            UpperLimbCollisionEvaluation trunkOnly = EvaluateTrunkOnly(controller, bodyAnchor, pose);
            evidence.trunkClearanceTraceM.Add(trunkOnly.minimumClearanceM);
            evidence.minimumObservedTrunkClearanceM = Mathf.Min(
                evidence.minimumObservedTrunkClearanceM, trunkOnly.minimumClearanceM);
            evidence.readbackSamples++;

            Vector3 actualElbowBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodyAnchor, setup.elbow.position);
            Vector3 actualWristBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodyAnchor, setup.wrist.position);
            evidence.maximumFkResidualM = Mathf.Max(evidence.maximumFkResidualM,
                Vector3.Distance(actualElbowBodyM, pose.elbowPositionBodyM),
                Vector3.Distance(actualWristBodyM, pose.wristPositionBodyM));
            evidence.maximumSegmentLengthResidualM = Mathf.Max(evidence.maximumSegmentLengthResidualM,
                Mathf.Abs(Vector3.Distance(setup.upperArm.position, setup.elbow.position) - setup.upperArmLengthM),
                Mathf.Abs(Vector3.Distance(setup.elbow.position, setup.wrist.position) - setup.forearmLengthM));
            evidence.motionTrace.Add(new MotionReadbackSample
            {
                sampleIndex = evidence.readbackSamples - 1,
                timestampS = Time.realtimeSinceStartup,
                finalOutputAngles = frame.finalOutputAngles,
                elbowPositionBodyM = actualElbowBodyM,
                wristPositionBodyM = actualWristBodyM,
                trunkClearanceM = trunkOnly.minimumClearanceM
            });
        }

        static bool HasEvent(
            List<UpperLimbControlEvent> events, int startIndex,
            UpperLimbControlEventKind kind, SeatedHandSide side)
        {
            for (int i = Mathf.Max(0, startIndex); i < events.Count; i++)
                if (events[i].eventKind == kind && events[i].side == side)
                    return true;
            return false;
        }

        static UpperLimbJointAngles CurrentAngles(BilateralUpperLimbController controller,
            SeatedHandSide side) => side == SeatedHandSide.Left ? controller.LeftCurrent : controller.RightCurrent;

        static float MaxJointAngleDifference(UpperLimbJointAngles a, UpperLimbJointAngles b)
        {
            float maximum = 0f;
            for (int joint = 0; joint < 10; joint++)
                maximum = Mathf.Max(maximum, Mathf.Abs(a.Get(joint) - b.Get(joint)));
            return maximum;
        }

        static void WriteEvidence(CollisionEvidence evidence)
        {
            string outputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", EvidencePath));
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllText(outputPath, JsonUtility.ToJson(evidence, true));
            Debug.Log("[Game04ArmTrunkProxyCollision] Runtime evidence saved: " + outputPath);
        }

        static void WriteIndependenceEvidence(BilateralIndependenceEvidence evidence)
        {
            string outputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", IndependenceEvidencePath));
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllText(outputPath, JsonUtility.ToJson(evidence, true));
            Debug.Log("[Game04BilateralCollisionIndependence] Runtime evidence saved: " + outputPath);
        }

        static SkinnedMeshRenderer FindBodyRenderer(GameObject root)
        {
            Transform body = root.transform.Find("BodyRoot/Visuals/Body");
            return body ? body.GetComponent<SkinnedMeshRenderer>() : null;
        }

        static void AssertOnlyArmRenderersEnabled(Renderer[] renderers)
        {
            int armSkinCount = 0;
            int forearmCount = 0;
            int handCount = 0;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (!renderer.enabled) continue;
                bool isArmSkin = renderer is SkinnedMeshRenderer skin &&
                    skin.sharedMesh && skin.sharedMesh.name == ArmMeshName + " (distributed forearm roll)";
                bool isHand = IsUnderElenaHand(renderer.transform);
                bool isForearm = IsBareForearm(renderer);
                Assert.IsTrue(isArmSkin || isForearm || isHand,
                    "Only bare arm skin and hands may render: " + renderer.name);
                armSkinCount += isArmSkin ? 1 : 0;
                forearmCount += isForearm ? 1 : 0;
                handCount += isHand ? 1 : 0;
            }
            Assert.AreEqual(1, armSkinCount);
            Assert.AreEqual(2, forearmCount);
            Assert.That(handCount, Is.GreaterThanOrEqualTo(2));
        }

        static bool IsBareForearm(Renderer renderer) =>
            renderer.name == "Bare forearm skin L" || renderer.name == "Bare forearm skin R";

        static bool IsUnderElenaHand(Transform transform)
        {
            for (Transform current = transform; current; current = current.parent)
                if (current.name == "ElenaHand_L" || current.name == "ElenaHand_R") return true;
            return false;
        }

        static void StopSceneTraceRecorders()
        {
            UpperLimbTraceRecorder[] recorders = Object.FindObjectsOfType<UpperLimbTraceRecorder>(true);
            for (int i = 0; i < recorders.Length; i++)
            {
                if (!recorders[i]) continue;
                recorders[i].recordOnStart = false;
                if (recorders[i].IsRecording) recorders[i].StopRecording();
            }
        }
    }
}
#endif
