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
        // Batch-only. Never alters EditorBuildSettings.scenes or replaces a user's scene.
        public static void BuildStandalone()
        {
            if(!Application.isBatchMode)throw new System.InvalidOperationException("Use batch mode");
            string output=System.Environment.GetEnvironmentVariable("NEURALIFE_R61_EXE");
            if(string.IsNullOrEmpty(output)||!System.IO.Path.IsPathRooted(output)||System.IO.File.Exists(output))
                throw new System.InvalidOperationException("Set NEURALIFE_R61_EXE to a new absolute exe path");
            var previous=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            var path=AssetDatabase.GenerateUniqueAssetPath("Assets/VirtualHand/Experiments/R6/R61Batch.unity");
            try{
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
                new GameObject("R6.1 isolated lab").AddComponent<R6Lab>();
                if(!EditorSceneManager.SaveScene(scene,path))throw new System.IO.IOException("Save temporary scene");
                var report=BuildPipeline.BuildPlayer(new[]{path},output,BuildTarget.StandaloneWindows64,BuildOptions.Development);
                if(report.summary.result!=UnityEditor.Build.Reporting.BuildResult.Succeeded)
                    throw new System.InvalidOperationException(report.summary.result.ToString());
            }finally{
                if(previous.IsValid()&&previous.isLoaded)UnityEngine.SceneManagement.SceneManager.SetActiveScene(previous);
                if(scene.IsValid()&&scene.isLoaded)EditorSceneManager.CloseScene(scene,true);
                AssetDatabase.DeleteAsset(path);
            }
        }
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
