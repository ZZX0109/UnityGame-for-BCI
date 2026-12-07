#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.DexterousInputLab.Editor
{
    /// <summary>
    /// Builds the task-owned lab scene directly without changing the shared
    /// project EditorBuildSettings scene list.
    /// </summary>
    public static class DexterousInputLabStandaloneBuildMenu
    {
        private const string ScenePath =
            "Assets/VirtualHand/Experiments/DexterousInputLab/Scenes/DexterousInputLab.unity";
        private const BuildTarget Target = BuildTarget.StandaloneWindows64;

        [MenuItem("Neuralife/Experiments/Build Dexterous Input Lab Player...")]
        private static void BuildPlayer()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            {
                EditorUtility.DisplayDialog("Dexterous Input Lab",
                    "Stop Play Mode and wait for script compilation before building.", "OK");
                return;
            }

            if (!File.Exists(ScenePath))
            {
                EditorUtility.DisplayDialog("Dexterous Input Lab",
                    "The lab scene was not found at " + ScenePath, "OK");
                return;
            }

            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, Target))
            {
                EditorUtility.DisplayDialog("Dexterous Input Lab",
                    "The Unity Windows x64 build module is not installed.", "OK");
                return;
            }

            var projectDirectory = Directory.GetParent(Application.dataPath)?.FullName;
            if (string.IsNullOrEmpty(projectDirectory))
            {
                Debug.LogError("[CODEX-H12-005] Could not resolve the Unity project directory.");
                return;
            }

            var suggestedDirectory = Path.Combine(projectDirectory, "Builds");
            var suggestedName = "DexterousInputLab_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var outputPath = EditorUtility.SaveFilePanel(
                "Build Dexterous Input Lab", suggestedDirectory, suggestedName, "exe");
            if (string.IsNullOrEmpty(outputPath))
                return;

            if (File.Exists(outputPath))
            {
                EditorUtility.DisplayDialog("Dexterous Input Lab",
                    "Choose a new output filename so an existing build is not overwritten.", "OK");
                return;
            }

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = outputPath,
                target = Target,
                options = BuildOptions.None
            };

            var report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
            {
                Debug.LogError("[CODEX-H12-005] Dexterous Input Lab build " +
                    report.summary.result + "; errors=" + report.summary.totalErrors +
                    "; output=" + outputPath);
                EditorUtility.DisplayDialog("Dexterous Input Lab",
                    "Build " + report.summary.result + " with " +
                    report.summary.totalErrors + " error(s). See the Unity Console.", "OK");
                return;
            }

            Debug.Log("[CODEX-H12-005] Built standalone lab: " + outputPath +
                " (" + report.summary.totalSize + " bytes)");
            EditorUtility.DisplayDialog("Dexterous Input Lab",
                "Windows x64 build completed.\n" + outputPath, "OK");
        }
    }
}
#endif
