// GLM-H06-111 targeted EditMode tests: composition/decomposition of
// anatomical wrist channels (PS/FE/RU) with the frozen swing-twist method,
// ROM guarding, calibration validation and the explicit software-reference
// provenance. Pure quaternion math - fully deterministic.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H06;

namespace Neuralife.VirtualHand.Tests
{
    public class AnatomicalWristMotionMapperTests
    {
        static AnatomicalWristCalibration Cal() =>
            AnatomicalWristCalibration.Neutral(WristSide.Right);

        [Test]
        public void NeutralPose_DecomposesToZeroChannels()
        {
            var mapper = new AnatomicalWristMotionMapper(Cal(),
                AnatomicalWristMotionMapper.ProvenanceBone);
            var pose = mapper.DecomposePose(Quaternion.identity);
            Assert.AreEqual(0.0, pose.PronationSupinationRad, 1e-9);
            Assert.AreEqual(0.0, pose.FlexionExtensionRad, 1e-9);
            Assert.AreEqual(0.0, pose.RadialUlnarRad, 1e-9);
            Assert.That(pose.ResidualRad, Is.LessThan(1e-6),
                "the neutral pose reconstructs exactly");
        }

        [Test]
        public void PurePsTwist_DecomposesToPsChannelOnly()
        {
            var mapper = new AnatomicalWristMotionMapper(Cal(),
                AnatomicalWristMotionMapper.ProvenanceBone);
            // 30 degrees of pronation about the twist axis.
            Quaternion q = Quaternion.AngleAxis(30f, Vector3.right);
            var pose = mapper.DecomposePose(q);
            Assert.AreEqual(30.0 * Mathf.Deg2Rad,
                pose.PronationSupinationRad, 1e-4);
            Assert.AreEqual(0.0, pose.FlexionExtensionRad, 1e-4);
            Assert.AreEqual(0.0, pose.RadialUlnarRad, 1e-4);
        }

        [Test]
        public void ComposeThenDecompose_RoundTrips()
        {
            var mapper = new AnatomicalWristMotionMapper(Cal(),
                AnatomicalWristMotionMapper.ProvenanceBone);
            var original = new AnatomicalWristPose
            {
                PronationSupinationRad = 0.35,
                FlexionExtensionRad = -0.4,
                RadialUlnarRad = 0.15,
            };
            Quaternion q = mapper.ComposeCommand(original);
            var decomposed = mapper.DecomposePose(q);
            // The FE x RU cross term leaks into the twist channel under any
            // Euler-like decomposition (inherent to non-commutative
            // rotations); the honest bound is the product of the swing
            // magnitudes, not zero.
            double crossTerm = Math.Abs(original.FlexionExtensionRad *
                                        original.RadialUlnarRad);
            Assert.AreEqual(original.PronationSupinationRad,
                decomposed.PronationSupinationRad, crossTerm + 1e-4);
            // FE accuracy is bounded by the PS root-find scan step
            // (0.1 deg ≈ 1.7e-3 rad propagates one-to-one into FE).
            Assert.AreEqual(original.FlexionExtensionRad,
                decomposed.FlexionExtensionRad, 5e-4);
            UnityEngine.Debug.Log("[H06-111] roundtrip PS=" +
                decomposed.PronationSupinationRad.ToString("F6") +
                " FE=" + decomposed.FlexionExtensionRad.ToString("F6") +
                " RU=" + decomposed.RadialUlnarRad.ToString("F6") +
                " residual=" + decomposed.ResidualRad.ToString("F6"));
            Assert.That(decomposed.ResidualRad, Is.LessThan(1e-3),
                "the frozen-order composition reconstructs the pose");
        }

        [Test]
        public void RomViolation_IsRefused()
        {
            var mapper = new AnatomicalWristMotionMapper(Cal(),
                AnatomicalWristMotionMapper.ProvenanceBone);
            var over = new AnatomicalWristPose
            {
                PronationSupinationRad = AnatomicalWristMotionMapper.RomLimitRad + 0.1,
            };
            Assert.Throws<ArgumentOutOfRangeException>(() => mapper.ComposeCommand(over));
        }

        [Test]
        public void CalibrationValidation_RejectsBadAxes()
        {
            var good = Cal();
            Assert.IsTrue(AnatomicalWristMotionMapper.ValidateCalibration(good));

            var badAxis = good;
            badAxis.TwistAxis = Vector3.zero;
            Assert.IsFalse(AnatomicalWristMotionMapper.ValidateCalibration(badAxis),
                "a zero twist axis is not a valid calibration");

            var badNeutral = good;
            badNeutral.NeutralLocal = new Quaternion(float.NaN, 0, 0, 1);
            Assert.IsFalse(AnatomicalWristMotionMapper.ValidateCalibration(badNeutral),
                "a NaN neutral pose is not a valid calibration");
        }

        [Test]
        public void SoftwareReferenceProvenance_IsExplicitNotSilent()
        {
            // A missing forearm bone is configured as an explicit
            // software-reference calibration with its own provenance label;
            // the mapper refuses any other provenance string.
            Assert.DoesNotThrow(() => new AnatomicalWristMotionMapper(Cal(),
                AnatomicalWristMotionMapper.ProvenanceSoftwareReference));
            Assert.Throws<ArgumentException>(() => new AnatomicalWristMotionMapper(
                Cal(), "silent-fallback"));
        }

        [Test]
        public void ResetNeutral_RestoresIdentityCalibration()
        {
            var reset = AnatomicalWristMotionMapper.ResetNeutral(WristSide.Left);
            Assert.AreEqual(Quaternion.identity.ToAngle(),
                reset.NeutralLocal.ToAngle());
            Assert.AreEqual(WristSide.Left, reset.Side);
            Assert.IsTrue(AnatomicalWristMotionMapper.ValidateCalibration(reset));
        }
    }

    static class QuaternionAngleExtension
    {
        public static float ToAngle(this Quaternion q) =>
            Mathf.Acos(Mathf.Clamp(q.w, -1f, 1f)) * 2f * Mathf.Rad2Deg;
    }
}
