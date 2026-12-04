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
                // Rework 4: distal vertices carry the geometric pad/side/
                // tip/distal_phalanx refinement (unclassified where the
                // geometry carries no reliable face).
                Assert.IsTrue(sampler.TryBuildRegionCandidates(
                    out var pf, out var pl, out var candidates, out var meshGuid, out var buildReason),
                    "candidate build failed: " + buildReason);
                Assert.Greater(candidates.Count, 0);
                foreach (var c in candidates)
                {
                    Assert.IsFalse(string.IsNullOrEmpty(c.MeshGuid), "mesh GUID recorded");
                    Assert.IsFalse(string.IsNullOrEmpty(c.BonePath), "bone path recorded");
                    Assert.Greater(c.WeightConfidence, 0f, "dominant weight confidence present");
                    Assert.AreEqual(
                        c.Region == "unclassified" ? "unclassified" : "classified", c.Status,
                        "status matches the region reliability");
                }

                string side = hand == FingerContactHand.Left ? "left" : "right";
                string json = sampler.ExportCandidatesJson(hand, pf, pl, candidates, meshGuid);
                Directory.CreateDirectory(EvidenceDir);
                File.WriteAllText(Path.Combine(EvidenceDir, side + "-region-map.json"), json);

                // Rework 4 review gate: the pad/side faces required by the
                // v3 spec must exist in the real-mesh sidecar.
                StringAssert.Contains("\"pad\"", json, "pad face present in " + side);
                StringAssert.Contains("\"side\"", json, "side face present in " + side);

                // Coverage receipt from the REFINED maps: per-region counts
                // incl. the separately listed unknown (unclassified) ratio.
                var sb = new System.Text.StringBuilder();
                sb.Append("hand=").Append(side)
                  .Append(" classifiedVertices=").Append(pf[0].TotalCount + pf[1].TotalCount
                    + pf[2].TotalCount + pf[3].TotalCount + pf[4].TotalCount + pl.TotalCount).Append("\n");
                sb.Append("palm=").Append(pl.TotalCount).Append("\n");
                for (int f = 0; f < 5; f++)
                {
                    sb.Append(((FingerContactFinger)f).ToString().ToLowerInvariant())
                      .Append("=");
                    foreach (var kv in pf[f].Regions)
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
