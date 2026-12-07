// GLM-H06-123: builds the saved functional trajectory scene — the
// ACCEPTED anatomical wrist lab (H06-122) plus the functional trajectory
// component wired to it, a visible status TextMesh and a capture-ready
// framing. The scene asset is saved at WristFunctionalTrajectoryLab.unity
// and registered in the build settings.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand.Experiments.WristAnatomy;
using Neuralife.VirtualHand.Experiments.WristFunctional;

namespace Neuralife.VirtualHand.Experiments.WristFunctional.Editor
{
    public static class WristFunctionalTrajectoryLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/" +
            "WristFunctionalTrajectoryLab.unity";

        /// <summary>
        /// Builds (or idempotently completes) the functional lab on top of
        /// the accepted anatomical lab hierarchy in the active scene.
        /// </summary>
        public static GameObject BuildInPlace()
        {
            // the ACCEPTED anatomical builder assembles the base: hands,
            // Host/Router/NeuralifeDemoController chain, mappers, display
            AnatomicalWristLabBuilder.BuildInPlace();

            var root = GameObject.Find(AnatomicalWristLabController.RootName);
            if (root == null)
            {
                // BuildInPlace always creates the root; defensive only
                root = new GameObject(AnatomicalWristLabController.RootName);
            }

            var lab = root.GetComponent<WristFunctionalTrajectoryLab>()
                      ?? root.AddComponent<WristFunctionalTrajectoryLab>();
            lab.anatomicalLab =
                root.GetComponent<AnatomicalWristLabController>();

            var display = root.transform.Find("FunctionalDisplay");
            if (display == null)
            {
                display = new GameObject("FunctionalDisplay").transform;
                display.SetParent(root.transform, false);
                display.localPosition = new Vector3(-0.12f, 0.62f, 0f);
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
                var mesh = display.gameObject.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0045f;
                mesh.anchor = TextAnchor.UpperLeft;
                mesh.color = new Color(0.7f, 0.95f, 1f);
                Font font = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                mesh.font = font;
                display.gameObject.GetComponent<MeshRenderer>()
                    .sharedMaterial = font.material;
            }
            return root;
        }

        /// <summary>Saves the lab scene asset + registers build settings.</summary>
        public static void BuildAndSaveScene()
        {
            BuildInPlace();
            var scene = UnityEngine.SceneManagement.SceneManager
                .GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            // inline (the PlayMode test assembly is NOT referenced here)
            var enabled = new System.Collections.Generic.List<
                UnityEditor.EditorBuildSettingsScene>(
                UnityEditor.EditorBuildSettings.scenes);
            if (!enabled.Exists(s => s.path == ScenePath))
            {
                enabled.Add(new UnityEditor.EditorBuildSettingsScene(
                    ScenePath, true));
                UnityEditor.EditorBuildSettings.scenes = enabled.ToArray();
            }
        }

        [MenuItem("Neuralife/VirtualHand/Build Wrist Functional Trajectory Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }

    /// <summary>batchmode entry: -executeMethod builds and saves the lab
    /// scene headlessly.</summary>
    public static class WristFunctionalTrajectoryLabBuildCli
    {
        public static void Execute()
        {
            WristFunctionalTrajectoryLabBuilder.BuildInPlace();
            WristFunctionalTrajectoryLabBuilder.BuildAndSaveScene();
            UnityEngine.Debug.Log("[H06-123] functional scene saved: " +
                WristFunctionalTrajectoryLabBuilder.ScenePath);
        }
    }
}
