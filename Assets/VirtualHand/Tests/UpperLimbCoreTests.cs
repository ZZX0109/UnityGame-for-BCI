using System.Linq;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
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
        public void SoftwareAdapterRefusesMeasuredSensorProvenanceClaims()
        {
            GameObject owner = new GameObject("UpperLimbProvenanceTest");
            try
            {
                BilateralUpperLimbController controller = owner.AddComponent<BilateralUpperLimbController>();
                Assert.That(controller.TrySetInputProvenance(
                    UpperLimbInputProvenance.SensorMeasured), Is.False);
                Assert.That(controller.TrySetInputProvenance(
                    UpperLimbInputProvenance.DeviceEstimate), Is.False);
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
                Assert.That(arm.bodyController.leftUpperArm, Is.Not.Null);
                Assert.That(arm.bodyController.rightUpperArm, Is.Not.Null);
                Assert.That(arm.bodyController.leftElbow, Is.Not.Null);
                Assert.That(arm.bodyController.rightElbow, Is.Not.Null);
                Assert.That(arm.bodyController.leftWrist, Is.Not.Null);
                Assert.That(arm.bodyController.rightWrist, Is.Not.Null);
                Assert.That(arm.GetComponentInChildren<HandRigDriver>(), Is.Not.Null);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        static bool IsFinite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);
    }
}
