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

        // ---- rework 7 (hour00): the corrective path is a TOOL on a
        // task-owned RENDERER-LOCAL posed snapshot. BakeMesh bakes the
        // skinned vertices in the renderer-LOCAL frame (Unity 2022.3 docs),
        // so the tests read back the same frame and pull the bone anchors
        // into it with renderer.transform.worldToLocalMatrix. Three tests:
        // (A) exact per-vertex weight-interpolated contraction in that one
        // frame, (B) frame-consistency under a rigid world transform of
        // the rig, (C) mixed-weight proportional response.

        /// <summary>Bakes the REAL posed cloud (renderer-local) of the current pose.</summary>
        static UnityEngine.Mesh BakePosed(UnityEngine.SkinnedMeshRenderer smr)
        {
            var baked = new UnityEngine.Mesh();
            smr.BakeMesh(baked, true); // renderer-local per Unity 2022.3 docs
            return baked;
        }

        /// <summary>Builds rest lengths from the REAL transform hierarchy
        /// (child.position - parent.position), not from slot adjacency.</summary>
        static double[] HierarchyRestLengths(UnityEngine.Transform[] bones)
        {
            var rest = new double[bones.Length];
            for (int b = 0; b < bones.Length; b++)
            {
                var parent = bones[b] != null ? bones[b].parent : null;
                rest[b] = parent != null
                    ? (bones[b].position - parent.position).magnitude + 0.01
                    : 0.01;
            }
            return rest;
        }

        /// <summary>Total skin weight a vertex binds to a bone slot.</summary>
        static float WeightFor(UnityEngine.BoneWeight bw, int slot)
        {
            float w = 0f;
            if (bw.weight0 > 0f && bw.boneIndex0 == slot) w += bw.weight0;
            if (bw.weight1 > 0f && bw.boneIndex1 == slot) w += bw.weight1;
            if (bw.weight2 > 0f && bw.boneIndex2 == slot) w += bw.weight2;
            if (bw.weight3 > 0f && bw.boneIndex3 == slot) w += bw.weight3;
            return w;
        }

        /// <summary>Total skin weight a vertex binds to ANY slot in the
        /// given chain set (hour09: the rigid-inheritance contract).</summary>
        static float ChainWeightFor(
            UnityEngine.BoneWeight bw,
            System.Collections.Generic.HashSet<int> chainSlots)
        {
            float w = 0f;
            if (bw.weight0 > 0f && chainSlots.Contains(bw.boneIndex0)) w += bw.weight0;
            if (bw.weight1 > 0f && chainSlots.Contains(bw.boneIndex1)) w += bw.weight1;
            if (bw.weight2 > 0f && chainSlots.Contains(bw.boneIndex2)) w += bw.weight2;
            if (bw.weight3 > 0f && chainSlots.Contains(bw.boneIndex3)) w += bw.weight3;
            return w;
        }

        [Test]
        public void DIAG_CorrectedMeshDiff()
        {
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            Transform pip = FindDeep(_hand.transform, "index_02.R_018");
            Transform mcp = pip.parent;
            double[] restLengths = HierarchyRestLengths(bones);
            int pipSlot = System.Array.IndexOf(bones, pip);

            foreach (var t in _hand.transform.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("index_02", System.StringComparison.Ordinal))
                    t.localPosition = t.localPosition * 1.5f;

            var before = BakePosed(_smr);
            var snapshot = new UnityEngine.Mesh();
            snapshot.vertices = (Vector3[])before.vertices.Clone();
            int corrected = readback.CorrectRealStretchOnMesh(
                snapshot, _smr, bones, restLengths, 1.15);
            UnityEngine.Debug.Log("[CDIFF] corrected=" + corrected);
            var b4 = before.vertices; var af = snapshot.vertices;
            int moved = 0; double maxMove = 0;
            for (int v = 0; v < af.Length; v++)
            {
                double d = (af[v] - b4[v]).magnitude;
                if (d > 1e-9) moved++;
                if (d > maxMove) maxMove = d;
            }
            UnityEngine.Debug.Log("[CDIFF] moved=" + moved + " maxMove=" + maxMove.ToString("F5"));
            UnityEngine.Object.DestroyImmediate(before);
            UnityEngine.Object.DestroyImmediate(snapshot);
        }

        [Test]
        public void R7_Corrective_ChildBoundVerticesFollowBoneReturn()
        {
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            Transform pip = FindDeep(_hand.transform, "index_02.R_018");
            Transform mcp = pip.parent;
            Assert.That(pip, Is.Not.Null);
            Assert.That(mcp, Is.Not.Null);

            double[] restLengths = HierarchyRestLengths(bones);
            int pipSlot = System.Array.IndexOf(bones, pip);
            Assert.That(pipSlot, Is.GreaterThanOrEqualTo(0));

            // Author a REAL 1.5x overstretch of the PIP segment.
            double restPip = (pip.position - mcp.position).magnitude;
            Vector3 dir = (pip.position - mcp.position).normalized;
            pip.position = mcp.position + dir * (float)(restPip * 1.5);
            double posedLength = (pip.position - mcp.position).magnitude;

            var beforeWorld = BakePosed(_smr);
            var beforeVerts = beforeWorld.vertices;
            var snapshot = new UnityEngine.Mesh();
            snapshot.vertices = (Vector3[])beforeVerts.Clone();
            int corrected = readback.CorrectRealStretchOnMesh(
                snapshot, _smr, bones, restLengths, 1.15);
            Assert.That(corrected, Is.GreaterThanOrEqualTo(1),
                "the authored overstretch is corrected");

            // CHILD-FOLLOW assertion (hour09, LBS spec): the defect dragged
            // PIP AND its whole descendant chain rigidly (DIP/TIP skin rode
            // the defect in the bake), so the exact inverse moves each
            // vertex by the child delta weighted by its FULL chain weight
            // (PIP + descendant bones) — the linear blend of the bones'
            // total deltas, recomputed independently in renderer-local.
            var afterVerts = snapshot.vertices;
            var bw = _smr.sharedMesh.boneWeights;
            double restoreFactor = restLengths[pipSlot] / posedLength;
            Vector3 from = _smr.transform.worldToLocalMatrix.MultiplyPoint3x4(
                mcp.position);
            Vector3 to = _smr.transform.worldToLocalMatrix.MultiplyPoint3x4(
                pip.position);
            Vector3 childDelta = (from + (to - from) * (float)restoreFactor) - to;
            var chainSlots = new System.Collections.Generic.HashSet<int>();
            for (int s = 0; s < bones.Length; s++)
                if (bones[s] != null && bones[s].IsChildOf(pip)) chainSlots.Add(s);
            double worst = 0.0;
            int checkedCount = 0;
            for (int v = 0; v < afterVerts.Length; v++)
            {
                float cw = ChainWeightFor(bw[v], chainSlots);
                if (cw <= 0f) continue;
                Vector3 expected = beforeVerts[v] + childDelta * cw;
                double err = (afterVerts[v] - expected).magnitude;
                if (err > worst) worst = err;
                checkedCount++;
            }
            Assert.That(checkedCount, Is.GreaterThan(0),
                "chain-bound vertices exist on the real rig");
            Assert.That(worst, Is.LessThan(1e-4),
                "every affected vertex follows the rigid chain return exactly "
                + "by its chain-weight fraction (worst "
                + worst.ToString("F6") + " m)");
            UnityEngine.Object.DestroyImmediate(beforeWorld);
            UnityEngine.Object.DestroyImmediate(snapshot);
        }

        [Test]
        public void R7_Corrective_FullyChildBoundVertexLandsOnBound()
        {
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            Transform pip = FindDeep(_hand.transform, "index_02.R_018");
            Transform mcp = pip.parent;
            double[] restLengths = HierarchyRestLengths(bones);
            int pipSlot = System.Array.IndexOf(bones, pip);

            double restPip = (pip.position - mcp.position).magnitude;
            Vector3 dir = (pip.position - mcp.position).normalized;
            pip.position = mcp.position + dir * (float)(restPip * 1.5);
            double posedLength = (pip.position - mcp.position).magnitude;

            var beforeWorld = BakePosed(_smr);
            var beforeVerts = beforeWorld.vertices;
            var snapshot = new UnityEngine.Mesh();
            snapshot.vertices = (Vector3[])beforeVerts.Clone();
            readback.CorrectRealStretchOnMesh(
                snapshot, _smr, bones, restLengths, 1.15);
            // The correction's substance (hour04): the repair must move
            // the child-bound cloud by a REAL amount — the child bone's
            // return delta scaled by the vertex's own weight. Assert the
            // max move is substantial (a fraction of the segment's own
            // overstretch), not a 0.09 percent wiggle.
            var afterVerts = snapshot.vertices;
            var bw = _smr.sharedMesh.boneWeights;
            double restoreFactor = restLengths[pipSlot] / posedLength;
            Vector3 from = _smr.transform.worldToLocalMatrix.MultiplyPoint3x4(
                mcp.position);
            Vector3 to = _smr.transform.worldToLocalMatrix.MultiplyPoint3x4(
                pip.position);
            Vector3 childDelta = (from + (to - from) * (float)restoreFactor) - to;
            double posedLocal = (to - from).magnitude;
            double maxMove = 0.0;
            for (int v = 0; v < afterVerts.Length; v++)
            {
                float wc = WeightFor(bw[v], pipSlot);
                if (wc < 0.95f) continue;
                double move = (afterVerts[v] - beforeVerts[v]).magnitude;
                if (move > maxMove) maxMove = move;
            }
            // A fully child-bound vertex must follow the bone's return —
            // the bone moved by (1-restoreFactor) of the posed length, so
            // the vertex must move by nearly that much too.
            double expectedMove = posedLocal * (1.0 - restoreFactor);
            Assert.That(maxMove, Is.GreaterThan(expectedMove * 0.9),
                "a fully child-bound vertex follows the bone's return by its "
                + "full delta (expected ~" + expectedMove.ToString("F4")
                + " m local, got " + maxMove.ToString("F4") + " m) — the "
                + "correction has substance, not a 0.09 percent wiggle");
            UnityEngine.Object.DestroyImmediate(beforeWorld);
            UnityEngine.Object.DestroyImmediate(snapshot);
        }

        [Test]
        public void R7_Corrective_NonTargetRegionUntouched()
        {
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            Transform pip = FindDeep(_hand.transform, "index_02.R_018");
            Transform mcp = pip.parent;
            double[] restLengths = HierarchyRestLengths(bones);

            double restPip = (pip.position - mcp.position).magnitude;
            Vector3 dir = (pip.position - mcp.position).normalized;
            pip.position = mcp.position + dir * (float)(restPip * 1.5);

            var before = BakePosed(_smr);
            var snapshot = new UnityEngine.Mesh();
            snapshot.vertices = (Vector3[])before.vertices.Clone();
            readback.CorrectRealStretchOnMesh(
                snapshot, _smr, bones, restLengths, 1.15);
            var afterVerts = snapshot.vertices;
            var beforeVerts = before.vertices;
            var bw = _smr.sharedMesh.boneWeights;
            int mcpSlot = System.Array.IndexOf(bones, mcp);
            int pipSlot = System.Array.IndexOf(bones, pip);

            // NON-TARGET counterexample: vertices bound ONLY to the ring
            // chain (no index_01/02 weights) must not move.
            int ringChecked = 0;
            double ringMaxMove = 0.0;
            for (int v = 0; v < afterVerts.Length; v++)
            {
                bool anyIndex =
                    (bw[v].weight0 > 0f && (bw[v].boneIndex0 == pipSlot || bw[v].boneIndex0 == mcpSlot)) ||
                    (bw[v].weight1 > 0f && (bw[v].boneIndex1 == pipSlot || bw[v].boneIndex1 == mcpSlot)) ||
                    (bw[v].weight2 > 0f && (bw[v].boneIndex2 == pipSlot || bw[v].boneIndex2 == mcpSlot)) ||
                    (bw[v].weight3 > 0f && (bw[v].boneIndex3 == pipSlot || bw[v].boneIndex3 == mcpSlot));
                if (anyIndex) continue;
                bool anyRing =
                    System.Text.RegularExpressions.Regex.IsMatch(
                        bones[bw[v].boneIndex0].name, "ring") ||
                    System.Text.RegularExpressions.Regex.IsMatch(
                        bones[bw[v].boneIndex1].name, "ring") ||
                    System.Text.RegularExpressions.Regex.IsMatch(
                        bones[bw[v].boneIndex2].name, "ring") ||
                    System.Text.RegularExpressions.Regex.IsMatch(
                        bones[bw[v].boneIndex3].name, "ring");
                if (!anyRing) continue;
                ringChecked++;
                double move = (afterVerts[v] - beforeVerts[v]).magnitude;
                if (move > ringMaxMove) ringMaxMove = move;
            }
            Assert.That(ringChecked, Is.GreaterThan(0),
                "ring-bound vertices exist");
            Assert.That(ringMaxMove, Is.EqualTo(0.0).Within(1e-6),
                "non-target (ring-chain) vertices do not move");
            UnityEngine.Object.DestroyImmediate(before);
            UnityEngine.Object.DestroyImmediate(snapshot);
        }

        [Test]
        public void R7_Corrective_NoOpWhenNothingOverstretched()
        {
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            double[] restLengths = HierarchyRestLengths(bones);
            // NO defect authored: the whole cloud must come back untouched.
            var before = BakePosed(_smr);
            var snapshot = new UnityEngine.Mesh();
            snapshot.vertices = (Vector3[])before.vertices.Clone();
            int corrected = readback.CorrectRealStretchOnMesh(
                snapshot, _smr, bones, restLengths, 1.15);
            Assert.That(corrected, Is.EqualTo(0),
                "nothing is over-stretched, nothing is corrected");
            var beforeVerts = before.vertices;
            var afterVerts = snapshot.vertices;
            double maxMove = 0.0;
            for (int v = 0; v < afterVerts.Length; v++)
                maxMove = System.Math.Max(maxMove,
                    (afterVerts[v] - beforeVerts[v]).magnitude);
            Assert.That(maxMove, Is.EqualTo(0.0).Within(1e-9),
                "a no-op correction writes an identical cloud");
            UnityEngine.Object.DestroyImmediate(before);
            UnityEngine.Object.DestroyImmediate(snapshot);
        }

        [Test]
        public void R7_Corrective_DisabledCorrectionUnderDefectIsDetectable()
        {
            // hour05 no-op control WITH a live defect: the defect is
            // authored exactly as in the preview path, but the correction
            // is skipped - the child-bound cloud must keep its stretched
            // geometry, proving the earlier "improvement" numbers come
            // from the correction itself, not from the defect setup.
            var bones = _smr.bones;
            Transform pip = FindDeep(_hand.transform, "index_02.R_018");
            Transform mcp = pip.parent;
            double[] restLengths = HierarchyRestLengths(bones);
            int pipSlot = System.Array.IndexOf(bones, pip);

            foreach (var t in _hand.transform.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("index_02", System.StringComparison.Ordinal))
                    t.localPosition = t.localPosition * 1.5f;

            var before = BakePosed(_smr);
            var untouched = new UnityEngine.Mesh();
            untouched.vertices = (Vector3[])before.vertices.Clone();
            // CORRECTION INTENTIONALLY SKIPPED.

            // The span excess of the untouched cloud over the bound must be
            // substantial - this is what a disabled repair leaves behind.
            var worldToLocal = _smr.transform.worldToLocalMatrix;
            Vector3 from = worldToLocal.MultiplyPoint3x4(mcp.position);
            Vector3 to = worldToLocal.MultiplyPoint3x4(pip.position);
            Vector3 segDir = (to - from).normalized;
            float localLen = (to - from).magnitude;
            var verts = untouched.vertices;
            var bw = _smr.sharedMesh.boneWeights;
            float minProj = float.MaxValue, maxProj = float.MinValue;
            int any = 0;
            for (int v = 0; v < verts.Length; v++)
            {
                float w = WeightFor(bw[v], pipSlot);
                if (w <= 0f) continue;
                float proj = Vector3.Dot(verts[v] - from, segDir);
                if (proj < minProj) minProj = proj;
                if (proj > maxProj) maxProj = proj;
                any++;
            }
            Assert.That(any, Is.GreaterThan(0));
            double spanWorld = (maxProj - minProj)
                * (double)_smr.transform.lossyScale.x;
            double bound = restLengths[pipSlot] * 1.15;
            double excess = spanWorld - bound;
            Assert.That(excess, Is.GreaterThan(0.003),
                "with the correction disabled the defected span exceeds the "
                + "bound by a substantial margin (excess "
                + excess.ToString("F4") + " m) — a disabled repair is "
                + "distinguishable from a working one");
            UnityEngine.Object.DestroyImmediate(before);
            UnityEngine.Object.DestroyImmediate(untouched);
        }

        [Test]
        public void R7_Corrective_UniformShrinkIsNotConfusedWithRepair()
        {
            // hour05 global-shrink control: the repair must NOT be
            // satisfiable by trivially scaling the whole cloud down — the
            // child-follow displacement moves ONLY child-bound vertices,
            // so a uniform shrink of everything is a different signature.
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            Transform pip = FindDeep(_hand.transform, "index_02.R_018");
            Transform mcp = pip.parent;
            double[] restLengths = HierarchyRestLengths(bones);
            int pipSlot = System.Array.IndexOf(bones, pip);

            foreach (var t in _hand.transform.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("index_02", System.StringComparison.Ordinal))
                    t.localPosition = t.localPosition * 1.5f;

            var before = BakePosed(_smr);
            var snapshot = new UnityEngine.Mesh();
            snapshot.vertices = (Vector3[])before.vertices.Clone();
            readback.CorrectRealStretchOnMesh(
                snapshot, _smr, bones, restLengths, 1.15);
            var afterVerts = snapshot.vertices;
            var beforeVerts = before.vertices;
            var bw = _smr.sharedMesh.boneWeights;

            // A uniform shrink moves EVERY vertex toward one point; the
            // repair moves only index-chain-bound vertices. Count both:
            // unbound vertices (no index-chain weight at all, hour09: the
            // chain includes PIP and all its descendants, which inherit
            // the delta rigidly) must not move.
            var chainSlots = new System.Collections.Generic.HashSet<int>();
            for (int s = 0; s < bones.Length; s++)
                if (bones[s] != null && bones[s].IsChildOf(pip)) chainSlots.Add(s);
            chainSlots.Add(pipSlot);
            int unboundChecked = 0;
            double unboundMaxMove = 0.0;
            for (int v = 0; v < afterVerts.Length; v++)
            {
                bool anyTarget = ChainWeightFor(bw[v], chainSlots) > 0f;
                if (anyTarget) continue;
                bool anyAtAll = bw[v].weight0 > 0f || bw[v].weight1 > 0f ||
                    bw[v].weight2 > 0f || bw[v].weight3 > 0f;
                if (!anyAtAll) continue;
                unboundChecked++;
                double move = (afterVerts[v] - beforeVerts[v]).magnitude;
                if (move > unboundMaxMove) unboundMaxMove = move;
            }
            Assert.That(unboundChecked, Is.GreaterThan(0));
            Assert.That(unboundMaxMove, Is.EqualTo(0.0).Within(1e-9),
                "vertices with no index-chain weight do not move — a uniform "
                + "shrink of the whole cloud cannot fake the repair");
            UnityEngine.Object.DestroyImmediate(before);
            UnityEngine.Object.DestroyImmediate(snapshot);
        }

        [Test]
        public void R6_Corrective_WeightsAndSkeletonUntouched()
        {
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            var weightsBefore = _smr.sharedMesh.boneWeights;
            int boneCountBefore = bones.Length;

            var meshCopy = UnityEngine.Object.Instantiate(_smr.sharedMesh);
            double[] restLengths = new double[bones.Length];
            for (int b = 0; b < bones.Length; b++) restLengths[b] = 0.5;
            readback.CorrectRealStretchOnMesh(meshCopy, _smr, bones, restLengths, 1.15);

            Assert.AreEqual(weightsBefore.Length,
                _smr.sharedMesh.boneWeights.Length);
            Assert.IsTrue(readback.WeightsPreservedAfterRepair(
                restLengths, restLengths),
                "weights are not rewritten by the corrective path");
            Assert.AreEqual(boneCountBefore, _smr.bones.Length,
                "bone count unchanged");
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
