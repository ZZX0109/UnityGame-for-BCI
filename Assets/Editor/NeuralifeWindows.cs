using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

// Build the optional lab entries without modifying the Street-only editor and PICO lists.
public static class NeuralifeWindows
{
    public static void Build()
    {
        var scenes = new[]
        {
            "Assets/StreetCrossing/Scenes/StreetCrossingScene.unity",
            "Assets/HandSyncLab/Scenes/HandSyncLab.unity",
            "Assets/UpperLimbMetricsLab/Scenes/UpperLimbMetricsLab.unity",
            "Assets/UpperLimbTaskLab/Scenes/UpperLimbTaskLab.unity"
        };
        const string output = "BuildOutput/CurrentWindows/Game03.exe";
        if (File.Exists(output)) throw new BuildFailedException("Choose a fresh delivery folder.");
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        var report = BuildPipeline.BuildPlayer(scenes, output, BuildTarget.StandaloneWindows64, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded)
            throw new BuildFailedException("Game03 compilation or packaging failed: " + report.summary.result);
    }
}
