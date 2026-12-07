// GLM-H17-126: builds the saved bimanual coordination scene — opens the
// ACCEPTED HandJointLab scene (two Elena hands + drivers + orbit camera),
// adds the BimanualCoordinationLab component, and saves the result as a
// new scene asset. The build-settings file is not this task's property
// and is left untouched; tools load the scene via
// EditorSceneManager.LoadSceneInPlayMode.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation.Editor
{
    public static class BimanualCoordinationLabBuilder
    {
        public const string SourceScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/HandJointLab.unity";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/BimanualCoordinationLab.unity";

        /// <summary>Opens the accepted joint-lab scene and adds the
        /// coordination lab (idempotent).</summary>
        public static void BuildInPlace()
        {
            EditorSceneManager.OpenScene(SourceScenePath,
                OpenSceneMode.Single);
            var root = GameObject.Find("HandJointLab");
            if (root == null) return; // defensive: source scene owns it
            var lab = root.GetComponent<BimanualCoordinationLab>()
                      ?? root.AddComponent<BimanualCoordinationLab>();
            lab.jointLab = root.GetComponent<HandJointLab>()
                           ?? root.GetComponentInChildren<HandJointLab>();
            var display = root.transform.Find("BimanualDisplay");
            if (display == null)
            {
                display = new GameObject("BimanualDisplay").transform;
                display.SetParent(root.transform, false);
                display.localPosition = new Vector3(0f, 0.42f, 0.4f);
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
                var mesh = display.gameObject.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.006f;
                mesh.anchor = TextAnchor.UpperCenter;
                mesh.alignment = TextAlignment.Center;
                mesh.color = new Color(0.6f, 1f, 0.75f);
                Font font = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                mesh.font = font;
                display.gameObject.GetComponent<MeshRenderer>()
                    .sharedMaterial = font.material;
            }
            EditorSceneManager.MarkSceneDirty(root.transform.gameObject
                .scene);
        }

        /// <summary>Saves the lab scene as a NEW asset (no build-settings
        /// writes).</summary>
        public static void BuildAndSaveScene()
        {
            BuildInPlace();
            var scene = UnityEngine.SceneManagement.SceneManager
                .GetActiveScene();
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        [MenuItem("Neuralife/VirtualHand/Build Bimanual Coordination Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }

    /// <summary>batchmode entry: -executeMethod builds and saves the lab
    /// scene headlessly.</summary>
    public static class BimanualCoordinationLabBuildCli
    {
        public static void Execute()
        {
            BimanualCoordinationLabBuilder.BuildAndSaveScene();
            UnityEngine.Debug.Log("[H17-126] bimanual scene saved: " +
                BimanualCoordinationLabBuilder.ScenePath);
        }
    }
}
