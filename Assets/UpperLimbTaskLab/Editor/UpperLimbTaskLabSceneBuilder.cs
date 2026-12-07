using System.IO;
using System.Linq;
using StreetCrossing.Integration;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.UpperLimbTaskLab.Editor
{
    /// <summary>Builds a separate lab scene from the saved Game03 runtime scene.</summary>
    public static class UpperLimbTaskLabSceneBuilder
    {
        const string SourceScene = "Assets/StreetCrossing/Scenes/StreetCrossingScene.unity";
        const string LabScene = "Assets/UpperLimbTaskLab/Scenes/UpperLimbTaskLab.unity";

        [MenuItem("Neuralife/Upper Limb/Build R72 Task Lab Scene")]
        public static void Build()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LabScene));
            if (File.Exists(LabScene))
            {
                VerifyExistingLabScene();
                return;
            }

            Scene previousActive = SceneManager.GetActiveScene();
            Scene source = default;
            try
            {
                source = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Additive);
                var bindings = source.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<StreetCrossingFullBodyBinding>(true))
                    .ToArray();
                if (bindings.Length != 1 || !bindings[0].enableUpperLimbRuntime || !bindings[0].upperLimbHandsPrefab)
                    throw new System.InvalidOperationException(
                        "The source scene must contain exactly one enabled, configured upper-limb binding.");

                GameObject labRoot = new GameObject("Neuralife Upper Limb Task Lab");
                SceneManager.MoveGameObjectToScene(labRoot, source);
                labRoot.AddComponent<UpperLimbTaskLabDriver>();
                if (!EditorSceneManager.SaveScene(source, LabScene, true))
                    throw new IOException("Unity failed to save the generated task-lab scene.");

                Debug.Log("[UpperLimbTaskLab] Created " + LabScene +
                          " as a separate scene; source StreetCrossingScene was not saved or changed.");
            }
            finally
            {
                if (source.IsValid() && source.isLoaded)
                    EditorSceneManager.CloseScene(source, true);
                if (previousActive.IsValid() && previousActive.isLoaded)
                    SceneManager.SetActiveScene(previousActive);
            }
        }

        [MenuItem("Neuralife/Upper Limb/Open R72 Task Lab Scene")]
        public static void OpenLabScene()
        {
            if (!File.Exists(LabScene))
                throw new FileNotFoundException("Build the R72 task-lab scene first.", LabScene);
            EditorSceneManager.OpenScene(LabScene, OpenSceneMode.Single);
        }

        static void VerifyExistingLabScene()
        {
            Scene lab = EditorSceneManager.OpenScene(LabScene, OpenSceneMode.Additive);
            try
            {
                var drivers = lab.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<UpperLimbTaskLabDriver>(true))
                    .ToArray();
                if (drivers.Length != 1)
                    throw new System.InvalidOperationException(
                        "The existing task-lab scene must contain exactly one UpperLimbTaskLabDriver.");
                Debug.Log("[UpperLimbTaskLab] Existing separate task-lab scene is valid: " + LabScene);
            }
            finally
            {
                if (lab.IsValid() && lab.isLoaded)
                    EditorSceneManager.CloseScene(lab, true);
            }
        }
    }
}
