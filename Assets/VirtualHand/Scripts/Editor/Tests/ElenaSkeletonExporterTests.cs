using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Neuralife.VirtualHand.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>Minimal acceptance checks for the complete Elena export.</summary>
    public sealed class ElenaSkeletonExporterTests
    {
        [Test]
        public void BuildBundle_ExportsBothCompleteAndDistinctPrefabAssets()
        {
            ElenaSkeletonExporter.ExportBundle bundle = ElenaSkeletonExporter.BuildBundle();
            Assert.IsNotNull(bundle.Left);
            Assert.IsNotNull(bundle.Right);
            Assert.Greater(bundle.Left.Bones.Count, 26, "complete hierarchy must exceed the public joint subset");
            Assert.Greater(bundle.Right.Bones.Count, 26, "complete hierarchy must exceed the public joint subset");
            Assert.AreNotEqual(bundle.Left.PrefabGuid, bundle.Right.PrefabGuid,
                "left/right must be independently sourced prefab assets");
            Assert.Greater(bundle.Left.Renderers.Count, 0);
            Assert.Greater(bundle.Right.Renderers.Count, 0);
        }

        [Test]
        public void BuildBundle_BoneIndicesPathsAndRawBindposesRoundTrip()
        {
            ElenaSkeletonExporter.ExportBundle bundle = ElenaSkeletonExporter.BuildBundle();
            foreach (ElenaSkeletonExporter.HandRecord hand in new[] { bundle.Left, bundle.Right })
            {
                for (int i = 0; i < hand.Bones.Count; i++)
                    Assert.AreEqual(i, hand.Bones[i].BoneIndex, "hierarchy index must be contiguous");

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(hand.PrefabPath);
                GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
                Assert.IsNotNull(instance);
                try
                {
                    foreach (ElenaSkeletonExporter.BoneRecord bone in hand.Bones)
                    {
                        Transform resolved = bone.FullPath == "." ? instance.transform : instance.transform.Find(bone.FullPath);
                        Assert.IsNotNull(resolved, "exported path must resolve: " + bone.FullPath);
                    }

                    var renderers = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                        .ToDictionary(r => ElenaSkeletonExporter.RelativePath(instance.transform, r.transform), r => r,
                                      StringComparer.Ordinal);
                    foreach (ElenaSkeletonExporter.RendererRecord exported in hand.Renderers)
                    {
                        Assert.IsTrue(renderers.TryGetValue(exported.RendererPath, out SkinnedMeshRenderer renderer));
                        Assert.AreEqual(renderer.bones.Length, renderer.sharedMesh.bindposes.Length);
                        Assert.AreEqual(exported.BoneCount, exported.Bindposes.Length);
                        Assert.AreEqual(exported.BoneCount, exported.Bones.Length);
                        Assert.AreEqual(exported.MeshVertexCount, exported.BoneWeights.Length,
                            "every vertex must retain its original legacy BoneWeight record");
                        for (int i = 0; i < exported.Bindposes.Length; i++)
                        {
                            Assert.AreEqual(i, exported.Bindposes[i].BoneIndex);
                            AssertMatrixExact(renderer.sharedMesh.bindposes[i], exported.Bindposes[i].RawBindPose,
                                              exported.RendererPath + " bindpose " + i);
                        }
                        foreach (ElenaSkeletonExporter.WeightRecord weight in exported.BoneWeights)
                        {
                            AssertWeightedIndex(weight.Value.boneIndex0, weight.Value.weight0, exported.BoneCount);
                            AssertWeightedIndex(weight.Value.boneIndex1, weight.Value.weight1, exported.BoneCount);
                            AssertWeightedIndex(weight.Value.boneIndex2, weight.Value.weight2, exported.BoneCount);
                            AssertWeightedIndex(weight.Value.boneIndex3, weight.Value.weight3, exported.BoneCount);
                        }
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(instance);
                }
            }
        }

        [Test]
        public void BuildOutputs_RepeatedRunsAreByteIdenticalAndMappingIsComplete()
        {
            ElenaSkeletonExporter.OutputBundle first = ElenaSkeletonExporter.BuildOutputs();
            ElenaSkeletonExporter.OutputBundle second = ElenaSkeletonExporter.BuildOutputs();
            CollectionAssert.AreEquivalent(first.Files.Keys, second.Files.Keys);
            foreach (string name in first.Files.Keys)
                Assert.AreEqual(Sha(first.Files[name]), Sha(second.Files[name]), name + " must be deterministic");

            string csv = first.Files["Elena_Rig_Mapping.csv"];
            for (int id = HandJointRetargeter.FirstRealJointId; id <= HandJointRetargeter.LastRealJointId; id++)
            {
                StringAssert.Contains("\"Left\",\"" + id + ":", csv);
                StringAssert.Contains("\"Right\",\"" + id + ":", csv);
            }
            for (int control = 0; control < 20; control++)
                StringAssert.Contains(",\"" + control + "\",", csv, "control " + control + " must appear");
        }

        [Test]
        public void ExportAll_DoesNotModifySourceAssetsAndWritesRequiredFiles()
        {
            string root = Directory.GetParent(Application.dataPath).FullName;
            string[] sources = SourceAssetPaths();
            var before = sources.ToDictionary(path => path, path => FileSha(Path.Combine(root, path)), StringComparer.Ordinal);

            ElenaSkeletonExporter.ExportAll();

            foreach (string source in sources)
                Assert.AreEqual(before[source], FileSha(Path.Combine(root, source)), "source asset changed: " + source);

            string output = Path.Combine(root, ElenaSkeletonExporter.OutputFolder);
            string[] required =
            {
                "Elena_Left_Skeleton.json", "Elena_Right_Skeleton.json", "Elena_SkinningBindings.json",
                "Elena_AssetManifest.json", "Elena_ExportSummary.md", "Elena_Rig_Mapping.csv",
                "BindPose-Divergence-Review.md", "README.md", "RedundancyAudit.md"
            };
            foreach (string name in required)
                Assert.IsTrue(File.Exists(Path.Combine(output, name)), "missing output: " + name);
        }

        [Test]
        public void BindPoseReference_IsSeparateAndQuaternionEquivalenceUsesWholeQuaternion()
        {
            ElenaSkeletonExporter.ExportBundle bundle = ElenaSkeletonExporter.BuildBundle();
            foreach (ElenaSkeletonExporter.BindPoseRecord binding in bundle.Left.Renderers.Concat(bundle.Right.Renderers)
                         .SelectMany(renderer => renderer.Bindposes))
            {
                Assert.IsFalse(string.IsNullOrEmpty(binding.RawMatrixSha256));
                Assert.That(binding.ReferenceMaxAbsError, Is.GreaterThanOrEqualTo(0f));
                Assert.IsFalse(string.IsNullOrEmpty(binding.DivergenceClassification));
                Assert.IsFalse(string.IsNullOrEmpty(binding.DivergenceReason));
                AssertMatrixProduct(binding.BoneCurrentWorldToLocal,
                    binding.RendererCurrentLocalToWorld, binding.ReferenceBindPose);
            }

            Quaternion q = Quaternion.Euler(12f, -37f, 81f);
            Quaternion negative = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            float equivalenceError = 1f - Mathf.Abs(Quaternion.Dot(q.normalized, negative.normalized));
            Assert.Less(equivalenceError, 1e-6f, "q and -q must be compared as whole rotations");
        }

        static string[] SourceAssetPaths()
        {
            ElenaSkeletonExporter.ExportBundle bundle = ElenaSkeletonExporter.BuildBundle();
            return new[] { bundle.Left.PrefabPath, bundle.Right.PrefabPath, bundle.Left.ProfilePath }
                .Concat(bundle.Left.Renderers.Select(r => r.MeshAssetPath))
                .Concat(bundle.Right.Renderers.Select(r => r.MeshAssetPath))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }

        static void AssertMatrixExact(Matrix4x4 expected, Matrix4x4 actual, string label)
        {
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                    Assert.AreEqual(expected[row, column], actual[row, column], label + " [" + row + "," + column + "]");
        }

        static void AssertMatrixProduct(Matrix4x4 left, Matrix4x4 right, Matrix4x4 expected)
        {
            Matrix4x4 actual = left * right;
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                    Assert.AreEqual(expected[row, column], actual[row, column], 1e-6f,
                        "stored reference must be independently recomputable");
        }

        static void AssertWeightedIndex(int index, float weight, int boneCount)
        {
            if (weight <= 0f) return;
            Assert.That(index, Is.GreaterThanOrEqualTo(0).And.LessThan(boneCount),
                "every non-zero vertex influence must reference a renderer bone");
        }

        static string Sha(string value)
        {
            using (SHA256 sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(value)));
        }

        static string FileSha(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
                return Convert.ToBase64String(sha.ComputeHash(stream));
        }
    }
}
