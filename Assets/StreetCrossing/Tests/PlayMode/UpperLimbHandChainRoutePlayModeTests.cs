using System;
using System.Collections;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using StreetCrossing.Integration;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace StreetCrossing.Tests.PlayMode
{
    /// <summary>Checks that Game03 adapter hand input reaches routed real finger bones.</summary>
    public sealed class UpperLimbHandChainRoutePlayModeTests
    {
        const string SceneName = "StreetCrossingScene";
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
            public bool leftProviderActive;
            public bool rightProviderActive;
            public bool leftFrameAccepted;
            public bool rightFrameAccepted;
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

        [UnityTest]
        public IEnumerator AdapterHandControlsReachRealBilateralFingerBonesIndependently()
        {
            StreetCrossingFullBodyBinding[] oldBindings =
                Object.FindObjectsOfType<StreetCrossingFullBodyBinding>(true);
            for (int i = 0; i < oldBindings.Length; i++)
                if (oldBindings[i]) Object.Destroy(oldBindings[i].gameObject);
            yield return null;

            AsyncOperation load = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            Assert.IsNotNull(load, "The saved Game03 scene could not be loaded.");
            yield return load;

            StreetCrossingFullBodyBinding binding = null;
            for (int i = 0; i < 180; i++)
            {
                binding = Object.FindObjectOfType<StreetCrossingFullBodyBinding>();
                if (binding && binding.IsWired && binding.IsUpperLimbRuntimeReady) break;
                yield return null;
            }

            Assert.IsNotNull(binding, "The Game03 arm and hand binding did not initialize.");
            BilateralUpperLimbController controller = binding.UpperLimbController;
            Assert.IsNotNull(controller);
            Assert.IsTrue(controller.IsReady, controller.LastAdmissionError);
            Assert.AreEqual(UpperLimbTrunkMode.FixedReference, controller.trunkMode,
                "Game03 arm control must use the torso only as a fixed reference.");
            FullBodyPoseController body = controller.bodyController;
            Assert.IsNotNull(body);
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

            ControllerHandPair pair = binding.UpperLimbHandsInstance
                ? binding.UpperLimbHandsInstance.GetComponent<ControllerHandPair>() : null;
            Assert.IsNotNull(pair, "The existing routed first-person hand pair is missing.");
            Assert.IsTrue(pair.leftHand && pair.rightHand, "Both existing hand drivers are required.");
            Assert.IsNotNull(pair.leftWrist && pair.leftWrist.visualRoot
                ? pair.leftWrist.visualRoot : null, "The left hand visual root is missing.");
            Assert.IsNotNull(pair.rightWrist && pair.rightWrist.visualRoot
                ? pair.rightWrist.visualRoot : null, "The right hand visual root is missing.");

            pair.leftHand.CacheBones();
            pair.rightHand.CacheBones();
            float[] leftOpen = PoseLibrary.OpenPose(pair.leftHand);
            float[] rightOpen = PoseLibrary.OpenPose(pair.rightHand);
            float[] leftFist = PoseLibrary.FistPose(pair.leftHand);
            float[] rightFist = PoseLibrary.FistPose(pair.rightHand);

            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Left, leftOpen));
            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Right, rightOpen));
            yield return WaitFrames(60);

            Transform leftRoot = pair.leftWrist.visualRoot;
            Transform rightRoot = pair.rightWrist.visualRoot;
            float[] leftOpenDistances = TipDistances(leftRoot);
            float[] rightOpenDistances = TipDistances(rightRoot);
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
            Assert.IsFalse(leftArmClamped, "The Game03 left arm target was unexpectedly clamped.");
            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Left, leftFist));
            yield return WaitFrames(60);
            float[] leftFistDistances = TipDistances(leftRoot);
            float[] rightDuringLeftFist = TipDistances(rightRoot);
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
            float leftSeamResidualM = Vector3.Distance(pair.leftWrist.transform.position, leftWrist.position);
            float rightSeamResidualM = Vector3.Distance(pair.rightWrist.transform.position, rightWrist.position);
            maximumWristHandSeamResidualM = Mathf.Max(maximumWristHandSeamResidualM,
                leftSeamResidualM, rightSeamResidualM);
            float leftUpperLengthResidualM = Mathf.Abs(
                Vector3.Distance(leftUpper.position, leftElbow.position) - leftGeometry.upperArmLengthM);
            float leftForearmLengthResidualM = Mathf.Abs(
                Vector3.Distance(leftElbow.position, leftWrist.position) - leftGeometry.forearmLengthM);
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
            AssertCurl(leftOpenDistances, leftFistDistances, "Game03 left");
            AssertStable(rightOpenDistances, rightDuringLeftFist, "Game03 right while left closes");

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
            Assert.IsFalse(rightArmClamped, "The Game03 right arm target was unexpectedly clamped.");
            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Right, rightFist));
            yield return WaitFrames(60);
            float[] leftDuringRightFist = TipDistances(leftRoot);
            float[] rightFistDistances = TipDistances(rightRoot);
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
            leftSeamResidualM = Vector3.Distance(pair.leftWrist.transform.position, leftWrist.position);
            rightSeamResidualM = Vector3.Distance(pair.rightWrist.transform.position, rightWrist.position);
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
            Assert.That(rightMotionFrame.finalOutputAngles.shoulderRotationDeg,
                Is.EqualTo(rightArmTarget.shoulderRotationDeg).Within(0.1f));
            Assert.That(rightMotionFrame.finalOutputAngles.forearmPronationDeg,
                Is.EqualTo(rightArmTarget.forearmPronationDeg).Within(0.1f));
            Assert.That(rightMotionFrame.finalOutputAngles.wristFlexionDeg,
                Is.EqualTo(rightArmTarget.wristFlexionDeg).Within(0.1f));
            Assert.That(rightMotionFrame.finalOutputAngles.wristDeviationDeg,
                Is.EqualTo(rightArmTarget.wristDeviationDeg).Within(0.1f));
            Assert.That(leftArmDriftDuringRightM, Is.LessThanOrEqualTo(MaximumArmDriftMeters));
            Assert.That(leftSeamResidualM, Is.LessThanOrEqualTo(leftAligner.toleranceMeters));
            Assert.That(rightSeamResidualM, Is.LessThanOrEqualTo(rightAligner.toleranceMeters));
            Assert.That(rightUpperLengthResidualM, Is.LessThanOrEqualTo(MaximumArmDriftMeters));
            Assert.That(rightForearmLengthResidualM, Is.LessThanOrEqualTo(MaximumArmDriftMeters));
            AssertCurl(rightOpenDistances, rightFistDistances, "Game03 right");
            AssertStable(leftFistDistances, leftDuringRightFist, "Game03 left while right closes");

            HandInputRouter router = binding.UpperLimbHandsInstance.GetComponent<HandInputRouter>();
            Assert.IsNotNull(router);
            Assert.IsNotNull(router.ActiveProviderLeft, "The existing left router provider did not activate.");
            Assert.IsNotNull(router.ActiveProviderRight, "The existing right router provider did not activate.");
            Assert.IsTrue(controller.LeftHandInputAccepted, "The left hand frame was not accepted by its route.");
            Assert.IsTrue(controller.RightHandInputAccepted, "The right hand frame was not accepted by its route.");

            var evidence = new RouteEvidence
            {
                project = "Game03",
                inputPath = "Per-side shoulder, elbow, forearm-pronation, and wrist targets plus PoseLibrary simulated open/fist controls submitted concurrently through the existing Game03 adapter and HandInputRouter -> real arm and hand bones",
                trunkReferenceMode = controller.trunkMode.ToString(),
                leftProviderActive = router.ActiveProviderLeft != null,
                rightProviderActive = router.ActiveProviderRight != null,
                leftFrameAccepted = controller.LeftHandInputAccepted,
                rightFrameAccepted = controller.RightHandInputAccepted,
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

        static float[] TipDistances(Transform visualRoot)
        {
            Transform wrist = FindBone(visualRoot, "hand.R_02");
            Assert.IsNotNull(wrist, "The actual hand wrist landmark is missing.");
            string[] tips =
            {
                "thumb_03.R_end", "index_03.R_end", "middle_03.R_end",
                "ring_03.R_end", "pinky_03.R_end"
            };
            var distances = new float[tips.Length];
            for (int i = 0; i < tips.Length; i++)
            {
                Transform tip = FindBone(visualRoot, tips[i]);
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
