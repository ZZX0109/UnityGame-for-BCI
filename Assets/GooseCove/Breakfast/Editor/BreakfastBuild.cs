using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GooseCove.Breakfast.Editor
{
    public static class BreakfastBuild
    {
        const string Generated = "Assets/GooseCove/Generated";

        [MenuItem("Tools/Goose Cove/Create Breakfast Scene")]
        public static void Create()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("Breakfast", typeof(BreakfastTable));
            string path = AssetDatabase.GenerateUniqueAssetPath("Assets/GooseCove/Breakfast/Breakfast.unity");
            SaveNew(scene, path);
            Selection.activeGameObject = root;
            Debug.Log("Breakfast ready at " + path + ". Press Play. Build settings left unchanged.");
        }

        static void SaveNew(Scene scene, string path)
        {
            if (File.Exists(path) || File.Exists(path + ".meta") || !EditorSceneManager.SaveScene(scene, path))
                throw new IOException("Could not create a new scene at " + path);
        }

        static string OutputPath()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-gooseOutput");
            if (i < 0 || i + 1 >= args.Length || !Path.IsPathRooted(args[i + 1]) ||
                Path.GetPathRoot(args[i + 1]).Length < 3 ||
                !string.Equals(Path.GetExtension(args[i + 1]), ".exe", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Expected -gooseOutput <absolute Windows .exe path>");
            string path = Path.GetFullPath(args[i + 1]);
            string directory = Path.GetDirectoryName(path);
            if (Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length != 0)
                throw new IOException("Use a fresh build directory. Preserving " + directory);
            return path;
        }

        // Keep the two generated scenes separate from hand-authored scenes. Compare a saved
        // scene to a fresh default instance before reuse and never rewrite a changed scene.
        static string Prepare(string name, Type component)
        {
            string path = Generated + "/" + name + ".unity";
            // The command-line editor starts on an untitled scene and cannot open additive scenes.
            if (!Application.isBatchMode) throw new BuildFailedException("Use -batchmode for Windows builds");
            var draft = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            try
            {
                if (SceneManager.GetActiveScene() != draft)
                    throw new BuildFailedException("Cannot activate a clean scene for " + name);
                var expected = new GameObject(name, component).GetComponent(component);
                if (name == "GooseClassic")
                {
                    var settings = new SerializedObject(expected);
                    settings.FindProperty("fixedSeed").intValue = 74;
                    settings.FindProperty("recordEvents").boolValue = true;
                    settings.FindProperty("autoSelectRay").boolValue = false;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                if (!File.Exists(path))
                {
                    SaveNew(draft, path);
                    return path;
                }
                string defaults = JsonUtility.ToJson(expected);
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                var roots = scene.GetRootGameObjects();
                var actual = roots.Length == 1 ? roots[0].GetComponent(component) as MonoBehaviour : null;
                if (scene.isDirty || !actual || !actual.isActiveAndEnabled || actual.name != name ||
                    actual.GetComponents<Component>().Length != 2 || actual.transform.childCount != 0 ||
                    actual.transform.position != Vector3.zero || actual.transform.rotation != Quaternion.identity ||
                    actual.transform.localScale != Vector3.one ||
                    defaults != JsonUtility.ToJson(actual))
                    throw new BuildFailedException("Unexpected generated scene. Preserving " + path);
                return path;
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        public static void Windows()
        {
            string path = OutputPath();
            if (!AssetDatabase.IsValidFolder(Generated) &&
                string.IsNullOrEmpty(AssetDatabase.CreateFolder("Assets/GooseCove", "Generated")))
                throw new IOException("Cannot create " + Generated);
            string breakfast = Prepare("Breakfast", typeof(BreakfastTable));
            var classic = Type.GetType("GooseCove.Sorting.GooseTable, Neuralife.GooseCove");
            if (classic == null) Debug.LogWarning("GooseTable unavailable. Building Breakfast only.");
            string[] scenes = classic == null ? new[] { breakfast }
                : new[] { breakfast, Prepare("GooseClassic", classic) };
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes = scenes, locationPathName = path, target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            });
            if (report == null || report.summary.result != BuildResult.Succeeded || !File.Exists(path))
                throw new BuildFailedException("Breakfast build did not produce " + path);
            Debug.Log("Breakfast Windows x64 built at " + path + " from " + string.Join(", ", scenes));
        }
    }
}
