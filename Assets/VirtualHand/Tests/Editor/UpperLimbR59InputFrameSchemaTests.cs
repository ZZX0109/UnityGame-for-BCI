#if UNITY_EDITOR
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class UpperLimbR59InputFrameSchemaTests
    {
        [Test]
        public void TenJointVectorRoundTripsThroughCanonicalRadians()
        {
            UpperLimbJointAngles degrees = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 18.25f,
                shoulderAbductionDeg = -27f,
                shoulderRotationDeg = 44.125f,
                elbowFlexionDeg = 101.5f,
                forearmPronationDeg = -63.75f,
                wristFlexionDeg = 7.125f,
                wristDeviationDeg = -11.5f,
                clavicleProtractionDeg = 2.75f,
                clavicleElevationDeg = 3.5f,
                clavicleAxialRotationDeg = -4.25f
            };

            UpperLimbJointAnglesRadians radians = UpperLimbJointAnglesRadians.FromDegrees(degrees);
            Assert.IsTrue(radians.IsFinite);
            UpperLimbJointAngles roundTrip = radians.ToDegrees();
            Assert.IsTrue(roundTrip.IsFinite);
            for (int i = 0; i < 10; i++)
                Assert.That(roundTrip.Get(i), Is.EqualTo(degrees.Get(i)).Within(0.0001f),
                    "Joint channel " + i + " did not round-trip through radians.");
        }

        [Test]
        public void InputFrameSchemaNamesItsBodyAxesAndCanonicalJointOrder()
        {
            Assert.AreEqual("upper_limb_joint_input", UpperLimbJointInputFrame.RecordTypeValue);
            Assert.AreEqual(1, UpperLimbJointInputFrame.CurrentSchemaVersion);
            Assert.AreEqual("pelvis_bodySpace(+Y-up,+X-wearer-right,+Z-forward)",
                UpperLimbJointInputFrame.CanonicalBodyFrame);
            Assert.AreEqual(
                "shoulder_flexion,shoulder_abduction,shoulder_rotation,elbow_flexion,forearm_pronation,wrist_flexion,wrist_deviation,clavicle_protraction,clavicle_elevation,clavicle_axial_rotation",
                UpperLimbJointInputFrame.CanonicalJointIdentitySchema);
        }

        [Test]
        public void NonFiniteRadiansAreRejectedByTheValueContract()
        {
            UpperLimbJointAnglesRadians radians = new UpperLimbJointAnglesRadians
            {
                elbowFlexionRad = float.NaN
            };
            Assert.IsFalse(radians.IsFinite);
            radians.elbowFlexionRad = float.PositiveInfinity;
            Assert.IsFalse(radians.IsFinite);
        }
    }
}
#endif
