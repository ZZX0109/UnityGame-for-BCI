using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp.Editor
{
    /// <summary>
    /// Authors the R20 unified demo scene. The scene itself carries only a
    /// camera and the controller; the production chain is loaded additively
    /// at runtime from the existing authored PhysicalGraspLab scene. This is
    /// deliberate: no second Host / Router / Executor is ever serialized.
    /// </summary>
    public static class NeuralifeDemoHubBuilder
    {
        public const string ScenePath = "Assets/VirtualHand/Scenes/NeuralifeDemoHub.unity";
        public const string LabScenePath = "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";

        [MenuItem("Neuralife/R20/Build Unified Demo Hub")]
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            var camera = cameraObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.05f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.09f, 0.11f, 1f);
            cameraObject.AddComponent<AudioListener>();
            cameraObject.transform.position = new Vector3(0f, 1.35f, -2.6f);
            cameraObject.transform.LookAt(new Vector3(0f, 1.1f, 0f));

            var controllerObject = new GameObject("NeuralifeDemoController");
            controllerObject.AddComponent<NeuralifeDemoController>();

            EditorSceneManager.SaveScene(scene, ScenePath);
            EnsureBuildSettings();
            Debug.Log("[R20] saved " + ScenePath + " (single Host/Router/Executor loaded additively)");
        }

        static void EnsureBuildSettings()
        {
            var scenes = new List<EditorBuildSettingsScene>(
                EditorBuildSettings.scenes ?? System.Array.Empty<EditorBuildSettingsScene>());
            foreach (string path in new[] { ScenePath, LabScenePath })
            {
                if (! scenes.Any(s => s.path == path))
                    scenes.Add(new EditorBuildSettingsScene(path, true));
                else
                {
                    var existing = scenes.First(s => s.path == path);
                    existing.enabled = true;
                }
            }
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // Called with Unity -executeMethod from a batchmode compile pass.
        public static int BuildSceneFromCommandLine()
        {
            BuildScene();
            return 0;
        }
    }
}
