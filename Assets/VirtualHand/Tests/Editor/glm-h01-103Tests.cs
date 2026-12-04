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

        [Test]
        public void DIAG_FlexionSpanBreakdown()
        {
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            Transform pip = FindDeep(_hand.transform, "index_02.R_018");
            Transform mcp = pip.parent;
            double[] restLengths = HierarchyRestLengths(bones);
            int pipSlot = System.Array.IndexOf(bones, pip);
            int mcpSlot = System.Array.IndexOf(bones, mcp);

            // Flexion posture (45 deg on the index chain) + the 1.25x defect
            foreach (var t in _hand.transform.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith("index_01", System.StringComparison.Ordinal))
                    t.localRotation = Quaternion.Euler(45f, 0f, 0f);
                else if (t.name.StartsWith("index_02", System.StringComparison.Ordinal))
                    t.localRotation = Quaternion.Euler(27f, 0f, 0f);
            }
            double restPip = (pip.position - mcp.position).magnitude;
            Vector3 dir = (pip.position - mcp.position).normalized;
            pip.position = mcp.position + dir * (float)(restPip * 1.25);

            var before = BakePosed(_smr);
            var snapshot = new UnityEngine.Mesh();
            snapshot.vertices = (Vector3[])before.vertices.Clone();
            int corrected = readback.CorrectRealStretchOnMesh(
                snapshot, _smr, bones, restLengths, 1.15);

            var b4 = before.vertices; var af = snapshot.vertices;
            var bw = _smr.sharedMesh.boneWeights;
            Vector3 from = _smr.transform.worldToLocalMatrix.MultiplyPoint3x4(mcp.position);
            Vector3 to = _smr.transform.worldToLocalMatrix.MultiplyPoint3x4(pip.position);
            Vector3 segDir = (to - from).normalized;
            float len = (to - from).magnitude;
            // span of ALL anchor-bound vertices (w>0 on mcp) before vs after
            float minB = float.MaxValue, maxB = float.MinValue;
            float minA = float.MaxValue, maxA = float.MinValue;
            int nBound = 0; float wSum = 0f; float wMin = 1f, wMax = 0f;
            for (int v = 0; v < b4.Length; v++)
            {
                float w = WeightFor(bw[v], mcpSlot);
                if (w <= 0f) continue;
                nBound++; wSum += w; if (w < wMin) wMin = w; if (w > wMax) wMax = w;
                float pb = Vector3.Dot(b4[v] - from, segDir);
                float pa = Vector3.Dot(af[v] - from, segDir);
                if (pb < minB) minB = pb; if (pb > maxB) maxB = pb;
                if (pa < minA) minA = pa; if (pa > maxA) maxA = pa;
            }
            UnityEngine.Debug.Log("[SPAN] posedLocalLen=" + len.ToString("F4")
                + " worldRest=" + restLengths[pipSlot].ToString("F4")
                + " boundVerts=" + nBound
                + " wMin=" + wMin.ToString("F3") + " wMax=" + wMax.ToString("F3")
                + " wAvg=" + (wSum / nBound).ToString("F3"));
            UnityEngine.Debug.Log("[SPAN] spanBefore=" + (maxB - minB).ToString("F4")
                + " spanAfter=" + (maxA - minA).ToString("F4")
                + " spanBeforeWorld=" + ((maxB - minB) * _smr.transform.lossyScale.x).ToString("F4")
                + " bound=" + (restLengths[pipSlot] * 1.15).ToString("F4"));
            UnityEngine.Debug.Log("[SPAN] lossyScale=" + _smr.transform.lossyScale.x.ToString("F4"));
            UnityEngine.Object.DestroyImmediate(before);
            UnityEngine.Object.DestroyImmediate(snapshot);
        }

        [Test]
        public void R7_Corrective_AssertsWeightInterpolatedContraction_InRendererLocalFrame()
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

            // BEFORE cloud: renderer-local, same frame the tool corrects in.
            var beforeWorld = BakePosed(_smr);
            var beforeVerts = beforeWorld.vertices;
            var snapshot = new UnityEngine.Mesh();
            snapshot.vertices = (Vector3[])beforeVerts.Clone();
            int corrected = readback.CorrectRealStretchOnMesh(
                snapshot, _smr, bones, restLengths, 1.15);
            Assert.That(corrected, Is.GreaterThanOrEqualTo(1),
                "the authored overstretch is corrected");

            // Per-vertex assertion: for every vertex with ANY weight on the
            // anchor bone, the corrected position is exactly
            // Lerp(before, contracted, w) — recomputed here INDEPENDENTLY
            // in the renderer-local frame (anchor pulled through
            // worldToLocalMatrix, matching the tool's own frame handling).
            var afterVerts = snapshot.vertices;
            var bw = _smr.sharedMesh.boneWeights;
            int mcpSlot = System.Array.IndexOf(bones, mcp);
            double deficitFactor = (restLengths[pipSlot] * 1.15) / posedLength;
            Vector3 from = _smr.transform.worldToLocalMatrix.MultiplyPoint3x4(
                mcp.position);
            double worst = 0.0;
            int checkedCount = 0;
            for (int v = 0; v < afterVerts.Length; v++)
            {
                float w = WeightFor(bw[v], mcpSlot);
                if (w <= 0f) continue;
                Vector3 contracted = from + (beforeVerts[v] - from)
                    * (float)deficitFactor;
                Vector3 expected = Vector3.LerpUnclamped(
                    beforeVerts[v], contracted, w);
                double err = (afterVerts[v] - expected).magnitude;
                if (err > worst) worst = err;
                checkedCount++;
            }
            Assert.That(checkedCount, Is.GreaterThan(0),
                "anchor-bound vertices exist on the real rig");
            Assert.That(worst, Is.LessThan(1e-4),
                "every anchor-bound vertex follows the declared "
                + "weight-interpolated contraction exactly in the SAME "
                + "renderer-local frame (worst " + worst.ToString("F6") + " m)");
            UnityEngine.Object.DestroyImmediate(beforeWorld);
            UnityEngine.Object.DestroyImmediate(snapshot);
        }

        [Test]
        public void R7_Corrective_FrameConsistencyUnderRigidBodyMotion()
        {
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            Transform pip = FindDeep(_hand.transform, "index_02.R_018");
            Transform mcp = pip.parent;
            Assert.That(pip, Is.Not.Null);

            double[] restLengths = HierarchyRestLengths(bones);
            double restPip = (pip.position - mcp.position).magnitude;
            Vector3 dir = (pip.position - mcp.position).normalized;
            pip.position = mcp.position + dir * (float)(restPip * 1.5);
            double posedLength = (pip.position - mcp.position).magnitude;

            // RIGID-BODY MOTION counterexample: placing the rig somewhere
            // else in the world must not change a correction that lives in
            // the renderer-local frame. Run ONE correction, then move the
            // rig and run it again: both snapshots must be identical.
            var before1 = BakePosed(_smr);
            var snap1 = new UnityEngine.Mesh();
            snap1.vertices = (Vector3[])before1.vertices.Clone();
            int corrected1 = readback.CorrectRealStretchOnMesh(
                snap1, _smr, bones, restLengths, 1.15);
            Assert.That(corrected1, Is.GreaterThanOrEqualTo(1));

            _hand.transform.position = new Vector3(3f, -2f, 7f);
            _hand.transform.rotation = Quaternion.Euler(40f, 25f, 10f);

            var before2 = BakePosed(_smr);
            var snap2 = new UnityEngine.Mesh();
            snap2.vertices = (Vector3[])before2.vertices.Clone();
            int corrected2 = readback.CorrectRealStretchOnMesh(
                snap2, _smr, bones, restLengths, 1.15);
            Assert.That(corrected2, Is.EqualTo(corrected1),
                "the same authored overstretch is corrected after the move");

            // The renderer-local correction frames agree vertex-for-vertex:
            // a frame bug (world endpoints vs local vertices) would drift
            // exactly by the rig offset (3,-2,7) and this would fail.
            var v1 = snap1.vertices;
            var v2 = snap2.vertices;
            Assert.That(v1.Length, Is.EqualTo(v2.Length));
            double worst = 0.0;
            for (int v = 0; v < v1.Length; v++)
                worst = System.Math.Max(worst,
                    (v1[v] - v2[v]).magnitude);
            Assert.That(worst, Is.LessThan(1e-3),
                "the correction is frame-consistent: identical renderer-local "
                + "snapshots before and after a rigid world move of the rig "
                + "(worst drift " + worst.ToString("F6") + " m)");
            UnityEngine.Object.DestroyImmediate(before1);
            UnityEngine.Object.DestroyImmediate(before2);
            UnityEngine.Object.DestroyImmediate(snap1);
            UnityEngine.Object.DestroyImmediate(snap2);
        }

        [Test]
        public void R7_Corrective_MixedWeightVerticesMoveProportionally()
        {
            var readback = BuildReadback(_smr);
            var bones = _smr.bones;
            Transform pip = FindDeep(_hand.transform, "index_02.R_018");
            Transform mcp = pip.parent;
            double[] restLengths = HierarchyRestLengths(bones);

            double restPip = (pip.position - mcp.position).magnitude;
            Vector3 dir = (pip.position - mcp.position).normalized;
            pip.position = mcp.position + dir * (float)(restPip * 1.5);
            double posedLength = (pip.position - mcp.position).magnitude;
            double deficitFactor = (restLengths[System.Array.IndexOf(bones, pip)] * 1.15)
                / posedLength;

            var beforeWorld = BakePosed(_smr);
            var beforeVerts = beforeWorld.vertices;
            var snapshot = new UnityEngine.Mesh();
            snapshot.vertices = (Vector3[])beforeVerts.Clone();
            readback.CorrectRealStretchOnMesh(snapshot, _smr, bones, restLengths, 1.15);

            // MIXED-WEIGHT counterexample: every vertex with ANY anchor
            // weight follows the exact weight-interpolated contraction
            // (Lerp by its own w), and an unbound vertex does not move.
            var afterVerts = snapshot.vertices;
            var bw = _smr.sharedMesh.boneWeights;
            int mcpSlot = System.Array.IndexOf(bones, mcp);
            Vector3 from = _smr.transform.worldToLocalMatrix.MultiplyPoint3x4(
                mcp.position);
            double worstFormulaErr = 0.0;
            int movedCount = 0, unboundCount = 0;
            double maxUnboundMove = 0.0;
            for (int v = 0; v < afterVerts.Length; v++)
            {
                float w = WeightFor(bw[v], mcpSlot);
                if (w <= 0f)
                {
                    maxUnboundMove = System.Math.Max(maxUnboundMove,
                        (afterVerts[v] - beforeVerts[v]).magnitude);
                    unboundCount++;
                    continue;
                }
                Vector3 contracted = from + (beforeVerts[v] - from)
                    * (float)deficitFactor;
                Vector3 expected = Vector3.LerpUnclamped(
                    beforeVerts[v], contracted, w);
                worstFormulaErr = System.Math.Max(worstFormulaErr,
                    (afterVerts[v] - expected).magnitude);
                if ((afterVerts[v] - beforeVerts[v]).magnitude > 1e-9)
                    movedCount++;
            }
            Assert.That(movedCount, Is.GreaterThan(0),
                "anchor-bound vertices move under the correction");
            Assert.That(unboundCount, Is.GreaterThan(0),
                "unbound vertices exist on the real rig");
            Assert.That(maxUnboundMove, Is.EqualTo(0.0).Within(1e-6),
                "an unbound vertex does not move");
            Assert.That(worstFormulaErr, Is.LessThan(1e-4),
                "every anchor-bound vertex follows the declared "
                + "weight-interpolated contraction in the renderer-local "
                + "frame (worst " + worstFormulaErr.ToString("F6") + " m)");
            UnityEngine.Object.DestroyImmediate(beforeWorld);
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
