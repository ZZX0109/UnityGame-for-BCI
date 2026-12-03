// GLM-H06-101 targeted EditMode tests: three-channel wrist separation,
// anatomical range gates, atomic refusal and the compose invariant.
// Deterministic, synthetic evidence only.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H06;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH06101RuntimeTests
    {
        const double D2R = System.Math.PI / 180.0;

        [Test]
        public void ThreeChannels_IndependentlyServeable()
        {
            var rt = new GLMH06101Runtime();
            rt.SetWristPose(30 * D2R, 10 * D2R, 90 * D2R,
                GLMH06101Provenance.Measured);
            Assert.AreEqual(30 * D2R, rt.Flexion, 1e-12);
            Assert.AreEqual(10 * D2R, rt.Deviation, 1e-12);
            Assert.AreEqual(90 * D2R, rt.Pronation, 1e-12);
            Assert.AreEqual(GLMH06101Provenance.Measured, rt.Provenance);
        }

        [Test]
        public void ComposeInvariant_EachDimensionMapsToOneAxis()
        {
            // Pure flexion: rotation must be exactly about local X — the
            // right vector is UNCHANGED and up tilts strictly in the YZ plane.
            Quaternion pureFlex = GLMH06101Runtime.ComposeWristRotation(
                30 * (float)D2R, 0f, 0f);
            Vector3 right = pureFlex * Vector3.right;
            Assert.AreEqual(1f, right.x, 1e-5f);
            Assert.AreEqual(0f, right.y, 1e-5f, "flexion leaves the X axis fixed");
            Assert.AreEqual(0f, right.z, 1e-5f);
            // Pure pronation: about local Z, never leaking X/Y tilt.
            Quaternion purePron = GLMH06101Runtime.ComposeWristRotation(
                0f, 0f, (float)(90 * D2R));
            Vector3 fwd = purePron * Vector3.forward;
            Assert.AreEqual(0f, fwd.x, 1e-5f, "pronation does not tilt forward off-axis");
            Assert.AreEqual(0f, fwd.y, 1e-5f);
            // Blended: setting one channel never moves the others.
            var rt = new GLMH06101Runtime();
            rt.SetWristPose(0.0, 0.0, 0.0, GLMH06101Provenance.Measured);
            Quaternion before = rt.WristRotation();
            rt.SetWristPose(45 * D2R, 0.0, 0.0, GLMH06101Provenance.Measured);
            Quaternion after = rt.WristRotation();
            Assert.AreEqual(
                Vector3.Angle(before * Vector3.up, after * Vector3.up), 45f, 1e-3f,
                "a pure flexion write tilts up-vector exactly 45° and nothing else");
        }

        [Test]
        public void AnatomicalRanges_RefuseOutOfRange()
        {
            var rt = new GLMH06101Runtime();
            // Deviation: ulnar +60° ok, +61° refused; radial -30° ok, -31° refused.
            rt.SetWristPose(0, 60 * D2R, 0, GLMH06101Provenance.Measured);
            Assert.Throws<ArgumentException>(() => rt.SetWristPose(0, 61 * D2R, 0,
                GLMH06101Provenance.Measured));
            rt.SetWristPose(0, -30 * D2R, 0, GLMH06101Provenance.Measured);
            Assert.Throws<ArgumentException>(() => rt.SetWristPose(0, -31 * D2R, 0,
                GLMH06101Provenance.Measured));
            // Flexion ±90°; pronation ±180°.
            Assert.Throws<ArgumentException>(() => rt.SetWristPose(91 * D2R, 0, 0,
                GLMH06101Provenance.Measured));
            Assert.Throws<ArgumentException>(() => rt.SetWristPose(0, 0, 181 * D2R,
                GLMH06101Provenance.Measured));
            // NaN/Inf refused everywhere.
            Assert.Throws<ArgumentException>(() => rt.SetWristPose(double.NaN, 0, 0,
                GLMH06101Provenance.Measured));
            Assert.Throws<ArgumentException>(() => rt.SetWristPose(0, double.PositiveInfinity, 0,
                GLMH06101Provenance.Measured));
        }

        [Test]
        public void RefusalIsAtomic_PriorPoseUntouched()
        {
            var rt = new GLMH06101Runtime();
            rt.SetWristPose(20 * D2R, 10 * D2R, 30 * D2R,
                GLMH06101Provenance.Measured);
            // The pronation is bad: the WHOLE write (incl. flexion/deviation) refused.
            Assert.Throws<ArgumentException>(() => rt.SetWristPose(
                80 * D2R, 40 * D2R, 999 * D2R, GLMH06101Provenance.Measured));
            Assert.AreEqual(20 * D2R, rt.Flexion, 1e-12, "flexion untouched by refused write");
            Assert.AreEqual(10 * D2R, rt.Deviation, 1e-12);
            Assert.AreEqual(30 * D2R, rt.Pronation, 1e-12);
            Assert.AreEqual(GLMH06101Provenance.Measured, rt.Provenance);
            // Untyped provenance is refused too.
            Assert.Throws<ArgumentException>(() => rt.SetWristPose(0, 0, 0, "loose"));
        }

        [Test]
        public void ResetToNeutral_IsLabelledAssistance()
        {
            var rt = new GLMH06101Runtime();
            rt.SetWristPose(30 * D2R, 10 * D2R, 90 * D2R,
                GLMH06101Provenance.Measured);
            rt.ResetToNeutral();
            Assert.AreEqual(0.0, rt.Flexion, 1e-15);
            Assert.AreEqual(0.0, rt.Deviation, 1e-15);
            Assert.AreEqual(0.0, rt.Pronation, 1e-15);
            Assert.AreEqual(GLMH06101Provenance.Assistance, rt.Provenance,
                "a composed neutral reset is assistance, never silently measured");
            Assert.That(Quaternion.Angle(rt.WristRotation(), Quaternion.identity),
                Is.LessThan(1e-3f));
        }
    }
}
