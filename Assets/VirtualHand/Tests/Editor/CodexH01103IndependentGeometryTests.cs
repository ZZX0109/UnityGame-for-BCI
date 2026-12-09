using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand.H01;

namespace Neuralife.VirtualHand.Tests
{
    // Independent reviewer oracle: the fixtures and error calculation below are
    // authored outside GLM-H01-103. Only its public correction API is invoked.
    public class CodexH01103IndependentGeometryTests
    {
        static Vector3[] Bake(SkinnedMeshRenderer renderer)
        {
            var snapshot = new Mesh();
            try
            {
                renderer.BakeMesh(snapshot, true);
                return snapshot.vertices;
            }
            finally { UnityEngine.Object.DestroyImmediate(snapshot); }
        }

        static bool UsesIndexBone(BoneWeight w, bool[] isIndex)
        {
            return (w.weight0 > 0f && isIndex[w.boneIndex0]) ||
                   (w.weight1 > 0f && isIndex[w.boneIndex1]) ||
                   (w.weight2 > 0f && isIndex[w.boneIndex2]) ||
                   (w.weight3 > 0f && isIndex[w.boneIndex3]);
        }

        static double Rms(Vector3[] measured, Vector3[] reference,
            List<int> indices)
        {
            double sum = 0;
            foreach (int i in indices)
                sum += (measured[i] - reference[i]).sqrMagnitude;
            return Math.Sqrt(sum / indices.Count);
        }

        static double Radius(Vector3[] points)
        {
            Vector3 lo = points[0], hi = points[0];
            foreach (var p in points) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            return (hi - lo).magnitude;
        }

        static double SurfaceArea(Vector3[] points, int[] triangles)
        {
            double area = 0;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                var a = points[triangles[i]];
                var b = points[triangles[i + 1]];
                var c = points[triangles[i + 2]];
                area += Vector3.Cross(b - a, c - a).magnitude * 0.5;
            }
            return area;
        }

        static double MaxEdgeLengthDelta(Vector3[] a, Vector3[] b, int[] triangles)
        {
            double worst = 0;
            for (int i = 0; i < triangles.Length; i += 3)
                for (int j = 0; j < 3; j++)
                {
                    int x = triangles[i + j], y = triangles[i + (j + 1) % 3];
                    worst = Math.Max(worst, Math.Abs(
                        Vector3.Distance(a[x], a[y]) - Vector3.Distance(b[x], b[y])));
                }
            return worst;
        }

