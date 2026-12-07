using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation.EditorTools
{
    /// <summary>
    /// GLM-H17-125: builds and saves the ThumbOppositionContactLab scene —
    /// both Elena hands on the task-owned evaluator, a TextMesh provenance
    /// label, and the frozen Host/router wiring the other accepted labs
    /// use. The evaluator itself is read-only geometry observation.
    /// </summary>
    public static class ThumbOppositionContactLabBuilder
    {
        public const string LabScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/ThumbOppositionContactLab.unity";
        public const string RootName = "ThumbOppositionContactLabRoot";

        [MenuItem("Neuralife/VirtualHand/Build Thumb Opposition Contact Lab")]
        public static void BuildFromMenu() => BuildAndSave();

        public static void BuildAndSave()
        {
            var root = new GameObject(RootName);
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();

            // the accepted H08-113 wiring: Host + router on the lab root
            var host = root.AddComponent<VirtualHandHost>();
            var router = root.AddComponent<HandInputRouter>();
            host.inputRouter = router;

            // both Elena hands, named for the evaluator's side lookup
            foreach (var side in new[] { "Hand_L", "Hand_R" })
            {
                if (root.transform.Find(side) != null) continue;
                var prefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/Elena"
                    + side + ".prefab";
                AssetDatabase.ImportAsset(prefabPath,
                    ImportAssetOptions.ForceUpdate);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    prefabPath);
                if (prefab == null)
                {
                    Debug.LogError("[H17-125] prefab missing: " + prefabPath);
                    continue;
                }
                var hand = (GameObject)PrefabUtility.InstantiatePrefab(
                    prefab, scene);
                hand.name = side;
                hand.transform.SetParent(root.transform, false);
                hand.transform.localPosition = side == "Hand_L"
                    ? new Vector3(-0.35f, 0f, 0f)
                    : new Vector3(0.35f, 0f, 0f);
            }

            // the task-owned evaluator
            var lab = root.GetComponent<ThumbOppositionContactLab>()
                ?? root.AddComponent<ThumbOppositionContactLab>();
            lab.leftHand = root.transform.Find("Hand_L")?.gameObject;
            lab.rightHand = root.transform.Find("Hand_R")?.gameObject;
            lab.contactThresholdMeters =
                ThumbOppositionContactLab.DefaultThresholdMeters;
            lab.dwellSeconds = ThumbOppositionContactLab.DefaultDwellSeconds;

            // visible provenance label (world-space TextMesh: captured by
            // RenderTexture cameras, unlike ScreenSpaceOverlay)
            var labelGo = root.transform.Find("ProvenanceLabel")?.gameObject;
            if (labelGo == null)
            {
                labelGo = new GameObject("ProvenanceLabel");
                labelGo.AddComponent<TextMesh>();
            }
            labelGo.transform.SetParent(root.transform, false);
            labelGo.transform.localPosition = new Vector3(-0.12f, 0.30f, 0f);
            // r6 (review hour2345 readable-UI gate): the TextMesh readable
            // face is its local -Z; the evidence camera sits at +Z, so
            // yaw 180 or the capture shows mirrored text (the SAME
            // mirrored-text rejection H15-103 r3 received).
            labelGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            var mesh = labelGo.GetComponent<TextMesh>();
            if (mesh == null) mesh = labelGo.AddComponent<TextMesh>();
            mesh.fontSize = 48;
            mesh.characterSize = 0.0045f;
            mesh.anchor = TextAnchor.UpperLeft;
            mesh.color = Color.white;
            // r5: the label seeds the LIVE state text - UpdateStatusLabel
            // overwrites it every frame from the real evaluator state
            mesh.text = "side=Right target=Index contact=none\n"
                + "software geometry only - not force, not verified "
                + "patient activity";
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            mesh.font = font;
            mesh.GetComponent<MeshRenderer>().sharedMaterial = font.material;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, LabScenePath);

            // PlayMode LoadSceneAsync requires build-settings registration
            var buildScenes = new System.Collections.Generic.List<
                EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            bool registered = buildScenes.Exists(
                sc => sc.path == LabScenePath);
            if (!registered)
            {
                buildScenes.Add(new EditorBuildSettingsScene(
                    LabScenePath, true));
                EditorBuildSettings.scenes = buildScenes.ToArray();
            }
            Debug.Log("[H17-125] saved " + LabScenePath +
                " buildSettingsRegistered=" + true);
        }
    }
}
