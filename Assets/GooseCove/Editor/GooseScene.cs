using GooseCove.Sorting;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.GooseCoveEditor
{
    public static class GooseScene
    {
        [MenuItem("Tools/Goose Cove/Create Playable Scene")]
        public static void Create()
            => CreateScene("GooseCove", typeof(GooseTable));

        [MenuItem("Tools/Goose Cove/Create Free Hand Sandbox")]
        public static void CreateWorkshop()
            => CreateScene("FreeHandSandbox", typeof(GooseCove.Workshop.FreeHandSandbox));

        static void CreateScene(string name, System.Type component)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject(name, component);
            var path = AssetDatabase.GenerateUniqueAssetPath("Assets/GooseCove/" + name + ".unity");
            if (!EditorSceneManager.SaveScene(scene, path))
                throw new System.IO.IOException("Could not save " + path);
            Selection.activeGameObject = root;
            Debug.Log("Goose Cove ready at " + path + ". Press Play. Build settings left unchanged.");
        }
    }
}
