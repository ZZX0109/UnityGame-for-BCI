using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace GooseCove.Station
{
    public static class StationBuild
    {
        const string Room="Assets/Neuralife/Wheelchair/WheelchairIndoor.unity";

        [MenuItem("Tools/Goose Cove/Play E50 Breakfast")]
        public static void Play()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(Room);
            SessionState.SetBool("Neuralife.E50Once",true);
            SessionState.SetBool("GooseCove.StationOnce",true);
            EditorApplication.EnterPlaymode();
        }
        public static void Windows()
        {
            string[] args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"-gooseOutput");
            if (!Application.isBatchMode || i<0 || i+1>=args.Length || !Path.IsPathRooted(args[i+1]))
                throw new ArgumentException("Expected -gooseOutput with an absolute path");
            string file=Path.GetFullPath(args[i+1]), folder=Path.GetDirectoryName(file);
            if (Directory.Exists(folder) || !file.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Use a new output directory");
            Directory.CreateDirectory(folder);
            var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes=new[]{Room},
                locationPathName=file,target=BuildTarget.StandaloneWindows64
            });
            if(report.summary.result!=BuildResult.Succeeded) throw new IOException("E50 breakfast build failed");
        }
    }
}
