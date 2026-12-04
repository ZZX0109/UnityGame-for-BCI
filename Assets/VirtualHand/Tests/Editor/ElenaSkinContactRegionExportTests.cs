using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using System.IO;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H08-101 rework 2 export gate: instantiate the REAL Elena skinned
    /// prefabs (ElenaHand_L/R.glb), resolve the sampler on the actual skin
    /// weights, classify anatomical regions and export the deterministic
    /// left/right sidecar JSON + coverage receipt under evidence/.
    /// </summary>
    public class ElenaSkinContactRegionExportTests
    {
        const string LeftPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        const string RightPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        const string EvidenceDir = "evidence/GLM-H08-101";

        [Test]
        public void ExportBothHands_DeterministicSidecars()
        {
            ExportOneHand(FingerContactHand.Left, LeftPrefabPath);
            ExportOneHand(FingerContactHand.Right, RightPrefabPath);

            // Determinism: regenerating the same hand must be byte-identical.
            string left1 = File.ReadAllText(Path.Combine(EvidenceDir, "left-region-map.json"));
            ExportOneHand(FingerContactHand.Left, LeftPrefabPath);
            string left2 = File.ReadAllText(Path.Combine(EvidenceDir, "left-region-map.json"));
            Assert.AreEqual(left1, left2, "repeated generation must be byte-identical");
            StringAssert.Contains("\"mesh_guid\": \"", left1);
            StringAssert.Contains("\"points\": [", left1);
            StringAssert.Contains("\"status\": \"classified\"", left1);
        }

        static void ExportOneHand(FingerContactHand hand, string prefabPath)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.IsNotNull(prefab, "missing Elena prefab: " + prefabPath);
            var instance = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
            try
            {
                var sampler = instance.GetComponentInChildren<ElenaSkinContactSampler>(true)
                    ?? instance.AddComponent<ElenaSkinContactSampler>();
                if (sampler.skinRenderer == null)
                    sampler.skinRenderer = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);

                Assert.IsTrue(sampler.TryResolve(out var resolveReason),
                    "sampler resolve failed: " + resolveReason);
                Assert.IsTrue(sampler.TryBuildRegionMap(out var perFinger, out var palm, out var reason),
                    "region build failed: " + reason);

                int total = palm.TotalCount;
                for (int f = 0; f < 5; f++) total += perFinger[f].TotalCount;
                Assert.Greater(total, 0, "the real mesh must classify at least one vertex");

                // Full candidate sidecar (rework 3: per-candidate point,
                // normal, mesh GUID, bone path, weight confidence, status).
                Assert.IsTrue(sampler.TryBuildRegionCandidates(
                    out var pf, out var pl, out var candidates, out var meshGuid, out var buildReason),
                    "candidate build failed: " + buildReason);
                Assert.Greater(candidates.Count, 0);
                foreach (var c in candidates)
                {
                    Assert.IsFalse(string.IsNullOrEmpty(c.MeshGuid), "mesh GUID recorded");
                    Assert.IsFalse(string.IsNullOrEmpty(c.BonePath), "bone path recorded");
                    Assert.Greater(c.WeightConfidence, 0f, "dominant weight confidence present");
                    Assert.AreEqual("classified", c.Status);
                }

                string side = hand == FingerContactHand.Left ? "left" : "right";
                string json = sampler.ExportCandidatesJson(hand, perFinger, palm, candidates, meshGuid);
                Directory.CreateDirectory(EvidenceDir);
                File.WriteAllText(Path.Combine(EvidenceDir, side + "-region-map.json"), json);

                // Coverage receipt: per-region counts for the coverage.md.
                var sb = new System.Text.StringBuilder();
                sb.Append("hand=").Append(side)
                  .Append(" classifiedVertices=").Append(total).Append("\n");
                sb.Append("palm=").Append(palm.TotalCount).Append("\n");
                for (int f = 0; f < 5; f++)
                {
                    sb.Append(((FingerContactFinger)f).ToString().ToLowerInvariant())
                      .Append("=");
                    foreach (var kv in perFinger[f].Regions)
                        sb.Append(kv.Key).Append(":").Append(kv.Value.Count).Append(" ");
                    sb.Append("\n");
                }
                File.WriteAllText(Path.Combine(EvidenceDir, side + "-coverage.txt"), sb.ToString());
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }
    }
}
