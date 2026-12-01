using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Neuralife.VirtualHand.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H01-151 targeted EditMode tests: the real prefab export is
    /// deterministic and 100% traceable to renderer bone indices, and two
    /// synthetic fixtures (missing bone, altered bind) prove the matching
    /// logic catches divergence. No asset is modified.
    /// </summary>
    public class ElenaBindPoseInventoryExporterTests
    {
        private const string LeftPrefabPath = ElenaBindPoseInventoryExporter.LeftPrefabPath;
        private const string RightPrefabPath = ElenaBindPoseInventoryExporter.RightPrefabPath;

        [Test]
        public void Export_BothRealPrefabs_AccountedWithGuidsAndSortedPaths()
        {
            ElenaBindPoseInventoryExporter.ExportResult result =
                ElenaBindPoseInventoryExporter.ExportFromPrefabs(LeftPrefabPath, RightPrefabPath);

            Assert.AreEqual(2, result.Hands.Count, "both hands must be exported");
            Assert.AreEqual("left", result.Hands[0].Side);
            Assert.AreEqual("right", result.Hands[1].Side);
            Assert.IsFalse(string.IsNullOrEmpty(result.Hands[0].AssetGuid), "left prefab GUID required");
            Assert.IsFalse(string.IsNullOrEmpty(result.Hands[1].AssetGuid), "right prefab GUID required");
            Assert.AreNotEqual(result.Hands[0].AssetGuid, result.Hands[1].AssetGuid,
                "the two sides must reference their own prefab assets");

            foreach (ElenaBindPoseInventoryExporter.HandRecord hand in result.Hands)
            {
                Assert.IsFalse(string.IsNullOrEmpty(hand.DependencyHash));
                Assert.IsFalse(string.IsNullOrEmpty(hand.UnityVersion));
                Assert.Greater(hand.RendererBindings.Count, 0);
                for (int i = 1; i < hand.Bones.Count; i++)
                {
                    int order = string.CompareOrdinal(hand.Bones[i - 1].Path, hand.Bones[i].Path);
                    Assert.LessOrEqual(order, 0,
                        "records must be sorted by path (traversal-independent)");
                }
                foreach (ElenaBindPoseInventoryExporter.BoneRecord bone in hand.Bones)
                {
                    Assert.AreEqual(16, bone.LocalMatrixRowMajor.Length);
                    Assert.AreEqual(16, bone.WorldMatrixRowMajor.Length);
                    float[] q = bone.LocalRotationXyzw;
                    float norm = Mathf.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
                    Assert.AreEqual(1f, norm, 1e-5f);
                    Assert.GreaterOrEqual(q[3], 0f, "q/-q representative must be whole-quaternion canonical");
                }
            }
        }

        [Test]
        public void Export_RealPrefabs_AllResolvableBindPosesTracedToRendererIndices()
        {
            ElenaBindPoseInventoryExporter.ExportResult result =
                ElenaBindPoseInventoryExporter.ExportFromPrefabs(LeftPrefabPath, RightPrefabPath);

            foreach (ElenaBindPoseInventoryExporter.HandRecord hand in result.Hands)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(hand.PrefabPath);
                Assert.IsNotNull(prefab);
                GameObject instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
                try
                {
                    // Every path that appears in any renderer's bones array must
                    // have a bind matrix traceable to a renderer index.
                    var expected = new Dictionary<string, int>();
                    foreach (SkinnedMeshRenderer renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        Mesh mesh = renderer.sharedMesh;
                        if (mesh == null) continue;
                        Transform[] bones = renderer.bones;
                        for (int i = 0; i < Mathf.Min(bones.Length, mesh.bindposes.Length); i++)
                        {
                            if (bones[i] == null) continue;
                            string path = RelativePath(instance.transform, bones[i]);
                            expected[path] = i;
                        }
                    }
                    Assert.Greater(expected.Count, 0, "fixture sanity: renderers must reference bones");

                    int traced = 0;
                    var byPath = new Dictionary<string, ElenaBindPoseInventoryExporter.BoneRecord>();
                    foreach (ElenaBindPoseInventoryExporter.BoneRecord record in hand.Bones)
                        byPath[record.Path] = record;

                    foreach (var pair in expected)
                    {
                        Assert.IsTrue(byPath.TryGetValue(pair.Key, out var record),
                            $"renderer bone {pair.Key} must exist in the inventory");
                        Assert.IsNotNull(record.BindPoseRowMajor,
                            $"bone {pair.Key} must carry a bind matrix");
                        Assert.IsTrue(record.BindPoseRendererIndex.HasValue);
                        Assert.AreEqual(pair.Value, record.BindPoseRendererIndex.Value,
                            $"bind matrix of {pair.Key} must trace to renderer bone index");
                        traced++;
                    }
                    Assert.AreEqual(expected.Count, traced,
                        "100% of resolvable bind poses must trace to renderer indices");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(instance);
                }
            }
        }

        [Test]
        public void Export_RepeatedRunsAreByteIdentical()
        {
            ElenaBindPoseInventoryExporter.ExportResult first =
                ElenaBindPoseInventoryExporter.ExportFromPrefabs(LeftPrefabPath, RightPrefabPath);
            ElenaBindPoseInventoryExporter.ExportResult second =
                ElenaBindPoseInventoryExporter.ExportFromPrefabs(LeftPrefabPath, RightPrefabPath);

            string a = ElenaBindPoseInventoryExporter.ToDeterministicJson(first);
            string b = ElenaBindPoseInventoryExporter.ToDeterministicJson(second);

            Assert.AreEqual(Sha256(a), Sha256(b),
                "two repeated exports from the same imported assets must have identical SHA-256");
            Assert.IsFalse(string.IsNullOrEmpty(a));
        }

        [Test]
        public void Export_RendererBindingsRetainEveryRendererIndexAndMeshIdentity()
        {
            var result = ElenaBindPoseInventoryExporter.ExportFromPrefabs(LeftPrefabPath, RightPrefabPath);
            foreach (var hand in result.Hands)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(hand.PrefabPath);
                GameObject instance = UnityEngine.Object.Instantiate(prefab);
                try
                {
                    int expected = 0;
                    foreach (SkinnedMeshRenderer renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (renderer.sharedMesh == null) continue;
                        expected += Mathf.Min(renderer.bones.Length, renderer.sharedMesh.bindposes.Length);
                    }
                    Assert.AreEqual(expected, hand.RendererBindings.Count);
                    foreach (var binding in hand.RendererBindings)
                    {
                        Assert.IsFalse(string.IsNullOrEmpty(binding.RendererPath));
                        Assert.IsFalse(string.IsNullOrEmpty(binding.MeshName));
                        Assert.IsFalse(string.IsNullOrEmpty(binding.BonePath));
                        Assert.AreEqual(16, binding.BindPoseRowMajor.Length);
                    }
                }
                finally { UnityEngine.Object.DestroyImmediate(instance); }
            }
        }

        [Test]
        public void Fixture_MissingBone_TransformWithoutRendererReferenceGetsNullBind()
        {
            GameObject root = new GameObject("rig");
            GameObject boneA = new GameObject("BoneA");
            boneA.transform.SetParent(root.transform);
            GameObject boneB = new GameObject("BoneB");
            boneB.transform.SetParent(root.transform);
            boneB.transform.localPosition = new Vector3(0.01f, 0.02f, 0.03f);

            Mesh mesh = new Mesh();
            mesh.bindposes = new[] { Matrix4x4.identity };
            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { boneA.transform }; // BoneB intentionally unbound

            var hand = new ElenaBindPoseInventoryExporter.HandRecord { Side = "fixture" };
            var diagnostics = new List<string>();
            ElenaBindPoseInventoryExporter.CollectFromExternalRig(root.transform, "fixture", hand, diagnostics);

            Assert.AreEqual(2, hand.Bones.Count);
            var byPath = new Dictionary<string, ElenaBindPoseInventoryExporter.BoneRecord>();
            foreach (ElenaBindPoseInventoryExporter.BoneRecord record in hand.Bones)
                byPath[record.Path] = record;

            Assert.IsNotNull(byPath["BoneA"].BindPoseRowMajor, "renderer-bound bone must carry its matrix");
            Assert.IsNull(byPath["BoneB"].BindPoseRowMajor,
                "a transform without a renderer reference must keep a null bind pose");
            Assert.IsNull(byPath["BoneB"].ParentPath,
                "a direct child of the side root must keep a null parent_path");
        }

        [Test]
        public void Fixture_AlteredBind_IsExportedExactlyAndConflictIsReported()
        {
            GameObject root = new GameObject("rig");
            GameObject boneA = new GameObject("BoneA");
            boneA.transform.SetParent(root.transform);

            Matrix4x4 altered = Matrix4x4.Translate(new Vector3(0.1f, 0.2f, 0.3f));
            Mesh mesh = new Mesh();
            mesh.bindposes = new[] { altered };
            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { boneA.transform };

            var hand = new ElenaBindPoseInventoryExporter.HandRecord { Side = "fixture" };
            var diagnostics = new List<string>();
            ElenaBindPoseInventoryExporter.CollectFromExternalRig(root.transform, "fixture", hand, diagnostics);

            Assert.AreEqual(1, hand.Bones.Count);
            float[] exported = hand.Bones[0].BindPoseRowMajor;
            Assert.IsNotNull(exported);
            Assert.AreEqual(16, exported.Length);
            // Row-major layout must round-trip the altered matrix exactly.
            float[] expectedRowMajor =
            {
                altered.m00, altered.m01, altered.m02, altered.m03,
                altered.m10, altered.m11, altered.m12, altered.m13,
                altered.m20, altered.m21, altered.m22, altered.m23,
                altered.m30, altered.m31, altered.m32, altered.m33
            };
            for (int i = 0; i < 16; i++)
                Assert.AreEqual(expectedRowMajor[i], exported[i], 1e-6f,
                    $"altered bind must round-trip exactly at row-major index {i}");

            // Second renderer disagreeing on the same bone: typed conflict.
            // It lives on its own GameObject; the conflict check keys by the
            // shared bone's path, not by renderer placement.
            GameObject renderer2Go = new GameObject("renderer2");
            renderer2Go.transform.SetParent(root.transform);
            Mesh mesh2 = new Mesh();
            mesh2.bindposes = new[] { Matrix4x4.identity };
            var renderer2 = renderer2Go.AddComponent<SkinnedMeshRenderer>();
            renderer2.sharedMesh = mesh2;
            renderer2.bones = new[] { boneA.transform };
            var diagnostics2 = new List<string>();
            var hand2 = new ElenaBindPoseInventoryExporter.HandRecord { Side = "fixture2" };
            ElenaBindPoseInventoryExporter.CollectFromExternalRig(root.transform, "fixture2", hand2, diagnostics2);

            bool conflict = diagnostics2.Exists(d => d.Contains("CONFLICT") && d.Contains("BoneA"));
            Assert.IsTrue(conflict,
                "two renderers disagreeing on one bind matrix must produce a typed CONFLICT diagnostic");
            UnityEngine.Object.DestroyImmediate(root.gameObject);
        }

        private static string RelativePath(Transform root, Transform t)
        {
            var segments = new Stack<string>();
            Transform current = t;
            while (current != null && current != root)
            {
                segments.Push(current.name);
                current = current.parent;
            }
            return string.Join("/", segments.ToArray());
        }

        private static string Sha256(string value)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(value));
                var sb = new StringBuilder();
                foreach (byte b in hash) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }
    }
}
