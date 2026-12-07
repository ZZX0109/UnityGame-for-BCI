using System;
using System.Collections;
using System.IO;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using StreetCrossing.Integration;
using StreetCrossing.Player;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace StreetCrossing.Tests.PlayMode
{
    public sealed class UpperLimbR71KinematicClosurePlayModeTests
    {
        const string SceneName = "StreetCrossingScene";
        const float PositionToleranceM = UpperLimbKinematics.ElbowPoleConvergenceToleranceMeters;
        const float SegmentLengthToleranceM = 0.0005f;
        const float RotationNumericToleranceDeg = 0.01f;
        const float SettledAngleToleranceDeg = 0.5f;

        [UnityTest]
        public IEnumerator RuntimeBilateralMotionClosesAgainstActualGame03Bones()
        {
            StreetCrossingFullBodyBinding[] oldBindings = Object.FindObjectsOfType<StreetCrossingFullBodyBinding>(true);
            foreach (StreetCrossingFullBodyBinding oldBinding in oldBindings)
                if (oldBinding) Object.Destroy(oldBinding.gameObject);
            yield return null;

            AsyncOperation load = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            Assert.IsNotNull(load, "The saved Game03 runtime scene could not be loaded.");
            yield return load;

            StreetCrossingFullBodyBinding binding = null;
            for (int frame = 0; frame < 180; frame++)
            {
                binding = Object.FindObjectOfType<StreetCrossingFullBodyBinding>();
                if (binding && binding.IsWired && binding.IsUpperLimbRuntimeReady)
                    break;
                yield return null;
            }
            Assert.IsNotNull(binding, "The Game03 body/hand binding did not initialize.");
            Assert.IsTrue(binding.IsUpperLimbRuntimeReady,
                binding.UpperLimbController ? binding.UpperLimbController.LastAdmissionError : "Controller missing.");

            BilateralUpperLimbController controller = binding.UpperLimbController;
            FullBodyPoseController body = controller.bodyController;
            Assert.IsNotNull(body);
            Assert.IsTrue(controller.IsReady, controller.LastAdmissionError);
            var evidence = new R71RuntimeEvidence
            {
                schemaVersion = 1,
                baselineCommit = "c6c124f1a37e31179dca892c304ffd48dd4759a0",
                scenePath = "Assets/StreetCrossing/Scenes/StreetCrossingScene.unity",
                positionToleranceM = PositionToleranceM,
                segmentLengthToleranceM = SegmentLengthToleranceM,
                rotationNumericToleranceDeg = RotationNumericToleranceDeg,
                settledAngleToleranceDeg = SettledAngleToleranceDeg,
                toleranceBasis = "1 mm existing software FK/pole integration tolerance; 0.5 mm R58 segment-length check; 0.01 degree quaternion identity numeric tolerance; none are clinical thresholds.",
                softwareSimulatedInputOnly = true
            };

            UpperLimbJointAngles leftFirst = MakePose(SeatedHandSide.Left, controller.LeftCurrent, 48f, 72f);
            UpperLimbJointAngles rightFirst = MakePose(SeatedHandSide.Right, controller.RightCurrent, 55f, 68f);
            Vector3 rightWristBeforeLeft = body.rightWrist.position;
            Vector3 leftWristBefore = body.leftWrist.position;
            Assert.IsTrue(controller.TrySetJointAngles(SeatedHandSide.Left, leftFirst,
                out UpperLimbJointAngles leftAccepted, out bool leftClamped), controller.LastAdmissionError);
            Assert.IsFalse(leftClamped);
            bool leftSettled = false;
            yield return DriveSingleSide(controller, body, SeatedHandSide.Left, leftAccepted, evidence, value => leftSettled = value);
            evidence.leftOnlyWristMovementM = Vector3.Distance(body.leftWrist.position, leftWristBefore);
            evidence.rightWristDriftDuringLeftOnlyM = Vector3.Distance(body.rightWrist.position, rightWristBeforeLeft);

            Vector3 leftWristBeforeRight = body.leftWrist.position;
            Vector3 rightWristBefore = body.rightWrist.position;
            Assert.IsTrue(controller.TrySetJointAngles(SeatedHandSide.Right, rightFirst,
                out UpperLimbJointAngles rightAccepted, out bool rightClamped), controller.LastAdmissionError);
            Assert.IsFalse(rightClamped);
            bool rightSettled = false;
            yield return DriveSingleSide(controller, body, SeatedHandSide.Right, rightAccepted, evidence, value => rightSettled = value);
            evidence.rightOnlyWristMovementM = Vector3.Distance(body.rightWrist.position, rightWristBefore);
            evidence.leftWristDriftDuringRightOnlyM = Vector3.Distance(body.leftWrist.position, leftWristBeforeRight);

            UpperLimbJointAngles leftPair = MakeVisiblePose(SeatedHandSide.Left, controller.LeftCurrent);
            UpperLimbJointAngles rightPair = MakeVisiblePose(SeatedHandSide.Right, controller.RightCurrent);
            Assert.IsTrue(controller.TrySetBilateralJointAngles(leftPair, rightPair,
                out bool leftPairClamped, out bool rightPairClamped), controller.LastAdmissionError);
            Assert.IsFalse(leftPairClamped);
            Assert.IsFalse(rightPairClamped);
            bool pairSettled = false;
            yield return DriveBothSides(controller, body, leftPair, rightPair, evidence, value => pairSettled = value);

            for (int i = 0; i < 30; i++)
            {
                yield return null;
                CaptureFrame(controller, body, SeatedHandSide.Left, evidence, true);
                CaptureFrame(controller, body, SeatedHandSide.Right, evidence, true);
            }
            evidence.leftFinalPose = controller.LeftCurrent;
            evidence.rightFinalPose = controller.RightCurrent;
            evidence.leftSettled = leftSettled;
            evidence.rightSettled = rightSettled;
            evidence.bilateralSettled = pairSettled;

            var player = Object.FindObjectOfType<PedestrianPlayerController>();
            Assert.IsNotNull(player);
            Assert.IsNotNull(player.View);
            var handControls = new float[20];
            handControls[5] = 0.92f;
            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Left, handControls));
            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Right, handControls));
            for (int i = 0; i < 6; i++) yield return null;
            HandInputRouter router = binding.UpperLimbHandsInstance.GetComponent<HandInputRouter>();
            evidence.leftHandRouteActive = router && router.ActiveProviderLeft != null;
            evidence.rightHandRouteActive = router && router.ActiveProviderRight != null;
            evidence.screenshotPath = CapturePlayerView(player.View,
                "evidence/R71/visuals/upper-limb-fk-rig-closure.png");
            evidence.FinalizeAggregates();
            WriteEvidence(evidence);

            Assert.IsTrue(leftSettled, "Left runtime joint target did not settle.");
            Assert.IsTrue(rightSettled, "Right runtime joint target did not settle.");
            Assert.IsTrue(pairSettled, "Bilateral runtime target did not settle.");
            Assert.That(evidence.leftOnlyWristMovementM, Is.GreaterThan(0.01f));
            Assert.That(evidence.rightOnlyWristMovementM, Is.GreaterThan(0.01f));
            Assert.That(evidence.rightWristDriftDuringLeftOnlyM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(evidence.leftWristDriftDuringRightOnlyM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.IsTrue(evidence.leftHandRouteActive && evidence.rightHandRouteActive,
                "The existing two-side hand provider route must remain active.");
            Assert.Greater(evidence.leftFrameSamples, 0);
            Assert.Greater(evidence.rightFrameSamples, 0);
            Assert.That(evidence.maximumShoulderPositionErrorM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(evidence.maximumElbowPositionErrorM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(evidence.maximumWristPositionErrorM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(evidence.maximumUpperArmLengthErrorM, Is.LessThanOrEqualTo(SegmentLengthToleranceM));
            Assert.That(evidence.maximumForearmLengthErrorM, Is.LessThanOrEqualTo(SegmentLengthToleranceM));
            Assert.That(evidence.maximumUpperArmRotationErrorDeg, Is.LessThanOrEqualTo(RotationNumericToleranceDeg));
            Assert.That(evidence.maximumForearmRotationErrorDeg, Is.LessThanOrEqualTo(RotationNumericToleranceDeg));
            Assert.That(evidence.maximumWristRotationErrorDeg, Is.LessThanOrEqualTo(RotationNumericToleranceDeg));
            Assert.That(evidence.maximumObservedJointSpeedDegS,
                Is.LessThanOrEqualTo(controller.maximumJointSpeedDegPerSecond + 0.1f));
            Assert.That(evidence.maximumObservedJointAccelerationDegS2,
                Is.LessThanOrEqualTo(controller.maximumJointAccelerationDegPerSecondSquared + 1f));
            Assert.That(evidence.maximumSettledWristStepM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.IsNotEmpty(evidence.screenshotPath, "An actual player-camera image is required.");
        }

        static IEnumerator DriveSingleSide(
            BilateralUpperLimbController controller, FullBodyPoseController body,
            SeatedHandSide side, UpperLimbJointAngles target, R71RuntimeEvidence evidence,
            Action<bool> setSettled)
        {
            int settledFrames = 0;
            for (int i = 0; i < 180; i++)
            {
                yield return null;
                CaptureFrame(controller, body, SeatedHandSide.Left, evidence, false);
                CaptureFrame(controller, body, SeatedHandSide.Right, evidence, false);
                if (controller.TryGetMotionFrame(side, out UpperLimbMotionFrame frame) && frame.isValid &&
                    frame.finalOutputAngles.ApproximatelyEquals(target, SettledAngleToleranceDeg))
                    settledFrames++;
                else
                    settledFrames = 0;
                if (settledFrames >= 3)
                {
                    setSettled(true);
                    yield break;
                }
            }
            setSettled(false);
        }

        static IEnumerator DriveBothSides(
            BilateralUpperLimbController controller, FullBodyPoseController body,
            UpperLimbJointAngles leftTarget, UpperLimbJointAngles rightTarget,
            R71RuntimeEvidence evidence, Action<bool> setSettled)
        {
            int settledFrames = 0;
            for (int i = 0; i < 180; i++)
            {
                yield return null;
                CaptureFrame(controller, body, SeatedHandSide.Left, evidence, false);
                CaptureFrame(controller, body, SeatedHandSide.Right, evidence, false);
                bool leftReady = controller.TryGetMotionFrame(SeatedHandSide.Left, out UpperLimbMotionFrame left) &&
                    left.isValid && left.finalOutputAngles.ApproximatelyEquals(leftTarget, SettledAngleToleranceDeg);
                bool rightReady = controller.TryGetMotionFrame(SeatedHandSide.Right, out UpperLimbMotionFrame right) &&
                    right.isValid && right.finalOutputAngles.ApproximatelyEquals(rightTarget, SettledAngleToleranceDeg);
                if (leftReady && rightReady) settledFrames++; else settledFrames = 0;
                if (settledFrames >= 3)
                {
                    setSettled(true);
                    yield break;
                }
            }
            setSettled(false);
        }

        static void CaptureFrame(
            BilateralUpperLimbController controller, FullBodyPoseController body,
            SeatedHandSide side, R71RuntimeEvidence evidence, bool trackSettledStep)
        {
            if (!controller.TryGetMotionFrame(side, out UpperLimbMotionFrame frame) || !frame.isValid)
                return;
            R71SideMetrics metrics = side == SeatedHandSide.Left ? evidence.leftMetrics : evidence.rightMetrics;
            if (!frame.hasKinematicReferencePose)
            {
                metrics.framesWithoutKinematicReference++;
                return;
            }
            metrics.frameSamples++;
            metrics.maximumShoulderPositionErrorM = Mathf.Max(metrics.maximumShoulderPositionErrorM,
                Vector3.Distance(frame.shoulderPositionBodyM, frame.kinematicShoulderPositionBodyM));
            metrics.maximumElbowPositionErrorM = Mathf.Max(metrics.maximumElbowPositionErrorM,
                Vector3.Distance(frame.elbowPositionBodyM, frame.kinematicElbowPositionBodyM));
            metrics.maximumWristPositionErrorM = Mathf.Max(metrics.maximumWristPositionErrorM,
                Vector3.Distance(frame.wristPositionBodyM, frame.kinematicWristPositionBodyM));
            metrics.maximumUpperArmRotationErrorDeg = Mathf.Max(metrics.maximumUpperArmRotationErrorDeg,
                Quaternion.Angle(frame.shoulderRotationBody, frame.kinematicUpperArmRotationBody));
            metrics.maximumForearmRotationErrorDeg = Mathf.Max(metrics.maximumForearmRotationErrorDeg,
                Quaternion.Angle(frame.elbowRotationBody, frame.kinematicForearmRotationBody));
            metrics.maximumWristRotationErrorDeg = Mathf.Max(metrics.maximumWristRotationErrorDeg,
                Quaternion.Angle(frame.wristRotationBody, frame.kinematicWristRotationBody));
            BoneSet bones = GetBones(body, side);
            metrics.maximumUpperArmLengthErrorM = Mathf.Max(metrics.maximumUpperArmLengthErrorM,
                Mathf.Abs(Vector3.Distance(bones.upper.position, bones.elbow.position) - frame.calibratedUpperArmLengthM));
            metrics.maximumForearmLengthErrorM = Mathf.Max(metrics.maximumForearmLengthErrorM,
                Mathf.Abs(Vector3.Distance(bones.elbow.position, bones.wrist.position) - frame.calibratedForearmLengthM));
            for (int i = 0; i < 10; i++)
            {
                metrics.maximumObservedJointSpeedDegS = Mathf.Max(metrics.maximumObservedJointSpeedDegS,
                    Mathf.Abs(frame.jointVelocityDegS.Get(i)));
                metrics.maximumObservedJointAccelerationDegS2 = Mathf.Max(metrics.maximumObservedJointAccelerationDegS2,
                    Mathf.Abs(frame.jointAccelerationDegS2.Get(i)));
            }
            if (trackSettledStep)
            {
                if (metrics.hasPreviousSettledWrist)
                    metrics.maximumSettledWristStepM = Mathf.Max(metrics.maximumSettledWristStepM,
                        Vector3.Distance(metrics.previousSettledWristBodyM, frame.wristPositionBodyM));
                metrics.previousSettledWristBodyM = frame.wristPositionBodyM;
                metrics.hasPreviousSettledWrist = true;
            }
        }

        static UpperLimbJointAngles MakePose(
            SeatedHandSide side, UpperLimbJointAngles current, float flexion, float elbowFlexion)
        {
            float mirror = side == SeatedHandSide.Left ? 1f : -1f;
            current.shoulderFlexionDeg = flexion;
            current.shoulderAbductionDeg = 18f * mirror;
            current.shoulderRotationDeg = -14f * mirror;
            current.elbowFlexionDeg = elbowFlexion;
            current.forearmPronationDeg = 28f * mirror;
            current.wristFlexionDeg = 14f;
            current.wristDeviationDeg = -10f * mirror;
            return current;
        }

        static UpperLimbJointAngles MakeVisiblePose(SeatedHandSide side, UpperLimbJointAngles current)
        {
            float mirror = side == SeatedHandSide.Left ? 1f : -1f;
            current.shoulderFlexionDeg = 75f;
            current.shoulderAbductionDeg = 15f * mirror;
            current.shoulderRotationDeg = 0f;
            current.elbowFlexionDeg = 70f;
            current.forearmPronationDeg = 0f;
            current.wristFlexionDeg = 0f;
            current.wristDeviationDeg = 0f;
            return current;
        }

        static BoneSet GetBones(FullBodyPoseController body, SeatedHandSide side) => side == SeatedHandSide.Left
            ? new BoneSet { upper = body.leftUpperArm, elbow = body.leftElbow, wrist = body.leftWrist }
            : new BoneSet { upper = body.rightUpperArm, elbow = body.rightElbow, wrist = body.rightWrist };

        static string CapturePlayerView(Camera camera, string relativePath)
        {
            if (!camera || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return string.Empty;
            const int width = 1280;
            const int height = 720;
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", relativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            RenderTexture previous = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
                return path;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previous;
                if (image) Object.DestroyImmediate(image);
                target.Release();
                Object.DestroyImmediate(target);
            }
        }

        static void WriteEvidence(R71RuntimeEvidence evidence)
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R71"));
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "runtime-closure-playmode.json"),
                JsonUtility.ToJson(evidence, true), new System.Text.UTF8Encoding(false));
        }

        struct BoneSet { public Transform upper; public Transform elbow; public Transform wrist; }

        [Serializable]
        sealed class R71RuntimeEvidence
        {
            public int schemaVersion;
            public string baselineCommit;
            public string scenePath;
            public float positionToleranceM;
            public float segmentLengthToleranceM;
            public float rotationNumericToleranceDeg;
            public float settledAngleToleranceDeg;
            public string toleranceBasis;
            public bool softwareSimulatedInputOnly;
            public int leftFrameSamples;
            public int rightFrameSamples;
            public R71SideMetrics leftMetrics = new R71SideMetrics();
            public R71SideMetrics rightMetrics = new R71SideMetrics();
            public float leftOnlyWristMovementM;
            public float rightOnlyWristMovementM;
            public float rightWristDriftDuringLeftOnlyM;
            public float leftWristDriftDuringRightOnlyM;
            public bool leftSettled;
            public bool rightSettled;
            public bool bilateralSettled;
            public bool leftHandRouteActive;
            public bool rightHandRouteActive;
            public UpperLimbJointAngles leftFinalPose;
            public UpperLimbJointAngles rightFinalPose;
            public float maximumShoulderPositionErrorM;
            public float maximumElbowPositionErrorM;
            public float maximumWristPositionErrorM;
            public float maximumUpperArmLengthErrorM;
            public float maximumForearmLengthErrorM;
            public float maximumUpperArmRotationErrorDeg;
            public float maximumForearmRotationErrorDeg;
            public float maximumWristRotationErrorDeg;
            public float maximumObservedJointSpeedDegS;
            public float maximumObservedJointAccelerationDegS2;
            public float maximumSettledWristStepM;
            public string screenshotPath;

            public void FinalizeAggregates()
            {
                leftFrameSamples = leftMetrics.frameSamples;
                rightFrameSamples = rightMetrics.frameSamples;
                maximumShoulderPositionErrorM = Mathf.Max(leftMetrics.maximumShoulderPositionErrorM, rightMetrics.maximumShoulderPositionErrorM);
                maximumElbowPositionErrorM = Mathf.Max(leftMetrics.maximumElbowPositionErrorM, rightMetrics.maximumElbowPositionErrorM);
                maximumWristPositionErrorM = Mathf.Max(leftMetrics.maximumWristPositionErrorM, rightMetrics.maximumWristPositionErrorM);
                maximumUpperArmLengthErrorM = Mathf.Max(leftMetrics.maximumUpperArmLengthErrorM, rightMetrics.maximumUpperArmLengthErrorM);
                maximumForearmLengthErrorM = Mathf.Max(leftMetrics.maximumForearmLengthErrorM, rightMetrics.maximumForearmLengthErrorM);
                maximumUpperArmRotationErrorDeg = Mathf.Max(leftMetrics.maximumUpperArmRotationErrorDeg, rightMetrics.maximumUpperArmRotationErrorDeg);
                maximumForearmRotationErrorDeg = Mathf.Max(leftMetrics.maximumForearmRotationErrorDeg, rightMetrics.maximumForearmRotationErrorDeg);
                maximumWristRotationErrorDeg = Mathf.Max(leftMetrics.maximumWristRotationErrorDeg, rightMetrics.maximumWristRotationErrorDeg);
                maximumObservedJointSpeedDegS = Mathf.Max(leftMetrics.maximumObservedJointSpeedDegS, rightMetrics.maximumObservedJointSpeedDegS);
                maximumObservedJointAccelerationDegS2 = Mathf.Max(leftMetrics.maximumObservedJointAccelerationDegS2, rightMetrics.maximumObservedJointAccelerationDegS2);
                maximumSettledWristStepM = Mathf.Max(leftMetrics.maximumSettledWristStepM, rightMetrics.maximumSettledWristStepM);
            }
        }

        [Serializable]
        sealed class R71SideMetrics
        {
            public int frameSamples;
            public int framesWithoutKinematicReference;
            public float maximumShoulderPositionErrorM;
            public float maximumElbowPositionErrorM;
            public float maximumWristPositionErrorM;
            public float maximumUpperArmLengthErrorM;
            public float maximumForearmLengthErrorM;
            public float maximumUpperArmRotationErrorDeg;
            public float maximumForearmRotationErrorDeg;
            public float maximumWristRotationErrorDeg;
            public float maximumObservedJointSpeedDegS;
            public float maximumObservedJointAccelerationDegS2;
            public float maximumSettledWristStepM;
            public Vector3 previousSettledWristBodyM;
            public bool hasPreviousSettledWrist;
        }
    }
}
