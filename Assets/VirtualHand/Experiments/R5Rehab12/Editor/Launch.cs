using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Neuralife.Rehab.Editor
{
    public static class Launch
    {
        public static void Make(string id)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var runner=new GameObject("Rehab • "+id).AddComponent<RehabView>();
            runner.module=id;
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Selection.activeObject=runner;
        }
        [MenuItem("Neuralife/R5/M02")] static void M02() => Make("M02");
    }
}
