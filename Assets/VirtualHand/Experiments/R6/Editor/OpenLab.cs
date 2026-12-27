using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.R6.Editor
{
    public static class OpenLab
    {
        const string Root="Neuralife/R6/";
        [MenuItem(Root+"Open Lab")] public static void Open()=>Create(0);
        [MenuItem(Root+"A EMG")] public static void A()=>Create(0);
        [MenuItem(Root+"B Door")] public static void B()=>Create(1);
        [MenuItem(Root+"C Sponge")] public static void C()=>Create(2);
        [MenuItem(Root+"D Key")] public static void D()=>Create(3);
        [MenuItem(Root+"E Reach")] public static void E()=>Create(4);
        [MenuItem(Root+"F Exo")] public static void F()=>Create(5);
        static void Create(int page)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var lab=new GameObject("Neuralife R6 | offline").AddComponent<R6Lab>();
            lab.Page=page;
            Selection.activeGameObject=lab.gameObject;
            Debug.Log("R6 temporary scene ready. Enter Play Mode. No device or external service.");
        }
    }
}
