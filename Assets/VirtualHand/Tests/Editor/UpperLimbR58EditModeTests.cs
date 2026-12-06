#if UNITY_EDITOR
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class UpperLimbR58EditModeTests
    {
        const string FullBodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";

        [Test]
        public void SavedFullBodyPrefabProvidesMeasuredLeftAndRightGeometry()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab, "The clean Game03 body prefab is missing.");
            GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            Assert.IsNotNull(instance);
            try
            {
                FullBodyPoseController body = instance.GetComponentInChildren<FullBodyPoseController>(true);
                Assert.IsNotNull(body, "The saved body prefab has no existing FullBodyPoseController.");
                Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left, out UpperLimbArmGeometry left));
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right, out UpperLimbArmGeometry right));

                Assert.That(left.upperArmLengthM, Is.GreaterThan(0.10f).And.LessThan(0.60f));
                Assert.That(left.forearmLengthM, Is.GreaterThan(0.10f).And.LessThan(0.60f));
                Assert.That(right.upperArmLengthM, Is.GreaterThan(0.10f).And.LessThan(0.60f));
                Assert.That(right.forearmLengthM, Is.GreaterThan(0.10f).And.LessThan(0.60f));
                Assert.That(left.side, Is.EqualTo(SeatedHandSide.Left));
                Assert.That(right.side, Is.EqualTo(SeatedHandSide.Right));
                Assert.That(left.supportsClavicleArticulation, Is.EqualTo(right.supportsClavicleArticulation));
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void FullBodyWriterAppliesOneSideWithoutChangingTheOtherOrSegmentLengths()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab);
            GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            Assert.IsNotNull(instance);
            try
            {
                FullBodyPoseController body = instance.GetComponentInChildren<FullBodyPoseController>(true);
                Assert.IsNotNull(body);
                Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left, out UpperLimbArmGeometry left));
                Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right, out UpperLimbArmGeometry right));
                Transform leftUpper = body.leftUpperArm;
                Transform leftElbow = body.leftElbow;
                Transform leftWrist = body.leftWrist;
                Transform rightUpper = body.rightUpperArm;
                Transform rightElbow = body.rightElbow;
                Transform rightWrist = body.rightWrist;
                Vector3 rightUpperBefore = rightUpper.position;
                Vector3 rightElbowBefore = rightElbow.position;
                Vector3 rightWristBefore = rightWrist.position;

                UpperLimbJointAngles requested = UpperLimbJointAngles.Neutral;
                requested.elbowFlexionDeg = left.restElbowFlexionDeg;
                requested.shoulderFlexionDeg = 25f;
                requested.shoulderAbductionDeg = 8f;
                Assert.IsTrue(body.TryApplyUpperLimbJointAngles(
                    SeatedHandSide.Left, requested, UpperLimbRomProfile.LabDefault,
                    out _, out _));

                Assert.That(Vector3.Distance(rightUpper.position, rightUpperBefore), Is.LessThan(0.00001f));
                Assert.That(Vector3.Distance(rightElbow.position, rightElbowBefore), Is.LessThan(0.00001f));
                Assert.That(Vector3.Distance(rightWrist.position, rightWristBefore), Is.LessThan(0.00001f));
                Assert.That(Vector3.Distance(leftUpper.position, leftElbow.position),
                    Is.EqualTo(left.upperArmLengthM).Within(0.0005f));
                Assert.That(Vector3.Distance(leftElbow.position, leftWrist.position),
                    Is.EqualTo(left.forearmLengthM).Within(0.0005f));
                Assert.That(Vector3.Distance(rightUpper.position, rightElbow.position),
                    Is.EqualTo(right.upperArmLengthM).Within(0.0005f));
                Assert.That(Vector3.Distance(rightElbow.position, rightWrist.position),
                    Is.EqualTo(right.forearmLengthM).Within(0.0005f));
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }
    }
}
#endif
