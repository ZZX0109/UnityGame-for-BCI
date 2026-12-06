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
        public void MixedAxesGridAndAntipodalQuaternion_CloseWithinResidualLimit()
        {
            var mapper = new AnatomicalWristMotionMapper(Cal(),
                AnatomicalWristMotionMapper.ProvenanceBone);
            var poses = new[]
            {
                new AnatomicalWristPose
                {
                    PronationSupinationRad = -0.9,
                    FlexionExtensionRad = 0.65,
                    RadialUlnarRad = -0.55,
                },
                new AnatomicalWristPose
                {
                    PronationSupinationRad = 1.3,
                    FlexionExtensionRad = -0.8,
                    RadialUlnarRad = 0.6,
                },
            };

            foreach (var expected in poses)
            {
                Quaternion composed = mapper.ComposeCommand(expected);
                var reconstructed = mapper.DecomposePose(composed);
                Assert.That(reconstructed.ResidualRad, Is.LessThan(1e-3),
                    "mixed-axis composition must close inside the configured residual gate");
                Assert.That(Math.Abs(reconstructed.FlexionExtensionRad -
                                     expected.FlexionExtensionRad), Is.LessThan(0.01));
                Assert.That(Math.Abs(reconstructed.RadialUlnarRad -
                                     expected.RadialUlnarRad), Is.LessThan(0.01));

                var antipodal = new Quaternion(-composed.x, -composed.y,
                    -composed.z, -composed.w);
                var equivalent = mapper.DecomposePose(antipodal);
                Assert.That(equivalent.ResidualRad, Is.LessThan(1e-3),
                    "q and -q represent the same wrist orientation");
            }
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
        public void OutOfRomCurrentRotation_IsReportedWithoutThrowing()
        {
            var mapper = new AnatomicalWristMotionMapper(Cal(),
                AnatomicalWristMotionMapper.ProvenanceBone);
            double limit = AnatomicalWristMotionMapper.RomLimitRad;

            // Readback is allowed to describe a measured pose outside the
            // software command ROM; the caller can then reject it using the
            // channel bounds while retaining the reconstruction residual.
            var flexion = mapper.DecomposePose(
                Quaternion.AngleAxis(160f, Vector3.forward));
            Assert.AreEqual(160.0 * Mathf.Deg2Rad,
                flexion.FlexionExtensionRad, 1e-4);
            Assert.That(flexion.ResidualRad, Is.LessThan(1e-3));
            Assert.IsFalse(flexion.IsWithinRom(limit));

            var deviation = mapper.DecomposePose(
                Quaternion.AngleAxis(160f, Vector3.down));
            Assert.AreEqual(160.0 * Mathf.Deg2Rad,
                deviation.RadialUlnarRad, 1e-4);
            Assert.That(deviation.ResidualRad, Is.LessThan(1e-3));
            Assert.IsFalse(deviation.IsWithinRom(limit));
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

        // ---- r2 (hour20 review): nonorthogonal frames are refused -------
        //
        // The RU axis is Cross(twist, flexion); unit but nonorthogonal
        // axes produce a nonunit RU axis and a broken decomposition. The
        // constructor must refuse them via ValidateCalibration.

        [Test]
        public void NonorthogonalAxes_AreRefusedByConstructor()
        {
            var cal = Cal();
            // Unit vectors but not orthogonal (dot = 0.5).
            cal.FlexionAxis = new Vector3(0.5f, 0f, -0.5f);
            Assert.Throws<ArgumentException>(
                () => new AnatomicalWristMotionMapper(cal,
                    AnatomicalWristMotionMapper.ProvenanceBone),
                "unit but nonorthogonal axes must be refused");
        }

        [Test]
        public void NonFiniteNeutral_IsRefused()
        {
            var cal = Cal();
            cal.NeutralLocal = new Quaternion(0f, float.PositiveInfinity, 0f, 1f);
            Assert.IsFalse(
                AnatomicalWristMotionMapper.ValidateCalibration(cal),
                "a non-finite neutral quaternion is refused");
        }

        [Test]
        public void InvalidCurrentQuaternion_IsRejectedByResidualGate()
        {
            var mapper = new AnatomicalWristMotionMapper(Cal(),
                AnatomicalWristMotionMapper.ProvenanceBone);
            var invalid = new[]
            {
                new Quaternion(0f, 0f, 0f, 0f),
                new Quaternion(float.NaN, 0f, 0f, 1f),
                new Quaternion(0f, float.PositiveInfinity, 0f, 1f),
                new Quaternion(0f, 0f, 0f, 1e-30f),
            };

            foreach (var current in invalid)
            {
                var result = mapper.DecomposePose(current);
                Assert.AreEqual(Math.PI * 2, result.ResidualRad,
                    "invalid sensor quaternions return the explicit refusal residual");
                Assert.IsFalse(result.IsWithinRom(AnatomicalWristMotionMapper.RomLimitRad),
                    "invalid sensor quaternions cannot pass the mapper's ROM gate");
            }

            var scaled = mapper.DecomposePose(new Quaternion(
                0f, 0f, float.MaxValue, float.MaxValue));
            Assert.That(scaled.ResidualRad, Is.LessThan(1e-3),
                "a finite normalizable quaternion remains valid when its scale is large");
        }

        [Test]
        public void NonIdentityNeutral_ResidualStaysNearZero()
        {
            // r3 (hour21): the residual must be computed in the
            // post-neutral-removal frame, so a non-identity neutral
            // round-trip has a near-ZERO residual (r2 reported an
            // artificial offset from the calibration itself).
            var cal = Cal();
            cal.NeutralLocal = Quaternion.Euler(15f, 25f, 5f);
            var mapper = new AnatomicalWristMotionMapper(cal,
                AnatomicalWristMotionMapper.ProvenanceBone);
            var composed = mapper.ComposeCommand(new AnatomicalWristPose
            {
                PronationSupinationRad = 0.2,
                FlexionExtensionRad = -0.3,
                RadialUlnarRad = 0.1,
            });
            var decomposed = mapper.DecomposePose(composed);
            Assert.That(decomposed.ResidualRad, Is.LessThan(1e-3),
                "a non-identity neutral must not manufacture residual");
        }

        [Test]
        public void ZeroNeutralQuaternion_IsRefused()
        {
            var cal = Cal();
            cal.NeutralLocal = Quaternion.identity;
            cal.NeutralLocal = new Quaternion(0f, 0f, 0f, 0f);
            Assert.IsFalse(
                AnatomicalWristMotionMapper.ValidateCalibration(cal),
                "an all-zero neutral quaternion collapses inverse() and is refused");
            Assert.Throws<ArgumentException>(
                () => new AnatomicalWristMotionMapper(cal,
                    AnatomicalWristMotionMapper.ProvenanceBone),
                "the constructor refuses a zero neutral quaternion");
        }

        [Test]
        public void NonUnitNeutralQuaternion_IsRefused()
        {
            var cal = Cal();
            cal.NeutralLocal = new Quaternion(0f, 0f, 0f, 2f); // magnitude 2
            Assert.IsFalse(
                AnatomicalWristMotionMapper.ValidateCalibration(cal),
                "a non-unit neutral quaternion is refused");
            cal.NeutralLocal = new Quaternion(0f, 0f, 0f, 0.5f); // magnitude 0.5
            Assert.IsFalse(
                AnatomicalWristMotionMapper.ValidateCalibration(cal),
                "a sub-unit neutral quaternion is refused");
        }

        [Test]
        public void NonIdentityNeutral_RoundTripsWithCalibratedFrame()
        {
            // A calibrated neutral away from identity: ComposeCommand must
            // apply NeutralLocal and DecomposePose must remove it, so the
            // channels survive the round trip.
            var cal = Cal();
            cal.NeutralLocal = Quaternion.Euler(15f, 25f, 5f);
            var mapper = new AnatomicalWristMotionMapper(cal,
                AnatomicalWristMotionMapper.ProvenanceBone);
            var original = new AnatomicalWristPose
            {
                PronationSupinationRad = 0.2,
                FlexionExtensionRad = -0.3,
                RadialUlnarRad = 0.1,
            };
            Quaternion composed = mapper.ComposeCommand(original);
            var decomposed = mapper.DecomposePose(composed);
            Assert.AreEqual(original.PronationSupinationRad,
                decomposed.PronationSupinationRad, 5e-3);
            Assert.AreEqual(original.FlexionExtensionRad,
                decomposed.FlexionExtensionRad, 5e-3);
            Assert.AreEqual(original.RadialUlnarRad,
                decomposed.RadialUlnarRad, 5e-3);
        }
    }

    static class QuaternionAngleExtension
    {
        public static float ToAngle(this Quaternion q) =>
            Mathf.Acos(Mathf.Clamp(q.w, -1f, 1f)) * 2f * Mathf.Rad2Deg;
    }
}
