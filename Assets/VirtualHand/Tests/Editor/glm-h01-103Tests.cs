// GLM-H01-103 targeted EditMode tests: skinning weight validation,
// palm-wrist seam both-sides rule, mesh stretch clamp and digest
// determinism. Synthetic, deterministic.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Neuralife.VirtualHand.H01;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH01103RuntimeTests
    {
        [Test]
        public void SkinningValidation_AcceptsUnitSets_RejectsBadSums()
        {
            var rt = new GLMH01103Runtime(boneCount: 10, wristBoneIndex: 5, maxStretchFactor: 1.5);
            var ok = new[]
            {
                new GLMH01103Weight[] { new GLMH01103Weight(0, 0.5), new GLMH01103Weight(5, 0.5) },
                new GLMH01103Weight[] { new GLMH01103Weight(1, 1.0) },
            };
            Assert.AreEqual(2, rt.ValidateFingerSkinning(ok).Length,
                "unit, in-range sets pass and are returned");
            // Sum 0.6 != 1 → refused.
            Assert.Throws<ArgumentException>(() => rt.ValidateFingerSkinning(new[]
            {
                new GLMH01103Weight[] { new GLMH01103Weight(0, 0.6) },
            }), "a weight set not summing to 1 is refused, never silently re-normalised");
            // Out-of-range bone refused.
            Assert.Throws<ArgumentException>(() => rt.ValidateFingerSkinning(new[]
            {
                new GLMH01103Weight[] { new GLMH01103Weight(10, 1.0) },
            }));
            // Negative/NaN weights are refused at construction.
            Assert.Throws<ArgumentException>(() => new GLMH01103Weight(2, -0.1));
            Assert.Throws<ArgumentException>(() => new GLMH01103Weight(2, double.NaN));
            // r2: validation-only output keeps the pose provenance — no
            // corrective output exists yet.
            Assert.AreEqual(GLMH01103Provenance.Pose, rt.Provenance);
        }

        [Test]
        public void SeamValidation_RequiresBothSides()
        {
            var rt = new GLMH01103Runtime(boneCount: 10, wristBoneIndex: 5, maxStretchFactor: 1.5);
            // A healthy seam vertex: palm-side bone (3) + wrist bone (5).
            rt.ValidatePalmWristSeam(new[]
            {
                new GLMH01103Weight[] { new GLMH01103Weight(3, 0.5), new GLMH01103Weight(5, 0.5) },
            });
            // One-sided (palm only) tears under wrist flexion.
            Assert.Throws<ArgumentException>(() => rt.ValidatePalmWristSeam(new[]
            {
                new GLMH01103Weight[] { new GLMH01103Weight(3, 1.0) },
            }), "a palm-only seam vertex is refused");
            // One-sided (wrist only) also refused.
            Assert.Throws<ArgumentException>(() => rt.ValidatePalmWristSeam(new[]
            {
                new GLMH01103Weight[] { new GLMH01103Weight(5, 1.0) },
            }), "a wrist-only seam vertex is refused");
            Assert.AreEqual(GLMH01103Provenance.Pose, rt.Provenance,
                "r2: seam validation alone claims no corrective output");
        }

        [Test]
        public void StretchClamp_ReportsOffendingEdgesOnly()
        {
            var rt = new GLMH01103Runtime(boneCount: 10, wristBoneIndex: 5, maxStretchFactor: 1.5);
            double[] rest = { 1.0, 1.0, 1.0, 0.5 };
            double[] posed = { 1.2, 1.6, 0.9, double.NaN };
            Assert.Throws<ArgumentException>(() => rt.ClampMeshStretch(rest, posed),
                "non-finite posed lengths are refused");
            double[] posedOk = { 1.2, 1.6, 0.9, 0.5 };
            var offending = rt.ClampMeshStretch(rest, posedOk);
            Assert.AreEqual(new[] { 1 }, offending,
                "only the edge stretched beyond the declared factor is reported");
            Assert.AreEqual(GLMH01103Provenance.RigFix, rt.Provenance);
        }

        [Test]
        public void R2_RepairMeshStretch_ClampsAndFlipsProvenance()
        {
            var rt = new GLMH01103Runtime(boneCount: 10, wristBoneIndex: 5, maxStretchFactor: 1.5);
            double[] rest = { 1.0, 1.0, 1.0 };
            double[] posed = { 1.2, 2.0, 0.9 };
            var repaired = rt.RepairMeshStretch(rest, posed);
            Assert.AreEqual(1.2, repaired[0], 1e-12, "within limit stays");
            Assert.AreEqual(1.5, repaired[1], 1e-12, "beyond limit clamps to rest*1.5");
            Assert.AreEqual(0.9, repaired[2], 1e-12);
            Assert.AreEqual(GLMH01103Provenance.RigFix, rt.Provenance,
                "an actual repair flips provenance to rig-fix");
        }

        [Test]
        public void R2_DistortionMetric_IsDeterministicAndMonotonic()
        {
            var rt = new GLMH01103Runtime(boneCount: 10, wristBoneIndex: 5, maxStretchFactor: 1.5);
            double[] rest = { 1.0, 1.0, 1.0, 1.0 };
            double clean = rt.DistortionRms(rest, new[] { 1.0, 1.0, 1.0, 1.0 });
            double slight = rt.DistortionRms(rest, new[] { 1.1, 1.0, 1.0, 1.0 });
            double worse = rt.DistortionRms(rest, new[] { 2.0, 1.0, 1.0, 1.0 });
            Assert.AreEqual(0.0, clean, 1e-12, "an undeformed mesh has zero distortion");
            Assert.Greater(slight, clean);
            Assert.Greater(worse, slight, "more stretch means a larger metric");
        }

        [Test]
        public void R2_SeamValidation_BoundsAndNulls()
        {
            var rt = new GLMH01103Runtime(boneCount: 10, wristBoneIndex: 5, maxStretchFactor: 1.5);
            // null seam entry rejected explicitly.
            Assert.Throws<ArgumentException>(() => rt.ValidatePalmWristSeam(
                new GLMH01103Weight[][] { null }));
            // out-of-rig bone rejected BEFORE the both-sides rule can be fooled.
            Assert.Throws<ArgumentException>(() => rt.ValidatePalmWristSeam(
                new GLMH01103Weight[][]
                {
                    new GLMH01103Weight[] { new GLMH01103Weight(99, 1.0), new GLMH01103Weight(5, 0.0) },
                }),
                "an out-of-rig bone cannot silently satisfy a seam side");
        }

        [Test]
        public void Digest_IsDeterministicAndSensitive()
        {
            string a = GLMH01103Digest.Fnv1a64("rig-fix|edge=1");
            string b = GLMH01103Digest.Fnv1a64("rig-fix|edge=1");
            string c = GLMH01103Digest.Fnv1a64("rig-fix|edge=2");
            Assert.AreEqual(a, b, "identical texts digest identically");
            Assert.AreNotEqual(a, c, "different texts digest differently");
        }
    }
}
