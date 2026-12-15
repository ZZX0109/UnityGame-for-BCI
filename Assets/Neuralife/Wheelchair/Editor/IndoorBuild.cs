using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;
using Unity.XR.OpenXR.Features.PICOSupport;

namespace Neuralife.Wheelchair.Editor
{
    // This recipe uses the host's manual XR bootstrap, never the Street Crossing scene list.
    public static class IndoorBuild
    {
        const string Scene = "Assets/Neuralife/Wheelchair/WheelchairIndoor.unity";
        const string AppId = "com.neuralife.wheelchair.vr";

        static string Revision()
        {
            var start = new ProcessStartInfo("git", "rev-parse HEAD") {
                WorkingDirectory = Path.GetFullPath("."), UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardOutput = true
            };
            using var git = Process.Start(start);
            string sha = git.StandardOutput.ReadToEnd().Trim();
            git.WaitForExit();
            if (git.ExitCode != 0 || sha.Length != 40) throw new BuildFailedException("Missing Git revision");
            return sha;
        }

        [MenuItem("Neuralife/Wheelchair/Build Windows")]
        public static void Windows()
        {
            string sha = Revision();
            string folder = "BuildOutput/Wheelchair/Windows";
            Directory.CreateDirectory(folder);
            string product = PlayerSettings.productName, version = PlayerSettings.bundleVersion;
            var mode = PlayerSettings.fullScreenMode;
            try
            {
                PlayerSettings.productName = "Neuralife Wheelchair";
                PlayerSettings.bundleVersion = "1.0+" + sha;
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    target = BuildTarget.StandaloneWindows64, scenes = new[] { Scene },
                    locationPathName = folder + "/NeuralifeWheelchair.exe"
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException(report.summary.result.ToString());
                File.Copy("Design/Wheelchair/Elena.md",folder+"/Elena.md",true);
            }
            finally
            {
                PlayerSettings.productName = product;
                PlayerSettings.bundleVersion = version;
                PlayerSettings.fullScreenMode = mode;
                AssetDatabase.SaveAssets();
            }
        }

        [MenuItem("Neuralife/Wheelchair/Build PICO APK")]
        public static void Android()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new BuildFailedException("Switch the active target to Android first");
            Neuralife.XR.Editor.PicoProject.Validate();
            const BuildTargetGroup group = BuildTargetGroup.Android;
            string sha = Revision();
            var gaze = OpenXRSettings.GetSettingsForBuildTargetGroup(group).GetFeature<EyeGazeInteraction>();
            var pico = PICOProjectSetting.GetProjectConfig();
            if (!gaze || !pico) throw new BuildFailedException("Missing OpenXR gaze feature or PICO settings");
            string id = PlayerSettings.GetApplicationIdentifier(group);
            string product = PlayerSettings.productName, version = PlayerSettings.bundleVersion;
            bool eye = pico.isEyeTracking, enabled = gaze.enabled, bundle = EditorUserBuildSettings.buildAppBundle;
            var color = PlayerSettings.colorSpace;
            string folder = "BuildOutput/Wheelchair/PICO/" + sha.Substring(0, 12);
            Directory.CreateDirectory(folder);
            try
            {
                PlayerSettings.productName = "Neuralife Wheelchair";
                PlayerSettings.SetApplicationIdentifier(group, AppId);
                PlayerSettings.bundleVersion = "1.0+" + sha;
                PlayerSettings.colorSpace = ColorSpace.Linear;
                EditorUserBuildSettings.buildAppBundle = false;
                gaze.enabled = pico.isEyeTracking = true;
                EditorUtility.SetDirty(gaze);
                EditorUtility.SetDirty(pico);
                AssetDatabase.SaveAssets();
                if (!gaze.enabled || !pico.isEyeTracking) throw new BuildFailedException("Gaze option reset");
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    target = BuildTarget.Android, scenes = new[] { Scene },
                    locationPathName = folder + "/NeuralifeWheelchair.apk",
                    extraScriptingDefines = new[] { "NEURALIFE_PICO_XR" }
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException(report.summary.result.ToString());
                File.Copy("Design/Wheelchair/Elena.md",folder+"/Elena.md",true);
                File.WriteAllText(folder+"/build.txt", $"{sha}\n{Scene}\n{AppId}\n{Application.unityVersion}\n");
            }
            finally
            {
                PlayerSettings.productName = product;
                PlayerSettings.SetApplicationIdentifier(group, id);
                PlayerSettings.bundleVersion = version;
                PlayerSettings.colorSpace = color;
                EditorUserBuildSettings.buildAppBundle = bundle;
                // Player builds unload Resources. Restore the reloaded assets, not stale native handles.
                gaze = OpenXRSettings.GetSettingsForBuildTargetGroup(group).GetFeature<EyeGazeInteraction>();
                pico = PICOProjectSetting.GetProjectConfig();
                gaze.enabled = enabled;
                pico.isEyeTracking = eye;
                EditorUtility.SetDirty(gaze);
                EditorUtility.SetDirty(pico);
                AssetDatabase.SaveAssets();
            }
        }
    }
}
