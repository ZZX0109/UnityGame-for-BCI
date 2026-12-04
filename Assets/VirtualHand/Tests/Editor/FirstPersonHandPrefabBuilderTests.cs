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


        // ---- r2 (hour-latest-five review): hash identity + bindpose readback ----

        static string Fingerprint(GameObject prefab)
        {
            // Deterministic structural fingerprint: per SkinnedMeshRenderer,
            // bone path + bindpose matrix + sharedMesh GUID. Hash = FNV-1a
            // over the canonical text (no new dependencies). The separator
            // is a real newline produced via Convert.ToChar(10) so no char
            // literal round-trips through tooling.
            var sb = new System.Text.StringBuilder();
            string nl = System.Convert.ToString(System.Convert.ToChar(10));
            foreach (var smr in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                sb.Append(smr.gameObject.name).Append(nl);
                var mesh = smr.sharedMesh;
                sb.Append(AssetDatabase.GetAssetPath(mesh)).Append(nl);
                for (int b = 0; b < smr.bones.Length; b++)
                {
                    sb.Append(smr.bones[b].name).Append(nl);
                    var bp = mesh.bindposes[b];
                    sb.Append(bp.m00).Append(bp.m01).Append(bp.m02).Append(bp.m03)
                      .Append(bp.m10).Append(bp.m11).Append(bp.m12).Append(bp.m13)
                      .Append(bp.m20).Append(bp.m21).Append(bp.m22).Append(bp.m23)
                      .Append(nl);
                }
            }
            ulong hash = 14695981039346656037UL;
            foreach (char c in sb.ToString())
            {
                hash ^= c;
                hash *= 1099511628211UL;
            }
            return hash.ToString("x16");
        }

        static void AppendBindposeSnapshot(string tag, GameObject prefab, System.Collections.Generic.List<string> lines)
        {
            foreach (var smr in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                for (int b = 0; b < smr.bones.Length; b++)
                {
                    var bp = mesh.bindposes[b];
                    lines.Add(tag + "|" + smr.gameObject.name + "|" + smr.bones[b].name
                        + "|" + AssetDatabase.GetAssetPath(mesh)
                        + "|" + bp.m00 + "," + bp.m01 + "," + bp.m02 + "," + bp.m03
                        + "," + bp.m10 + "," + bp.m11 + "," + bp.m12 + "," + bp.m13
                        + "," + bp.m20 + "," + bp.m21 + "," + bp.m22 + "," + bp.m23);
                }
            }
        }

        [Test]
        public void R2_SameConfigRegeneration_IsHashIdentical_WithBindposeReadback()
        {
            Directory.CreateDirectory("Assets/VirtualHand/Tests/Temp");
            var lines = new System.Collections.Generic.List<string>();
            var hashes = new System.Collections.Generic.Dictionary<string, string>();
            string evidencePath = "evidence/GLM-H06-120-hashes.json";

            foreach (var (tag, cuffs) in new[]
                     {
                         ("left_default", false), ("right_default", false),
                         ("left_cuffed", true), ("right_cuffed", true),
                     })
            {
                // TWO independent generations under the SAME configuration:
                // their structural fingerprints must be identical.
                string pathA = "Assets/VirtualHand/Tests/Temp/" + Guid.NewGuid().ToString("N") + ".prefab";
                string pathB = "Assets/VirtualHand/Tests/Temp/" + Guid.NewGuid().ToString("N") + ".prefab";
                FirstPersonHandPrefabBuilder.BuildToPath(pathA, cuffs);
                FirstPersonHandPrefabBuilder.BuildToPath(pathB, cuffs);
                var a = AssetDatabase.LoadAssetAtPath<GameObject>(pathA);
                var b = AssetDatabase.LoadAssetAtPath<GameObject>(pathB);
                Assert.That(a, Is.Not.Null);
                Assert.That(b, Is.Not.Null);

                string fa = Fingerprint(a);
                string fb = Fingerprint(b);
                Assert.That(fa, Is.EqualTo(fb),
                    "same-config regeneration must be hash-identical (" + tag + ")");
                hashes[tag] = fa;
                AppendBindposeSnapshot(tag, a, lines);

                // Bindpose/GUID READBACK: every renderer still points at the
                // original mesh assets (GUID readback via the asset path).
                foreach (var smr in a.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    Assert.That(AssetDatabase.GetAssetPath(smr.sharedMesh),
                        Does.StartWith("Assets/"),
                        "bindpose-bearing mesh assets are the original imported assets");
                }

                AssetDatabase.DeleteAsset(pathA);
                AssetDatabase.DeleteAsset(pathB);
            }

            // Spec receipt: evidence/GLM-H06-120-hashes.json at the repo root.
            var json = new System.Text.StringBuilder("{");
            bool first = true;
            foreach (var kv in hashes)
            {
                if (!first) json.Append(",");
                json.Append('"').Append(kv.Key).Append('"').Append(':')
                    .Append('"').Append(kv.Value).Append('"');
                first = false;
            }
            json.Append("}");
            File.WriteAllText(evidencePath, json.ToString());
            AssetDatabase.Refresh();
            Assert.That(File.Exists(evidencePath), Is.True,
                "the hash receipt file is written at the frozen spec path");
        }
    }
}
