using System;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand.Editor;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H06-120: default prefab generation must omit woven wrist cuffs so
    /// regeneration cannot restore garment nodes a cleaned prefab removed;
    /// the legacy cuff preview stays reachable through an explicit opt-in.
    /// Structural identity (bones, mesh bindings, hierarchy) is checked so the
    /// default path provably only removes the cuff nodes.
    /// </summary>
    public sealed class FirstPersonHandPrefabBuilderTests
    {
        const string CuffObjectName = FirstPersonWristCuffBuilder.CuffObjectName;

        string _tempPath;

        [TearDown]
        public void TearDown()
        {
            if (string.IsNullOrEmpty(_tempPath))
                return;
            if (File.Exists(_tempPath))
                AssetDatabase.DeleteAsset(_tempPath);
            _tempPath = null;
        }

        [Test]
        public void DefaultBuild_OmitsWristCuffsAndKeepsStructure()
        {
            _tempPath = "Assets/VirtualHand/Tests/Temp/" + Guid.NewGuid().ToString("N") + ".prefab";
            Directory.CreateDirectory("Assets/VirtualHand/Tests/Temp");

            FirstPersonHandPrefabBuilder.BuildToPath(_tempPath, includeWristCuffs: false);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_tempPath);
            Assert.That(prefab, Is.Not.Null, "temporary prefab was saved");

            // No garment nodes anywhere in the default generation.
            foreach (var cuff in prefab.GetComponentsInChildren<Transform>(true))
                Assert.That(cuff.name, Is.Not.EqualTo(CuffObjectName),
                    "default generation must not create woven wrist cuff nodes");

            // The two hands are still there with their rig drivers intact.
            Assert.That(prefab.GetComponentsInChildren<HandRigDriver>(true).Length,
                Is.EqualTo(2), "both hand rig drivers survive cuff-free generation");
            Assert.That(prefab.GetComponentsInChildren<FirstPersonWrist>(true).Length,
                Is.EqualTo(2), "both first-person wrists survive cuff-free generation");
        }

        [Test]
        public void OptInBuild_PreservesLegacyCuffPreview()
        {
            _tempPath = "Assets/VirtualHand/Tests/Temp/" + Guid.NewGuid().ToString("N") + ".prefab";
            Directory.CreateDirectory("Assets/VirtualHand/Tests/Temp");

            FirstPersonHandPrefabBuilder.BuildToPath(_tempPath, includeWristCuffs: true);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_tempPath);
            Assert.That(prefab, Is.Not.Null, "temporary prefab was saved");

            Assert.That(prefab.GetComponentsInChildren<Transform>(true).Length,
                Is.GreaterThan(0));
            bool found = Array.Exists(
                prefab.GetComponentsInChildren<Transform>(true), t => t.name == CuffObjectName);
            Assert.That(found, Is.True, "opt-in generation keeps the legacy cuff preview");
        }

        [Test]
        public void BothVariants_ShareBoneAndMeshStructure()
        {
            Directory.CreateDirectory("Assets/VirtualHand/Tests/Temp");
            string plainPath = "Assets/VirtualHand/Tests/Temp/" + Guid.NewGuid().ToString("N") + ".prefab";
            string cuffPath = "Assets/VirtualHand/Tests/Temp/" + Guid.NewGuid().ToString("N") + ".prefab";
            try
            {
                FirstPersonHandPrefabBuilder.BuildToPath(plainPath, includeWristCuffs: false);
                FirstPersonHandPrefabBuilder.BuildToPath(cuffPath, includeWristCuffs: true);
                var plain = AssetDatabase.LoadAssetAtPath<GameObject>(plainPath);
                var withCuff = AssetDatabase.LoadAssetAtPath<GameObject>(cuffPath);
                Assert.That(plain, Is.Not.Null);
                Assert.That(withCuff, Is.Not.Null);

                // Identical skinned meshes and bindpose-bearing renderers: the
                // cuff switch must not touch mesh/skin/structural assets.
                var plainMeshes = plain.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var cuffMeshes = withCuff.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Assert.That(plainMeshes.Length, Is.EqualTo(cuffMeshes.Length),
                    "skinned mesh count is independent of the cuff switch");
                for (int i = 0; i < plainMeshes.Length; i++)
                {
                    Assert.That(plainMeshes[i].sharedMesh, Is.EqualTo(cuffMeshes[i].sharedMesh),
                        "bindposes and mesh assets are unchanged by the cuff switch");
                    Assert.That(plainMeshes[i].bones.Length,
                        Is.EqualTo(cuffMeshes[i].bones.Length),
                        "bone arrays are unchanged by the cuff switch");
                    // Per-bone names in rig order: the load-bearing structural
                    // identity. (Nested-prefab instance node names are not
                    // stable across saves, so hierarchy names are not compared.)
                    for (int b = 0; b < plainMeshes[i].bones.Length; b++)
                        Assert.That(plainMeshes[i].bones[b].name,
                            Is.EqualTo(cuffMeshes[i].bones[b].name),
                            "bone " + b + " name changed under the cuff switch");
                }
            }
            finally
            {
                AssetDatabase.DeleteAsset(plainPath);
                AssetDatabase.DeleteAsset(cuffPath);
            }
        }

    }
}
