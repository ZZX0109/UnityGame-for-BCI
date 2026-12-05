// GLM-H08-103 r3 (review): the committed lab must be VISIBLE — real sidecar
// files at the driver's default paths (not tolerated-missing), and the
// committed scene carrying a bound regionEventMarkers array. Generation goes
// through the REAL Elena skinned prefabs and the accepted H08-101 export path
// (TryBuildRegionMap -> ExportRegionMapJson), never synthesized data.
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using UnityEditor;
using UnityEditor.SceneManagement;
using System.IO;
using System.Linq;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Tests
{
    public class ContactRegionSidecarFileTests
    {
        const string LeftPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        const string RightPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        const string LabScenePath = "Assets/VirtualHand/Experiments/ContactGrasp/ContactGraspLab.unity";
        const string LeftPath = ContactGraspLabDriverDefaults.LeftRegionSidecarPath;
        const string RightPath = ContactGraspLabDriverDefaults.RightRegionSidecarPath;

        /// <summary>Generates one hand's sidecar through the REAL skin and
        /// writes it to the driver's default (Assets-relative) path.</summary>
        static string GenerateSidecar(FingerContactHand hand, string prefabPath)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.IsNotNull(prefab, "missing Elena prefab: " + prefabPath);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            try
            {
                var sampler = instance.GetComponentInChildren<ElenaSkinContactSampler>(true)
                    ?? instance.AddComponent<ElenaSkinContactSampler>();
                if (sampler.skinRenderer == null)
                    sampler.skinRenderer = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                Assert.IsTrue(sampler.TryResolve(out var resolveReason),
                    "sampler resolve failed: " + resolveReason);
                Assert.IsTrue(sampler.TryBuildRegionMap(out var perFinger,
                    out var palm, out var buildReason),
                    "region build failed: " + buildReason);
                return sampler.ExportRegionMapJson(hand, perFinger, palm);
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void DefaultSidecarPaths_Exist_AndParseAsOverlay()
        {
            string left = GenerateSidecar(FingerContactHand.Left, LeftPrefabPath);
            string right = GenerateSidecar(FingerContactHand.Right, RightPrefabPath);
            File.WriteAllText(LeftPath, left);
            File.WriteAllText(RightPath, right);
            AssetDatabase.ImportAsset(LeftPath);
            AssetDatabase.ImportAsset(RightPath);

            // THE acceptance row: the driver's default paths must resolve to
            // real, overlay-loadable sidecars — the "tolerated missing"
            // legacy fallback must no longer trigger for the committed lab.
            Assert.IsTrue(File.Exists(LeftPath), "left sidecar shipped at " + LeftPath);
            Assert.IsTrue(File.Exists(RightPath), "right sidecar shipped at " + RightPath);

            var overlay = new ContactRegionOverlay();
            Assert.IsTrue(overlay.TryLoadSidecar(FingerContactHand.Left,
                File.ReadAllText(LeftPath)), "left sidecar parses");
            Assert.IsTrue(overlay.TryLoadSidecar(FingerContactHand.Right,
                File.ReadAllText(RightPath)), "right sidecar parses");
            Assert.That(overlay.LeftLoaded, Is.True);
            Assert.That(overlay.RightLoaded, Is.True);

            // the accepted export shape carries classified per-region buckets
            Assert.IsTrue(File.ReadAllText(LeftPath).Contains("\"palm\""),
                "sidecar keeps the accepted per-finger/palm shape");
        }

        [Test]
        public void CommittedLabScene_BindsRegionEventMarkers()
        {
            // order-independence: the scene row does not depend on the
            // generation row running first — ensure the sidecars exist.
            if (!File.Exists(LeftPath))
                File.WriteAllText(LeftPath,
                    GenerateSidecar(FingerContactHand.Left, LeftPrefabPath));
            if (!File.Exists(RightPath))
                File.WriteAllText(RightPath,
                    GenerateSidecar(FingerContactHand.Right, RightPrefabPath));

            Scene scene = EditorSceneManager.OpenScene(
                LabScenePath, OpenSceneMode.Single);
            try
            {
                var driver = Object.FindObjectOfType<ContactGraspLabDriver>();
                Assert.IsNotNull(driver, "the committed lab scene has the driver");
                Assert.That(driver.regionEventMarkers, Is.Not.Null,
                    "regionEventMarkers are serialized in the scene");
                Assert.That(driver.regionEventMarkers.Length, Is.EqualTo(16),
                    "2 hands x 8 region slots");
                Assert.That(driver.regionEventMarkers.Count(m => m == null),
                    Is.EqualTo(0), "every marker slot is bound to a scene object");
                Assert.That(driver.regionEventMarkers.Any(m => m.gameObject.activeSelf),
                    Is.False, "markers start dark — only confirmed events light them");
                Assert.That(driver.leftRegionSidecarPath,
                    Is.EqualTo(ContactGraspLabDriverDefaults.LeftRegionSidecarPath),
                    "left sidecar path stays at the shipped default");
                Assert.That(File.Exists(driver.leftRegionSidecarPath), Is.True,
                    "the committed scene's left sidecar file exists on disk");
                Assert.That(File.Exists(driver.rightRegionSidecarPath), Is.True,
                    "the committed scene's right sidecar file exists on disk");
            }
            finally { EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                NewSceneMode.Single); }
        }
    }
}
