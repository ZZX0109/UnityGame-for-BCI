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
