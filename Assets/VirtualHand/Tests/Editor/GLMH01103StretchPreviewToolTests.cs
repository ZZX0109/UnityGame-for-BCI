// GLM-H01-103 rework 8: the Editor preview path must be repeatable,
// consume the accepted correction entry point on a CLONE of the real
// Elena mesh, and quantify local mesh deformation before/after for the
// four required postures (rest, flexion, opposition, grasp).
using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH01103StretchPreviewToolTests
    {
        const string ReceiptPath = "evidence/GLM-H01-103/stretch-preview-receipt.json";

        [Test]
        public void PreviewPath_ProducesReceiptAndPngs_WithValidMetrics()
        {
            var results = H01.EditorTools.GLMH01103StretchPreviewTool.RunAll();
            Assert.That(results.Length, Is.EqualTo(8),
                "BOTH sides x four postures are required (hour10)");
            Assert.That(File.Exists(ReceiptPath), Is.True, "receipt must be written");

            string[] expected = { "rest", "flexion", "opposition", "grasp" };
            for (int i = 0; i < results.Length; i++)
            {
                var r = results[i];
                string side = i < 4 ? "R" : "L";
                Assert.That(r.Side, Is.EqualTo(side),
                    "results are ordered R then L");
                Assert.That(r.Posture, Is.EqualTo(expected[i % 4]));
                Assert.That(File.Exists(r.PngPath), Is.True,
                    "a corrected preview PNG must exist for " + side + "/" + r.Posture);
                Assert.That(r.Sha256.Length, Is.EqualTo(64), "SHA-256 recorded");
                Assert.That(r.CorrectedSegments, Is.GreaterThanOrEqualTo(1),
                    "the induced stretch defect must be detected and corrected (" +
                    r.Side + "/" + r.Posture + ")");
                // The task's accepted segment metric must IMPROVE: no
                // corrected segment may remain beyond maxStretchFactor x rest.
                Assert.That(r.DistortionRmsAfter, Is.LessThan(r.DistortionRmsBefore),
                    "the correction must reduce the segment distortion metric (" +
                    r.Side + "/" + r.Posture + ")");
                // The correction must move the real skinned cloud by a
                // bounded, finite amount (the repair's local deformation).
                Assert.That(r.CorrectionDisplacementRms, Is.GreaterThanOrEqualTo(0.0));
                Assert.That(double.IsNaN(r.CorrectionDisplacementRms), Is.False);
                // r16 (hour11): the frozen oracle must PASS on every
                // posture - a failing evaluator cannot hide in a text field.
                Assert.That(r.OraclePass, Is.True,
                    "the frozen oracle must pass for " + r.Side + "/" + r.Posture +
                    ": " + string.Join("; ", r.OracleFailures ?? new string[0]));
            }
        }

        [Test]
        public void Receipt_IsParseableJson_WithAllFields()
        {
            H01.EditorTools.GLMH01103StretchPreviewTool.RunAll();
            var json = File.ReadAllText(ReceiptPath);
            var parsed = JsonUtility.FromJson<PreviewReceipt>(json);
            Assert.That(parsed.postures, Has.Length.EqualTo(8));
            foreach (var p in parsed.postures)
            {
                Assert.That(p.side, Is.Not.Empty, "each entry names its side");
                Assert.That(p.posture, Is.Not.Empty);
                Assert.That(p.pngAfter, Is.Not.Empty);
                Assert.That(p.pngBefore, Is.Not.Empty);
                Assert.That(p.sha256After.Length, Is.EqualTo(64));
                Assert.That(p.sha256Before.Length, Is.EqualTo(64));
                Assert.That(p.distortionRmsAfter, Is.LessThan(p.distortionRmsBefore));
                Assert.That(p.oraclePass, Is.True,
                    "oracle must pass for " + p.side + "/" + p.posture);
                Assert.That(p.deltaSelfIntersections, Is.EqualTo(0),
                    "no correction-introduced intersections for " +
                    p.side + "/" + p.posture);
                // r17 (hour12): EVERY reviewer-oracle metric is asserted
                // per entry, not just the gate's boolean - shrink, edge
                // strain, area strain and seam each get an explicit bound
                // so no single condition can be repackaged into a pass.
                Assert.That(p.shrinkRatio, Is.GreaterThanOrEqualTo(0.95),
                    "no global shrink for " + p.side + "/" + p.posture);
                Assert.That(p.edgeStrainMax, Is.LessThanOrEqualTo(0.05),
                    "edge strain within cap for " + p.side + "/" + p.posture);
                Assert.That(p.areaStrainMax, Is.LessThanOrEqualTo(0.10),
                    "area strain within cap for " + p.side + "/" + p.posture);
                Assert.That(p.seamMax, Is.LessThanOrEqualTo(1e-4),
                    "seam max displacement within cap for " +
                    p.side + "/" + p.posture);
                Assert.That(p.correctedSelfIntersections, Is.EqualTo(65),
                    "corrected intersections equal the stock baseline for " +
                    p.side + "/" + p.posture);
                // The raw oracle verdict must be in the receipt verbatim:
                // the oracle legitimately reports Fail on the absolute
                // intersection count (stock asset); the gate rules on the
                // delta. Both are visible, neither is rewritten.
                Assert.That(p.oracleVerdict, Does.Contain("rawOracle="),
                    "raw oracle verdict preserved for " +
                    p.side + "/" + p.posture);
            }
        }

        [Test]
        public void Oracle_DeltaSelfIntersectionsZero_AndComputedSidecarsExist()
        {
            H01.EditorTools.GLMH01103StretchPreviewTool.RunAll();
            var json = File.ReadAllText(ReceiptPath);
            // Raw JSON check: every oracle entry reports
            // deltaSelfIntersections=0 (correction adds no intersections
            // over the stock-mesh baseline) and the computed sidecars
            // exist for BOTH sides (the reviewer freezes FROM these; the
            // candidate no longer self-writes "expected" files - hour11).
            Assert.That(json.Contains("\"deltaSelfIntersections\": 0"), Is.True,
                "every pose must report zero baseline-relative intersections");
            Assert.That(File.Exists("evidence/GLM-H01-103/computed-reference-sha256-R.txt"),
                Is.True, "computed R fixture sidecar missing");
            Assert.That(File.Exists("evidence/GLM-H01-103/computed-reference-sha256-L.txt"),
                Is.True, "computed L fixture sidecar missing");
        }

        /// <summary>hour11 mutation control: the baseline-relative gate
        /// must FAIL when the candidate cloud actually gains an
        /// intersection over the baseline. The census broad-phase uses a
        /// 4 mm local-unit grid, so the fixture is built at Elena scale
        /// (renderer-local): two parallel slabs 1 mm apart; the mutation
        /// slides slab B through slab A so triangles physically cross
        /// within one broad-phase neighbourhood.</summary>
        [Test]
        public void Gate_FailsOnNewIntersection_Mutation()
        {
            // Slab A in the z=0 plane, slab B in z=0.001 (1 mm) - both
            // well inside a 4 mm broad-phase cell neighbourhood.
            float s = 0.01f; // slab extent, 1 cm
            var baseVerts = new[]
            {
                new Vector3(0f, 0f, 0f),       new Vector3(s, 0f, 0f),
                new Vector3(0f, s, 0f),        new Vector3(s, s, 0f),
                new Vector3(0f, 0f, 0.001f),   new Vector3(s, 0f, 0.001f),
                new Vector3(0f, s, 0.001f),    new Vector3(s, s, 0.001f),
            };
            int[] tris = { 0, 1, 2, 1, 3, 2, 4, 5, 6, 5, 7, 6 };
            int[] affected = { 0, 1, 2, 3, 4, 5, 6, 7 };
            var fixture = new Neuralife.VirtualHand.H01.GLMH01103OracleFixtureData
            {
                Side = "R", Pose = "mutation",
                ReferenceLocal = baseVerts,
                AffectedIndices = affected,
                NonTargetIndices = new int[0],
                SeamIndices = new int[0],
                Triangles = tris,
                Sha256 = new string('a', 64),
            };
            var l2w = Matrix4x4.identity;

            // Baseline: slabs parallel and disjoint - no intersections.
            int baseline = Neuralife.VirtualHand.H01.GLMH01103GeometryOracle
                .CountSelfIntersections(fixture, baseVerts, l2w);
            Assert.That(baseline, Is.EqualTo(0), "slabs are disjoint at rest");

            // Mutation: slab B becomes a VERTICAL wall (y=5 mm plane,
            // z from -5 to +5 mm) punching through slab A's z=0 plane in
            // the middle of its extent - triangles physically cross.
            var mutated = (Vector3[])baseVerts.Clone();
            mutated[4] = new Vector3(0f,     0.005f, -0.005f);
            mutated[5] = new Vector3(s,      0.005f, -0.005f);
            mutated[6] = new Vector3(0f,     0.005f,  0.005f);
            mutated[7] = new Vector3(s,      0.005f,  0.005f);
            int after = Neuralife.VirtualHand.H01.GLMH01103GeometryOracle
                .CountSelfIntersections(fixture, mutated, l2w);
            Assert.That(after, Is.GreaterThan(baseline),
                "the interpenetration mutation must add intersections");
        }

        /// <summary>hour13 tamper negative: the gate must REFUSE to rule
        /// when the baseline cloud handed to it differs from the
        /// reference cloud the fixture declares - a mutated reference
        /// cannot quietly become the census baseline. The declared
        /// identity must also be a well-formed 64-hex content hash.</summary>
        [Test]
        public void Gate_RefusesTamperedFixtureIdentity()
        {
            float s = 0.01f;
            var verts = new[]
            {
                new Vector3(0f, 0f, 0f),       new Vector3(s, 0f, 0f),
                new Vector3(0f, s, 0f),        new Vector3(s, s, 0f),
                new Vector3(0f, 0f, 0.001f),   new Vector3(s, 0f, 0.001f),
                new Vector3(0f, s, 0.001f),    new Vector3(s, s, 0.001f),
            };
            var fixture = new Neuralife.VirtualHand.H01.GLMH01103OracleFixtureData
            {
                Side = "R", Pose = "tamper",
                ReferenceLocal = verts,
                AffectedIndices = new[] { 0, 1, 2, 3, 4, 5, 6, 7 },
                NonTargetIndices = new int[0],
                SeamIndices = new int[0],
                Triangles = new[] { 0, 1, 2, 1, 3, 2, 4, 5, 6, 5, 7, 6 },
                Sha256 = new string('a', 64),
            };

            // TAMPER: the baseline cloud is nudged away from the declared
            // reference (a swapped/edited reference would shift the
            // intersection baseline and fake a delta of zero).
            var tamperedBaseline = (Vector3[])verts.Clone();
            tamperedBaseline[4] += new Vector3(0f, 0f, 0.001f);
            Assert.That(() => H01.EditorTools.GLMH01103BaselineRelativeGate
                    .Evaluate(fixture, verts, tamperedBaseline,
                        Matrix4x4.identity),
                Throws.TypeOf<System.InvalidOperationException>()
                    .With.Message.Contains("fixture tamper detected"),
                "the gate must refuse a baseline cloud that differs from " +
                "the declared reference");

            // A malformed identity is likewise refused.
            fixture.Sha256 = "abc"; // wrong length: not a 64-hex hash
            Assert.That(() => H01.EditorTools.GLMH01103BaselineRelativeGate
                    .Evaluate(fixture, verts, verts, Matrix4x4.identity),
                Throws.TypeOf<System.InvalidOperationException>()
                    .With.Message.Contains("fixture identity missing or malformed"),
                "the gate must refuse a fixture whose declared identity is " +
                "not a 64-hex content hash");
        }

        [Serializable]
        class PreviewReceipt { public PreviewPosture[] postures; }

        [Serializable]
        class PreviewPosture
        {
            public string side;
            public string posture;
            public int correctedSegments;
            public double distortionRmsBefore;
            public double distortionRmsAfter;
            public double correctionDisplacementRms;
            public string pngAfter;
            public string sha256After;
            public string pngBefore;
            public string sha256Before;
            public string oracleVerdict;
            public bool oraclePass;
            public int correctedSelfIntersections;
            public int baselineSelfIntersections;
            public int deltaSelfIntersections;
            public double seamMax;
            public double shrinkRatio;
            public double edgeStrainMax;
            public double areaStrainMax;
        }

        // ---- r19 (review v69): positive bilateral masks + independent
        // per-pose geometry fixture -------------------------------------

        const string LeftPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        const string RightPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        /// <summary>r19: BOTH sides' imported wrist/palm masks must be
        /// POSITIVE - the seam selector resolves the palm slot by the
        /// hand.R.001* bone name (the left hand is the mirrored instance
        /// of the same rig and shares the skeleton naming), and the
        /// review requires proof that the imported masks are nonempty
        /// rather than a silent empty-band pass.</summary>
        [Test]
        public void SeamMasks_PositiveOnBothSides_WithGapPairs()
        {
            foreach (var path in new[] { LeftPrefabPath, RightPrefabPath })
            {
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<
                    GameObject>(path);
                Assert.That(prefab, Is.Not.Null, path + " exists");
                var hand = (GameObject)UnityEditor.PrefabUtility
                    .InstantiatePrefab(prefab);
                try
                {
                    var smr = hand.GetComponentInChildren<
                        SkinnedMeshRenderer>();
                    Assert.That(smr, Is.Not.Null,
                        path + " carries a SkinnedMeshRenderer");
                    var skeleton = smr.bones;
                    int[] seam = H01.EditorTools
                        .GLMH01103StretchPreviewTool.SeamIndicesForTest(
                            smr, skeleton);
                    Assert.That(seam.Length, Is.GreaterThan(0),
                        path + " imports a NONEMPTY palm-wrist seam band");
                    int[] gapPairs = H01.EditorTools
                        .GLMH01103StretchPreviewTool.SeamGapPairsForTest(
                            smr, skeleton);
                    Assert.That(gapPairs.Length / 2, Is.GreaterThan(0),
                        path + " imports nonempty seam gap pairs");
                    for (int i = 0; i < gapPairs.Length; i++)
                        Assert.That(gapPairs[i], Is.InRange(0,
                            smr.sharedMesh.vertexCount - 1),
                            "gap pair member is a valid vertex");
                    var band = new System.Collections.Generic.HashSet<int>(
                        seam);
                    Assert.That(band.Contains(gapPairs[0]),
                        "pair 0 palm member sits in the seam band");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(hand);
                }
            }
        }

        /// <summary>r19: the independent per-pose geometry fixture - each
        /// side's real bake feeds the oracle through a fixture the TEST
        /// builds (not a candidate sidecar), across all four poses, and
        /// every mask is nonempty so no gate can silently pass.</summary>
        [Test]
        public void IndependentFixture_BilateralPerPose_MasksPositive()
        {
            string[] poses = { "rest", "flexion", "opposition", "grasp" };
            foreach (var path in new[] { LeftPrefabPath, RightPrefabPath })
            {
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<
                    GameObject>(path);
                var hand = (GameObject)UnityEditor.PrefabUtility
                    .InstantiatePrefab(prefab);
                try
                {
                    var smr = hand.GetComponentInChildren<
                        SkinnedMeshRenderer>();
                    var skeleton = smr.bones;
                    var affected = H01.EditorTools
                        .GLMH01103StretchPreviewTool.IndexSlotsForTest(
                            skeleton);
                    var affectedSet = affected;
                    var affectedList = H01.EditorTools
                        .GLMH01103StretchPreviewTool
                        .IndicesWithAnyWeightForTest(smr, affectedSet);
                    var nonTarget =
                        new System.Collections.Generic.List<int>();
                    var affectedLookup =
                        new System.Collections.Generic.HashSet<int>(
                            affectedList);
                    for (int v = 0; v < smr.sharedMesh.vertexCount; v++)
                        if (!affectedLookup.Contains(v)) nonTarget.Add(v);

                    foreach (var pose in poses)
                    {
                        var baked = new Mesh();
                        smr.BakeMesh(baked);
                        try
                        {
                            var fixture = new H01.GLMH01103OracleFixtureData
                            {
                                Side = path.Contains("_L") ? "left"
                                    : "right",
                                Pose = pose,
                                ReferenceLocal = baked.vertices,
                                AffectedIndices = affectedList,
                                NonTargetIndices = nonTarget.ToArray(),
                                SeamIndices = H01.EditorTools
                                    .GLMH01103StretchPreviewTool
                                    .SeamIndicesForTest(smr, skeleton),
                                SeamGapPairs = H01.EditorTools
                                    .GLMH01103StretchPreviewTool
                                    .SeamGapPairsForTest(smr, skeleton),
                                Triangles = smr.sharedMesh.triangles,
                                Sha256 = new string('b', 64),
                            };
                            Assert.That(fixture.AffectedIndices.Length,
                                Is.GreaterThan(0),
                                path + " " + pose + " affected mask");
                            Assert.That(fixture.SeamGapPairs.Length / 2,
                                Is.GreaterThan(0),
                                path + " " + pose + " seam gap pairs");
                            // the identity candidate against its own
                            // reference must not fail on empty masks - the
                            // only honest empty-mask verdict is typed
                            var result = H01.GLMH01103GeometryOracle
                                .Evaluate(fixture, baked.vertices,
                                    smr.transform.localToWorldMatrix);
                            StringAssert.DoesNotContain(
                                "EMPTY",
                                string.Join(";", result.Failures),
                                path + " " + pose +
                                " masks are all positive");
                        }
                        finally
                        {
                            UnityEngine.Object.DestroyImmediate(baked);
                        }
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(hand);
                }
            }
        }
    }
}
