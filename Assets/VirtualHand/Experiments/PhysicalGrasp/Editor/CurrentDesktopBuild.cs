using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp.Editor
{
    public static class CurrentDesktopBuild
    {
        [MenuItem("Neuralife/Current/Build Desktop")]
        public static void Build()
        {
            var output = Environment.GetEnvironmentVariable("NL_DESKTOP_DIR")
                ?? Path.GetFullPath("BuildOutput/CurrentDesktop");
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0 || Path.GetFileNameWithoutExtension(scenes[0]) != "PhysicalGraspLab" ||
                scenes.Any(s => !File.Exists(s))) throw new InvalidOperationException("Check desktop build scenes");
            Directory.CreateDirectory(output);
            var report = BuildPipeline.BuildPlayer(scenes, Path.Combine(output, "NeuralifeDesktop.exe"),
                BuildTarget.StandaloneWindows64, BuildOptions.None);
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Desktop build failed: " + report.summary.result);
        }
    }
}
