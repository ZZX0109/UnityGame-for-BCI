using System;
using System.Collections;
using System.IO;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>Checks that the Game04 arm adapter routes hand input to actual finger bones.</summary>
    public sealed class UpperLimbHandChainRoutePlayModeTests
    {
        const string LabScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const float MinimumCurlMeters = 0.005f;
        const float MinimumArmMotionMeters = 0.01f;
        const float MinimumElbowMotionMeters = 0.005f;
        const float MaximumArmDriftMeters = 0.001f;
        const float MaximumOppositeSideDriftMeters = 0.004f;

        [Serializable]
        sealed class RouteEvidence
        {
            public string project;
            public string inputPath;
            public string trunkReferenceMode;
            public bool leftFrameAccepted;
            public bool rightFrameAccepted;
            public int deterministicCaptureFramerate;
            public float leftArmWristTravelM;
            public float rightArmWristTravelM;
            public float leftElbowRelativeRotationDeg;
            public float rightElbowRelativeRotationDeg;
            public float leftRequestedElbowFlexionDeg;
            public float leftAppliedElbowFlexionDeg;
            public float rightRequestedElbowFlexionDeg;
            public float rightAppliedElbowFlexionDeg;
            public UpperLimbJointAngles leftRequestedArmAngles;
            public UpperLimbJointAngles leftAppliedArmAngles;
            public UpperLimbJointAngles rightRequestedArmAngles;
            public UpperLimbJointAngles rightAppliedArmAngles;
            public float leftWristBoneRotationDeltaDeg;
            public float rightWristBoneRotationDeltaDeg;
            public string leftCollisionStatus;
            public string rightCollisionStatus;
            public string leftCollisionModel;
            public string rightCollisionModel;
            public float leftMinimumProxyClearanceM;
            public float rightMinimumProxyClearanceM;
            public bool collisionLimitedAfterLeftPhase;
            public bool collisionLimitedAfterRightPhase;
            public float rightArmWristDriftDuringLeftM;
            public float leftArmWristDriftDuringRightM;
            public float maximumWristHandSeamResidualM;
            public float maximumArmSegmentLengthResidualM;
            public float[] leftOpenM;
            public float[] leftFistM;
            public float[] leftDuringRightFistM;
            public float[] rightOpenM;
            public float[] rightDuringLeftFistM;
            public float[] rightFistM;
        }

        [Serializable]
        sealed class RouteDiagnostic
        {
            public string project;
            public string adapterLastAdmissionError;
            public bool leftFrameAccepted;
            public bool leftSnapshotFound;
            public bool leftSnapshotActive;
            public string leftOutputSource;
            public string leftSourceId;
            public long leftRevision;
            public long leftRoutedRevision;
            public long leftProductionWrites;
            public string leftDriverName;
            public bool leftDriverMirrored;
            public float[] leftOpenControls20;
            public float[] leftFistControls20;
            public float[] leftDriverControls20;
            public float[] leftComposedControls20;
            public bool rightFrameAccepted;
            public bool rightSnapshotFound;
            public bool rightSnapshotActive;
            public string rightOutputSource;
            public string rightSourceId;
            public string rightLastRefusal;
            public long rightRevision;
            public long rightRoutedRevision;
            public long rightProductionWrites;
            public string rightDriverName;
            public bool rightDriverMirrored;
            public float[] rightDriverControls20;
            public float[] rightComposedControls20;
        }

        int _originalCaptureFramerate;

        [SetUp]
        public void SetUp() => _originalCaptureFramerate = Time.captureFramerate;

        [TearDown]
        public void TearDown() => Time.captureFramerate = _originalCaptureFramerate;

        [UnityTest]
        public IEnumerator AdapterHandControlsReachRealBilateralFingerBonesIndependently()
        {
            const string entryScenePath =
                "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
            yield return EditorSceneManager.LoadSceneInPlayMode(
                entryScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            Assert.That(Object.FindObjectOfType<PhysicalGraspLabDriver>().OpenUpperLimbControls(), Is.True);
            while (SceneManager.GetActiveScene().path != LabScenePath)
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
            for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
            Assert.IsTrue(controller.IsReady, controller.LastAdmissionError);
            Assert.AreEqual(UpperLimbTrunkMode.FixedReference, controller.trunkMode,
                "Game04 arm control must use the torso only as a fixed reference.");
            Assert.IsNotNull(controller.bodyController);
            Assert.IsNotNull(controller.handHost);
            FullBodyPoseController body = controller.bodyController;
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            Transform leftUpper = body.leftUpperArm;
            Transform leftElbow = body.leftElbow;
            Transform leftWrist = body.leftWrist;
            Transform rightUpper = body.rightUpperArm;
            Transform rightElbow = body.rightElbow;
            Transform rightWrist = body.rightWrist;
            ElenaWristAligner leftAligner = FindWristAligner(body.transform, true);
            ElenaWristAligner rightAligner = FindWristAligner(body.transform, false);
            Assert.IsNotNull(leftAligner, "The existing left Elena wrist aligner is missing.");
            Assert.IsNotNull(rightAligner, "The existing right Elena wrist aligner is missing.");
            Time.captureFramerate = 60;

            HandRigDriver leftDriver = controller.handHost.GetHand(SeatedHandSide.Left);
            HandRigDriver rightDriver = controller.handHost.GetHand(SeatedHandSide.Right);
            Assert.IsNotNull(leftDriver, "The existing left host hand driver is missing.");
            Assert.IsNotNull(rightDriver, "The existing right host hand driver is missing.");
            leftDriver.CacheBones();
            rightDriver.CacheBones();

            float[] leftOpen = PoseLibrary.OpenPose(leftDriver);
            float[] rightOpen = PoseLibrary.OpenPose(rightDriver);
            float[] leftFist = PoseLibrary.FistPose(leftDriver);
            float[] rightFist = PoseLibrary.FistPose(rightDriver);
            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Left, leftOpen));
            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Right, rightOpen));
            yield return WaitFrames(60);

            Transform leftRigRoot = leftDriver.transform;
            Transform rightRigRoot = rightDriver.transform;
            float[] leftOpenDistances = TipDistances(leftRigRoot, true);
            float[] rightOpenDistances = TipDistances(rightRigRoot, false);
            float maximumWristHandSeamResidualM = 0f;
            Vector3 leftWristBeforeLeftArmMove = leftWrist.position;
            Quaternion leftWristRotationBeforeLeftArmMove = leftWrist.rotation;
            Quaternion leftShoulderBeforeLeftArmMove = leftUpper.rotation;
            Quaternion leftElbowRelativeBeforeLeftArmMove = Quaternion.Inverse(leftUpper.rotation) * leftElbow.rotation;
            Vector3 leftElbowBeforeLeftArmMove = leftElbow.position;
            Vector3 rightUpperBeforeLeftArmMove = rightUpper.position;
            Vector3 rightElbowBeforeLeftArmMove = rightElbow.position;
            Vector3 rightWristBeforeLeftArmMove = rightWrist.position;

            UpperLimbJointAngles leftArmTarget = controller.LeftCurrent;
            leftArmTarget.shoulderFlexionDeg += 24f;
            leftArmTarget.shoulderAbductionDeg += 8f;
            leftArmTarget.shoulderRotationDeg += 6f;
            leftArmTarget.elbowFlexionDeg += 12f;
            leftArmTarget.forearmPronationDeg += 15f;
            leftArmTarget.wristFlexionDeg += 8f;
            leftArmTarget.wristDeviationDeg += 5f;
            Assert.IsTrue(controller.TrySetJointAngles(SeatedHandSide.Left, leftArmTarget,
                out _, out bool leftArmClamped), controller.LastAdmissionError);
            Assert.IsFalse(leftArmClamped, "The Game04 left arm target was unexpectedly clamped.");
            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Left, leftFist));
            yield return WaitFrames(60);
            float[] leftFistDistances = TipDistances(leftRigRoot, true);
            float[] rightDuringLeftFist = TipDistances(rightRigRoot, false);
            Assert.IsTrue(controller.TryGetMotionFrame(SeatedHandSide.Left, out UpperLimbMotionFrame leftMotionFrame));
            Assert.IsTrue(leftMotionFrame.isValid, "The moving left arm did not publish a valid motion frame.");
            bool collisionLimitedAfterLeftPhase = controller.CollisionMotionLimited;
            float leftArmWristTravelM = Vector3.Distance(leftWrist.position, leftWristBeforeLeftArmMove);
            float leftArmElbowTravelM = Vector3.Distance(leftElbow.position, leftElbowBeforeLeftArmMove);
            float leftShoulderRotationDeg = Quaternion.Angle(leftUpper.rotation, leftShoulderBeforeLeftArmMove);
            float leftElbowRelativeRotationDeg = Quaternion.Angle(leftElbowRelativeBeforeLeftArmMove,
                Quaternion.Inverse(leftUpper.rotation) * leftElbow.rotation);
            float leftWristBoneRotationDeltaDeg = Quaternion.Angle(
                leftWristRotationBeforeLeftArmMove, leftWrist.rotation);
            float rightArmWristDriftDuringLeftM = Vector3.Distance(rightWrist.position, rightWristBeforeLeftArmMove);
            float rightArmDriftDuringLeftM = Mathf.Max(
                Vector3.Distance(rightUpper.position, rightUpperBeforeLeftArmMove),
                Vector3.Distance(rightElbow.position, rightElbowBeforeLeftArmMove),
                rightArmWristDriftDuringLeftM);
            float leftSeamResidualM = Vector3.Distance(
                HandWristLandmark(leftRigRoot, true).position, leftWrist.position);
            float rightSeamResidualM = Vector3.Distance(
                HandWristLandmark(rightRigRoot, false).position, rightWrist.position);
            maximumWristHandSeamResidualM = Mathf.Max(maximumWristHandSeamResidualM,
                leftSeamResidualM, rightSeamResidualM);
            float leftUpperLengthResidualM = Mathf.Abs(
                Vector3.Distance(leftUpper.position, leftElbow.position) - leftGeometry.upperArmLengthM);
            float leftForearmLengthResidualM = Mathf.Abs(
                Vector3.Distance(leftElbow.position, leftWrist.position) - leftGeometry.forearmLengthM);
            bool leftSnapshotFound = controller.handHost.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Left, out AuthorizedHandInputSnapshot leftSnapshot);
            bool rightSnapshotFound = controller.handHost.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Right, out AuthorizedHandInputSnapshot rightSnapshot);
            Debug.Log("HAND_CHAIN_ROUTE_DIAG " + JsonUtility.ToJson(new RouteDiagnostic
            {
                project = "Game04",
                adapterLastAdmissionError = controller.LastAdmissionError,
                leftFrameAccepted = controller.LeftHandInputAccepted,
                leftSnapshotFound = leftSnapshotFound,
                leftSnapshotActive = leftSnapshotFound && leftSnapshot.Active,
                leftOutputSource = leftSnapshotFound ? leftSnapshot.Source.ToString() : string.Empty,
                leftSourceId = leftSnapshotFound ? leftSnapshot.SourceId : string.Empty,
                leftRevision = leftSnapshotFound ? leftSnapshot.Revision : 0,
                leftRoutedRevision = leftSnapshotFound ? leftSnapshot.RoutedRevision : 0,
                leftProductionWrites = leftSnapshotFound ? leftSnapshot.ProductionWrites : 0,
                leftDriverName = leftDriver.name,
                leftDriverMirrored = leftDriver.IsMirrored,
                leftOpenControls20 = leftOpen,
                leftFistControls20 = leftFist,
                leftDriverControls20 = leftDriver.LastControls,
                leftComposedControls20 = leftSnapshotFound ? leftSnapshot.ComposedControls20 : null,
                rightFrameAccepted = controller.RightHandInputAccepted,
                rightSnapshotFound = rightSnapshotFound,
                rightSnapshotActive = rightSnapshotFound && rightSnapshot.Active,
                rightOutputSource = rightSnapshotFound ? rightSnapshot.Source.ToString() : string.Empty,
                rightSourceId = rightSnapshotFound ? rightSnapshot.SourceId : string.Empty,
                rightLastRefusal = rightSnapshotFound ? rightSnapshot.LastRefusal.ToString() : string.Empty,
                rightRevision = rightSnapshotFound ? rightSnapshot.Revision : 0,
                rightRoutedRevision = rightSnapshotFound ? rightSnapshot.RoutedRevision : 0,
                rightProductionWrites = rightSnapshotFound ? rightSnapshot.ProductionWrites : 0,
                rightDriverName = rightDriver.name,
                rightDriverMirrored = rightDriver.IsMirrored,
                rightDriverControls20 = rightDriver.LastControls,
                rightComposedControls20 = rightSnapshotFound ? rightSnapshot.ComposedControls20 : null,
            }));
            Assert.IsTrue(controller.RightHandInputAccepted,
                "The right arm and hand frame was not accepted while the left hand closed.");
            Assert.IsTrue(rightSnapshotFound && rightSnapshot.Active,
                "The right host route stopped while the left hand closed.");
            Assert.That(leftArmWristTravelM, Is.GreaterThan(MinimumArmMotionMeters));
            Assert.That(leftArmElbowTravelM, Is.GreaterThan(MinimumElbowMotionMeters));
            Assert.That(leftShoulderRotationDeg, Is.GreaterThan(1f));
            Assert.That(leftElbowRelativeRotationDeg, Is.GreaterThan(1f));
            Assert.That(leftWristBoneRotationDeltaDeg, Is.GreaterThan(1f),
                "The combined forearm-pronation and wrist targets did not rotate the actual wrist bone.");
            Assert.That(leftMotionFrame.finalOutputAngles.shoulderRotationDeg,
                Is.EqualTo(leftArmTarget.shoulderRotationDeg).Within(0.1f));
            Assert.That(leftMotionFrame.finalOutputAngles.forearmPronationDeg,
                Is.EqualTo(leftArmTarget.forearmPronationDeg).Within(0.1f));
            Assert.That(leftMotionFrame.finalOutputAngles.wristFlexionDeg,
                Is.EqualTo(leftArmTarget.wristFlexionDeg).Within(0.1f));
            Assert.That(leftMotionFrame.finalOutputAngles.wristDeviationDeg,
                Is.EqualTo(leftArmTarget.wristDeviationDeg).Within(0.1f));
            Assert.That(rightArmDriftDuringLeftM, Is.LessThanOrEqualTo(MaximumArmDriftMeters));
            Assert.That(leftSeamResidualM, Is.LessThanOrEqualTo(leftAligner.toleranceMeters));
            Assert.That(rightSeamResidualM, Is.LessThanOrEqualTo(rightAligner.toleranceMeters));
            Assert.That(leftUpperLengthResidualM, Is.LessThanOrEqualTo(MaximumArmDriftMeters));
            Assert.That(leftForearmLengthResidualM, Is.LessThanOrEqualTo(MaximumArmDriftMeters));
            Assert.IsFalse(collisionLimitedAfterLeftPhase,
                "The clear left arm path was unexpectedly limited by the geometric proxy.");
            AssertCurl(leftOpenDistances, leftFistDistances, "Game04 left");
            AssertStable(rightOpenDistances, rightDuringLeftFist, "Game04 right while left closes");

            Vector3 rightWristBeforeRightArmMove = rightWrist.position;
            Quaternion rightWristRotationBeforeRightArmMove = rightWrist.rotation;
            Quaternion rightShoulderBeforeRightArmMove = rightUpper.rotation;
            Quaternion rightElbowRelativeBeforeRightArmMove = Quaternion.Inverse(rightUpper.rotation) * rightElbow.rotation;
            Vector3 rightElbowBeforeRightArmMove = rightElbow.position;
            Vector3 leftUpperBeforeRightArmMove = leftUpper.position;
            Vector3 leftElbowBeforeRightArmMove = leftElbow.position;
            Vector3 leftWristBeforeRightArmMove = leftWrist.position;
            UpperLimbJointAngles rightArmTarget = controller.RightCurrent;
            rightArmTarget.shoulderFlexionDeg += 22f;
            rightArmTarget.shoulderAbductionDeg -= 7f;
            rightArmTarget.shoulderRotationDeg -= 5f;
            rightArmTarget.elbowFlexionDeg += 10f;
            rightArmTarget.forearmPronationDeg -= 12f;
            rightArmTarget.wristFlexionDeg -= 7f;
            rightArmTarget.wristDeviationDeg -= 4f;
            Assert.IsTrue(controller.TrySetJointAngles(SeatedHandSide.Right, rightArmTarget,
                out _, out bool rightArmClamped), controller.LastAdmissionError);
            Assert.IsFalse(rightArmClamped, "The Game04 right arm target was unexpectedly clamped.");
            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Right, rightFist));
            yield return WaitFrames(60);
            float[] leftDuringRightFist = TipDistances(leftRigRoot, true);
            float[] rightFistDistances = TipDistances(rightRigRoot, false);
            Assert.IsTrue(controller.TryGetMotionFrame(SeatedHandSide.Right, out UpperLimbMotionFrame rightMotionFrame));
            Assert.IsTrue(rightMotionFrame.isValid, "The moving right arm did not publish a valid motion frame.");
            bool collisionLimitedAfterRightPhase = controller.CollisionMotionLimited;
            float rightArmWristTravelM = Vector3.Distance(rightWrist.position, rightWristBeforeRightArmMove);
            float rightArmElbowTravelM = Vector3.Distance(rightElbow.position, rightElbowBeforeRightArmMove);
            float rightShoulderRotationDeg = Quaternion.Angle(rightUpper.rotation, rightShoulderBeforeRightArmMove);
            float rightElbowRelativeRotationDeg = Quaternion.Angle(rightElbowRelativeBeforeRightArmMove,
                Quaternion.Inverse(rightUpper.rotation) * rightElbow.rotation);
            float rightWristBoneRotationDeltaDeg = Quaternion.Angle(
                rightWristRotationBeforeRightArmMove, rightWrist.rotation);
            float leftArmWristDriftDuringRightM = Vector3.Distance(leftWrist.position, leftWristBeforeRightArmMove);
            float leftArmDriftDuringRightM = Mathf.Max(
                Vector3.Distance(leftUpper.position, leftUpperBeforeRightArmMove),
                Vector3.Distance(leftElbow.position, leftElbowBeforeRightArmMove),
                leftArmWristDriftDuringRightM);
            leftSeamResidualM = Vector3.Distance(
                HandWristLandmark(leftRigRoot, true).position, leftWrist.position);
            rightSeamResidualM = Vector3.Distance(
                HandWristLandmark(rightRigRoot, false).position, rightWrist.position);
            maximumWristHandSeamResidualM = Mathf.Max(maximumWristHandSeamResidualM,
                leftSeamResidualM, rightSeamResidualM);
            float rightUpperLengthResidualM = Mathf.Abs(
                Vector3.Distance(rightUpper.position, rightElbow.position) - rightGeometry.upperArmLengthM);
            float rightForearmLengthResidualM = Mathf.Abs(
                Vector3.Distance(rightElbow.position, rightWrist.position) - rightGeometry.forearmLengthM);
            Assert.That(rightArmWristTravelM, Is.GreaterThan(MinimumArmMotionMeters));
            Assert.That(rightArmElbowTravelM, Is.GreaterThan(MinimumElbowMotionMeters));
            Assert.That(rightShoulderRotationDeg, Is.GreaterThan(1f));
            Assert.That(rightElbowRelativeRotationDeg, Is.GreaterThan(1f));
            Assert.That(rightWristBoneRotationDeltaDeg, Is.GreaterThan(1f),
                "The combined forearm-pronation and wrist targets did not rotate the actual wrist bone.");
            Assert.That(rightMotionFrame.userInputAngles.shoulderRotationDeg,
                Is.EqualTo(rightArmTarget.shoulderRotationDeg).Within(0.1f));
            Assert.That(rightMotionFrame.userInputAngles.forearmPronationDeg,
                Is.EqualTo(rightArmTarget.forearmPronationDeg).Within(0.1f));
            Assert.That(rightMotionFrame.userInputAngles.wristFlexionDeg,
                Is.EqualTo(rightArmTarget.wristFlexionDeg).Within(0.1f));
            Assert.That(rightMotionFrame.userInputAngles.wristDeviationDeg,
                Is.EqualTo(rightArmTarget.wristDeviationDeg).Within(0.1f));
            Assert.That(rightMotionFrame.finalOutputAngles.forearmPronationDeg,
                Is.EqualTo(rightArmTarget.forearmPronationDeg).Within(0.1f),
                "Proxy limiting of arm-segment positions must preserve a safe forearm-axis rotation.");
            Assert.That(rightMotionFrame.finalOutputAngles.wristFlexionDeg,
                Is.EqualTo(rightArmTarget.wristFlexionDeg).Within(0.1f),
                "Proxy limiting of arm-segment positions must preserve safe wrist flexion.");
            Assert.That(rightMotionFrame.finalOutputAngles.wristDeviationDeg,
                Is.EqualTo(rightArmTarget.wristDeviationDeg).Within(0.1f),
                "Proxy limiting of arm-segment positions must preserve safe wrist deviation.");
            Assert.That(leftArmDriftDuringRightM, Is.LessThanOrEqualTo(MaximumArmDriftMeters));
            Assert.That(leftSeamResidualM, Is.LessThanOrEqualTo(leftAligner.toleranceMeters));
            Assert.That(rightSeamResidualM, Is.LessThanOrEqualTo(rightAligner.toleranceMeters));
            Assert.That(rightUpperLengthResidualM, Is.LessThanOrEqualTo(MaximumArmDriftMeters));
            Assert.That(rightForearmLengthResidualM, Is.LessThanOrEqualTo(MaximumArmDriftMeters));
            Assert.IsTrue(rightMotionFrame.hasCollisionEvaluation,
                "The right arm frame did not report the configured geometric collision evaluation.");
            Assert.AreEqual("metric-segment-capsules-v1", rightMotionFrame.collisionEvaluationModel);
            Assert.AreEqual(UpperLimbCollisionStatus.Contact, rightMotionFrame.collisionStatus,
                "The right target should be limited at the saved capsule-proxy contact band.");
            Assert.IsTrue(collisionLimitedAfterRightPhase,
                "The right arm proxy-contact phase did not raise the collision-limit state.");
            Assert.That(rightMotionFrame.collisionMinimumClearanceM, Is.GreaterThan(-0.006f),
                "The right arm output crossed deeper than the capsule-proxy contact band.");
            AssertCurl(rightOpenDistances, rightFistDistances, "Game04 right");
            AssertStable(leftFistDistances, leftDuringRightFist, "Game04 left while right closes");
            Assert.IsTrue(controller.LeftHandInputAccepted, "The left hand frame was not accepted by its host route.");
            Assert.IsTrue(controller.RightHandInputAccepted, "The right hand frame was not accepted by its host route.");

            var evidence = new RouteEvidence
            {
                project = "Game04",
                inputPath = "Per-side shoulder, elbow, forearm-pronation, and wrist targets plus PoseLibrary simulated open/fist controls submitted concurrently through the existing Game04 adapter and HandInputHost/Router -> real arm and hand bones",
                trunkReferenceMode = controller.trunkMode.ToString(),
                leftFrameAccepted = controller.LeftHandInputAccepted,
                rightFrameAccepted = controller.RightHandInputAccepted,
                deterministicCaptureFramerate = Time.captureFramerate,
                leftArmWristTravelM = leftArmWristTravelM,
                rightArmWristTravelM = rightArmWristTravelM,
                leftElbowRelativeRotationDeg = leftElbowRelativeRotationDeg,
                rightElbowRelativeRotationDeg = rightElbowRelativeRotationDeg,
                leftRequestedElbowFlexionDeg = leftArmTarget.elbowFlexionDeg,
                leftAppliedElbowFlexionDeg = leftMotionFrame.finalOutputAngles.elbowFlexionDeg,
                rightRequestedElbowFlexionDeg = rightArmTarget.elbowFlexionDeg,
                rightAppliedElbowFlexionDeg = rightMotionFrame.finalOutputAngles.elbowFlexionDeg,
                leftRequestedArmAngles = leftArmTarget,
                leftAppliedArmAngles = leftMotionFrame.finalOutputAngles,
                rightRequestedArmAngles = rightArmTarget,
                rightAppliedArmAngles = rightMotionFrame.finalOutputAngles,
                leftWristBoneRotationDeltaDeg = leftWristBoneRotationDeltaDeg,
                rightWristBoneRotationDeltaDeg = rightWristBoneRotationDeltaDeg,
                leftCollisionStatus = leftMotionFrame.collisionStatus.ToString(),
                rightCollisionStatus = rightMotionFrame.collisionStatus.ToString(),
                leftCollisionModel = leftMotionFrame.collisionEvaluationModel,
                rightCollisionModel = rightMotionFrame.collisionEvaluationModel,
                leftMinimumProxyClearanceM = leftMotionFrame.collisionMinimumClearanceM,
                rightMinimumProxyClearanceM = rightMotionFrame.collisionMinimumClearanceM,
                collisionLimitedAfterLeftPhase = collisionLimitedAfterLeftPhase,
                collisionLimitedAfterRightPhase = collisionLimitedAfterRightPhase,
                rightArmWristDriftDuringLeftM = rightArmWristDriftDuringLeftM,
                leftArmWristDriftDuringRightM = leftArmWristDriftDuringRightM,
                maximumWristHandSeamResidualM = maximumWristHandSeamResidualM,
                maximumArmSegmentLengthResidualM = Mathf.Max(leftUpperLengthResidualM,
                    leftForearmLengthResidualM, rightUpperLengthResidualM, rightForearmLengthResidualM),
                leftOpenM = leftOpenDistances,
                leftFistM = leftFistDistances,
                leftDuringRightFistM = leftDuringRightFist,
                rightOpenM = rightOpenDistances,
                rightDuringLeftFistM = rightDuringLeftFist,
                rightFistM = rightFistDistances
            };
            Debug.Log("HAND_CHAIN_ROUTE_METRICS " + JsonUtility.ToJson(evidence));
            Assert.That(Object.FindObjectOfType<UpperLimbLabPanel>().ReturnToDemoHub(), Is.True);
            while (SceneManager.GetActiveScene().path != entryScenePath)
                yield return null;
            yield return null;
            Assert.That(Object.FindObjectOfType<PhysicalGraspLabDriver>().SelectedScenario,
                Is.EqualTo(PhysicalGraspScenario.FinePinch));
        }

        static void StopSceneTraceRecorders()
        {
            UpperLimbTraceRecorder[] recorders = Object.FindObjectsOfType<UpperLimbTraceRecorder>(true);
            for (int i = 0; i < recorders.Length; i++)
            {
                if (!recorders[i]) continue;
                recorders[i].recordOnStart = false;
                if (recorders[i].IsRecording) recorders[i].StopRecording();
                string path = recorders[i].FilePath;
                if (!string.IsNullOrWhiteSpace(path) &&
                    Path.GetFileName(path).StartsWith("upper-limb-v5-", StringComparison.Ordinal) &&
                    File.Exists(path))
                {
                    try { File.Delete(path); }
                    catch (IOException exception)
                    {
                        Debug.LogWarning("Could not remove this test-created temporary arm trace: " + exception.Message);
                    }
                    catch (UnauthorizedAccessException exception)
                    {
                        Debug.LogWarning("Could not remove this test-created temporary arm trace: " + exception.Message);
                    }
                }
                recorders[i].enabled = false;
            }
        }

        [UnityTest]
        public IEnumerator HandControlWritesPreserveSnapshotsWithoutPerCommandGarbage()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(LabScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            StopSceneTraceRecorders();
            var arms = Object.FindObjectOfType<BilateralUpperLimbController>();
            for (int i = 0; i < 180 && !arms.IsReady; i++) yield return null;
            Assert.True(arms.IsReady);
            var initial = arms.CapturePoseSnapshot();
            var left = SeatedHandSide.Left;
            var right = SeatedHandSide.Right;
            try
            {
                var input = new float[20];
                input[2] = .75f;
                Assert.True(arms.TrySetHandControls(left, input));
                input[2] = .125f;
                Assert.True(arms.TrySetHandControls(right, input));
                Assert.AreEqual(.75f, arms.GetHandControlValue(left, 2));
                var captured = arms.CapturePoseSnapshot();
                Assert.True(arms.TrySetHandControl(left, 2, .25f));
                Assert.AreEqual(.125f, arms.GetHandControlValue(right, 2));
                Assert.AreEqual(.75f, captured.leftHandControls20[2]);
                input[19] = float.NaN;
                Assert.False(arms.TrySetHandControls(left, input));
                Assert.AreEqual(.25f, arms.GetHandControlValue(left, 2));
                input[19] = .5f;
                Assert.True(arms.TrySetHandControls(left, input));
                bool accepted = true;
                using var allocations = Unity.Profiling.ProfilerRecorder.StartNew(
                    Unity.Profiling.ProfilerCategory.Memory, "GC.Alloc", 4096,
                    Unity.Profiling.ProfilerRecorderOptions.CollectOnlyOnCurrentThread |
                    Unity.Profiling.ProfilerRecorderOptions.StartImmediately);
                long start = System.GC.GetAllocatedBytesForCurrentThread();
                int first = allocations.Count;
                var sample = new byte[65536];
                int calibrated = allocations.Count;
                long calibratedBytes = System.GC.GetAllocatedBytesForCurrentThread();
                System.GC.KeepAlive(sample);
                int before = allocations.Count;
                long heap = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                for (int i = 0; i < 512; i++)
                {
                    input[2] = (i & 1) * .5f;
                    accepted &= arms.TrySetHandControls(left, input);
                }
                int middle = allocations.Count;
                long heapMiddle = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                long split = System.GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 512; i++)
                    accepted &= arms.TrySetHandControl(right, 2, (i & 1) * .25f);
                long end = System.GC.GetAllocatedBytesForCurrentThread();
                int after = allocations.Count;
                long heapEnd = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                Debug.Log($"HandWrites n=512 calibration={calibrated-first}/{calibratedBytes-start} fullEvents={middle-before} individualEvents={after-middle} fullHeapDelta={heapMiddle-heap} individualHeapDelta={heapEnd-heapMiddle} threadBytes={end-calibratedBytes}");
                Assert.Greater(calibrated, first, "GC.Alloc must detect an explicit allocation");
                Assert.AreEqual(before, after);
                Assert.True(accepted);
                Assert.AreEqual(.5f, arms.GetHandControlValue(left, 2));
                Assert.AreEqual(.25f, arms.GetHandControlValue(right, 2));
                Assert.AreEqual(.125f, captured.rightHandControls20[2]);
                Assert.AreEqual(0L, end - calibratedBytes);
            }
            finally
            {
                arms.TrySetHandControls(left, initial.leftHandControls20);
                arms.TrySetHandControls(right, initial.rightHandControls20);
            }
        }

        // Reconstruct the slider endpoints from the U-ARM 02/03 captures. The
        // original mouse timing is unknown. Compare distal skin to palm skin.
        [UnityTest]
        public IEnumerator PadProbesMatchFullRigOnBothHands()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(LabScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            StopSceneTraceRecorders();
            var arms = Object.FindObjectOfType<BilateralUpperLimbController>();
            for (int i = 0; i < 180 && !arms.IsReady; i++) yield return null;
            Assert.IsTrue(arms.IsReady);
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic;
            var type = typeof(HandRigDriver);
            var find = type.GetMethod("FindNativeSegmentTransform", flags);
            var apply = type.GetMethod("ApplyNative", flags);
            string[] digits = { "thumb", "index", "middle", "ring", "pinky" };
            foreach (var side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                var hand = arms.handHost.GetHand(side);
                var controls = (float[])type.GetField("_current", flags).GetValue(hand);
                var saved = (float[])controls.Clone();
                var columns = (Vector3[])type.GetField("columns", flags).GetValue(hand);
                var result = new float[20];
                object[] args = { controls };
                try
                {
                    foreach (float curl in new[] { 0f, .46f, .78f, 1f })
                    {
                        for (int k = 0; k < 20; k++)
                            controls[k] = (k & 3) == 3 ? (k == 3 ? .82f : .32f) : curl;
                        apply.Invoke(hand, args);
                        for (int j = 0; j < digits.Length; j++)
                        {
                            var tip = (Transform)find.Invoke(hand, new object[] { digits[j] + "_03.R_end" });
                            Assert.IsNotNull(tip);
                            var point = tip.position + Vector3.right * .002f;
                            var anchor = tip.InverseTransformPoint(point);
                            hand.TryPlanPadMotion(j, tip, point, Vector3.up * .0004f, result);
                            Assert.Less(Vector3.Distance(tip.position, point - Vector3.right * .002f), .000001f);
                            for (int i = 0; i < 4; i++)
                            {
                                int k = 4 * j + i;
                                float initial = controls[k], step = initial > .998f ? -.002f : .002f;
                                controls[k] += step;
                                apply.Invoke(hand, args);
                                var full = (tip.TransformPoint(anchor) - point) / step;
                                controls[k] = initial;
                                Assert.AreEqual(full, columns[i], $"{side} {curl} {digits[j]} {i}");
                            }
                            apply.Invoke(hand, args);
                        }
                    }
                }
                finally
                {
                    Array.Copy(saved, controls, 20);
                    apply.Invoke(hand, args);
                }
            }
        }

        [UnityTest]
        public IEnumerator ManualFistEndpointsOnBothHands()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(LabScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            StopSceneTraceRecorders();
            var arms = Object.FindObjectOfType<BilateralUpperLimbController>();
            for(int i=0; i<180 && !arms.IsReady; i++) yield return null;
            Assert.IsTrue(arms.IsReady);
            int fps=Time.captureFramerate;
            Time.captureFramerate=60;
            try
            {
                var left = arms.handHost.GetHand(SeatedHandSide.Left);
                var right = arms.handHost.GetHand(SeatedHandSide.Right);
                float[] l={0,0,0,.5f, .8f,1,1,.3f, 1,1,1,.4f, 1,1,1,.5f, 1,1,1,.5f};
                float[] r={0,0,0,.5f, 1,1,1,.5f, 1,1,1,.5f, 1,1,1,.5f, 1,1,1,.5f};
                Assert.IsTrue(arms.TrySetHandControls(SeatedHandSide.Left,l));
                Assert.IsTrue(arms.TrySetHandControls(SeatedHandSide.Right,r));
                yield return WaitFrames(100);
                float maxGap=Mathf.Max(MeasureFist(left,"left"),MeasureFist(right,"right"));
                l[0]=l[1]=l[2]=1; l[3]=.3f;
                Assert.IsTrue(arms.TrySetHandControls(SeatedHandSide.Left,l));
                yield return WaitFrames(100);
                float thumbGap=ThumbGap(left);
                Debug.Log($"U-ARM thumb gap {1000*thumbGap:F3} mm");
                CaptureFist();
                ExportSkin(left,"left");
                ExportSkin(right,"right");
                Assert.IsTrue(arms.TrySetHandControls(SeatedHandSide.Left,PoseLibrary.OpenPose(left)));
                Assert.IsTrue(arms.TrySetHandControls(SeatedHandSide.Right,PoseLibrary.OpenPose(right)));
                yield return WaitFrames(100);
                foreach(var hand in new[]{left,right})
                    for(int k=0;k<20;k++)
                        Assert.That(hand.LastControls[k],Is.EqualTo(hand.ProfileOpen[k]).Within(.001f),"failed to reopen at "+k);
                Assert.GreaterOrEqual(thumbGap,-.00001f,"thumb collided with the fingers");
                Assert.Less(maxGap,.006f,"large distal skin gap at recorded maximum flexion");
            }
            finally { Time.captureFramerate=fps; }
        }

        [UnityTest]
        public IEnumerator ManualDigitsKeepOtherJointsStillAndClearThumb()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(LabScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            StopSceneTraceRecorders();
            var arms = Object.FindObjectOfType<BilateralUpperLimbController>();
            for (int i = 0; i < 180 && !arms.IsReady; i++) yield return null;
            Assert.IsTrue(arms.IsReady);
            int fps = Time.captureFramerate;
            Time.captureFramerate = 60;
            try
            {
                string[] names = { "thumb", "index", "middle", "ring", "pinky" };
                foreach (var side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
                {
                    var hand = arms.handHost.GetHand(side);
                    var joints = new Transform[15];
                    var rest = new Quaternion[15];
                    for (int j = 0; j < joints.Length; j++)
                        joints[j] = FindBone(hand.transform, names[j/3] + "_0" + (j%3+1));
                    float drift = 0f, minGap = float.PositiveInfinity;
                    for (int digit = 0; digit < 5; digit++)
                    {
                        var pose = (float[])PoseLibrary.OpenPose(hand).Clone();
                        Assert.IsTrue(arms.TrySetHandControls(side, pose));
                        yield return WaitFrames(60);
                        for (int j = 0; j < joints.Length; j++) rest[j] = joints[j].localRotation;
                        pose[4*digit] = pose[4*digit+1] = pose[4*digit+2] = 1f;
                        Assert.IsTrue(arms.TrySetHandControls(side, pose));
                        yield return WaitFrames(60);
                        for (int j = 0; j < joints.Length; j++)
                        {
                            float angle = Quaternion.Angle(rest[j], joints[j].localRotation);
                            if (j/3 != digit) drift = Mathf.Max(drift, angle);
                            else Assert.Greater(angle, .05f, joints[j].name);
                        }
                    }
                    var fist = PoseLibrary.FistPose(hand);
                    Assert.IsTrue(arms.TrySetHandControls(side, fist));
                    for (int frame = 0; frame < 60; frame++)
                    {
                        yield return null;
                        minGap = Mathf.Min(minGap, ThumbGap(hand));
                    }
                    Debug.Log($"U-ARM {side} non-target {drift:F5} deg, moving thumb {minGap*1000:F4} mm");
                    Assert.IsTrue(arms.TrySetHandControls(side, PoseLibrary.OpenPose(hand)));
                    yield return WaitFrames(60);
                    Assert.Less(drift, .05f, "non-target joint moved");
                    Assert.GreaterOrEqual(minGap, -.00001f, "thumb crossed finger while closing");
                }
            }
            finally { Time.captureFramerate = fps; }
        }

        [UnityTest]
        public IEnumerator UpperLimbObserverShowsClothedBodyAndHidesOnlyHeadInFirstPerson()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(LabScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            StopSceneTraceRecorders();
            yield return WaitFrames(5);
            var view = Object.FindObjectOfType<UpperLimbLabCamera>();
            var roll = Object.FindObjectOfType<UpperLimbForearmSkinTwist>();
            var vis = Object.FindObjectOfType<FirstPersonVisibility>();
            Assert.IsTrue(view && roll && vis && roll.IsBound);
            var skin = roll.proximalSkin;
            Assert.Greater(skin.sharedMesh.GetIndexCount(0), 20000u, "Only the cropped arm is visible");
            Assert.AreEqual(4, vis.HiddenRenderers.Length);
            foreach (bool first in new[] { false, true, false })
            {
                view.SetView(first);
                yield return WaitFrames(2);
                Assert.AreEqual(first, view.IsFirstPerson);
                foreach (var head in vis.HiddenRenderers) Assert.AreEqual(!first, head.enabled);
                foreach (var name in new[] { "Clothing", "Torso garment", "Shoes" })
                {
                    var item = System.Array.Find(vis.GetComponentsInChildren<SkinnedMeshRenderer>(true), r => r.name == name);
                    Assert.IsTrue(item && item.enabled && item.sharedMesh, name);
                }
                Assert.IsTrue(skin.enabled && roll.IsBound);
                if (first)
                {
                    var anchor = view.firstPersonAnchor;
                    var eye = view.controlledCamera.transform.position;
                    var body = roll.controller.bodyController;
                    Debug.Log($"[Observer] {anchor.parent.name} head={anchor.parent.position:F3} scale={anchor.parent.lossyScale:F2} anchor={anchor.position:F3} eye={eye:F3} hands={body.leftWrist.position:F3}/{body.rightWrist.position:F3}");
                    CaptureFist("observer-first.png");
                    Assert.That(Vector3.Distance(eye, anchor.parent.position), Is.EqualTo(anchor.localPosition.magnitude).Within(.0001f));
                    var baked = new Mesh();
                    try
                    {
                        foreach (var side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
                        {
                            var hand = roll.controller.handHost.GetHand(side);
                            var renderer = hand.GetComponentInChildren<SkinnedMeshRenderer>();
                            renderer.BakeMesh(baked, true);
                            Vector3 min = Vector3.one, max = Vector3.zero;
                            foreach (var vertex in baked.vertices)
                            {
                                var uv = view.controlledCamera.WorldToViewportPoint(renderer.transform.TransformPoint(vertex));
                                min = Vector3.Min(min, uv);
                                max = Vector3.Max(max, uv);
                            }
                            Debug.Log($"[Observer] {side} min={min:F3} max={max:F3}");
                            Assert.Greater(min.z, view.controlledCamera.nearClipPlane);
                            Assert.Greater(Mathf.Min(min.x, min.y), .01f, side.ToString());
                            Assert.Less(Mathf.Max(max.x, max.y), .99f, side.ToString());
                        }
                    }
                    finally { Object.Destroy(baked); }
                    foreach (var wrist in new[] {roll.controller.bodyController.leftWrist, roll.controller.bodyController.rightWrist})
                    {
                        var point = view.controlledCamera.WorldToViewportPoint(wrist.position);
                        Assert.Greater(point.z, view.controlledCamera.nearClipPlane);
                        Assert.That(point.x, Is.InRange(.04f, .96f));
                        Assert.That(point.y, Is.InRange(.04f, .96f));
                    }
                }
            }
            CaptureFist("observer-orbit.png");
        }

        // Diagnostic capture only. A successful recording says nothing about
        // triangle intersections. Run sweepmesh.py on the resulting streams.
        [UnityTest]
        public IEnumerator RecordBilateralClosureSurface()
        {
            var dir = Environment.GetEnvironmentVariable("NL_HAND_OUTPUT");
            if (string.IsNullOrEmpty(dir)) Assert.Ignore("Set NL_HAND_OUTPUT for mesh diagnostics");
            Directory.CreateDirectory(dir);
            yield return EditorSceneManager.LoadSceneInPlayMode(LabScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            StopSceneTraceRecorders();
            var arms = Object.FindObjectOfType<BilateralUpperLimbController>();
            for (int i = 0; i < 180 && !arms.IsReady; i++) yield return null;
            Assert.IsTrue(arms.IsReady);
            int fps = Time.captureFramerate;
            Time.captureFramerate = 60;
            var mesh = new Mesh();
            try
            {
                foreach (var side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
                {
                    var hand = arms.handHost.GetHand(side);
                    var skin = hand.GetComponentInChildren<SkinnedMeshRenderer>(true);
                    var name = side + "-sweep";
                    Assert.IsTrue(arms.TrySetHandControls(side, PoseLibrary.OpenPose(hand)));
                    yield return WaitFrames(60);
                    ExportSkin(hand, name);
                    using var file = new BinaryWriter(File.Open(Path.Combine(dir, name + ".bin"), FileMode.CreateNew));
                    var open = PoseLibrary.OpenPose(hand);
                    var fist = PoseLibrary.FistPose(hand);
                    var pose = new float[20];
                    for (int step = 0; step <= 40; step++)
                    {
                        float amount = 1f - Mathf.Abs(step - 20) / 20f;
                        for (int k = 0; k < pose.Length; k++) pose[k] = Mathf.Lerp(open[k], fist[k], amount);
                        Assert.IsTrue(arms.TrySetHandControls(side, pose));
                        yield return WaitFrames(6);
                        skin.BakeMesh(mesh, true);
                        file.Write(step);
                        file.Write(amount);
                        for (int k = 0; k < pose.Length; k++) file.Write(hand.LastControls[k]);
                        file.Write(ThumbGap(hand) * 1000);
                        foreach (var point in mesh.vertices)
                        {
                            var v = skin.transform.TransformPoint(point) * 1000;
                            file.Write(v.x);
                            file.Write(v.y);
                            file.Write(v.z);
                        }
                    }
                }

                var left = arms.handHost.GetHand(SeatedHandSide.Left);
                var right = arms.handHost.GetHand(SeatedHandSide.Right);
                Assert.IsTrue(arms.TrySetHandControls(SeatedHandSide.Left, PoseLibrary.FistPose(left)));
                Assert.IsTrue(arms.TrySetHandControls(SeatedHandSide.Right, PoseLibrary.FistPose(right)));
                yield return WaitFrames(60);
                CaptureFist("both-closed.png");
                Assert.GreaterOrEqual(ThumbGap(left), -.00001f);
                Assert.GreaterOrEqual(ThumbGap(right), -.00001f);
                Assert.Less(MeasureFist(left, "both-left"), .006f);
                Assert.Less(MeasureFist(right, "both-right"), .006f);
                Assert.IsTrue(arms.TrySetHandControls(SeatedHandSide.Left, PoseLibrary.OpenPose(left)));
                Assert.IsTrue(arms.TrySetHandControls(SeatedHandSide.Right, PoseLibrary.OpenPose(right)));
                yield return WaitFrames(60);
                CaptureFist("both-reopened.png");
            }
            finally
            {
                Object.Destroy(mesh);
                Time.captureFramerate = fps;
            }
        }

        static void ExportSkin(HandRigDriver hand,string side)
        {
            string dir=Environment.GetEnvironmentVariable("NL_HAND_OUTPUT");
            if(string.IsNullOrEmpty(dir))return;
            var skin=hand.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var mesh=new Mesh();
            skin.BakeMesh(mesh,true);
            var vertices=mesh.vertices;
            var weights=skin.sharedMesh.boneWeights;
            var bones=skin.bones;
            using var file=new StreamWriter(Path.Combine(dir,side+".obj"));
            for(int i=0;i<vertices.Length;i++){
                var v=skin.transform.TransformPoint(vertices[i])*1000;
                file.WriteLine(FormattableString.Invariant($"v {v.x:R} {v.y:R} {v.z:R} # {bones[weights[i].boneIndex0].name}"));
            }
            foreach (var b in hand.nativeProfile.bones)
            {
                var bone=FindBone(hand.transform,b.name);
                var q=Quaternion.Inverse(b.openLocal)*b.closedLocal;
                if(q.w<0)q=new Quaternion(-q.x,-q.y,-q.z,-q.w);
                q.ToAngleAxis(out _,out var axis);
                var pos=bone.position*1000;
                var x=bone.TransformVector(Vector3.right).normalized;
                var y=bone.TransformVector(Vector3.up).normalized;
                var z=bone.TransformVector(Vector3.forward).normalized;
                file.WriteLine($"# {b.name} {pos.ToString("F6")} {x.ToString("F6")} {y.ToString("F6")} {z.ToString("F6")} {axis.ToString("F6")}");
            }
            var t=mesh.triangles;
            for(int i=0;i<t.Length;i+=3)file.WriteLine($"f {1+t[i]} {1+t[i+1]} {1+t[i+2]}");
            Object.Destroy(mesh);
        }

        static void CaptureFist(string filename = "fist.png")
        {
            var dir=Environment.GetEnvironmentVariable("NL_HAND_OUTPUT");
            if(string.IsNullOrEmpty(dir))return;
            Directory.CreateDirectory(dir);
            var camera=Camera.main ?? Object.FindObjectOfType<Camera>();
            var previous=camera.targetTexture;
            var active=RenderTexture.active;
            var target=RenderTexture.GetTemporary(1280,720,24);
            var image=new Texture2D(1280,720,TextureFormat.RGB24,false);
            try
            {
                camera.targetTexture=target;
                camera.Render();
                RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,1280,720),0,0);
                image.Apply();
                File.WriteAllBytes(Path.Combine(dir, filename),image.EncodeToPNG());
                if (filename.StartsWith("observer-", StringComparison.Ordinal))
                {
                    var colors = image.GetPixels32();
                    int count = 0;
                    foreach (var c in colors)
                        if (c.r > 64 && c.r > c.b) count++;
                    Assert.Greater(count, 4000, filename + " lacks the clothed body or the hands");
                }
            }
            finally
            {
                camera.targetTexture=previous;
                RenderTexture.active=active;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(image);
            }
        }

        static float ThumbGap(HandRigDriver hand)
        {
            var p=hand.nativeProfile;
            var s=p.fingerSpheres;
            var centers=new Vector3[s.Length];
            var radii=new float[s.Length];
            float gap=float.PositiveInfinity;
            for(int i=0;i<s.Length;i++)
            {
                var bone=FindBone(hand.transform,p.bones[s[i].boneIndex].name);
                Assert.IsNotNull(bone);
                centers[i]=bone.TransformPoint(s[i].center);
                radii[i]=s[i].radius*Mathf.Abs(bone.lossyScale.x);
                if(!s[i].thumb)
                    for(int j=0;j<i && s[j].thumb;j++)
                        gap=Mathf.Min(gap,Vector3.Distance(centers[i],centers[j])-radii[i]-radii[j]);
            }
            Assert.IsFalse(float.IsInfinity(gap));
            return gap;
        }

        static float MeasureFist(HandRigDriver hand,string side)
        {
            var skin=hand.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var mesh=new Mesh();
            skin.BakeMesh(mesh,true);
            var vertices=mesh.vertices;
            var weights=skin.sharedMesh.boneWeights;
            var bones=skin.bones;
            Object.Destroy(mesh);
            var groups=new int[bones.Length];
            var fingers=new[]{"index","middle","ring","pinky"};
            for(int i=0;i<bones.Length;i++)
            {
                if(!bones[i])continue;
                string n=bones[i].name;
                groups[i]=n.StartsWith("hand.") || n.Contains("_base.") && !n.Contains("thumb") ? -1 : 0;
                for(int j=0;j<4;j++)
                    if(n.StartsWith(fingers[j]+"_03."))groups[i]=j+1;
            }
            for(int i=0;i<vertices.Length;i++) vertices[i]=skin.transform.TransformPoint(vertices[i]);
            var mm=new float[]{float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity};
            for(int i=0;i<vertices.Length;i++)
            {
                int f=groups[weights[i].boneIndex0]-1;
                if(f<0)continue;
                for(int j=0;j<vertices.Length;j++)
                    if(groups[weights[j].boneIndex0]==-1)
                        mm[f]=Mathf.Min(mm[f],(vertices[i]-vertices[j]).sqrMagnitude);
            }
            for(int k=0;k<4;k++)mm[k]=Mathf.Sqrt(mm[k])*1000;
            Debug.Log($"U-ARM {side} tip-palm mm {string.Join(",",mm)} / input {string.Join(",",hand.LastControls)}");
            return Mathf.Max(mm)*.001f;
        }

        static IEnumerator WaitFrames(int count)
        {
            for (int i = 0; i < count; i++) yield return null;
        }

        static Transform FindBone(Transform root, string landmark)
        {
            Transform[] bones = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < bones.Length; i++)
                if (ElenaNativeRigProfile.MatchesBone(bones[i].name, landmark))
                    return bones[i];
            return null;
        }

        static ElenaWristAligner FindWristAligner(Transform root, bool left)
        {
            ElenaWristAligner[] aligners = root.GetComponentsInChildren<ElenaWristAligner>(true);
            for (int i = 0; i < aligners.Length; i++)
                if (aligners[i] && aligners[i].isLeft == left)
                    return aligners[i];
            return null;
        }

        static Transform HandWristLandmark(Transform root, bool left)
        {
            string side = left ? ".L" : ".R";
            string alternateSide = left ? ".R" : ".L";
            Transform wrist = FindBone(root, "hand" + side + "_02") ??
                              FindBone(root, "hand" + alternateSide + "_02");
            Assert.IsNotNull(wrist, "The actual hand wrist landmark is missing.");
            return wrist;
        }

        static float[] TipDistances(Transform rigRoot, bool left)
        {
            string side = left ? ".L" : ".R";
            string alternateSide = left ? ".R" : ".L";
            Transform wrist = HandWristLandmark(rigRoot, left);
            string[] tips =
            {
                "thumb_03" + side + "_end", "index_03" + side + "_end",
                "middle_03" + side + "_end", "ring_03" + side + "_end",
                "pinky_03" + side + "_end"
            };
            string[] alternateTips =
            {
                "thumb_03" + alternateSide + "_end", "index_03" + alternateSide + "_end",
                "middle_03" + alternateSide + "_end", "ring_03" + alternateSide + "_end",
                "pinky_03" + alternateSide + "_end"
            };
            var distances = new float[tips.Length];
            for (int i = 0; i < tips.Length; i++)
            {
                Transform tip = FindBone(rigRoot, tips[i]) ?? FindBone(rigRoot, alternateTips[i]);
                Assert.IsNotNull(tip, "The actual fingertip landmark is missing: " + tips[i]);
                distances[i] = Vector3.Distance(wrist.position, tip.position);
            }
            return distances;
        }

        static void AssertCurl(float[] open, float[] fist, string side)
        {
            for (int finger = 1; finger < 5; finger++)
                Assert.Less(fist[finger], open[finger] - MinimumCurlMeters,
                    side + " fingertip " + finger + " did not move toward the wrist on the actual rig.");
            Assert.Greater(Mathf.Abs(fist[0] - open[0]), 0.002f,
                side + " thumb did not move on the actual rig.");
        }

        static void AssertStable(float[] baseline, float[] observed, string label)
        {
            for (int i = 0; i < baseline.Length; i++)
                Assert.That(Mathf.Abs(observed[i] - baseline[i]),
                    Is.LessThanOrEqualTo(MaximumOppositeSideDriftMeters),
                    label + " changed fingertip distance " + i + " on the opposite hand.");
        }
    }
}
