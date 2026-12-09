using System.Linq;
using System.IO;
using System.Reflection;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class UpperLimbCoreTests
    {
        const string ReplayPath = "Assets/VirtualHand/Experiments/UpperLimbCore/UpperLimbReplayDemo.jsonl.txt";
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";

        [Test]
        public void ForwardKinematicsPreservesBothSegmentLengthsAndClampsJointLimits()
        {
            UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                SeatedHandSide.Right, new Vector3(0.23f, 0.92f, 0.02f), 0.31f, 0.27f);
            UpperLimbJointAngles requested = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 185f,
                shoulderAbductionDeg = -22f,
                shoulderRotationDeg = 95f,
                elbowFlexionDeg = 155f,
                forearmPronationDeg = -100f,
                wristFlexionDeg = 75f,
                wristDeviationDeg = -40f
            };

            Assert.That(UpperLimbKinematics.TryForward(geometry, requested,
                UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose pose,
                out bool clamped), Is.True);
            Assert.That(clamped, Is.True);
            UpperLimbJointAngles accepted = UpperLimbRomProfile.LabDefault.Clamp(requested, out _);
            Assert.That(accepted.shoulderFlexionDeg, Is.EqualTo(150f));
            Assert.That(accepted.shoulderAbductionDeg, Is.EqualTo(-20f));
            Assert.That(accepted.shoulderRotationDeg, Is.EqualTo(90f));
            Assert.That(accepted.elbowFlexionDeg, Is.EqualTo(145f));
            Assert.That(accepted.forearmPronationDeg, Is.EqualTo(-90f));
            Assert.That(accepted.wristFlexionDeg, Is.EqualTo(70f));
            Assert.That(accepted.wristDeviationDeg, Is.EqualTo(-35f));
            Assert.That(Vector3.Distance(pose.shoulderPositionBodyM, pose.elbowPositionBodyM),
                Is.EqualTo(geometry.upperArmLengthM).Within(0.0001f));
            Assert.That(Vector3.Distance(pose.elbowPositionBodyM, pose.wristPositionBodyM),
                Is.EqualTo(geometry.forearmLengthM).Within(0.0001f));
            Assert.That(IsFinite(pose.wristPositionBodyM), Is.True);
        }

        [TestCase(30f)]
        [TestCase(-30f)]
        public void SameSignedShoulderRotationMirrorsTheFlexedWrist(float shoulderRotation)
        {
            UpperLimbArmGeometry left = UpperLimbArmGeometry.CreateLaboratoryDefault(
                SeatedHandSide.Left, new Vector3(-0.23f, 0.92f, 0.02f), 0.31f, 0.27f);
            UpperLimbArmGeometry right = UpperLimbArmGeometry.CreateLaboratoryDefault(
                SeatedHandSide.Right, new Vector3(0.23f, 0.92f, 0.02f), 0.31f, 0.27f);
            UpperLimbJointAngles angles = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 40f,
                shoulderAbductionDeg = 25f,
                shoulderRotationDeg = shoulderRotation,
                elbowFlexionDeg = 75f
            };
            UpperLimbRomProfile rom = UpperLimbRomProfile.LabDefault;
            Assert.That(UpperLimbKinematics.TryForward(left, angles, rom, out var leftPose, out bool leftClamped),
                Is.True);
            Assert.That(UpperLimbKinematics.TryForward(right, angles, rom, out var rightPose, out bool rightClamped),
                Is.True);
            Assert.That(leftClamped || rightClamped, Is.False);
            Vector3 mirroredWrist = Vector3.Scale(leftPose.wristPositionBodyM, new Vector3(-1f, 1f, 1f));
            Assert.That(Vector3.Distance(mirroredWrist, rightPose.wristPositionBodyM), Is.LessThan(0.0001f));
            Quaternion leftRotation = leftPose.forearmRotationBody;
            Quaternion mirroredRotation = new Quaternion(leftRotation.x, -leftRotation.y, -leftRotation.z,
                leftRotation.w);
            Assert.That(Quaternion.Angle(mirroredRotation, rightPose.forearmRotationBody), Is.LessThan(0.05f));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void IsolatedSideConstraintDoesNotReduceOppositeArmProgress(bool blockLeft)
        {
            UpperLimbJointAngles goalLeft = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 60f
            };
            UpperLimbJointAngles goalRight = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 60f
            };

            Assert.IsTrue(UpperLimbBilateralMotionGuard.TryFindMaximumIndependentSafeTargets(
                default, default, goalLeft, goalRight, 5f, 8,
                (left, right) => blockLeft
                    ? left.shoulderFlexionDeg <= 20f
                    : right.shoulderFlexionDeg <= 20f,
                out float leftSafeFraction, out float rightSafeFraction,
                out UpperLimbJointAngles safeLeft, out UpperLimbJointAngles safeRight));

            if (blockLeft)
            {
                Assert.That(leftSafeFraction, Is.EqualTo(1f / 3f).Within(0.003f));
                Assert.That(rightSafeFraction, Is.EqualTo(1f).Within(0.001f));
                Assert.That(safeLeft.shoulderFlexionDeg, Is.EqualTo(20f).Within(0.1f));
                Assert.That(safeRight.shoulderFlexionDeg, Is.EqualTo(60f).Within(0.01f));
            }
            else
            {
                Assert.That(leftSafeFraction, Is.EqualTo(1f).Within(0.001f));
                Assert.That(rightSafeFraction, Is.EqualTo(1f / 3f).Within(0.003f));
                Assert.That(safeLeft.shoulderFlexionDeg, Is.EqualTo(60f).Within(0.01f));
                Assert.That(safeRight.shoulderFlexionDeg, Is.EqualTo(20f).Within(0.1f));
            }
        }

        [Test]
        public void SharedInterArmConstraintStillLimitsBothTargetsTogether()
        {
            UpperLimbJointAngles goalLeft = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 40f
            };
            UpperLimbJointAngles goalRight = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 40f
            };

            Assert.IsTrue(UpperLimbBilateralMotionGuard.TryFindMaximumIndependentSafeTargets(
                default, default, goalLeft, goalRight, 5f, 8,
                (left, right) => left.shoulderFlexionDeg + right.shoulderFlexionDeg <= 60f,
                out float leftSafeFraction, out float rightSafeFraction,
                out UpperLimbJointAngles safeLeft, out UpperLimbJointAngles safeRight));

            Assert.That(leftSafeFraction, Is.EqualTo(0.75f).Within(0.003f));
            Assert.That(rightSafeFraction, Is.EqualTo(0.75f).Within(0.003f));
            Assert.That(safeLeft.shoulderFlexionDeg, Is.EqualTo(30f).Within(0.1f));
            Assert.That(safeRight.shoulderFlexionDeg, Is.EqualTo(30f).Within(0.1f));
        }

        [TestCase(SeatedHandSide.Left)]
        [TestCase(SeatedHandSide.Right)]
        public void ClavicleChannelsMoveTheShoulderBilaterallyWithoutChangingArmLengths(
            SeatedHandSide side)
        {
            float sideSign = side == SeatedHandSide.Right ? 1f : -1f;
            UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                side, new Vector3(sideSign * 0.20f, 0.40f, 0f), 0.30f, 0.27f);
            geometry.supportsClavicleArticulation = true;
            geometry.claviclePivotPositionBodyM = new Vector3(sideSign * 0.15f, 0.40f, 0f);
            geometry.neutralClavicleRotationBody = Quaternion.identity;
            geometry.clavicleProtractionAxisBody = Vector3.down * sideSign;
            geometry.clavicleElevationAxisBody = Vector3.forward * sideSign;
            geometry.clavicleAxialRotationAxisBody = Vector3.right * sideSign;

            Assert.That(UpperLimbKinematics.TryForward(geometry, UpperLimbJointAngles.Neutral,
                UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose neutral, out _), Is.True);
            UpperLimbJointAngles requested = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 15f,
                elbowFlexionDeg = 35f,
                clavicleProtractionDeg = 18f,
                clavicleElevationDeg = 12f,
                clavicleAxialRotationDeg = 20f
            };
            Assert.That(UpperLimbKinematics.TryForward(geometry, requested,
                UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose moved, out _), Is.True);

            Assert.That(moved.shoulderPositionBodyM.z, Is.GreaterThan(neutral.shoulderPositionBodyM.z));
            Assert.That(moved.shoulderPositionBodyM.y, Is.GreaterThan(neutral.shoulderPositionBodyM.y));
            Assert.That(Vector3.Distance(moved.shoulderPositionBodyM, moved.elbowPositionBodyM),
                Is.EqualTo(geometry.upperArmLengthM).Within(0.0001f));
            Assert.That(Vector3.Distance(moved.elbowPositionBodyM, moved.wristPositionBodyM),
                Is.EqualTo(geometry.forearmLengthM).Within(0.0001f));
            Assert.That(Quaternion.Angle(neutral.clavicleRotationBody, moved.clavicleRotationBody),
                Is.GreaterThan(1f));

            UpperLimbIkResult ik = UpperLimbKinematics.SolveInverse(
                geometry, UpperLimbRomProfile.LabDefault, requested,
                moved.wristPositionBodyM, moved.wristRotationBody, UpperLimbIkOptions.Default);
            Assert.That(ik.IsValid, Is.True);
            Assert.That(ik.jointAngles.clavicleProtractionDeg,
                Is.EqualTo(requested.clavicleProtractionDeg).Within(0.001f));
            Assert.That(ik.jointAngles.clavicleElevationDeg,
                Is.EqualTo(requested.clavicleElevationDeg).Within(0.001f));
            Assert.That(ik.jointAngles.clavicleAxialRotationDeg,
                Is.EqualTo(requested.clavicleAxialRotationDeg).Within(0.001f));
        }

        [Test]
        public void UnsupportedRigRejectsNonzeroClavicleAndLegacyRomUpgradesAdditively()
        {
            UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                SeatedHandSide.Right, new Vector3(0.2f, 0.4f, 0f));
            UpperLimbJointAngles requested = new UpperLimbJointAngles
            {
                clavicleProtractionDeg = 10f
            };
            Assert.That(UpperLimbKinematics.TryForward(geometry, requested,
                UpperLimbRomProfile.LabDefault, out _, out _), Is.False);
            Assert.That(UpperLimbKinematics.SolveInverse(geometry,
                UpperLimbRomProfile.FeedingTaskReference, requested,
                new Vector3(0.2f, 0.1f, 0.2f), Quaternion.identity,
                UpperLimbIkOptions.Default).IsValid, Is.False);

            UpperLimbRomProfile legacy = new UpperLimbRomProfile
            {
                shoulderFlexion = new UpperLimbAngleRange(-40f, 120f),
                shoulderAbduction = new UpperLimbAngleRange(-15f, 100f),
                shoulderRotation = new UpperLimbAngleRange(-80f, 80f),
                elbowFlexion = new UpperLimbAngleRange(0f, 140f),
                forearmPronation = new UpperLimbAngleRange(-80f, 80f),
                wristFlexion = new UpperLimbAngleRange(-60f, 60f),
                wristDeviation = new UpperLimbAngleRange(-30f, 30f)
            };
            UpperLimbRomProfile upgraded = legacy.UpgradeLegacy();
            Assert.That(upgraded.schemaVersion, Is.EqualTo(2));
            Assert.That(upgraded.shoulderFlexion.minDeg, Is.EqualTo(-40f));
            Assert.That(upgraded.wristDeviation.maxDeg, Is.EqualTo(30f));
            Assert.That(upgraded.clavicleProtraction.IsValid, Is.True);
            Assert.That(upgraded.clavicleElevation.IsValid, Is.True);
            Assert.That(upgraded.clavicleAxialRotation.IsValid, Is.True);

            UpperLimbJointAnglesRadians target =
                UpperLimbJointAnglesRadians.FromDegrees(
                    UpperLimbJointAngles.Neutral.With(7, 15f));
            UpperLimbJointAnglesRadians velocity = default;
            UpperLimbJointAnglesRadians next = UpperLimbMotionPlanner.Step(
                default, target, ref velocity, out _,
                60f * Mathf.Deg2Rad, 120f * Mathf.Deg2Rad, 0.1f);
            Assert.That(next.clavicleProtractionRad, Is.GreaterThan(0f));
            Assert.That(velocity.clavicleProtractionRad, Is.GreaterThan(0f));
        }

        [TestCase(SeatedHandSide.Left)]
        [TestCase(SeatedHandSide.Right)]
        public void WristQuaternionDecompositionRecoversCalibratedAnatomicalChannels(
            SeatedHandSide side)
        {
            float sideSign = side == SeatedHandSide.Right ? 1f : -1f;
            UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                side, new Vector3(sideSign * 0.24f, 0.94f, 0.02f), 0.30f, 0.26f);
            geometry.neutralForearmRotationBody = Quaternion.Euler(9f, -17f, 6f);
            geometry.neutralHandRelativeRotation = Quaternion.Euler(-8f, 13f, 11f);
            geometry.forearmLongAxisLocal = new Vector3(0.12f, -0.98f, 0.08f).normalized;
            geometry.wristFlexionAxisLocal = new Vector3(-0.97f, 0.14f, 0.18f).normalized;
            geometry.wristDeviationAxisLocal = new Vector3(0.16f, 0.20f, sideSign * 0.96f).normalized;

            UpperLimbJointAngles targetJoints = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 21f,
                shoulderAbductionDeg = 11f,
                shoulderRotationDeg = -7f,
                elbowFlexionDeg = 38f,
                forearmPronationDeg = 26f,
                wristFlexionDeg = -19f,
                wristDeviationDeg = 13f
            };
            Assert.That(UpperLimbKinematics.TryForward(geometry, targetJoints,
                UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose targetPose,
                out _), Is.True);

            UpperLimbJointAngles initial = targetJoints;
            initial.forearmPronationDeg = 0f;
            initial.wristFlexionDeg = 0f;
            initial.wristDeviationDeg = 0f;
            UpperLimbWristOrientationMapResult mapped =
                UpperLimbKinematics.DecomposeWristOrientation(
                    geometry, UpperLimbRomProfile.LabDefault, initial, targetPose.wristRotationBody);
            UpperLimbWristOrientationMapResult negatedQuaternion =
                UpperLimbKinematics.DecomposeWristOrientation(
                    geometry, UpperLimbRomProfile.LabDefault, initial,
                    new Quaternion(-targetPose.wristRotationBody.x, -targetPose.wristRotationBody.y,
                        -targetPose.wristRotationBody.z, -targetPose.wristRotationBody.w));

            Assert.That(mapped.IsConverged, Is.True);
            Assert.That(mapped.orientationResidualDeg, Is.LessThan(0.1f));
            Assert.That(mapped.jointAngles.forearmPronationDeg,
                Is.EqualTo(targetJoints.forearmPronationDeg).Within(0.2f));
            Assert.That(mapped.jointAngles.wristFlexionDeg,
                Is.EqualTo(targetJoints.wristFlexionDeg).Within(0.2f));
            Assert.That(mapped.jointAngles.wristDeviationDeg,
                Is.EqualTo(targetJoints.wristDeviationDeg).Within(0.2f));
            Assert.That(mapped.jointAngles.shoulderFlexionDeg,
                Is.EqualTo(initial.shoulderFlexionDeg).Within(0.001f));
            Assert.That(mapped.jointAngles.shoulderAbductionDeg,
                Is.EqualTo(initial.shoulderAbductionDeg).Within(0.001f));
            Assert.That(mapped.jointAngles.shoulderRotationDeg,
                Is.EqualTo(initial.shoulderRotationDeg).Within(0.001f));
            Assert.That(mapped.jointAngles.elbowFlexionDeg,
                Is.EqualTo(initial.elbowFlexionDeg).Within(0.001f));
            Assert.That(negatedQuaternion.IsConverged, Is.True);
            Assert.That(negatedQuaternion.jointAngles.forearmPronationDeg,
                Is.EqualTo(mapped.jointAngles.forearmPronationDeg).Within(0.001f));
            Assert.That(negatedQuaternion.jointAngles.wristFlexionDeg,
                Is.EqualTo(mapped.jointAngles.wristFlexionDeg).Within(0.001f));
            Assert.That(negatedQuaternion.jointAngles.wristDeviationDeg,
                Is.EqualTo(mapped.jointAngles.wristDeviationDeg).Within(0.001f));
        }

        [Test]
        public void WristQuaternionDecompositionRejectsInvalidCalibrationAndQuaternion()
        {
            UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                SeatedHandSide.Right, new Vector3(0.24f, 0.94f, 0f));
            UpperLimbJointAngles initial = UpperLimbJointAngles.Neutral;
            UpperLimbWristOrientationMapResult invalidQuaternion =
                UpperLimbKinematics.DecomposeWristOrientation(
                    geometry, UpperLimbRomProfile.LabDefault, initial, new Quaternion(0f, 0f, 0f, 0f));
            geometry.wristFlexionAxisLocal = Vector3.zero;
            UpperLimbWristOrientationMapResult invalidGeometry =
                UpperLimbKinematics.DecomposeWristOrientation(
                    geometry, UpperLimbRomProfile.LabDefault, initial, Quaternion.identity);

            Assert.That(invalidQuaternion.IsValid, Is.False);
            Assert.That(invalidGeometry.IsValid, Is.False);
        }

        [TestCase(SeatedHandSide.Left)]
        [TestCase(SeatedHandSide.Right)]
        public void WristQuaternionInverseSolveKeepsCurrentElbowBranch(
            SeatedHandSide side)
        {
            float sideSign = side == SeatedHandSide.Right ? 1f : -1f;
            UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                side, new Vector3(sideSign * 0.24f, 0.94f, 0.02f), 0.30f, 0.26f);
            geometry.neutralForearmRotationBody = Quaternion.Euler(9f, -17f, 6f);
            geometry.neutralHandRelativeRotation = Quaternion.Euler(-8f, 13f, 11f);
            geometry.forearmLongAxisLocal = new Vector3(0.12f, -0.98f, 0.08f).normalized;
            geometry.wristFlexionAxisLocal = new Vector3(-0.97f, 0.14f, 0.18f).normalized;
            geometry.wristDeviationAxisLocal = new Vector3(0.16f, 0.20f, sideSign * 0.96f).normalized;

            UpperLimbJointAngles initial = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = side == SeatedHandSide.Left ? 55f : 40f,
                shoulderAbductionDeg = side == SeatedHandSide.Left ? 18f : 8f,
                shoulderRotationDeg = side == SeatedHandSide.Left ? -10f : 10f,
                elbowFlexionDeg = side == SeatedHandSide.Left ? 68f : 78f,
                forearmPronationDeg = side == SeatedHandSide.Left ? 12f : -12f,
                wristFlexionDeg = side == SeatedHandSide.Left ? 12f : 8f,
                wristDeviationDeg = side == SeatedHandSide.Left ? -8f : 8f
            };
            UpperLimbJointAngles targetAngles = initial;
            targetAngles.forearmPronationDeg += side == SeatedHandSide.Left ? 15f : -15f;
            targetAngles.wristFlexionDeg += side == SeatedHandSide.Left ? 18f : -18f;
            targetAngles.wristDeviationDeg += side == SeatedHandSide.Left ? -10f : 10f;
            Assert.That(UpperLimbKinematics.TryForward(geometry, targetAngles,
                UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose targetPose,
                out _), Is.True);

            UpperLimbWristOrientationMapResult mapped =
                UpperLimbKinematics.DecomposeWristOrientation(
                    geometry, UpperLimbRomProfile.LabDefault, initial,
                    targetPose.wristRotationBody);
            UpperLimbIkResult solved = UpperLimbKinematics.SolveInverse(
                geometry, UpperLimbRomProfile.LabDefault, mapped.jointAngles,
                targetPose.wristPositionBodyM, targetPose.wristRotationBody,
                UpperLimbIkOptions.Default);

            Assert.That(mapped.IsConverged, Is.True);
            Assert.That(solved.IsConverged, Is.True);
            Assert.That(solved.positionResidualM, Is.LessThan(0.01f));
            Assert.That(solved.orientationResidualDeg, Is.LessThan(4f));
            Assert.That(solved.elbowPoleResidualM, Is.LessThan(0.01f));
            Assert.That(Quaternion.Angle(
                targetPose.wristRotationBody, solved.pose.wristRotationBody), Is.LessThan(0.1f));
        }

        [Test]
        public void InverseKinematicsConvergesToReachableSevenChannelPose()
        {
            UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                SeatedHandSide.Right, new Vector3(0.24f, 0.94f, 0f), 0.30f, 0.26f);
            UpperLimbJointAngles targetJoints = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 34f,
                shoulderAbductionDeg = 18f,
                shoulderRotationDeg = 12f,
                elbowFlexionDeg = 62f,
                forearmPronationDeg = -15f,
                wristFlexionDeg = 12f,
                wristDeviationDeg = 8f
            };
            Assert.That(UpperLimbKinematics.TryForward(geometry, targetJoints,
                UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose target,
                out _), Is.True);

            UpperLimbJointAngles initial = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 5f,
                shoulderAbductionDeg = 4f,
                elbowFlexionDeg = 28f
            };
            UpperLimbIkResult solved = UpperLimbKinematics.SolveInverse(
                geometry, UpperLimbRomProfile.LabDefault, initial,
                target.wristPositionBodyM, target.wristRotationBody,
                UpperLimbIkOptions.Default);

            Assert.That(solved.IsValid, Is.True);
            Assert.That(solved.status, Is.Not.EqualTo(UpperLimbIkStatus.PositionClamped));
            Assert.That(solved.positionResidualM, Is.LessThan(0.025f));
            Assert.That(solved.orientationResidualDeg, Is.LessThan(8f));
        }

        [Test]
        public void InverseKinematicsPreservesExistingElbowPoleBranch()
        {
            UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                SeatedHandSide.Right, new Vector3(0.24f, 0.94f, 0f), 0.30f, 0.26f);
            UpperLimbJointAngles targetJoints = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 34f,
                shoulderAbductionDeg = 18f,
                shoulderRotationDeg = 12f,
                elbowFlexionDeg = 62f,
                forearmPronationDeg = -15f,
                wristFlexionDeg = 12f,
                wristDeviationDeg = 8f
            };
            Assert.That(UpperLimbKinematics.TryForward(geometry, targetJoints,
                UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose target,
                out _), Is.True);

            UpperLimbIkResult solved = UpperLimbKinematics.SolveInverse(
                geometry, UpperLimbRomProfile.LabDefault, default,
                target.wristPositionBodyM, target.wristRotationBody,
                UpperLimbIkOptions.Default);

            Assert.That(solved.IsValid, Is.True);
            Assert.That(solved.positionResidualM, Is.LessThan(0.025f));
            Assert.That(solved.orientationResidualDeg, Is.LessThan(8f));
            Assert.That(solved.elbowPoleResidualM, Is.LessThan(0.025f));
            Assert.That(UpperLimbKinematics.TryGetElbowPoleResidual(
                solved.pose, solved.analyticReach, out float measuredPoleResidual), Is.True);
            Assert.That(measuredPoleResidual, Is.EqualTo(solved.elbowPoleResidualM).Within(0.0001f));

            Vector3 reachAxis = (solved.analyticReach.SolvedWristPositionMeters -
                solved.pose.shoulderPositionBodyM).normalized;
            Vector3 poleRadial = Vector3.ProjectOnPlane(
                solved.analyticReach.ElbowPositionMeters - solved.pose.shoulderPositionBodyM,
                reachAxis).normalized;
            Vector3 poleTangent = Vector3.Cross(reachAxis, poleRadial).normalized;
            UpperLimbKinematicPose offsetPose = solved.pose;
            offsetPose.elbowPositionBodyM += poleTangent * 0.05f;
            Assert.That(UpperLimbKinematics.TryGetElbowPoleResidual(
                offsetPose, solved.analyticReach, out measuredPoleResidual), Is.True);
            Assert.That(measuredPoleResidual, Is.EqualTo(0.05f).Within(0.001f));

            Vector3 axis = (solved.reachableWristBodyM - geometry.shoulderPositionBodyM).normalized;
            Vector3 expectedRadial = Vector3.ProjectOnPlane(
                solved.analyticReach.ElbowPositionMeters - geometry.shoulderPositionBodyM, axis).normalized;
            Vector3 solvedRadial = Vector3.ProjectOnPlane(
                solved.pose.elbowPositionBodyM - geometry.shoulderPositionBodyM, axis).normalized;
            Assert.That(Vector3.Angle(solvedRadial, expectedRadial), Is.LessThan(12f));
        }

        [Test]
        public void CollisionProxyReportsClearanceAndTrunkPenetrationWithoutPhysicsAuthority()
        {
            UpperLimbKinematicPose left = new UpperLimbKinematicPose
            {
                shoulderPositionBodyM = new Vector3(-0.32f, 0.90f, 0f),
                elbowPositionBodyM = new Vector3(-0.32f, 0.55f, 0f),
                wristPositionBodyM = new Vector3(-0.32f, 0.20f, 0f)
            };
            UpperLimbKinematicPose right = new UpperLimbKinematicPose
            {
                shoulderPositionBodyM = new Vector3(0.32f, 0.90f, 0f),
                elbowPositionBodyM = new Vector3(0.32f, 0.55f, 0f),
                wristPositionBodyM = new Vector3(0.32f, 0.20f, 0f)
            };
            UpperLimbCollisionEvaluation clear = UpperLimbCollisionEvaluator.Evaluate(
                left, 0.03f, 0.025f, Vector3.zero, new Vector3(0f, 1.1f, 0f),
                0.12f, right, true);
            Assert.That(clear.status, Is.EqualTo(UpperLimbCollisionStatus.Clear));
            Assert.That(clear.IsEvaluated, Is.True);
            Assert.That(clear.evaluatedTrunk, Is.True);
            Assert.That(clear.evaluatedOppositeArm, Is.True);
            Assert.That(clear.minimumClearanceM, Is.GreaterThan(0.1f));

            left.shoulderPositionBodyM.x = 0.02f;
            left.elbowPositionBodyM.x = 0.02f;
            left.wristPositionBodyM.x = 0.02f;
            UpperLimbCollisionEvaluation penetration = UpperLimbCollisionEvaluator.Evaluate(
                left, 0.03f, 0.025f, Vector3.zero, new Vector3(0f, 1.1f, 0f),
                0.12f, right, true);
            Assert.That(penetration.status, Is.EqualTo(UpperLimbCollisionStatus.Penetration));
            Assert.That(penetration.minimumClearanceM, Is.LessThan(-0.1f));

            UpperLimbCollisionEvaluation invalid = UpperLimbCollisionEvaluator.Evaluate(
                left, 0.03f, 0.025f, Vector3.zero, Vector3.zero, 0.12f, right, true);
            Assert.That(invalid.status, Is.EqualTo(UpperLimbCollisionStatus.InvalidSample));
        }

        [Test]
        public void CollisionMotionGuardStopsAtFirstUnsafePartOfSampledPath()
        {
            float safeFraction = UpperLimbCollisionMotionGuard.FindMaximumSafeFraction(
                fraction => fraction < 0.4375f || fraction > 0.625f,
                sampleCount: 16, refinementIterations: 10);

            Assert.That(safeFraction, Is.LessThan(0.4375f));
            Assert.That(safeFraction, Is.EqualTo(0.4375f).Within(0.001f));
        }

        [Test]
        public void CollisionMotionGuardFailsClosedForUnsafeStartOrInvalidPath()
        {
            Assert.That(UpperLimbCollisionMotionGuard.FindMaximumSafeFraction(
                _ => false, sampleCount: 8, refinementIterations: 8), Is.EqualTo(0f));
            Assert.That(UpperLimbCollisionMotionGuard.FindMaximumSafeFraction(
                null, sampleCount: 8, refinementIterations: 8), Is.EqualTo(0f));
            Assert.That(UpperLimbCollisionMotionGuard.FindMaximumSafeFraction(
                _ => true, sampleCount: 0, refinementIterations: 8), Is.EqualTo(0f));
        }

        [Test]
        public void CollisionMotionGuardUsesConfiguredToleranceAndHandlesPenetratingStart()
        {
            UpperLimbKinematicPose nearProxyArm = new UpperLimbKinematicPose
            {
                shoulderPositionBodyM = new Vector3(0.1451f, 0.1f, 0f),
                elbowPositionBodyM = new Vector3(0.1451f, 0.45f, 0f),
                wristPositionBodyM = new Vector3(0.1451f, 0.8f, 0f)
            };
            UpperLimbCollisionEvaluation withinTolerance = UpperLimbCollisionEvaluator.Evaluate(
                nearProxyArm, 0.03f, 0.025f, Vector3.zero,
                new Vector3(0f, 1f, 0f), 0.12f,
                default, false, 0.005f, 0.005f);
            Assert.AreEqual(UpperLimbCollisionStatus.Contact, withinTolerance.status);
            Assert.That(withinTolerance.minimumClearanceM, Is.EqualTo(-0.0049f).Within(0.000001f));
            Assert.IsTrue(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                withinTolerance, new UpperLimbCollisionEvaluation
                {
                    status = UpperLimbCollisionStatus.Clear,
                    minimumClearanceM = 0.02f
                }));

            nearProxyArm.shoulderPositionBodyM.x = 0.1449f;
            nearProxyArm.elbowPositionBodyM.x = 0.1449f;
            nearProxyArm.wristPositionBodyM.x = 0.1449f;
            UpperLimbCollisionEvaluation beyondEvaluatorTolerance = UpperLimbCollisionEvaluator.Evaluate(
                nearProxyArm, 0.03f, 0.025f, Vector3.zero,
                new Vector3(0f, 1f, 0f), 0.12f,
                default, false, 0.005f, 0.005f);
            Assert.AreEqual(UpperLimbCollisionStatus.Penetration, beyondEvaluatorTolerance.status);
            Assert.That(beyondEvaluatorTolerance.minimumClearanceM,
                Is.EqualTo(-0.0051f).Within(0.000001f));

            UpperLimbCollisionEvaluation clearStart = new UpperLimbCollisionEvaluation
            {
                status = UpperLimbCollisionStatus.Clear,
                minimumClearanceM = 0.02f
            };
            UpperLimbCollisionEvaluation toleratedContact = new UpperLimbCollisionEvaluation
            {
                status = UpperLimbCollisionStatus.Contact,
                minimumClearanceM = -0.0049f
            };
            UpperLimbCollisionEvaluation beyondTolerance = new UpperLimbCollisionEvaluation
            {
                status = UpperLimbCollisionStatus.Penetration,
                minimumClearanceM = -0.0051f
            };
            Assert.IsTrue(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                toleratedContact, clearStart));
            Assert.IsFalse(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                beyondTolerance, clearStart));

            UpperLimbCollisionEvaluation penetratingStart = new UpperLimbCollisionEvaluation
            {
                status = UpperLimbCollisionStatus.Penetration,
                minimumClearanceM = -0.01f
            };
            UpperLimbCollisionEvaluation recovering = new UpperLimbCollisionEvaluation
            {
                status = UpperLimbCollisionStatus.Contact,
                minimumClearanceM = -0.009f
            };
            UpperLimbCollisionEvaluation worsening = new UpperLimbCollisionEvaluation
            {
                status = UpperLimbCollisionStatus.Penetration,
                minimumClearanceM = -0.0102f
            };
            Assert.IsTrue(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                recovering, penetratingStart));
            Assert.IsFalse(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                worsening, penetratingStart));
            Assert.IsFalse(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                UpperLimbCollisionEvaluation.NotEvaluated, clearStart));
            toleratedContact.minimumClearanceM = float.NaN;
            Assert.IsFalse(UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(
                toleratedContact, clearStart));
        }

        [Test]
        public void FixedAndFreeTargetReferenceFramesFollowDifferentTrunkMotionPolicies()
        {
            var fixedReference = new UpperLimbTargetReferenceFrame
            {
                positionWorldM = new Vector3(-0.2f, 0.1f, 0.3f),
                rotationWorld = Quaternion.Euler(0f, 12f, 0f)
            };
            var movedBodyReference = new UpperLimbTargetReferenceFrame
            {
                positionWorldM = new Vector3(0.25f, 0.25f, -0.15f),
                rotationWorld = Quaternion.Euler(0f, 68f, 0f)
            };
            Vector3 targetInReferenceM = new Vector3(0.32f, 0.74f, 0.21f);
            Quaternion rotationInReference = Quaternion.Euler(28f, -9f, 14f);

            Vector3 fixedWorldTarget = fixedReference.ToWorldPosition(targetInReferenceM);
            Quaternion fixedWorldRotation = fixedReference.ToWorldRotation(rotationInReference);
            Vector3 compensatedBodyTarget = movedBodyReference.ToReferencePosition(fixedWorldTarget);
            Quaternion compensatedBodyRotation = movedBodyReference.ToReferenceRotation(fixedWorldRotation);
            Vector3 worldTargetAfterTrunkMotion = movedBodyReference.ToWorldPosition(compensatedBodyTarget);
            Quaternion worldRotationAfterTrunkMotion =
                movedBodyReference.ToWorldRotation(compensatedBodyRotation);

            Assert.That(fixedReference.IsFinite, Is.True);
            Assert.That(Vector3.Distance(worldTargetAfterTrunkMotion, fixedWorldTarget), Is.LessThan(0.0001f));
            Assert.That(Quaternion.Angle(worldRotationAfterTrunkMotion, fixedWorldRotation), Is.LessThan(0.01f));

            Vector3 freeWorldTarget = movedBodyReference.ToWorldPosition(targetInReferenceM);
            Assert.That(Vector3.Distance(freeWorldTarget, fixedWorldTarget), Is.GreaterThan(0.1f));
            Assert.That(Vector3.Distance(
                movedBodyReference.ToReferencePosition(freeWorldTarget), targetInReferenceM), Is.LessThan(0.0001f));
        }

        [Test]
        public void InverseKinematicsUsesExistingReachSolverForUnreachableTargets()
        {
            UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                SeatedHandSide.Left, new Vector3(-0.23f, 0.90f, 0f), 0.30f, 0.26f);
            UpperLimbIkResult solved = UpperLimbKinematics.SolveInverse(
                geometry, UpperLimbRomProfile.LabDefault, default,
                geometry.shoulderPositionBodyM + new Vector3(0f, 0f, 2f),
                Quaternion.identity, UpperLimbIkOptions.Default);

            Assert.That(solved.IsValid, Is.True);
            Assert.That(solved.status, Is.EqualTo(UpperLimbIkStatus.PositionClamped));
            Assert.That(solved.analyticReach.IsValid, Is.True);
            Assert.That(Vector3.Distance(solved.requestedWristBodyM, solved.reachableWristBodyM), Is.GreaterThan(1f));
        }

        [Test]
        public void ReplayAssetIsReadableAndPreservesPerSideSamples()
        {
            TextAsset replay = AssetDatabase.LoadAssetAtPath<TextAsset>(ReplayPath);
            Assert.That(replay, Is.Not.Null);

            GameObject owner = new GameObject("UpperLimbReplayPlayerTest");
            try
            {
                UpperLimbReplayPlayer player = owner.AddComponent<UpperLimbReplayPlayer>();
                player.framesJsonl = replay;
                Assert.That(player.TryLoad(out string error), Is.True, error);
                Assert.That(player.FrameCount, Is.EqualTo(12));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void ReplayPlayerLoadsRecordedV2TraceWithHandChannelsAndSkipsControlEvents()
        {
            var handControls = new float[20];
            handControls[3] = 0.5f;
            handControls[7] = 0.5f;
            var left = new UpperLimbMotionFrame
            {
                recordType = "upper_limb_motion_frame",
                schemaVersion = 2,
                side = SeatedHandSide.Left,
                epoch = 1,
                revision = 1,
                timestampS = 0.1d,
                provenance = UpperLimbInputProvenance.Simulated,
                originalProvenance = UpperLimbInputProvenance.Simulated,
                sourceId = "UpperLimbTraceTest",
                hasPose = true,
                isValid = true,
                userInputAngles = new UpperLimbJointAngles { elbowFlexionDeg = 25f },
                finalHandControls20 = handControls
            };
            var right = left;
            right.side = SeatedHandSide.Right;
            var controlEvent = new UpperLimbControlEvent
            {
                recordType = "upper_limb_control_event",
                schemaVersion = 1,
                eventKind = UpperLimbControlEventKind.ControlGrantAcquired,
                accepted = true
            };
            string trace = JsonUtility.ToJson(left) + "\n" + JsonUtility.ToJson(controlEvent) +
                           "\n" + JsonUtility.ToJson(right);

            GameObject owner = new GameObject("UpperLimbRecordedTraceReplayTest");
            try
            {
                UpperLimbReplayPlayer player = owner.AddComponent<UpperLimbReplayPlayer>();
                Assert.That(player.TryLoadJsonl(trace, out string error), Is.True, error);
                Assert.That(player.FrameCount, Is.EqualTo(2));
                Assert.That(player.HandControlFrameCount, Is.EqualTo(2));
                Assert.That(player.Status, Does.Contain("hand channels"));

                left.hasConfidence = true;
                left.confidence = 0.82f;
                var invalidConfidence = left;
                invalidConfidence.confidence = 1.01f;
                Assert.That(player.TryLoadJsonl(JsonUtility.ToJson(invalidConfidence), out error), Is.False);
                Assert.That(error, Does.Contain("motion-frame contract"));

                var missingAssistSource = left;
                missingAssistSource.hasAssistance = true;
                missingAssistSource.assistanceAngles = new UpperLimbJointAngles { elbowFlexionDeg = 5f };
                missingAssistSource.assistanceSourceId = string.Empty;
                Assert.That(player.TryLoadJsonl(JsonUtility.ToJson(missingAssistSource), out error), Is.False);
                Assert.That(error, Does.Contain("motion-frame contract"));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void ReplayPlayerLoadsV3TraceWithClavicleChannels()
        {
            var frame = new UpperLimbMotionFrame
            {
                recordType = "upper_limb_motion_frame",
                schemaVersion = 3,
                side = SeatedHandSide.Left,
                epoch = 1,
                revision = 1,
                timestampS = 0.1d,
                provenance = UpperLimbInputProvenance.Simulated,
                originalProvenance = UpperLimbInputProvenance.Simulated,
                sourceId = "UpperLimbV3ReplayTest",
                hasPose = true,
                isValid = true,
                userInputAngles = new UpperLimbJointAngles
                {
                    clavicleProtractionDeg = 12f,
                    clavicleElevationDeg = 8f,
                    clavicleAxialRotationDeg = 14f
                },
                finalHandControls20 = new float[20]
            };
            GameObject owner = new GameObject("UpperLimbV3ReplayTest");
            try
            {
                UpperLimbReplayPlayer player = owner.AddComponent<UpperLimbReplayPlayer>();
                Assert.That(player.TryLoadJsonl(JsonUtility.ToJson(frame), out string error), Is.True, error);
                Assert.That(player.FrameCount, Is.EqualTo(1));
                Assert.That(player.HandControlFrameCount, Is.EqualTo(1));

                frame.schemaVersion = 2;
                Assert.That(player.TryLoadJsonl(JsonUtility.ToJson(frame), out error), Is.False);
                Assert.That(error, Does.Contain("versioned motion-frame contract"));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void ReplayPlayerLoadsV4RigReferenceFrameAndRejectsInvalidCalibration()
        {
            var frame = new UpperLimbMotionFrame
            {
                recordType = "upper_limb_motion_frame",
                schemaVersion = 4,
                side = SeatedHandSide.Right,
                epoch = 3,
                revision = 8,
                timestampS = 0.25d,
                provenance = UpperLimbInputProvenance.Simulated,
                sourceId = "UpperLimbV4ContractTest",
                hasPose = true,
                isValid = true,
                hasKinematicReferencePose = true,
                kinematicShoulderPositionBodyM = new Vector3(0.21f, 0.42f, 0.02f),
                kinematicElbowPositionBodyM = new Vector3(0.38f, 0.31f, 0.16f),
                kinematicWristPositionBodyM = new Vector3(0.47f, 0.24f, 0.31f),
                kinematicUpperArmRotationBody = Quaternion.identity,
                kinematicForearmRotationBody = Quaternion.identity,
                kinematicWristRotationBody = Quaternion.identity,
                calibratedUpperArmLengthM = 0.30f,
                calibratedForearmLengthM = 0.27f,
                finalHandControls20 = new float[20]
            };
            GameObject owner = new GameObject("UpperLimbV4ContractTest");
            try
            {
                UpperLimbReplayPlayer player = owner.AddComponent<UpperLimbReplayPlayer>();
                Assert.That(player.TryLoadJsonl(JsonUtility.ToJson(frame), out string error), Is.True, error);
                Assert.That(player.FrameCount, Is.EqualTo(1));

                frame.calibratedUpperArmLengthM = float.NaN;
                Assert.That(player.TryLoadJsonl(JsonUtility.ToJson(frame), out error), Is.False);
                Assert.That(error, Does.Contain("versioned motion-frame contract"));

                frame.calibratedUpperArmLengthM = 0.30f;
                frame.hasKinematicReferencePose = false;
                Assert.That(player.TryLoadJsonl(JsonUtility.ToJson(frame), out error), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void ReplayPlayerRequiresV2CommandSchemaForClavicleChannels()
        {
            var command = new UpperLimbReplayCommandFrame
            {
                schemaVersion = 2,
                side = SeatedHandSide.Left,
                sequence = 1,
                timestampS = 0.1d,
                provenance = UpperLimbInputProvenance.Replay,
                originalProvenance = UpperLimbInputProvenance.Simulated,
                sourceId = "UpperLimbV2CommandTest",
                jointAngles = new UpperLimbJointAngles { clavicleElevationDeg = 8f }
            };
            GameObject owner = new GameObject("UpperLimbV2CommandTest");
            try
            {
                UpperLimbReplayPlayer player = owner.AddComponent<UpperLimbReplayPlayer>();
                Assert.That(player.TryLoadJsonl(JsonUtility.ToJson(command), out string error), Is.True, error);
                Assert.That(player.FrameCount, Is.EqualTo(1));

                command.schemaVersion = 1;
                Assert.That(player.TryLoadJsonl(JsonUtility.ToJson(command), out error), Is.False);
                Assert.That(error, Does.Contain("version-1/2 replay frame contract"));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void LatestRecordedTraceSkipsTruncatedNewerFile()
        {
            const string evidenceDirectoryVariable = "NEURALIFE_UPPER_LIMB_EVIDENCE_DIR";
            string previousEvidenceDirectory = System.Environment.GetEnvironmentVariable(
                evidenceDirectoryVariable);
            string testDirectory = Path.Combine(Path.GetTempPath(),
                "UpperLimbReplayFallbackTest-" + System.Guid.NewGuid().ToString("N"));
            var owner = new GameObject("UpperLimbReplayFallbackTest");
            try
            {
                Directory.CreateDirectory(testDirectory);
                System.Environment.SetEnvironmentVariable(evidenceDirectoryVariable, testDirectory);

                var frame = new UpperLimbMotionFrame
                {
                    recordType = "upper_limb_motion_frame",
                    schemaVersion = 2,
                    side = SeatedHandSide.Left,
                    epoch = 1,
                    revision = 1,
                    timestampS = 0.1d,
                    provenance = UpperLimbInputProvenance.Simulated,
                    originalProvenance = UpperLimbInputProvenance.Simulated,
                    sourceId = "UpperLimbReplayFallbackTest",
                    hasPose = true,
                    isValid = true,
                    finalHandControls20 = new float[20]
                };
                string olderTrace = Path.Combine(testDirectory, "upper-limb-v2-older.ndjson");
                string truncatedTrace = Path.Combine(testDirectory, "upper-limb-v2-newer.ndjson");
                string activePartialTrace = Path.Combine(testDirectory, "upper-limb-v2-active.ndjson.partial");
                File.WriteAllText(olderTrace, JsonUtility.ToJson(frame));
                File.WriteAllText(truncatedTrace, "{\"recordType\":\"upper_limb_motion_frame\"");
                File.WriteAllText(activePartialTrace, "incomplete");
                File.SetLastWriteTimeUtc(olderTrace,
                    new System.DateTime(2020, 1, 1, 0, 0, 0, System.DateTimeKind.Utc));
                File.SetLastWriteTimeUtc(truncatedTrace,
                    new System.DateTime(2021, 1, 1, 0, 0, 0, System.DateTimeKind.Utc));
                File.SetLastWriteTimeUtc(activePartialTrace,
                    new System.DateTime(2022, 1, 1, 0, 0, 0, System.DateTimeKind.Utc));

                UpperLimbReplayPlayer player = owner.AddComponent<UpperLimbReplayPlayer>();
                Assert.That(player.TryLoadLatestRecordedTrace(out string error), Is.True, error);
                Assert.That(player.LoadedSource, Is.EqualTo(olderTrace));
                Assert.That(player.FrameCount, Is.EqualTo(1));
                Assert.That(player.Status, Does.Contain("Skipped 1 newer unusable trace"));
            }
            finally
            {
                System.Environment.SetEnvironmentVariable(evidenceDirectoryVariable,
                    previousEvidenceDirectory);
                Object.DestroyImmediate(owner);
                if (Directory.Exists(testDirectory))
                    Directory.Delete(testDirectory, true);
            }
        }

        [Test]
        public void CapturedUpperLimbSmokeTraceCanBeLoadedForReplay()
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string tracePath = Path.Combine(projectRoot, "evidence", "upper-limb-smoke-trace.ndjson");
            Assert.That(File.Exists(tracePath), Is.True, "The captured v2 motion trace is missing.");

            GameObject owner = new GameObject("UpperLimbCapturedTraceReplayTest");
            try
            {
                UpperLimbReplayPlayer player = owner.AddComponent<UpperLimbReplayPlayer>();
                Assert.That(player.TryLoadJsonl(File.ReadAllText(tracePath), out string error), Is.True, error);
                Assert.That(player.FrameCount, Is.GreaterThan(0));
                Assert.That(player.HandControlFrameCount, Is.EqualTo(player.FrameCount));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void ReplayPlayerAppliesRecordedV2ControlsAndResumesAfterPauseThroughSceneHost()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            try
            {
                BilateralUpperLimbController controller = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<BilateralUpperLimbController>(true))
                    .SingleOrDefault();
                Assert.That(controller, Is.Not.Null);
                Assert.That(controller.bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry), Is.True);
                Assert.That(controller.bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry), Is.True);
                CaptureControllerMotionFrame(controller, SeatedHandSide.Left);
                CaptureControllerMotionFrame(controller, SeatedHandSide.Right);
                float expectedLegacyLeftUserFlexionDeg = 25f + leftGeometry.restElbowFlexionDeg;
                float expectedLegacyLeftTargetFlexionDeg = Mathf.Clamp(30f + leftGeometry.restElbowFlexionDeg,
                    controller.romProfile.elbowFlexion.minDeg, controller.romProfile.elbowFlexion.maxDeg);
                float expectedLegacyLeftAssistanceFlexionDeg =
                    expectedLegacyLeftTargetFlexionDeg - expectedLegacyLeftUserFlexionDeg;

                var handControls = new float[20];
                handControls[3] = 0.25f;
                handControls[7] = 0.75f;
                var frame = new UpperLimbMotionFrame
                {
                    recordType = "upper_limb_motion_frame",
                    schemaVersion = 2,
                    side = SeatedHandSide.Left,
                    epoch = 1,
                    revision = 1,
                    timestampS = 0.1d,
                    provenance = UpperLimbInputProvenance.Simulated,
                    originalProvenance = UpperLimbInputProvenance.Simulated,
                    sourceId = "UpperLimbReplayIntegrationTest",
                    hasConfidence = true,
                    confidence = 0.73f,
                    hasPose = true,
                    isValid = true,
                    elbowFlexionConventionVersion = 0,
                    userInputAngles = new UpperLimbJointAngles { elbowFlexionDeg = 25f },
                    hasAssistance = true,
                    assistanceAngles = new UpperLimbJointAngles { elbowFlexionDeg = 5f },
                    assistanceSourceId = "ReplayAssistTest",
                    finalHandControls20 = handControls
                };
                var secondFrame = frame;
                secondFrame.side = SeatedHandSide.Right;
                secondFrame.timestampS = 0.2d;
                secondFrame.provenance = UpperLimbInputProvenance.Preset;
                secondFrame.originalProvenance = UpperLimbInputProvenance.Preset;
                secondFrame.elbowFlexionConventionVersion = 1;
                secondFrame.sourceId = "RightPresetReplaySource";
                secondFrame.hasConfidence = false;
                secondFrame.confidence = 0f;
                secondFrame.hasAssistance = false;
                secondFrame.assistanceAngles = default;
                secondFrame.assistanceSourceId = string.Empty;

                UpperLimbReplayPlayer player = controller.GetComponent<UpperLimbReplayPlayer>();
                Assert.That(player, Is.Not.Null);
                player.controller = controller;
                string trace = JsonUtility.ToJson(frame) + "\n" + JsonUtility.ToJson(secondFrame);
                Assert.That(player.TryLoadJsonl(trace, out string error), Is.True, error);
                Assert.That(player.Play(), Is.True, player.Status);
                Assert.That(player.Step(), Is.True, player.Status);
                Assert.That(controller.inputProvenance, Is.EqualTo(UpperLimbInputProvenance.Replay));
                Assert.That(controller.leftTarget.elbowFlexionDeg,
                    Is.EqualTo(Mathf.Clamp(30f + leftGeometry.restElbowFlexionDeg,
                        controller.romProfile.elbowFlexion.minDeg,
                        controller.romProfile.elbowFlexion.maxDeg)).Within(0.001f));
                Assert.That(controller.GetHandControlValue(SeatedHandSide.Left, 3), Is.EqualTo(0.25f));
                Assert.That(controller.GetHandControlValue(SeatedHandSide.Left, 7), Is.EqualTo(0.75f));
                UpperLimbMotionFrame leftOutput = CaptureControllerMotionFrame(controller, SeatedHandSide.Left);
                Assert.That(leftOutput.hasOriginalInputMetadata, Is.True);
                Assert.That(leftOutput.originalSourceId, Is.EqualTo("UpperLimbReplayIntegrationTest"));
                Assert.That(leftOutput.hasConfidence, Is.True);
                Assert.That(leftOutput.confidence, Is.EqualTo(0.73f).Within(0.0001f));
                Assert.That(leftOutput.hasAssistance, Is.True);
                Assert.That(leftOutput.userInputAngles.elbowFlexionDeg,
                    Is.EqualTo(expectedLegacyLeftUserFlexionDeg).Within(0.001f));
                Assert.That(leftOutput.assistanceAngles.elbowFlexionDeg,
                    Is.EqualTo(expectedLegacyLeftAssistanceFlexionDeg).Within(0.001f));
                Assert.That(leftOutput.assistanceSourceId, Is.EqualTo("ReplayAssistTest"));
                UpperLimbMotionFrame rightBeforeSample = CaptureControllerMotionFrame(controller, SeatedHandSide.Right);
                Assert.That(rightBeforeSample.hasOriginalInputMetadata, Is.False);
                Assert.That(rightBeforeSample.hasConfidence, Is.False);
                player.Pause();
                Assert.That(player.NextFrameIndex, Is.EqualTo(1));
                Assert.That(player.Play(), Is.True, player.Status);
                Assert.That(player.NextFrameIndex, Is.EqualTo(1), "Resume must keep the next frame instead of restarting the trace.");
                Assert.That(player.IsPlaying, Is.True);
                Assert.That(player.Step(), Is.True, player.Status);
                Assert.That(controller.rightTarget.elbowFlexionDeg, Is.EqualTo(25f).Within(0.001f),
                    "Version 1 replay frames already use the anatomical extension-relative convention.");
                leftOutput = CaptureControllerMotionFrame(controller, SeatedHandSide.Left);
                Assert.That(leftOutput.originalProvenance, Is.EqualTo(UpperLimbInputProvenance.Simulated));
                Assert.That(leftOutput.originalSourceId, Is.EqualTo("UpperLimbReplayIntegrationTest"));
                Assert.That(leftOutput.hasConfidence, Is.True);
                UpperLimbMotionFrame rightOutput = CaptureControllerMotionFrame(controller, SeatedHandSide.Right);
                Assert.That(rightOutput.originalProvenance, Is.EqualTo(UpperLimbInputProvenance.Preset));
                Assert.That(rightOutput.originalSourceId, Is.EqualTo("RightPresetReplaySource"));
                Assert.That(rightOutput.hasConfidence, Is.False);
                Assert.That(rightOutput.confidence, Is.EqualTo(0f));

                Assert.That(controller.TrySetInputProvenance(UpperLimbInputProvenance.Simulated), Is.True);
                var inputEvents = new System.Collections.Generic.List<UpperLimbControlEventKind>();
                controller.ControlEventProduced += value => inputEvents.Add(value.eventKind);
                Assert.That(controller.TrySetBilateralJointAnglesWithAssistance(
                    new UpperLimbJointAngles { elbowFlexionDeg = 35f },
                    new UpperLimbJointAngles { elbowFlexionDeg = 30f }, 0.5f, "LabAssist.Left",
                    new UpperLimbJointAngles { elbowFlexionDeg = 40f }, default, 0f, string.Empty,
                    out bool leftWasClamped, out bool rightWasClamped), Is.True);
                Assert.That(leftWasClamped, Is.False);
                Assert.That(rightWasClamped, Is.False);
                Assert.That(controller.leftTarget.elbowFlexionDeg, Is.EqualTo(50f).Within(0.001f));
                Assert.That(controller.rightTarget.elbowFlexionDeg, Is.EqualTo(40f).Within(0.001f));
                leftOutput = CaptureControllerMotionFrame(controller, SeatedHandSide.Left);
                Assert.That(leftOutput.userInputAngles.elbowFlexionDeg, Is.EqualTo(35f).Within(0.001f));
                Assert.That(leftOutput.assistanceAngles.elbowFlexionDeg, Is.EqualTo(15f).Within(0.001f));
                Assert.That(leftOutput.assistanceSourceId, Is.EqualTo("LabAssist.Left"));
                CollectionAssert.Contains(inputEvents, UpperLimbControlEventKind.AssistanceChanged);

                float previousLeftTarget = controller.leftTarget.elbowFlexionDeg;
                float previousRightTarget = controller.rightTarget.elbowFlexionDeg;
                Assert.That(controller.TrySetBilateralJointAnglesWithAssistance(
                    new UpperLimbJointAngles { elbowFlexionDeg = 70f }, default, 0f, string.Empty,
                    new UpperLimbJointAngles { shoulderFlexionDeg = float.NaN }, default, 0f, string.Empty,
                    out _, out _), Is.False);
                Assert.That(controller.leftTarget.elbowFlexionDeg, Is.EqualTo(previousLeftTarget));
                Assert.That(controller.rightTarget.elbowFlexionDeg, Is.EqualTo(previousRightTarget));

                Assert.That(controller.TrySetInputProvenance(UpperLimbInputProvenance.Preset), Is.True);
                Assert.That(controller.leftTarget.elbowFlexionDeg, Is.EqualTo(35f).Within(0.001f));
                leftOutput = CaptureControllerMotionFrame(controller, SeatedHandSide.Left);
                Assert.That(leftOutput.hasAssistance, Is.False);
                Assert.That(leftOutput.assistanceSourceId, Is.Empty);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        [Test]
        public void LegacyPoseSnapshotConvertsCapturedPoseRelativeElbowAnglesOnBoundRig()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            try
            {
                BilateralUpperLimbController controller = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<BilateralUpperLimbController>(true))
                    .SingleOrDefault();
                Assert.That(controller, Is.Not.Null);
                CaptureControllerMotionFrame(controller, SeatedHandSide.Left);
                CaptureControllerMotionFrame(controller, SeatedHandSide.Right);
                Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);
                Assert.That(controller.bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry), Is.True);
                Assert.That(controller.bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry), Is.True);

                var snapshot = new UpperLimbPoseSnapshot
                {
                    elbowFlexionConventionVersion = 0,
                    leftTarget = new UpperLimbJointAngles { elbowFlexionDeg = 20f },
                    rightTarget = new UpperLimbJointAngles { elbowFlexionDeg = 30f },
                    leftHandControls20 = new float[20],
                    rightHandControls20 = new float[20],
                    trunkMode = controller.TrunkMode
                };
                Assert.That(controller.TryRestorePoseSnapshot(snapshot, out string error), Is.True, error);
                Assert.That(controller.leftTarget.elbowFlexionDeg,
                    Is.EqualTo(Mathf.Clamp(20f + leftGeometry.restElbowFlexionDeg,
                        controller.romProfile.elbowFlexion.minDeg,
                        controller.romProfile.elbowFlexion.maxDeg)).Within(0.001f));
                Assert.That(controller.rightTarget.elbowFlexionDeg,
                    Is.EqualTo(Mathf.Clamp(30f + rightGeometry.restElbowFlexionDeg,
                        controller.romProfile.elbowFlexion.minDeg,
                        controller.romProfile.elbowFlexion.maxDeg)).Within(0.001f));

                snapshot.elbowFlexionConventionVersion = 1;
                snapshot.leftTarget.elbowFlexionDeg = 41f;
                snapshot.rightTarget.elbowFlexionDeg = 52f;
                Assert.That(controller.TryRestorePoseSnapshot(snapshot, out error), Is.True, error);
                Assert.That(controller.leftTarget.elbowFlexionDeg, Is.EqualTo(41f).Within(0.001f));
                Assert.That(controller.rightTarget.elbowFlexionDeg, Is.EqualTo(52f).Within(0.001f));
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        static UpperLimbMotionFrame CaptureControllerMotionFrame(
            BilateralUpperLimbController controller, SeatedHandSide side)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo started = typeof(BilateralUpperLimbController).GetField("_started", flags);
            MethodInfo start = typeof(BilateralUpperLimbController).GetMethod("Start", flags);
            MethodInfo applySide = typeof(BilateralUpperLimbController).GetMethod("ApplySide", flags);
            string sidePrefix = side == SeatedHandSide.Left ? "_left" : "_right";
            FieldInfo revision = typeof(BilateralUpperLimbController).GetField(sidePrefix + "Revision", flags);
            FieldInfo timestamp = typeof(BilateralUpperLimbController).GetField(sidePrefix + "Timestamp", flags);
            FieldInfo admission = typeof(BilateralUpperLimbController).GetField(sidePrefix + "Admission", flags);
            Assert.That(started, Is.Not.Null);
            Assert.That(start, Is.Not.Null);
            Assert.That(applySide, Is.Not.Null);
            Assert.That(revision, Is.Not.Null);
            Assert.That(timestamp, Is.Not.Null);
            Assert.That(admission, Is.Not.Null);
            if (!(bool)started.GetValue(controller))
                start.Invoke(controller, null);
            object[] args =
            {
                side,
                side == SeatedHandSide.Left ? controller.LeftCurrent : controller.RightCurrent,
                revision.GetValue(controller),
                timestamp.GetValue(controller),
                admission.GetValue(controller),
                null
            };
            applySide.Invoke(controller, args);
            revision.SetValue(controller, args[2]);
            timestamp.SetValue(controller, args[3]);
            admission.SetValue(controller, args[4]);
            return (UpperLimbMotionFrame)args[5];
        }

        [Test]
        public void SoftwareAdapterRefusesMeasuredSensorProvenanceClaims()
        {
            GameObject owner = new GameObject("UpperLimbProvenanceTest");
            try
            {
                BilateralUpperLimbController controller = owner.AddComponent<BilateralUpperLimbController>();
                var events = new System.Collections.Generic.List<UpperLimbControlEvent>();
                controller.ControlEventProduced += value => events.Add(value);
                Assert.That(controller.TrySetInputProvenance(
                    UpperLimbInputProvenance.SensorMeasured), Is.False);
                Assert.That(controller.TrySetInputProvenance(
                    UpperLimbInputProvenance.DeviceEstimate), Is.False);
                Assert.That(controller.LastAdmissionError, Is.Not.Empty);
                Assert.That(controller.TrySetInputProvenance(
                    UpperLimbInputProvenance.Simulated), Is.True);
                Assert.That(controller.LastAdmissionError, Is.Empty);
                Assert.That(events.Count(value => value.eventKind == UpperLimbControlEventKind.InputRejected), Is.EqualTo(1));
                Assert.That(events.Count(value => value.eventKind == UpperLimbControlEventKind.InputRecovered), Is.EqualTo(1));
                Assert.That(events.Where(value => value.eventKind == UpperLimbControlEventKind.InputRejected ||
                    value.eventKind == UpperLimbControlEventKind.InputRecovered)
                    .All(value => value.side == SeatedHandSide.Unspecified), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void BuiltLabBindsBothArmsAndRoutesHandThroughExistingHost()
        {
            SceneAsset sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
            Assert.That(sceneAsset, Is.Not.Null);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            try
            {
                BilateralUpperLimbController arm = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<BilateralUpperLimbController>(true))
                    .SingleOrDefault();
                Assert.That(arm, Is.Not.Null);
                Assert.That(arm.bodyController, Is.Not.Null);
                Assert.That(arm.handHost, Is.Not.Null);
                Assert.That(arm.handHost.inputRouter, Is.Not.Null);
                Assert.That(arm.GetComponent<UpperLimbTraceRecorder>(), Is.Not.Null);
                UpperLimbLabPanel panel = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<UpperLimbLabPanel>(true))
                    .SingleOrDefault();
                Assert.That(panel, Is.Not.Null);
                Assert.That(panel.traceRecorder, Is.SameAs(arm.GetComponent<UpperLimbTraceRecorder>()));
                Assert.That(arm.bodyController.leftUpperArm, Is.Not.Null);
                Assert.That(arm.bodyController.rightUpperArm, Is.Not.Null);
                Assert.That(arm.bodyController.leftElbow, Is.Not.Null);
                Assert.That(arm.bodyController.rightElbow, Is.Not.Null);
                Assert.That(arm.bodyController.leftWrist, Is.Not.Null);
                Assert.That(arm.bodyController.rightWrist, Is.Not.Null);
                Assert.That(arm.leftSpatialTarget, Is.Not.Null);
                Assert.That(arm.rightSpatialTarget, Is.Not.Null);
                Assert.That(arm.leftSpatialTarget.position, Is.Not.EqualTo(arm.rightSpatialTarget.position));
                Assert.That(arm.bodyController.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                    out UpperLimbArmGeometry leftGeometry), Is.True);
                AssertNeutralRigFit(arm.bodyController, arm.bodySpace, SeatedHandSide.Left,
                    leftGeometry);
                Assert.That(arm.bodyController.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                    out UpperLimbArmGeometry rightGeometry), Is.True);
                AssertNeutralRigFit(arm.bodyController, arm.bodySpace, SeatedHandSide.Right,
                    rightGeometry);
                Assert.That(arm.RefreshSpatialTargets(), Is.True,
                    "Saved spatial markers must be recalculated from the current bound geometry before FK comparison.");
                Assert.That(UpperLimbKinematics.TryForward(leftGeometry, arm.leftSpatialGoalPose,
                    arm.romProfile, out UpperLimbKinematicPose leftGoalPose, out _), Is.True);
                Assert.That(UpperLimbKinematics.TryForward(rightGeometry, arm.rightSpatialGoalPose,
                    arm.romProfile, out UpperLimbKinematicPose rightGoalPose, out _), Is.True);
                Assert.That(Vector3.Distance(arm.leftSpatialTarget.position,
                    UpperLimbCoordinateFrames.BodyToWorldPosition(arm.bodySpace,
                        leftGoalPose.wristPositionBodyM)), Is.LessThan(0.001f));
                Assert.That(Vector3.Distance(arm.rightSpatialTarget.position,
                    UpperLimbCoordinateFrames.BodyToWorldPosition(arm.bodySpace,
                        rightGoalPose.wristPositionBodyM)), Is.LessThan(0.001f));
                UpperLimbIkResult leftGoal = UpperLimbKinematics.SolveInverse(
                    leftGeometry, arm.romProfile, default,
                    UpperLimbCoordinateFrames.WorldToBodyPosition(arm.bodySpace, arm.leftSpatialTarget.position),
                    Quaternion.Inverse(arm.bodySpace.rotation) * arm.leftSpatialTarget.rotation,
                    arm.ikOptions);
                Assert.That(leftGoal.IsValid, Is.True);
                Assert.That(leftGoal.status, Is.Not.EqualTo(UpperLimbIkStatus.PositionClamped));
                Assert.That(arm.GetComponentInChildren<HandRigDriver>(), Is.Not.Null);
                UpperLimbPhysicalGraspPort graspPort = arm.GetComponent<UpperLimbPhysicalGraspPort>();
                Assert.That(graspPort, Is.Not.Null);
                Assert.That(graspPort.executor, Is.Null,
                    "The upper-limb demo must not invent a second physical-grasp authority.");
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        [Test]
        public void BilateralWristTargetsCommitTogetherOrKeepBothPreviousTargets()
        {
            SceneAsset sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
            Assert.That(sceneAsset, Is.Not.Null);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            try
            {
                BilateralUpperLimbController controller = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<BilateralUpperLimbController>(true))
                    .SingleOrDefault();
                Assert.That(controller, Is.Not.Null);
                var controlEvents = new System.Collections.Generic.List<UpperLimbControlEventKind>();
                controller.ControlEventProduced += value => controlEvents.Add(value.eventKind);
                UpperLimbMotionFrame initialLeftFrame = CaptureControllerMotionFrame(
                    controller, SeatedHandSide.Left);
                Assert.That(initialLeftFrame.hasEndEffectorTarget, Is.False);
                Assert.That(controller.IsReady, Is.True);
                Assert.That(controller.bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry), Is.True);
                Assert.That(controller.bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry), Is.True);
                Assert.That(UpperLimbKinematics.TryForward(leftGeometry,
                    controller.LeftCurrent, controller.romProfile,
                    out UpperLimbKinematicPose leftPose, out _), Is.True);
                Assert.That(UpperLimbKinematics.TryForward(rightGeometry,
                    controller.RightCurrent, controller.romProfile,
                    out UpperLimbKinematicPose rightPose, out _), Is.True);

                UpperLimbJointAngles initialLeftTarget = controller.leftTarget;
                UpperLimbJointAngles initialRightTarget = controller.rightTarget;
                bool rejected = controller.TrySetBilateralWristTargets(
                    leftPose.wristPositionBodyM, leftPose.wristRotationBody,
                    rightPose.wristPositionBodyM, new Quaternion(0f, 0f, 0f, 0f),
                    out UpperLimbIkResult leftRejectedResult, out UpperLimbIkResult rightRejectedResult);
                Assert.That(rejected, Is.False);
                Assert.That(leftRejectedResult.IsValid, Is.False,
                    "Both wrist requests are validated before either solve.");
                Assert.That(rightRejectedResult.IsValid, Is.False);
                CollectionAssert.Contains(controlEvents, UpperLimbControlEventKind.InputRejected);
                Assert.That(controller.LastAdmissionError, Does.Contain("nonzero quaternion"));
                Assert.That(controller.leftTarget.ApproximatelyEquals(initialLeftTarget, 0.001f), Is.True);
                Assert.That(controller.rightTarget.ApproximatelyEquals(initialRightTarget, 0.001f), Is.True);
                Assert.That(CaptureControllerMotionFrame(controller, SeatedHandSide.Left)
                    .hasEndEffectorTarget, Is.False);
                Assert.That(CaptureControllerMotionFrame(controller, SeatedHandSide.Right)
                    .hasEndEffectorTarget, Is.False);

                bool accepted = controller.TrySetBilateralWristTargets(
                    leftPose.wristPositionBodyM, leftPose.wristRotationBody,
                    rightPose.wristPositionBodyM, rightPose.wristRotationBody,
                    out UpperLimbIkResult leftResult, out UpperLimbIkResult rightResult);
                Assert.That(accepted, Is.True);
                CollectionAssert.Contains(controlEvents, UpperLimbControlEventKind.InputRecovered);
                Assert.That(controller.LastAdmissionError, Is.Empty);
                Assert.That(leftResult.IsValid, Is.True);
                Assert.That(rightResult.IsValid, Is.True);
                Assert.That(controller.leftTarget.ApproximatelyEquals(leftResult.jointAngles, 0.001f), Is.True);
                Assert.That(controller.rightTarget.ApproximatelyEquals(rightResult.jointAngles, 0.001f), Is.True);
                UpperLimbMotionFrame committedLeftFrame = CaptureControllerMotionFrame(
                    controller, SeatedHandSide.Left);
                UpperLimbMotionFrame committedRightFrame = CaptureControllerMotionFrame(
                    controller, SeatedHandSide.Right);
                Assert.That(committedLeftFrame.hasEndEffectorTarget, Is.True);
                Assert.That(committedRightFrame.hasEndEffectorTarget, Is.True);

                UpperLimbJointAngles committedLeftTarget = controller.leftTarget;
                UpperLimbJointAngles committedRightTarget = controller.rightTarget;
                rejected = controller.TrySetBilateralWristTargets(
                    leftPose.wristPositionBodyM, leftPose.wristRotationBody,
                    rightPose.wristPositionBodyM + Vector3.up * 2f, rightPose.wristRotationBody,
                    out leftRejectedResult, out rightRejectedResult);
                Assert.That(rejected, Is.False);
                Assert.That(leftRejectedResult.IsValid, Is.True);
                Assert.That(leftRejectedResult.MeetsPoseTolerances(controller.ikOptions), Is.True);
                Assert.That(rightRejectedResult.status, Is.EqualTo(UpperLimbIkStatus.PositionClamped));
                Assert.That(controller.leftTarget.ApproximatelyEquals(committedLeftTarget, 0.001f), Is.True);
                Assert.That(controller.rightTarget.ApproximatelyEquals(committedRightTarget, 0.001f), Is.True);
                UpperLimbMotionFrame leftAfterSecondReject = CaptureControllerMotionFrame(
                    controller, SeatedHandSide.Left);
                UpperLimbMotionFrame rightAfterSecondReject = CaptureControllerMotionFrame(
                    controller, SeatedHandSide.Right);
                Assert.That(leftAfterSecondReject.hasEndEffectorTarget, Is.True);
                Assert.That(rightAfterSecondReject.hasEndEffectorTarget, Is.True);
                Assert.That(leftAfterSecondReject.requestedWristReferenceBodyM,
                    Is.EqualTo(committedLeftFrame.requestedWristReferenceBodyM));
                Assert.That(rightAfterSecondReject.requestedWristReferenceBodyM,
                    Is.EqualTo(committedRightFrame.requestedWristReferenceBodyM));
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        [Test]
        public void PhysicalGraspPortFailsClosedWhenExistingExecutorIsNotConnected()
        {
            var go = new GameObject("UpperLimbPhysicalGraspPortTest");
            try
            {
                UpperLimbPhysicalGraspPort port = go.AddComponent<UpperLimbPhysicalGraspPort>();
                Vector3 before = go.transform.position;

                Assert.That(port.TryReadBinding(7, out _, out var refusal), Is.False);
                Assert.That(refusal, Is.EqualTo(UpperLimbPhysicalBindingRefusal.ExecutorNotConfigured));
                Assert.That(go.transform.position, Is.EqualTo(before));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PhysicalGraspPortMapsOnlyTheRequestedAuthoritativeBinding()
        {
            var binding = new PhysicalGraspBindingSnapshot
            {
                Valid = true,
                ObjectId = 7,
                OwnerHand = FingerContactHand.Right,
                BindingGeneration = 3,
                LastCommandSequence = 11,
                LastTransitionSequence = 5,
                SourceEpoch = 2,
                SourceRevision = 9,
                AnchorTimestampS = 12.5d,
                PalmRelativePositionM = new Vector3(0.01f, 0.02f, 0.03f),
                PalmRelativeRotationXyzw = Quaternion.identity,
                DesiredWorldPositionM = new Vector3(0.2f, 0.4f, 0.6f),
                DesiredWorldRotationXyzw = Quaternion.identity,
                ActualWorldPositionM = new Vector3(0.21f, 0.4f, 0.6f),
                ActualWorldRotationXyzw = Quaternion.identity,
                PositionErrorM = 0.01f,
                AngularErrorDeg = 0f,
                SlipM = 0.002f
            };

            Assert.That(UpperLimbPhysicalGraspPort.TryMapBindingSnapshot(
                7, binding, out UpperLimbPhysicalBindingSample sample, out var refusal), Is.True);
            Assert.That(refusal, Is.EqualTo(UpperLimbPhysicalBindingRefusal.None));
            Assert.That(sample.schemaVersion, Is.EqualTo(1));
            Assert.That(sample.objectId, Is.EqualTo(7));
            Assert.That(sample.ownerHand, Is.EqualTo(FingerContactHand.Right));
            Assert.That(sample.bindingGeneration, Is.EqualTo(3));
            Assert.That(sample.actualWorldPositionM.x, Is.EqualTo(0.21f).Within(0.0001f));

            Assert.That(UpperLimbPhysicalGraspPort.TryMapBindingSnapshot(
                8, binding, out _, out refusal), Is.False);
            Assert.That(refusal, Is.EqualTo(UpperLimbPhysicalBindingRefusal.InvalidBinding));
        }

        [Test]
        public void MotionPlannerRespectsAccelerationSpeedAndTargetWithoutOvershoot()
        {
            float maximumSpeed = 120f * Mathf.Deg2Rad;
            float maximumAcceleration = 60f * Mathf.Deg2Rad;
            const float dt = 0.01f;
            UpperLimbJointAnglesRadians current = default;
            UpperLimbJointAnglesRadians velocity = default;
            UpperLimbJointAnglesRadians target =
                new UpperLimbJointAnglesRadians { elbowFlexionRad = 30f * Mathf.Deg2Rad };
            bool reached = false;

            for (int step = 0; step < 2000; step++)
            {
                float before = current.elbowFlexionRad;
                current = UpperLimbMotionPlanner.Step(current, target, ref velocity,
                    out UpperLimbJointAnglesRadians acceleration, maximumSpeed,
                    maximumAcceleration, dt);

                Assert.That(Mathf.Abs(acceleration.elbowFlexionRad),
                    Is.LessThanOrEqualTo(maximumAcceleration + 0.05f * Mathf.Deg2Rad));
                Assert.That(Mathf.Abs(velocity.elbowFlexionRad),
                    Is.LessThanOrEqualTo(maximumSpeed + 0.001f * Mathf.Deg2Rad));
                Assert.That(current.elbowFlexionRad,
                    Is.GreaterThanOrEqualTo(before - 0.0001f * Mathf.Deg2Rad));
                Assert.That(current.elbowFlexionRad,
                    Is.LessThanOrEqualTo(30.0001f * Mathf.Deg2Rad));

                if (Mathf.Abs(current.elbowFlexionRad - 30f * Mathf.Deg2Rad) <
                        0.0001f * Mathf.Deg2Rad &&
                    Mathf.Abs(velocity.elbowFlexionRad) < 0.0001f * Mathf.Deg2Rad)
                {
                    reached = true;
                    break;
                }
            }

            Assert.That(reached, Is.True, "The bounded trajectory should settle on its target.");
        }

        [Test]
        public void HandControlChangesDoNotModifyArmTargetsOrOppositeHand()
        {
            GameObject owner = new GameObject("UpperLimbHandIndependenceTest");
            try
            {
                BilateralUpperLimbController controller = owner.AddComponent<BilateralUpperLimbController>();
                controller.leftTarget = new UpperLimbJointAngles { shoulderFlexionDeg = 22f };
                controller.rightTarget = new UpperLimbJointAngles { shoulderAbductionDeg = 14f };
                float rightIndexMcp = controller.GetHandControlValue(SeatedHandSide.Right, 4);

                Assert.That(controller.TrySetHandControl(SeatedHandSide.Left, 4, 0.73f), Is.True);
                Assert.That(controller.GetHandControlValue(SeatedHandSide.Left, 4), Is.EqualTo(0.73f).Within(0.0001f));
                Assert.That(controller.GetHandControlValue(SeatedHandSide.Right, 4), Is.EqualTo(rightIndexMcp));
                Assert.That(controller.leftTarget.shoulderFlexionDeg, Is.EqualTo(22f));
                Assert.That(controller.rightTarget.shoulderAbductionDeg, Is.EqualTo(14f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void PauseResumeAndCancelEmitControlEvents()
        {
            GameObject owner = new GameObject("UpperLimbMotionEventsTest");
            try
            {
                BilateralUpperLimbController controller = owner.AddComponent<BilateralUpperLimbController>();
                var kinds = new System.Collections.Generic.List<UpperLimbControlEventKind>();
                controller.ControlEventProduced += value => kinds.Add(value.eventKind);
                controller.leftTarget = new UpperLimbJointAngles { elbowFlexionDeg = 45f };

                Assert.That(controller.PauseMotion(), Is.True);
                Assert.That(controller.MotionPaused, Is.True);
                Assert.That(controller.ResumeMotion(), Is.True);
                Assert.That(controller.MotionPaused, Is.False);
                controller.CancelMotion();
                Assert.That(controller.leftTarget.elbowFlexionDeg, Is.EqualTo(0f));

                CollectionAssert.Contains(kinds, UpperLimbControlEventKind.MotionPaused);
                CollectionAssert.Contains(kinds, UpperLimbControlEventKind.MotionResumed);
                CollectionAssert.Contains(kinds, UpperLimbControlEventKind.MotionCancelled);
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void RomLimitMaskIdentifiesEachOutOfRangeChannel()
        {
            UpperLimbJointAngles input = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 151f,
                forearmPronationDeg = -91f
            };

            UpperLimbJointLimitMask mask = UpperLimbRomProfile.LabDefault.GetLimitMask(input);
            Assert.That(mask.HasFlag(UpperLimbJointLimitMask.ShoulderFlexion), Is.True);
            Assert.That(mask.HasFlag(UpperLimbJointLimitMask.ForearmPronation), Is.True);
            Assert.That(mask.HasFlag(UpperLimbJointLimitMask.ElbowFlexion), Is.False);
        }

        [Test]
        public void AssistanceMixerWeightsAndRomClampsJointOffsets()
        {
            UpperLimbJointAngles user = new UpperLimbJointAngles
            {
                elbowFlexionDeg = 35f,
                wristFlexionDeg = 68f
            };
            UpperLimbJointAngles assistance = new UpperLimbJointAngles
            {
                elbowFlexionDeg = 20f,
                wristFlexionDeg = 10f
            };

            Assert.That(UpperLimbAssistanceMixer.TryCompose(
                UpperLimbRomProfile.LabDefault, user, assistance, 0.5f,
                out UpperLimbJointAngles acceptedUser,
                out UpperLimbJointAngles acceptedTarget,
                out UpperLimbJointAngles appliedAssistance,
                out UpperLimbJointLimitMask limitMask,
                out bool wasClamped, out bool hasAssistance), Is.True);
            Assert.That(acceptedUser.elbowFlexionDeg, Is.EqualTo(35f).Within(0.001f));
            Assert.That(acceptedTarget.elbowFlexionDeg, Is.EqualTo(45f).Within(0.001f));
            Assert.That(acceptedTarget.wristFlexionDeg, Is.EqualTo(70f).Within(0.001f));
            Assert.That(appliedAssistance.elbowFlexionDeg, Is.EqualTo(10f).Within(0.001f));
            Assert.That(appliedAssistance.wristFlexionDeg, Is.EqualTo(2f).Within(0.001f));
            Assert.That(limitMask.HasFlag(UpperLimbJointLimitMask.WristFlexion), Is.True);
            Assert.That(wasClamped, Is.True);
            Assert.That(hasAssistance, Is.True);

            Assert.That(UpperLimbAssistanceMixer.TryCompose(
                UpperLimbRomProfile.LabDefault, user, assistance, 0f,
                out _, out UpperLimbJointAngles unassistedTarget,
                out UpperLimbJointAngles unappliedAssistance, out _, out _, out bool stillAssisted), Is.True);
            Assert.That(unassistedTarget.wristFlexionDeg, Is.EqualTo(68f).Within(0.001f));
            Assert.That(unappliedAssistance.ApproximatelyEquals(default, 0.0001f), Is.True);
            Assert.That(stillAssisted, Is.False);
        }

        [Test]
        public void AssistanceMixerRejectsNonFiniteAndOutOfRangeInputs()
        {
            UpperLimbJointAngles user = new UpperLimbJointAngles { elbowFlexionDeg = 30f };
            UpperLimbJointAngles assistance = new UpperLimbJointAngles { elbowFlexionDeg = 10f };
            Assert.That(UpperLimbAssistanceMixer.TryCompose(
                UpperLimbRomProfile.LabDefault, user, assistance, 1.01f,
                out _, out _, out _, out _, out _, out _), Is.False);
            assistance.wristFlexionDeg = float.PositiveInfinity;
            Assert.That(UpperLimbAssistanceMixer.TryCompose(
                UpperLimbRomProfile.LabDefault, user, assistance, 0.5f,
                out _, out _, out _, out _, out _, out _), Is.False);
        }

        [Test]
        public void BilateralJointInputRejectsAndTracksBothSidesWhenControllerIsNotReady()
        {
            var owner = new GameObject("UpperLimbBilateralNotReadyTest");
            try
            {
                BilateralUpperLimbController controller = owner.AddComponent<BilateralUpperLimbController>();
                var events = new System.Collections.Generic.List<UpperLimbControlEvent>();
                controller.ControlEventProduced += value => events.Add(value);

                Assert.That(controller.TrySetBilateralJointAngles(
                    UpperLimbJointAngles.Neutral, UpperLimbJointAngles.Neutral,
                    out bool leftWasClamped, out bool rightWasClamped), Is.False);
                Assert.That(leftWasClamped, Is.False);
                Assert.That(rightWasClamped, Is.False);
                Assert.That(events.Count, Is.EqualTo(2));
                Assert.That(events.All(value => value.eventKind == UpperLimbControlEventKind.InputRejected), Is.True);
                Assert.That(events.All(value => !value.accepted), Is.True);
                CollectionAssert.AreEquivalent(
                    new[] { SeatedHandSide.Left, SeatedHandSide.Right },
                    events.Select(value => value.side));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void RejectedHandInputIsPreservedAndRecoveryIsRecorded()
        {
            GameObject owner = new GameObject("UpperLimbInputRecoveryTest");
            try
            {
                BilateralUpperLimbController controller = owner.AddComponent<BilateralUpperLimbController>();
                var kinds = new System.Collections.Generic.List<UpperLimbControlEventKind>();
                controller.ControlEventProduced += value => kinds.Add(value.eventKind);
                float before = controller.GetHandControlValue(SeatedHandSide.Left, 4);
                var invalid = new float[20];
                invalid[3] = 0.5f;
                invalid[7] = invalid[11] = invalid[15] = invalid[19] = 0.5f;
                invalid[4] = float.NaN;

                Assert.That(controller.TrySetHandControls(SeatedHandSide.Left, invalid), Is.False);
                Assert.That(controller.GetHandControlValue(SeatedHandSide.Left, 4), Is.EqualTo(before));
                CollectionAssert.Contains(kinds, UpperLimbControlEventKind.InputRejected);

                invalid[4] = 0.62f;
                Assert.That(controller.TrySetHandControls(SeatedHandSide.Left, invalid), Is.True);
                CollectionAssert.Contains(kinds, UpperLimbControlEventKind.InputRecovered);
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void TraceWriterFailureDoesNotEscapeControlEventCallback()
        {
            var owner = new GameObject("UpperLimbTraceWriterFailureTest");
            try
            {
                BilateralUpperLimbController controller = owner.AddComponent<BilateralUpperLimbController>();
                UpperLimbTraceRecorder recorder = owner.AddComponent<UpperLimbTraceRecorder>();
                recorder.controller = controller;
                recorder.recordOnStart = false;
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                FieldInfo writerField = typeof(UpperLimbTraceRecorder).GetField("_writer", flags);
                MethodInfo writeEvent = typeof(UpperLimbTraceRecorder).GetMethod("WriteControlEvent", flags);
                Assert.That(writerField, Is.Not.Null);
                Assert.That(writeEvent, Is.Not.Null);

                var disposedWriter = new StreamWriter(new MemoryStream());
                disposedWriter.Dispose();
                writerField.SetValue(recorder, disposedWriter);
                var handler = (System.Action<UpperLimbControlEvent>)System.Delegate.CreateDelegate(
                    typeof(System.Action<UpperLimbControlEvent>), recorder, writeEvent);
                controller.ControlEventProduced += handler;

                UnityEngine.TestTools.LogAssert.Expect(LogType.Error,
                    new System.Text.RegularExpressions.Regex(
                        "\\[UpperLimbTraceRecorder\\] Recording stopped after control event write failed: .+"));
                Assert.DoesNotThrow(() =>
                {
                    bool accepted = controller.TrySetWristTarget(
                        SeatedHandSide.Left, Vector3.zero, Quaternion.identity, out _);
                    Assert.That(accepted, Is.False);
                });
                Assert.That(recorder.IsRecording, Is.False);
                Assert.That(recorder.LastError, Does.Contain("control event write failed"));
                Assert.That(controller.LastAdmissionError, Does.Contain("not ready"));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void RecorderPublishesOnlyCompletedNdjsonAfterCleanStop()
        {
            const string evidenceDirectoryVariable = "NEURALIFE_UPPER_LIMB_EVIDENCE_DIR";
            string previousEvidenceDirectory = System.Environment.GetEnvironmentVariable(
                evidenceDirectoryVariable);
            string testDirectory = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                "UpperLimbTraceRecorderTest-" + System.Guid.NewGuid().ToString("N"));
            var owner = new GameObject("UpperLimbTraceRecorderFinalizeTest");
            try
            {
                System.Environment.SetEnvironmentVariable(evidenceDirectoryVariable, testDirectory);
                BilateralUpperLimbController controller = owner.AddComponent<BilateralUpperLimbController>();
                UpperLimbTraceRecorder recorder = owner.AddComponent<UpperLimbTraceRecorder>();
                recorder.controller = controller;
                recorder.recordOnStart = false;

                Assert.That(recorder.StartRecording(out string error), Is.True, error);
                string activePath = recorder.FilePath;
                Assert.That(System.IO.File.Exists(activePath), Is.True);
                Assert.That(activePath, Does.EndWith(".ndjson.partial"));
                recorder.StopRecording();

                string completedPath = recorder.FilePath;
                Assert.That(recorder.IsRecording, Is.False);
                Assert.That(recorder.LastError, Is.Empty);
                Assert.That(completedPath, Does.EndWith(".ndjson"));
                Assert.That(System.IO.File.Exists(completedPath), Is.True);
                Assert.That(System.IO.File.Exists(activePath), Is.False);
                Assert.That(System.IO.Directory.GetFiles(testDirectory,
                    "upper-limb-v5-*.ndjson").Length, Is.EqualTo(1));
            }
            finally
            {
                System.Environment.SetEnvironmentVariable(evidenceDirectoryVariable,
                    previousEvidenceDirectory);
                Object.DestroyImmediate(owner);
                if (System.IO.Directory.Exists(testDirectory))
                    System.IO.Directory.Delete(testDirectory, true);
            }
        }

        [Test]
        public void PoseSnapshotCopiesBothHandsAndFrameUsesExplicitV4RigReferenceState()
        {
            GameObject owner = new GameObject("UpperLimbSnapshotContractTest");
            try
            {
                BilateralUpperLimbController controller = owner.AddComponent<BilateralUpperLimbController>();
                Assert.That(controller.TrySetHandControl(SeatedHandSide.Left, 4, 0.44f), Is.True);
                UpperLimbPoseSnapshot snapshot = controller.CapturePoseSnapshot();
                Assert.That(snapshot.schemaVersion, Is.EqualTo(2));
                Assert.That(snapshot.elbowFlexionConventionVersion, Is.EqualTo(1));
                Assert.That(snapshot.leftHandControls20.Length, Is.EqualTo(20));
                Assert.That(snapshot.rightHandControls20.Length, Is.EqualTo(20));
                snapshot.leftHandControls20[4] = 0f;
                Assert.That(controller.GetHandControlValue(SeatedHandSide.Left, 4), Is.EqualTo(0.44f).Within(0.0001f));

                var frame = new UpperLimbMotionFrame
                {
                    recordType = "upper_limb_motion_frame",
                    schemaVersion = 4,
                    hasKinematicReferencePose = true,
                    kinematicShoulderPositionBodyM = new Vector3(0.2f, 0.4f, 0.0f),
                    kinematicElbowPositionBodyM = new Vector3(0.3f, 0.3f, 0.1f),
                    kinematicWristPositionBodyM = new Vector3(0.4f, 0.2f, 0.2f),
                    kinematicUpperArmRotationBody = Quaternion.identity,
                    kinematicForearmRotationBody = Quaternion.identity,
                    kinematicWristRotationBody = Quaternion.identity,
                    calibratedUpperArmLengthM = 0.3f,
                    calibratedForearmLengthM = 0.27f,
                    collisionStatus = UpperLimbCollisionStatus.NotEvaluated,
                    targetReferenceFramePositionWorldM = new Vector3(0.1f, 0.2f, 0.3f),
                    hasIkSolverMetrics = true,
                    ikSolverPositionResidualM = 0.012f,
                    ikSolverOrientationResidualDeg = 1.2f,
                    ikSolverElbowPoleResidualM = 0.003f,
                    ikSolverElbowPoleReferenceBodyM = new Vector3(0.2f, 0.6f, 0.1f),
                    hasElbowPoleResidual = true,
                    elbowPoleResidualM = 0.004f
                };
                string json = JsonUtility.ToJson(frame);
                Assert.That(json, Does.Contain("\"schemaVersion\":4"));
                Assert.That(json, Does.Contain("\"collisionStatus\":0"));
                Assert.That(json, Does.Contain("targetReferenceFramePositionWorldM"));
                Assert.That(json, Does.Contain("upper_limb_motion_frame"));
                Assert.That(json, Does.Contain("ikSolverElbowPoleReferenceBodyM"));
                Assert.That(json, Does.Contain("elbowPoleResidualM"));
                Assert.That(json, Does.Contain("hasKinematicReferencePose"));
                Assert.That(json, Does.Contain("calibratedUpperArmLengthM"));

                UpperLimbMotionFrame decoded = JsonUtility.FromJson<UpperLimbMotionFrame>(json);
                Assert.That(decoded.hasConfidence, Is.False);
                Assert.That(decoded.confidence, Is.EqualTo(0f));
                Assert.That(decoded.hasIkSolverMetrics, Is.True);
                Assert.That(decoded.ikSolverPositionResidualM, Is.EqualTo(0.012f).Within(0.0001f));
                Assert.That(decoded.ikSolverOrientationResidualDeg, Is.EqualTo(1.2f).Within(0.0001f));
                Assert.That(decoded.ikSolverElbowPoleResidualM, Is.EqualTo(0.003f).Within(0.0001f));
                Assert.That(decoded.hasElbowPoleResidual, Is.True);
                Assert.That(decoded.elbowPoleResidualM, Is.EqualTo(0.004f).Within(0.0001f));
                Assert.That(decoded.hasKinematicReferencePose, Is.True);
                Assert.That(decoded.calibratedForearmLengthM, Is.EqualTo(0.27f).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void MetricBodyCoordinatesIgnoreImportedSkeletonScale()
        {
            GameObject body = new GameObject("ScaledBodyFrameTest");
            try
            {
                body.transform.position = new Vector3(1.1f, 0.8f, -0.3f);
                body.transform.rotation = Quaternion.Euler(18f, 32f, -7f);
                body.transform.localScale = Vector3.one * 100f;
                Vector3 bodyPointM = new Vector3(0.18f, 0.31f, 0.27f);

                Vector3 worldPoint = UpperLimbCoordinateFrames.BodyToWorldPosition(
                    body.transform, bodyPointM);
                Vector3 roundTrip = UpperLimbCoordinateFrames.WorldToBodyPosition(
                    body.transform, worldPoint);

                Assert.That(body.transform.lossyScale.x, Is.GreaterThan(50f));
                Assert.That(Vector3.Distance(worldPoint, body.transform.position),
                    Is.EqualTo(bodyPointM.magnitude).Within(0.0001f));
                Assert.That(Vector3.Distance(roundTrip, bodyPointM), Is.LessThan(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(body);
            }
        }

        static bool IsFinite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);

        static void AssertNeutralRigFit(FullBodyPoseController body, Transform bodySpace,
            SeatedHandSide side, UpperLimbArmGeometry geometry)
        {
            UpperLimbJointAngles extended = UpperLimbJointAngles.Neutral;
            Assert.That(UpperLimbKinematics.TryForward(geometry, extended,
                UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose extensionPose, out _), Is.True);
            Vector3 extensionUpper = extensionPose.elbowPositionBodyM - extensionPose.shoulderPositionBodyM;
            Vector3 extensionForearm = extensionPose.wristPositionBodyM - extensionPose.elbowPositionBodyM;
            Assert.That(Vector3.Angle(extensionUpper, extensionForearm), Is.LessThan(0.1f),
                side + " elbow-flexion zero must represent full extension.");

            extended.elbowFlexionDeg = geometry.restElbowFlexionDeg;
            Assert.That(UpperLimbKinematics.TryForward(geometry, extended,
                UpperLimbRomProfile.LabDefault, out UpperLimbKinematicPose pose, out _), Is.True);
            Transform elbow = side == SeatedHandSide.Left ? body.leftElbow : body.rightElbow;
            Transform wrist = side == SeatedHandSide.Left ? body.leftWrist : body.rightWrist;
            Vector3 actualElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, elbow.position);
            Vector3 actualWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, wrist.position);
            Assert.That(Vector3.Distance(pose.elbowPositionBodyM, actualElbowBody), Is.LessThan(0.001f),
                side + " FK elbow should reproduce the bound rig neutral pose.");
            Assert.That(Vector3.Distance(pose.wristPositionBodyM, actualWristBody), Is.LessThan(0.001f),
                side + " FK wrist should reproduce the bound rig neutral pose.");
        }
    }
}