        static string FileSha256(string assetPath)
        {
            string root = Path.GetDirectoryName(Application.dataPath);
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(
                    File.ReadAllBytes(Path.Combine(root, assetPath))))
                    .Replace("-", "").ToLowerInvariant();
        }

        [TestCase("L", "rest")]
        [TestCase("L", "flexion")]
        [TestCase("L", "opposition")]
        [TestCase("L", "grasp")]
        [TestCase("R", "rest")]
        [TestCase("R", "flexion")]
        [TestCase("R", "opposition")]
        [TestCase("R", "grasp")]
        public void RealElena_CorrectorImprovesLocalIndexGeometry_WithoutGlobalShrink(
            string side, string posture)
        {
            string prefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_" + side + ".prefab";
            string expectedPrefabHash = side == "L"
                ? "5fc52c133b72ec7695ef59c9d4166f39d152a9cf84b0a6615eb94aaa172351e6"
                : "7f68d05e21cc7328574f220de51426c69f6e9be1340da19d6758cceaf36f7dbb";
            Assert.That(FileSha256(prefabPath), Is.EqualTo(expectedPrefabHash),
                "reviewer-frozen prefab asset identity");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.That(prefab, Is.Not.Null, "real Elena prefab must load");
            var hand = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            var corrected = new Mesh();
            try
            {
                var renderer = hand.GetComponentInChildren<SkinnedMeshRenderer>(true);
                Assert.That(renderer, Is.Not.Null);
                var bones = renderer.bones;
                Assert.That(bones.Length, Is.GreaterThan(20));
                var mesh = renderer.sharedMesh;
                Assert.That(mesh, Is.Not.Null);
                Assert.That(AssetDatabase.GetAssetPath(mesh),
                    Is.EqualTo("Assets/VirtualHand/Models/ElenaFF/ElenaHand_R.glb"));
                Assert.That(FileSha256(AssetDatabase.GetAssetPath(mesh)),
                    Is.EqualTo("3eb51d0b612fb4b5f3b63c9e32ac145be191abcfd38ca7d3c5cf4fe0a7ee2d58"),
                    "reviewer-frozen mesh source identity");
                Assert.That(mesh.boneWeights.Length, Is.EqualTo(mesh.vertexCount));

                var rest = new double[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                    rest[i] = bones[i] != null && bones[i].parent != null
                        ? Math.Max(0.0001, Vector3.Distance(bones[i].position,
                            bones[i].parent.position)) : 0.01;

                foreach (var bone in hand.GetComponentsInChildren<Transform>(true))
                    if (bone.name.StartsWith("index_01", StringComparison.Ordinal))
                    {
                        if (posture == "flexion") bone.localRotation = Quaternion.Euler(42f, 0f, 0f);
                        if (posture == "opposition") bone.localRotation = Quaternion.Euler(25f, 0f, 18f);
                        if (posture == "grasp") bone.localRotation = Quaternion.Euler(72f, 0f, 0f);
                    }
                var raw = Bake(renderer);

                int changedBones = 0;
                foreach (var bone in hand.GetComponentsInChildren<Transform>(true))
                    if (bone.name.StartsWith("index_02", StringComparison.Ordinal))
                    {
                        Vector3 segment = bone.position - bone.parent.position;
                        bone.position = bone.parent.position + 1.5f * segment;
                        changedBones++;
                    }
                Assert.That(changedBones, Is.GreaterThan(0));
                var defected = Bake(renderer);

                int wristSlot = Array.FindIndex(bones, b => b != null &&
                    b.name.StartsWith("hand.R.001", StringComparison.Ordinal));
                Assert.That(wristSlot, Is.GreaterThan(0));
                var readback = new GLMH01103SkinReadback(renderer, wristSlot, 1.15);
                int segments = readback.CorrectRealStretchOnMesh(
                    corrected, renderer, bones, rest, 1.15);
                Assert.That(segments, Is.GreaterThan(0));
                var repaired = corrected.vertices;
                Assert.That(repaired.Length, Is.EqualTo(raw.Length));

                var indexSlots = new bool[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                    indexSlots[i] = bones[i] != null &&
                        bones[i].name.StartsWith("index", StringComparison.Ordinal);
                var affected = new List<int>();
                var other = new List<int>();
                var weights = mesh.boneWeights;
                for (int i = 0; i < weights.Length; i++)
                    (UsesIndexBone(weights[i], indexSlots) ? affected : other).Add(i);
                Assert.That(affected.Count, Is.GreaterThan(0));
                Assert.That(other.Count, Is.GreaterThan(0));

                double before = Rms(defected, raw, affected);
                double after = Rms(repaired, raw, affected);
                double otherError = Rms(repaired, raw, other);
                double disabledError = Rms(defected, raw, affected);
                var globalShrink = new Vector3[defected.Length];
                for (int i = 0; i < defected.Length; i++)
                    globalShrink[i] = defected[i] * 0.9f;
                double shrinkOtherError = Rms(globalShrink, raw, other);
                // Reviewer-owned wrist region: the 100 mesh vertices nearest
                // the real wrist transform, excluding all index-weighted skin.
                Vector3 wristLocal = renderer.transform.InverseTransformPoint(bones[wristSlot].position);
                other.Sort((a, b) =>
                    (raw[a] - wristLocal).sqrMagnitude.CompareTo(
                        (raw[b] - wristLocal).sqrMagnitude));
                var wristRegion = other.GetRange(0, Math.Min(100, other.Count));
                double wristError = Rms(repaired, raw, wristRegion);
                double areaRatio = SurfaceArea(repaired, mesh.triangles) /
                    SurfaceArea(raw, mesh.triangles);
                double edgeDelta = MaxEdgeLengthDelta(repaired, raw, mesh.triangles);
                // Secondary topological cross-check on reviewer-supplied real
                // vertices and mask. This uses the candidate's intersection
                // census, so the independent vertex/edge/area checks above
                // remain the primary oracle.
                var intersectionFixture = new GLMH01103OracleFixtureData
                {
                    AffectedIndices = affected.ToArray(),
                    Triangles = mesh.triangles,
                };
                int rawIntersections = GLMH01103GeometryOracle.CountSelfIntersections(
                    intersectionFixture, raw, Matrix4x4.identity);
                int repairedIntersections = GLMH01103GeometryOracle.CountSelfIntersections(
                    intersectionFixture, repaired, Matrix4x4.identity);

                TestContext.WriteLine("{0}/{1}: prefab={2} mesh={3} " +
                    "vertices={4} affected={5} other={6} correctedSegments={7} " +
                    "before={8:R} after={9:R} other={10:R} " +
                    "disabled={11:R} globalShrinkOther={12:R} wrist={13:R} areaRatio={14:R} edgeDelta={15:R} intersections={16}/{17}",
                    side, posture, prefabPath,
                    AssetDatabase.GetAssetPath(mesh), mesh.vertexCount,
                    affected.Count, other.Count, segments, before, after,
                    otherError, disabledError, shrinkOtherError, wristError, areaRatio,
                    edgeDelta, rawIntersections, repairedIntersections);
                Assert.That(before, Is.GreaterThan(0.001));
                Assert.That(after, Is.LessThan(before * 0.25));
                Assert.That(otherError, Is.LessThan(0.0005));
                Assert.That(disabledError, Is.GreaterThan(after * 4));
                Assert.That(shrinkOtherError, Is.GreaterThan(otherError * 10));
                Assert.That(wristRegion.Count, Is.EqualTo(100));
                Assert.That(wristError, Is.LessThan(0.0005));
                Assert.That(areaRatio, Is.InRange(0.95, 1.05));
                Assert.That(edgeDelta, Is.LessThan(0.0005));
                Assert.That(rawIntersections, Is.GreaterThan(0),
                    "real mesh must enter the intersection census");
                Assert.That(repairedIntersections, Is.EqualTo(rawIntersections));
                Assert.That(Radius(repaired) / Radius(raw),
                    Is.InRange(0.95, 1.05), "global hand size must be preserved");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(corrected);
                UnityEngine.Object.DestroyImmediate(hand);
            }
        }
    }
}
