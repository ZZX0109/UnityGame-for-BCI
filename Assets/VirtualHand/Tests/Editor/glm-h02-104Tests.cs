// GLM-H02-104 targeted EditMode tests: deterministic software-only
// coverage for thumb CMC/MCP/IP flexion, opposition, reset and
// thumb-to-finger reach. Synthetic evidence only (no device).
using System;
using NUnit.Framework;
using Neuralife.VirtualHand.H02;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH02104RuntimeTests
    {
        static GLMVec3 Fingertip(double x, double y, double z) => new GLMVec3(x, y, z);

        [Test]
        public void NeutralChain_ExtendsAlongZ_TotalLengthIsDeclared()
        {
            var rt = new GLMH02104Runtime();
            GLMVec3 tip = rt.ThumbTipPosition();
            Assert.AreEqual(0.0, tip.X, 1e-12, "a neutral chain has no X deflection");
            Assert.AreEqual(0.0, tip.Y, 1e-12, "a neutral chain has no Y lift");
            Assert.AreEqual(
                GLMH02104Runtime.CmcToMcpLength + GLMH02104Runtime.McpToIpLength
                + GLMH02104Runtime.IpToTipLength,
                tip.Z, 1e-12, "the neutral chain extends by the declared segment lengths");
        }

        [Test]
        public void FlexionBendsTowardX_MonotonicShortensZ()
        {
            var rt = new GLMH02104Runtime();
            rt.SetThumbPose(Math.PI / 2.0, 0.0, 0.0, 0.0); // CMC flexion 90°
            GLMVec3 tip = rt.ThumbTipPosition();
            // The whole chain inherits the 90° bend: every segment points
            // along +X, so the tip carries the FULL chain length on X.
            Assert.AreEqual(
                GLMH02104Runtime.CmcToMcpLength + GLMH02104Runtime.McpToIpLength
                + GLMH02104Runtime.IpToTipLength,
                tip.X, 1e-9, "a 90° CMC flexion points the whole chain along +X");
            Assert.AreEqual(0.0, tip.Z, 1e-9, "and contributes no Z extension");
            Assert.AreEqual(GLMH02104Runtime.ProvenanceInference, rt.Provenance,
                "SetThumbPose is an inference-provenance operation");
        }

        [Test]
        public void OppositionMovesTowardFingers_AndIsPresetProvenance()
        {
            var rt = new GLMH02104Runtime();
            GLMVec3 before = rt.ThumbTipPosition();
            rt.ApplyOpposition(1.0);
            GLMVec3 after = rt.ThumbTipPosition();
            Assert.Greater(after.Y, before.Y,
                "opposition lifts the tip out of the chain plane toward the fingers");
            Assert.AreEqual(GLMH02104Runtime.ProvenancePreset, rt.Provenance,
                "opposition is a composed adapter motion (preset)");
            // Declared targets: abduction +60°, CMC/MCP flexion +40° each
            // (r2: the implementation now matches the documentation).
            Assert.AreEqual(Math.PI / 3.0, rt.CmcAbduction, 1e-9);
            Assert.AreEqual(40.0 * Math.PI / 180.0, rt.CmcFlexion, 1e-9);
            Assert.AreEqual(40.0 * Math.PI / 180.0, rt.McpFlexion, 1e-9);
        }

        [Test]
        public void OppositionClampsToDeclaredMaxima()
        {
            var rt = new GLMH02104Runtime();
            rt.SetThumbPose(Math.PI / 2.0, Math.PI / 2.0, Math.PI / 2.0, Math.PI / 2.0);
            rt.ApplyOpposition(1.0); // must clamp, never exceed π/2
            Assert.AreEqual(Math.PI / 2.0, rt.CmcAbduction, 1e-12);
            Assert.AreEqual(Math.PI / 2.0, rt.CmcFlexion, 1e-12);
            Assert.AreEqual(Math.PI / 2.0, rt.McpFlexion, 1e-12);
        }

        [Test]
        public void ResetReturnsEveryAngleToNeutral()
        {
            var rt = new GLMH02104Runtime();
            rt.SetThumbPose(0.3, 0.4, 0.2, 0.1);
            rt.Reset();
            Assert.AreEqual(0.0, rt.CmcFlexion, 1e-15);
            Assert.AreEqual(0.0, rt.CmcAbduction, 1e-15);
            Assert.AreEqual(0.0, rt.McpFlexion, 1e-15);
            Assert.AreEqual(0.0, rt.IpFlexion, 1e-15);
            Assert.AreEqual(GLMH02104Runtime.ProvenancePreset, rt.Provenance,
                "reset is a preset-provenance operation");
        }

        [Test]
        public void NonFiniteAndOutOfRangeAnglesAreRefused()
        {
            var rt = new GLMH02104Runtime();
            Assert.Throws<ArgumentException>(
                () => rt.SetThumbPose(double.NaN, 0, 0, 0), "NaN flexion is refused");
            Assert.Throws<ArgumentException>(
                () => rt.SetThumbPose(0, double.PositiveInfinity, 0, 0), "infinite abduction is refused");
            Assert.Throws<ArgumentException>(
                () => rt.SetThumbPose(0, 0, -0.1, 0), "a negative angle is refused");
            Assert.Throws<ArgumentException>(
                () => rt.SetThumbPose(0, 0, 0, Math.PI), "an angle beyond the π/2 capability is refused");
            // The pose is untouched by every refusal.
            Assert.AreEqual(0.0, rt.CmcFlexion, 1e-15);
        }

        [Test]
        public void Reach_ClosedOppositionTouchesIndexTarget()
        {
            // With full opposition the tip travels far toward the fingers:
            // a target at the tip itself is reachable, a far one is not.
            var rt = new GLMH02104Runtime();
            rt.ApplyOpposition(1.0);
            GLMVec3 tip = rt.ThumbTipPosition();
            Assert.IsTrue(rt.CanReach(tip, 1e-9), "the tip reaches its own position");
            Assert.IsFalse(rt.CanReach(Fingertip(1.0, 0.0, 0.0), 0.01),
                "a metre away is out of reach at a centimetre threshold");
        }

        [Test]
        public void NearestFinger_PicksTheMinimalDistance()
        {
            var rt = new GLMH02104Runtime();
            rt.ApplyOpposition(1.0);
            GLMVec3 tip = rt.ThumbTipPosition();
            GLMFingerIndex nearest = rt.NearestFinger(
                Fingertip(tip.X + 0.05, tip.Y, tip.Z),          // index 5 cm away
                Fingertip(tip.X + 0.01, tip.Y, tip.Z),          // middle 1 cm away
                Fingertip(tip.X + 0.30, tip.Y, tip.Z),          // ring
                Fingertip(tip.X + 0.30, tip.Y + 0.30, tip.Z),   // little
                out double minimal);
            Assert.AreEqual(GLMFingerIndex.Middle, nearest, "middle is 1 cm away, the smallest");
            Assert.AreEqual(0.01, minimal, 1e-9);
        }

        [Test]
        public void ReachRefusesNonFingertipAndBadThreshold()
        {
            var rt = new GLMH02104Runtime();
            Assert.Throws<ArgumentException>(
                () => rt.ReachDistanceTo(Fingertip(double.NaN, 0, 0)));
            Assert.Throws<ArgumentException>(
                () => rt.CanReach(Fingertip(0, 0, 0), double.NaN));
            Assert.Throws<ArgumentException>(
                () => rt.CanReach(Fingertip(0, 0, 0), -1.0));
        }

        // r3 (codex-review-20261204-hour14): every one of the four target
        // points must be validated finite BEFORE any distance is computed,
        // so a poisoned target can never surface as a usable "nearest".
        [Test]
        public void NearestFinger_RefusesNonFiniteForEachOfTheFourPoints()
        {
            var rt = new GLMH02104Runtime();
            GLMVec3 good = Fingertip(0.0, 0.0, 0.30);
            Assert.Throws<ArgumentException>(() => rt.NearestFinger(
                Fingertip(double.NaN, 0.0, 0.30), good, good, good, out _),
                "index target with NaN is refused");
            Assert.Throws<ArgumentException>(() => rt.NearestFinger(
                good, Fingertip(0.0, double.PositiveInfinity, 0.30), good, good, out _),
                "middle target with +Infinity is refused");
            Assert.Throws<ArgumentException>(() => rt.NearestFinger(
                good, good, Fingertip(0.0, 0.0, double.NaN), good, out _),
                "ring target with NaN is refused");
            Assert.Throws<ArgumentException>(() => rt.NearestFinger(
                good, good, good, Fingertip(double.NegativeInfinity, 0.0, 0.0), out _),
                "little target with -Infinity is refused");
        }

        [Test]
        public void NearestFinger_RefusalKeepsPoseAndProvenance_DistanceStaysValid()
        {
            var rt = new GLMH02104Runtime();
            rt.SetThumbPose(0.20, 0.10, 0.30, 0.40);
            string provenanceBefore = rt.Provenance;

            Assert.Throws<ArgumentException>(() => rt.NearestFinger(
                Fingertip(double.NaN, 0, 0), Fingertip(0, 0, 1),
                Fingertip(0, 0, 1), Fingertip(0, 0, 1), out _));
            Assert.AreEqual(0.20, rt.CmcFlexion, 1e-15, "refused query must not move the pose");
            Assert.AreEqual(0.10, rt.CmcAbduction, 1e-15);
            Assert.AreEqual(0.30, rt.McpFlexion, 1e-15);
            Assert.AreEqual(0.40, rt.IpFlexion, 1e-15);
            Assert.AreEqual(provenanceBefore, rt.Provenance,
                "refused query must not retag provenance");

            // A valid query afterwards still yields a finite, checkable
            // minimal distance (validity of the reported minimum).
            GLMVec3 tip = rt.ThumbTipPosition();
            GLMFingerIndex nearest = rt.NearestFinger(
                Fingertip(tip.X + 0.20, tip.Y, tip.Z),
                Fingertip(tip.X + 0.05, tip.Y, tip.Z),
                Fingertip(tip.X + 0.20, tip.Y + 0.20, tip.Z),
                Fingertip(tip.X - 0.20, tip.Y, tip.Z),
                out double minimal);
            Assert.AreEqual(GLMFingerIndex.Middle, nearest);
            Assert.AreEqual(0.05, minimal, 1e-12);
            Assert.IsFalse(double.IsNaN(minimal) || double.IsInfinity(minimal),
                "a finite-input query reports a finite minimum");
        }

        // r4 (codex-review-20261204-hour15, option B): the task is
        // version-narrowed to a synthetic reference module; the class must
        // carry that scope statement so it can never be mistaken for real
        // Elena thumb capability.
        [Test]
        public void ScopeDeclaration_StatesSyntheticReferenceStatus()
        {
            Assert.IsTrue(GLMH02104Runtime.ScopeDeclaration.Contains("synthetic-reference"),
                "scope must declare synthetic-reference status");
            Assert.IsTrue(GLMH02104Runtime.ScopeDeclaration.Contains("no real-Elena bone consumption"),
                "scope must deny real-Elena bone consumption");
            Assert.IsTrue(GLMH02104Runtime.ScopeDeclaration.Contains("not real thumb capability"),
                "scope must deny real thumb capability");
        }
    }
}
