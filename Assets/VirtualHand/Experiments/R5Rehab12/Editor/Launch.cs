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
            var camera=new GameObject("R5 Camera").AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.035f,.086f,.133f);
            camera.cullingMask=0;
            camera.gameObject.AddComponent<AudioListener>();
            var runner=new GameObject("Rehab • "+id).AddComponent<RehabView>();
            runner.module=id;
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Selection.activeObject=runner;
        }
        [MenuItem("Neuralife/R5/M02")] static void M02() => Make("M02");
        [MenuItem("Neuralife/R5/M10")] static void M10() => Make("M10");
        [MenuItem("Neuralife/R5/M11")] static void M11() => Make("M11");
        [MenuItem("Neuralife/R5/M09")] static void M09() => Make("M09");
        [MenuItem("Neuralife/R5/M06")] static void M06() => Make("M06");
        [MenuItem("Neuralife/R5/M03")] static void M03() => Make("M03");
        [MenuItem("Neuralife/R5/M01")] static void M01() => Make("M01");
        [MenuItem("Neuralife/R5/M05")] static void M05() => Make("M05");
        [MenuItem("Neuralife/R5/M04")] static void M04() => Make("M04");
        [MenuItem("Neuralife/R5/M07")] static void M07() => Make("M07");
        [MenuItem("Neuralife/R5/M08")] static void M08() => Make("M08");
        [MenuItem("Neuralife/R5/M12")] static void M12() => Make("M12");
    }
}
