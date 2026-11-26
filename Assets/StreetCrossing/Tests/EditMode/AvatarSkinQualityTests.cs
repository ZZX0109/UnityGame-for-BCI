using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand.Body;

namespace StreetCrossing.Tests.EditMode
{
    /// <summary>
    /// Regression for the VR segmented/torn avatar hypothesis: the platform default
    /// QualitySettings level can resolve to OneBone (Android with an empty
    /// m_PerPlatformDefaultQuality), and every Auto (m_Quality 0) SkinnedMeshRenderer
    /// then skins with a single bone — rigid limbs and torn seams. The narrow repair
    /// pins the actual prefab's descendant SMRs to explicit Bone4 locally, without
    /// touching global QualitySettings, and restores originals on lifecycle end.
    /// </summary>
    public sealed class AvatarSkinQualityTests
    {
        const string FullBodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        GameObject _instance;

        [TearDown]
        public void TearDown()
        {
            if (_instance)
                Object.DestroyImmediate(_instance);
        }

        [Test]
        public void OneBoneGlobalDefault_IsOverriddenToExplicitBone4AndGlobalRestored()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab, "The test requires the delivered full-body prefab.");

            _instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            var renderers = _instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var enabledBefore = new bool[renderers.Length];
            for (int i = 0; i < renderers.Length; i++) enabledBefore[i] = renderers[i].enabled;
            Assert.Greater(renderers.Length, 0, "the avatar prefab must contain SkinnedMeshRenderers");

            // Simulate the Android failure environment: the current global quality
            // level resolves every Auto SMR to OneBone.
            int originalLevel = QualitySettings.GetQualityLevel();
            int pinnedLevel = 0;   // VeryLow in this project: skinWeights 1 (OneBone)
            QualitySettings.SetQualityLevel(pinnedLevel, false);
            try
            {
                Assert.AreEqual(SkinWeights.OneBone, QualitySettings.skinWeights,
                    "the pinned test level must carry the OneBone global default for this regression");

                foreach (var renderer in renderers)
                    Assert.AreEqual(SkinQuality.Auto, renderer.quality,
                        "precondition: the shipped avatar SMRs are Auto");

                // The narrow repair, wired exactly like the runtime binding does.
                var helper = _instance.AddComponent<AvatarSkinQuality>();
                int remaining = 0;
                foreach (var renderer in renderers)
                    if (renderer.quality != SkinQuality.Bone4) remaining++;
                Assert.AreEqual(remaining, helper.Apply());
                Assert.AreEqual(0, helper.Apply(), "repeated pinning is idempotent");
                foreach (var renderer in renderers)
                {
                    Assert.AreEqual(SkinQuality.Bone4, renderer.quality,
                        "every avatar SMR must be explicitly Bone4 after the repair");
                }
                for (int i = 0; i < renderers.Length; i++)
                    Assert.AreEqual(enabledBefore[i], renderers[i].enabled, "pinning preserves visibility");

                // Global settings must be untouched by the helper.
                Assert.AreEqual(pinnedLevel, QualitySettings.GetQualityLevel(),
                    "the helper must not switch the global quality level");
                Assert.AreEqual(SkinWeights.OneBone, QualitySettings.skinWeights,
                    "the helper must not raise the global skinWeights");

                // The re-apply path is idempotent and must not re-capture the pinned
                // values as "originals" (double-apply then restore still restores).
                helper.Apply();
                helper.Restore();
                foreach (var renderer in renderers)
                    Assert.AreEqual(SkinQuality.Auto, renderer.quality,
                        "restore must return each SMR to its captured original quality");
                Assert.AreEqual(SkinWeights.OneBone, QualitySettings.skinWeights,
                    "restore must leave the global settings untouched too");

                // Re-enable after a restore: re-capture happens fresh.
                helper.Apply();
                foreach (var renderer in renderers)
                    Assert.AreEqual(SkinQuality.Bone4, renderer.quality,
                        "a second application after restore pins again");
            }
            finally
            {
                // Lifecycle restore, whatever the assertions above did.
                if (_instance)
                {
                    var helper = _instance.GetComponent<AvatarSkinQuality>();
                    if (helper)
                        helper.Restore();
                }
                QualitySettings.SetQualityLevel(originalLevel, false);
            }
        }
    }
}
