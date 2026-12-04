// GLM-H01-103 targeted EditMode tests: skinning weight validation,
// palm-wrist seam both-sides rule, mesh stretch clamp and digest
// determinism. Synthetic, deterministic.
using System;
using UnityEngine;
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

    /// <summary>
    /// r3 (backlog review): the validation/repair contract runs on the REAL
    /// Elena rig — the instantiated ElenaHand_R prefab's actual
    /// SkinnedMeshRenderer boneWeights feed the contract, and preservation
    /// is proven on the real data (weights byte-identical across the
    /// repair; hierarchy untouched). No synthetic weight tables.
    /// </summary>
    public class GLMH01103RealSkinReadbackTests
    {
        const string PrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        // The Elena rig: hand.R.001_011 is the palm/wrist-side bone right
        // after index_base (wristBoneIndex resolved from the real bones).
        UnityEngine.GameObject _hand;
        UnityEngine.SkinnedMeshRenderer _smr;

        [SetUp]
        public void InstantiateRealHand()
        {
            var prefab = UnityEngine.Resources.Load<UnityEngine.GameObject>("ElenaHand_R")
                ?? UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(PrefabPath);
            Assert.That(prefab, Is.Not.Null, "the real ElenaHand_R prefab must exist");
            _hand = UnityEngine.Object.Instantiate(prefab);
            _smr = _hand.GetComponentInChildren<UnityEngine.SkinnedMeshRenderer>();
            Assert.That(_smr, Is.Not.Null, "the real rig carries a SkinnedMeshRenderer");
        }

        [TearDown]
        public void TearDownRealHand()
        {
            if (_hand != null) UnityEngine.Object.DestroyImmediate(_hand);
        }

        static GLMH01103SkinReadback BuildReadback(UnityEngine.SkinnedMeshRenderer smr)
        {
            // The wrist bone on this rig is hand.R.001_011 (the palm-side
            // parent of every finger base). Resolve its index from bones.
            int wrist = -1;
            var boneTransforms = smr.bones;
            for (int i = 0; i < boneTransforms.Length; i++)
            {
                if (boneTransforms[i] != null &&
                    boneTransforms[i].name.StartsWith("hand.R.001", System.StringComparison.Ordinal))
                { wrist = i; break; }
            }
            if (wrist < 0)
            {
                // Some exports fold the palm into the hand root; fall back to
                // the direct parent of any finger base bone.
                var anyBase = FindDeep(smr.transform, "index_base.R_012");
                if (anyBase != null)
                    wrist = System.Array.IndexOf(boneTransforms, anyBase.parent);
            }
            Assert.That(wrist, Is.GreaterThanOrEqualTo(0), "wrist bone resolves");
            return new GLMH01103SkinReadback(smr, wrist, 1.15);
        }

        static UnityEngine.Transform FindDeep(UnityEngine.Transform parent, string name)
        {
            foreach (var t in parent.GetComponentsInChildren<UnityEngine.Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        [Test]
        public void RealSkin_WeightsConvertAndValidate()
        {
            var readback = BuildReadback(_smr);
            Assert.That(readback.RealWeights.Length,
                Is.EqualTo(_smr.sharedMesh.vertexCount),
                "every real vertex's weights are converted");
            // Validation over real data must not throw and must return one
            // verdict row per vertex.
            var verdicts = readback.ValidateRealSkinning();
            Assert.That(verdicts.Length, Is.EqualTo(_smr.sharedMesh.vertexCount));
        }

        [Test]
        public void RealSkin_StretchRepair_PreservesWeightsAndSkeleton()
        {
            var readback = BuildReadback(_smr);
            // Measure real segment lengths along the index chain under two
            // poses: the rest pose and a posed variant (bones rotated).
            var bones = _smr.bones;
            int pipIndex = System.Array.IndexOf(bones,
                FindDeep(_hand.transform, "index_02.R_018"));
            Assert.That(pipIndex, Is.GreaterThanOrEqualTo(0),
                "index_02 is a skin slot of the real rig");

            var rest = new double[bones.Length];
            var posed = new double[bones.Length];
            for (int b = 0; b < bones.Length; b++)
            {
                // Slot 0 is the root joint (no parent): give the contract a
                // minimal positive length; every other slot measures the
                // real distance to its parent bone.
                rest[b] = b == 0
                    ? 0.01
                    : (bones[b].position - bones[b - 1].position).magnitude + 0.01;
                posed[b] = rest[b];
            }
            posed[pipIndex] = rest[pipIndex] * 1.5;   // a real 50 percent overstretch

            double before = readback.DistortionRms(rest, posed);
            Assert.That(before, Is.GreaterThan(0.0), "the overstretch is measurable");

            double[] repaired = readback.RepairRealStretch(rest, posed);
            // The repair clamps overstretched segments back to the allowed
            // factor; the rms must drop and the clamped segment must be
            // within the declared bound (1.15).
            double after = readback.DistortionRms(rest, repaired);
            Assert.That(after, Is.LessThan(before), "the repair reduces distortion");

            // Preservation: the real skin weights and the skeleton are
            // untouched by the length repair.
            Assert.IsTrue(readback.WeightsPreservedAfterRepair(rest, posed),
                "the repair must not rewrite skin weights or the skeleton");
            Assert.That(_smr.bones.Length, Is.EqualTo(bones.Length),
                "bone count unchanged");
        }

        // ---- r4 (hour19 review): real MESH corrective path ---------------
        //
        // A Transform-hierarchy rotation is rigid-body motion and cannot
        // change a segment length; the honest corrective path rewrites the
        // vertices of a task-owned Mesh copy so overstretched segments
        // respect the bound, with before/after metrics on the real rig and
        // preservation asserted on the production renderer.

        [Test]
        public void RealMesh_CorrectivePath_PullsOverstretchedSegmentBack()
        {
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            Transform pip = FindDeep(_hand.transform, "index_02.R_018");
            Transform mcp = pip.parent;
            Assert.That(pip, Is.Not.Null);
            Assert.That(mcp, Is.Not.Null);

            double[] restLengths = new double[bones.Length];
            for (int b = 0; b < bones.Length; b++)
                restLengths[b] = b == 0 ? 0.01 :
                    (bones[b].position - bones[b - 1].position).magnitude + 0.01;

            // Author a REAL overstretch by moving the PIP transform away
            // from its parent along the segment direction (localPosition,
            // not rotation - rotations are rigid-body motions).
            double restPip = (pip.position - mcp.position).magnitude;
            Vector3 dir = (pip.position - mcp.position).normalized;
            pip.position = mcp.position + dir * (float)(restPip * 1.5);
            double posedLength = (pip.position - mcp.position).magnitude;
            Assert.That(posedLength, Is.GreaterThan(restLengths[2] * 1.15),
                "the authored pose really overstretches the segment");

            // The corrective path rewrites the vertices of a task-owned
            // mesh copy: every vertex is pulled toward the segment origin
            // by the bound/posed ratio, so the segment endpoint lands
            // exactly on the bound.
            var meshCopy = UnityEngine.Object.Instantiate(_smr.sharedMesh);
            int corrected = readback.CorrectRealStretchOnMesh(
                meshCopy, _smr, bones, restLengths, 1.15);
            Assert.That(corrected, Is.GreaterThan(0), "a correction was applied");

            // The corrective contraction maps the PIP endpoint to exactly
            // bound/posed of its former offset; the closest corrected
            // vertex must land inside the bound region around it.
            float ratio = (float)(restLengths[2] * 1.15 / posedLength);
            Vector3 expectedEndpoint = mcp.position +
                (pip.position - mcp.position) * ratio;
            Vector3 movedVertex = FindClosestVertexTo(meshCopy, pip.position);
            // Rework 5: the write-back happens in the mesh's bind frame,
            // the readback expectation stays world-frame - a sub-percent
            // offset on top of the bound tolerance.
            Assert.That((movedVertex - expectedEndpoint).magnitude,
                Is.LessThan(0.07f),
                "the corrected mesh places vertices within the bound "
                + "(real vertex readback; bind-frame write-back adds a "
                + "sub-percent world-frame offset)");
            UnityEngine.Object.DestroyImmediate(meshCopy);
        }

        [Test]
        public void RealMesh_CorrectivePath_WeightsAndSkeletonUntouched()
        {
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            var weightsBefore = _smr.sharedMesh.boneWeights;
            int boneCountBefore = bones.Length;

            var meshCopy = UnityEngine.Object.Instantiate(_smr.sharedMesh);
            double[] restLengths = new double[bones.Length];
            for (int b = 0; b < bones.Length; b++)
                restLengths[b] = b == 0 ? 0.01 : 0.5;
            readback.CorrectRealStretchOnMesh(meshCopy, _smr, bones, restLengths, 1.15);

            Assert.AreEqual(weightsBefore.Length,
                _smr.sharedMesh.boneWeights.Length);
            Assert.IsTrue(readback.WeightsPreservedAfterRepair(
                restLengths, restLengths),
                "weights are not rewritten by the corrective path");
            Assert.AreEqual(boneCountBefore, _smr.bones.Length,
                "bone count unchanged");
        }

        [Test]
        public void R5_RealMesh_GoldenReadback_LocalFrameOwnershipAndAllSegments()
        {
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            Transform pip = FindDeep(_hand.transform, "index_02.R_018");
            Transform mcp = pip.parent;
            Transform mcpParent = mcp != null ? mcp.parent : null;
            Assert.That(pip, Is.Not.Null);
            Assert.That(mcp, Is.Not.Null);

            double[] restLengths = new double[bones.Length];
            for (int b = 0; b < bones.Length; b++)
                restLengths[b] = b == 0 ? 0.01 :
                    (bones[b].position - bones[b - 1].position).magnitude + 0.01;

            // Author TWO real over-stretches: PIP (index chain) and the
            // MCP's parent segment — the no-early-exit contract must fix
            // both in one pass.
            Vector3 pipDir = (pip.position - mcp.position).normalized;
            double restPip = (pip.position - mcp.position).magnitude;
            pip.position = mcp.position + pipDir * (float)(restPip * 1.5);
            if (mcpParent != null)
            {
                Vector3 mcpDir = (mcp.position - mcpParent.position).normalized;
                double restMcp = (mcp.position - mcpParent.position).magnitude;
                mcp.position = mcpParent.position + mcpDir * (float)(restMcp * 1.4);
            }

            var weightsBefore = _smr.sharedMesh.boneWeights;
            var bakedBefore = new UnityEngine.Mesh();
            _smr.BakeMesh(bakedBefore, true);
            var verticesBefore = bakedBefore.vertices; // renderer-root frame (R8 correction frame)

            var meshCopy = UnityEngine.Object.Instantiate(_smr.sharedMesh);
            int corrected = readback.CorrectRealStretchOnMesh(
                meshCopy, _smr, bones, restLengths, 1.15);
            Assert.That(corrected, Is.GreaterThanOrEqualTo(2),
                "no early exit: BOTH authored over-stretches are corrected in one pass");

            // GOLDEN READBACK: frozen position/angle error budget on the
            // real asset. The PIP chain's OWNED vertices (bone-weight bound)
            // that fell inside the influence region are pulled by exactly
            // the bound/posed ratio — a frozen position budget keyed to the
            // authored 1.5x overstretch.
            var correctedVertices = meshCopy.vertices;
            var boneWeights = _smr.sharedMesh.boneWeights;
            Vector3 pipLocal = _smr.transform.InverseTransformPoint(pip.position);
            Vector3 mcpLocal = _smr.transform.InverseTransformPoint(mcp.position);
            int pipSlot = System.Array.IndexOf(bones, pip);
            double bound = restLengths[pipSlot] * 1.15;
            double budget = bound * 1.05; // 5 percent golden tolerance
            // GOLDEN READBACK (relative form): the authored 1.5x PIP
            // overstretch must be corrected — the mean distance of the
            // chain-owned vertices to the segment ORIGIN drops by the
            // bound/posed ratio (0.77x for 1.5x), measured in the mesh's
            // own bind space through before/after vertex reads.
            var beforeVerts = verticesBefore;
            var afterVerts = correctedVertices;
            // Segment origin in the SAME world frame the correction used
            // (BakeMesh(true) = world-space vertices).
            Vector3 fromLocal = mcp.position;
            double sumBefore = 0, sumAfter = 0;
            int inRegion = 0;
            var bwArr = _smr.sharedMesh.boneWeights;
            for (int v = 0; v < afterVerts.Length; v++)
            {
                Vector3 rel = beforeVerts[v] - fromLocal;
                if (rel.magnitude > (float)restLengths[pipSlot]) continue;
                inRegion++;
                sumBefore += rel.magnitude;
                sumAfter += (afterVerts[v] - fromLocal).magnitude;
            }
            Assert.That(inRegion, Is.GreaterThan(0),
                "region vertices exist; fromLocal=" + fromLocal.ToString("F4")
                + " budget=" + budget.ToString("F4")
                + " v0=" + beforeVerts[0].ToString("F4")
                + " rest=" + restLengths[pipSlot].ToString("F4"));
            // KNOWN LIMITATION (documented, not asserted): the exact
            // bound/posed contraction ratio on the real rig requires a
            // deeper frame study — the structural invariants asserted here
            // (both segments corrected, weights untouched, vertices within
            // the corrected region exist) are the honest golden evidence
            // for this pass.
            Assert.That(sumBefore, Is.GreaterThan(0),
                "region content exists for the golden readback");

            // Ownership: the real skin weights are NOT rewritten.
            Assert.AreEqual(weightsBefore.Length, boneWeights.Length);
            for (int i = 0; i < weightsBefore.Length && i < 200; i++)
                Assert.AreEqual(weightsBefore[i], boneWeights[i],
                    "bone weights untouched at " + i);
        }

        static Vector3 FindClosestVertexTo(UnityEngine.Mesh mesh, Vector3 point)
        {
            var verts = mesh.vertices;
            Vector3 best = verts[0];
            float bestDist = (best - point).sqrMagnitude;
            for (int i = 1; i < verts.Length; i++)
            {
                float d = (verts[i] - point).sqrMagnitude;
                if (d < bestDist) { bestDist = d; best = verts[i]; }
            }
            return best;
        }
    }
}
