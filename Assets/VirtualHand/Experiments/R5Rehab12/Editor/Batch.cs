using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.Rehab.Editor
{
    public static class Batch
    {
        // Single-scene build only. Never install, run, sign, or touch the project's scene list.
        public static void Build()
        {
            string id=Environment.GetEnvironmentVariable("R5_MODULE");
            string folder=Environment.GetEnvironmentVariable("R5_OUT");
            if(!Application.isBatchMode || id==null || !Catalog.All.ContainsKey(id) ||
                string.IsNullOrEmpty(folder) || !Path.IsPathRooted(folder) || Directory.Exists(folder))
                throw new BuildFailedException("R5 requires a known module and a new absolute output folder.");
            var target=EditorUserBuildSettings.activeBuildTarget;
            if(target!=BuildTarget.StandaloneWindows64 && target!=BuildTarget.Android)
                throw new BuildFailedException("Specify -buildTarget Win64 or Android.");
            if(target==BuildTarget.Android && PlayerSettings.Android.useCustomKeystore)
                throw new BuildFailedException("Use an isolated development project without a release keystore.");
            string extension=target==BuildTarget.Android?(EditorUserBuildSettings.buildAppBundle?".aab":".apk"):".exe";
            string scene=AssetDatabase.GenerateUniqueAssetPath("Assets/R5-"+id+"-"+Guid.NewGuid().ToString("N")+".unity");
            Launch.Make(id);
            if(!EditorSceneManager.SaveScene(SceneManager.GetActiveScene(),scene))
                throw new BuildFailedException("Could not write generated R5 scene.");
            try
            {
                Directory.CreateDirectory(folder);
                var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes=new[]{scene}, locationPathName=Path.Combine(folder,id+extension),
                    target=target, options=BuildOptions.Development
                });
                if(report.summary.result!=BuildResult.Succeeded)
                    throw new BuildFailedException(report.summary.result.ToString());
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                AssetDatabase.DeleteAsset(scene);
            }
        }
    }
}
