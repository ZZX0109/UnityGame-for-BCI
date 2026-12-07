using System.IO;
using System.Linq;
using Neuralife.UpperLimbMetricsLab;
using Neuralife.UpperLimbTaskLab;
using StreetCrossing.Integration;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.UpperLimbMetricsLab.Editor
{
    /// <summary>Creates an R73 copy of the actual Game03 task scene and adds only a read-only metrics observer.</summary>
    public static class UpperLimbMetricsSceneBuilder
    {
        const string SourceScene = "Assets/UpperLimbTaskLab/Scenes/UpperLimbTaskLab.unity";
        const string OutputScene = "Assets/UpperLimbMetricsLab/Scenes/UpperLimbMetricsLab.unity";

        [MenuItem("Neuralife/Upper Limb/Build R73 Runtime Metrics Lab")]
        public static void Build()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OutputScene));
            if (File.Exists(OutputScene))
            {
                VerifyExistingScene();
                return;
            }

            Scene previousActive = SceneManager.GetActiveScene();
            Scene source = default;
            try
            {
                source = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Additive);
                UpperLimbTaskLabDriver[] taskDrivers = source.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<UpperLimbTaskLabDriver>(true)).ToArray();
                StreetCrossingFullBodyBinding[] bindings = source.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<StreetCrossingFullBodyBinding>(true)).ToArray();
                if (taskDrivers.Length != 1 || bindings.Length != 1 ||
                    !bindings[0].enableUpperLimbRuntime || !bindings[0].upperLimbHandsPrefab)
                    throw new System.InvalidOperationException(
                        "R73 requires the saved R72 task scene and its single configured Game03 body/hand binding.");

                UpperLimbRuntimeMetricsRecorder existing = taskDrivers[0]
                    .GetComponent<UpperLimbRuntimeMetricsRecorder>();
                if (existing)
                    throw new System.InvalidOperationException("The R72 source scene already contains an R73 metrics recorder.");

                taskDrivers[0].gameObject.AddComponent<UpperLimbRuntimeMetricsRecorder>();
                if (!EditorSceneManager.SaveScene(source, OutputScene, true))
                    throw new IOException("Unity failed to save the isolated R73 metrics scene.");
                Debug.Log("[UpperLimbMetrics] Created " + OutputScene +
                          " as a separate scene; the R72 task scene and Game03 source scene were not saved or changed.");
            }
            finally
            {
                if (source.IsValid() && source.isLoaded) EditorSceneManager.CloseScene(source, true);
                if (previousActive.IsValid() && previousActive.isLoaded) SceneManager.SetActiveScene(previousActive);
            }
        }

        [MenuItem("Neuralife/Upper Limb/Open R73 Runtime Metrics Lab")]
        public static void OpenScene()
        {
            if (!File.Exists(OutputScene))
                throw new FileNotFoundException("Build the R73 metrics lab scene first.", OutputScene);
            EditorSceneManager.OpenScene(OutputScene, OpenSceneMode.Single);
        }

        static void VerifyExistingScene()
        {
            Scene scene = EditorSceneManager.OpenScene(OutputScene, OpenSceneMode.Additive);
            try
            {
                int recorders = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<UpperLimbRuntimeMetricsRecorder>(true)).Count();
                if (recorders != 1)
                    throw new System.InvalidOperationException("The existing R73 scene must contain exactly one metrics recorder.");
                Debug.Log("[UpperLimbMetrics] Existing R73 scene is valid: " + OutputScene);
            }
            finally
            {
                if (scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
