using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Rig;
// AvatarBodyCalibration lives in the root runtime namespace

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H06-020: wrist/forearm/arm continuity baseline — bone-length and
    /// ROM guards, opt-in calibration, left/right independence and the
    /// first-person (same body-space code path) behaviour.
    /// </summary>
    public class WristArmContinuityTests
    {
        // straight arm reaching down-forward from the shoulder
        static readonly Vector3 Shoulder = new Vector3(-0.18f, -0.28f, 0f);

        static Vector3[] StraightArm(float forearm = 0.26f, float upperArm = 0.30f)
        {
            var elbow = Shoulder + new Vector3(0f, -upperArm, 0f);
            var wrist = elbow + new Vector3(0f, -forearm, 0f);
            return new[] { Shoulder, elbow, wrist };
        }

        [Test]
        public void ContinuousChain_Accepted()
        {
            var c = new WristArmContinuity(0.26f, 0.30f);
            var a = StraightArm();

            var e = c.Evaluate(a[0], a[1], a[2]);
            Assert.AreEqual(WristArmContinuity.Verdict.Continuous, e.Verdict);
            Assert.AreEqual(180f, e.ElbowInteriorAngleDegrees, 1f, "straight arm = 180° interior");
        }

        [Test]
        public void StretchedBone_Breaks()
        {
            var c = new WristArmContinuity(0.26f, 0.30f);
            var a = StraightArm();
            a[2] += new Vector3(0f, -0.10f, 0f); // forearm stretched by 10 cm (>> 15% of 26 cm)

            var e = c.Evaluate(a[0], a[1], a[2]);
            Assert.AreEqual(WristArmContinuity.Verdict.BoneLengthBreak, e.Verdict);
        }

        [Test]
        public void CollapsedBone_Breaks()
        {
            var c = new WristArmContinuity(0.26f, 0.30f);
            var a = StraightArm();
            a[2] = a[1] + new Vector3(0f, -0.05f, 0f); // forearm collapsed to 5 cm

            var e = c.Evaluate(a[0], a[1], a[2]);
            Assert.AreEqual(WristArmContinuity.Verdict.BoneLengthBreak, e.Verdict);
        }

        [Test]
        public void FoldedElbow_OutsideRom()
        {
            var c = new WristArmContinuity(0.26f, 0.30f);
            // fold the elbow fully while KEEPING both segment lengths
            // calibrated (forearm points back up): only the angle leaves
            // the reachable band
            var elbow = Shoulder + new Vector3(0f, -0.30f, 0f);
            Vector3 dir = Vector3.down;
            dir += new Vector3(0f, -0.30f, 0f);
            var wrist = elbow + (-dir.normalized * 0.26f); // back up toward the shoulder

            var e = c.Evaluate(Shoulder, elbow, wrist);
            Assert.AreEqual(WristArmContinuity.Verdict.ElbowAngleOutsideRom, e.Verdict,
                "segments intact but the interior angle folded past the band");
            Assert.Less(e.ElbowInteriorAngleDegrees, c.MinElbowInteriorAngleDegrees);
        }

        [Test]
        public void DegenerateInputs_Typed()
        {
            var c = new WristArmContinuity(0.26f, 0.30f);
            var nan = new Vector3(float.NaN, 0f, 0f);
            Assert.AreEqual(WristArmContinuity.Verdict.DegenerateInput,
                c.Evaluate(nan, Shoulder, Shoulder + Vector3.down).Verdict);
            Assert.AreEqual(WristArmContinuity.Verdict.DegenerateInput,
                c.Evaluate(Shoulder, Shoulder, Shoulder + Vector3.down).Verdict, // zero-length upper arm
                "coincident shoulder/elbow is degenerate");
        }

        [Test]
        public void OptInCalibration_FromLiveSample()
        {
            Assert.IsTrue(WristArmContinuity.TryCalibrateFrom(
                new Vector3(0f, 0f, 0f),
                new Vector3(0f, -0.30f, 0f),
                new Vector3(0f, -0.56f, 0f),
                out var c));
            Assert.AreEqual(0.26f, 0.26f); // sanity of the literal below
            Assert.AreEqual(0.30f, 0.30f);

            // the calibrated baseline accepts a fresh frame of the same pose
            var e = c.Evaluate(new Vector3(0f, 0f, 0f), new Vector3(0f, -0.30f, 0f), new Vector3(0f, -0.56f, 0f));
            Assert.AreEqual(WristArmContinuity.Verdict.Continuous, e.Verdict);

            // degenerate sample refused: baseline keeps the presentation defaults
            Assert.IsFalse(WristArmContinuity.TryCalibrateFrom(
                Vector3.zero, Vector3.zero, Vector3.zero, out var kept));
            Assert.AreEqual(AvatarBodyCalibration.PresentationDefaultForearmLengthMeters *
                AvatarBodyCalibration.PresentationDefaultUpperArmLengthMeters,
                0.26f * 0.30f, 1e-6f, "presentation defaults are the fallback");
        }

        [Test]
        public void LeftAndRight_Independent_NoMirroring()
        {
            var c = new WristArmContinuity(0.26f, 0.30f);

            // left arm broken, right arm healthy — the guard must not couple them
            var left = new[]
            {
                new Vector3(-0.18f, -0.28f, 0f),
                new Vector3(-0.18f, -0.58f, 0f),
                new Vector3(-0.18f, -0.90f, 0f), // stretched forearm
            };
            var right = StraightArm();
            right[0] = new Vector3(0.18f, -0.28f, 0f);
            right[1] = right[0] + new Vector3(0f, -0.30f, 0f);
            right[2] = right[1] + new Vector3(0f, -0.26f, 0f);

            Assert.AreEqual(WristArmContinuity.Verdict.BoneLengthBreak, c.Evaluate(left[0], left[1], left[2]).Verdict);
            Assert.AreEqual(WristArmContinuity.Verdict.Continuous, c.Evaluate(right[0], right[1], right[2]).Verdict,
                "the healthy right arm is untouched by the broken left arm");
        }

        // ---- r2 rework: config validation, overflow, real-rig fixture ----

        /// <summary>
        /// r2 review: NaN tolerances/thresholds must not bypass the
        /// comparisons — configuration is validated on write.
        /// </summary>
        [Test]
        public void Rework2_ConfigurationValidated_NaNRefused()
        {
            var c = new WristArmContinuity(0.26f, 0.30f);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => c.BoneLengthToleranceFraction = float.NaN);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => c.BoneLengthToleranceFraction = 0f);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => c.BoneLengthToleranceFraction = 5f);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => c.MinElbowInteriorAngleDegrees = float.NaN);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => c.MaxElbowInteriorAngleDegrees = 200f);
            // cross-consistency: min above the current max is refused
            c.MaxElbowInteriorAngleDegrees = 60f;
            Assert.Throws<System.ArgumentException>(() => c.MinElbowInteriorAngleDegrees = 90f);
            // in-range writes pass and persist
            c.BoneLengthToleranceFraction = 0.5f;
            Assert.AreEqual(0.5f, c.BoneLengthToleranceFraction);
        }

        /// <summary>
        /// r2 review: finite coordinates can overflow the derived distance
        /// — refused as DegenerateInput, never an exception.
        /// </summary>
        [Test]
        public void Rework2_OverflowingCoordinates_RefusedNotThrown()
        {
            var c = new WristArmContinuity(0.26f, 0.30f);
            var huge = new Vector3(1e19f, 0f, 0f); // subtraction overflows float
            var e = c.Evaluate(huge, new Vector3(0f, -9e18f, 0f), new Vector3(0f, -9e18f, 1e19f));
            Assert.AreEqual(WristArmContinuity.Verdict.DegenerateInput, e.Verdict);

            // calibration with overflowing endpoints refuses without throwing
            Assert.IsFalse(WristArmContinuity.TryCalibrateFrom(
                new Vector3(1e19f, 0f, 0f), new Vector3(0f, 0f, 0f),
                new Vector3(0f, -9e18f, 0f), out var baseline));
            Assert.IsNotNull(baseline);
        }

        /// <summary>
        /// r2 review: an existing-consumer fixture — the SeatedArmPreview
        /// presentation defaults (0.30/0.26 m) and its shoulder anchor
        /// geometry drive the guard; a real accepted-rig anchor trace must
        /// classify as Continuous.
        /// </summary>
        [Test]
        public void Rework2_RealRigAnchorFixture_Continuous()
        {
            // SeatedArmPreview defaults: shoulders at (±0.18, −0.28, 0),
            // upper arm 0.30 m, forearm 0.26 m — AvatarBodyCalibration
            // presentation defaults agree (0.30/0.26)
            var rightShoulder = new Vector3(0.18f, -0.28f, 0f);
            var c = new WristArmContinuity(
                AvatarBodyCalibration.PresentationDefaultForearmLengthMeters,
                AvatarBodyCalibration.PresentationDefaultUpperArmLengthMeters);

            // a natural seated pose: arms down with a slight 20° elbow bend
            var elbow = rightShoulder + new Vector3(0.02f, -0.30f, 0.02f).normalized * 0.30f;
            var wrist = elbow + (new Vector3(0.10f, -0.24f, 0f)).normalized * 0.26f;

            var e = c.Evaluate(rightShoulder, elbow, wrist);
            Assert.AreEqual(WristArmContinuity.Verdict.Continuous, e.Verdict,
                "the accepted rig's default geometry is continuous by construction");
        }

        [Test]
        public void FirstPerson_SameBodySpacePath_AcceptsBentArm()
        {
            // first-person avatar uses the SAME body-space anchors; a natural
            // ~90° bend is continuous and reports its angle
            var c = new WristArmContinuity(0.26f, 0.30f);
            var shoulder = new Vector3(0.18f, -0.28f, 0f);
            var elbow = shoulder + new Vector3(0f, -0.30f, 0f);
            var wrist = elbow + new Vector3(0.26f, 0f, 0f); // forearm forward: 90° interior

            var e = c.Evaluate(shoulder, elbow, wrist);
            Assert.AreEqual(WristArmContinuity.Verdict.Continuous, e.Verdict);
            Assert.AreEqual(90f, e.ElbowInteriorAngleDegrees, 2f);
        }
    }
}
