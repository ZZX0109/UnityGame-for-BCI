using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using Unity.XR.OpenXR.Features.PICOSupport;

namespace Neuralife.LowerLimb.Editor
{
    public static class H02PicoBuild
    {
        public const string AppId = "com.neuralife.ll01.h02profile";
        const string PicoAsset = "Assets/Resources/PICOProjectSetting.asset";
        const string PlayerAsset = "ProjectSettings/ProjectSettings.asset";

        static void Restore(string path, byte[] original)
        {
            // BuildPipeline can save temporary settings before the in-memory
            // restoration runs. Preserve the exact input, including omitted defaults.
            if (!original.SequenceEqual(File.ReadAllBytes(path)))
                File.WriteAllBytes(path, original);
            if (path.StartsWith("Assets/", StringComparison.Ordinal))
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            else if (path == PlayerAsset)
                // Skip the shutdown flush of newly materialized Android defaults.
                EditorUtility.ClearDirty(AssetDatabase.LoadAllAssetsAtPath(PlayerAsset)[0]);
            if (!original.SequenceEqual(File.ReadAllBytes(path)))
                throw new BuildFailedException("Settings restoration failed in this build copy: " + path);
        }

        // The SDK consults Resources.Load again after the player asset pipeline has
        // run. An in-memory-only change can disappear before manifest generation.
        static void SaveProfileSettings(PICOProjectSetting pico)
        {
            pico.isHandTracking = pico.isEyeTracking = pico.isEyeTrackingCalibration = false;
            EditorUtility.SetDirty(pico);
            AssetDatabase.SaveAssetIfDirty(pico);
            AssetDatabase.ImportAsset(PicoAsset, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            var saved = Resources.Load<PICOProjectSetting>("PICOProjectSetting");
            if (!saved || saved.isHandTracking || saved.isEyeTracking || saved.isEyeTrackingCalibration)
                throw new BuildFailedException("Cannot persist the temporary PICO profile.");
        }

        static void CheckManifest(string path)
        {
            using var input = File.OpenRead(path);
            using var archive = new ZipArchive(input, ZipArchiveMode.Read);
            var manifest = archive.GetEntry("AndroidManifest.xml");
            if (manifest == null) throw new BuildFailedException("No manifest in profile APK.");
            using var source = manifest.Open();
            using var data = new MemoryStream();
            source.CopyTo(data);
            // Android binary XML stores ASCII identifiers in UTF-8 or UTF-16
            // string pools. Fail closed if the package identifier is unreadable.
            var strings = Encoding.UTF8.GetString(data.ToArray()).Replace("\0", "");
            if (!strings.Contains(AppId))
                throw new BuildFailedException("Cannot confirm profile package in APK.");
            foreach (var permission in new[] { "com.picovr.permission.EYE_TRACKING",
                "com.picovr.permission.HAND_TRACKING", "android.permission.CAMERA",
                "android.permission.RECORD_AUDIO" })
                if (strings.Contains(permission))
                    throw new BuildFailedException("Reject profile APK with unexpected permission " + permission);
        }

        static OpenXRFeature[] CheckXr()
        {
            const BuildTargetGroup group = BuildTargetGroup.Android;
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey,
                out XRGeneralSettingsPerBuildTarget settings))
                throw new BuildFailedException("Missing XR settings.");
            var cfg = settings.SettingsForBuildTarget(group);
            if (!cfg || !cfg.InitManagerOnStart || !cfg.Manager ||
                !cfg.Manager.activeLoaders.Any(x => x is OpenXRLoader))
                throw new BuildFailedException("Android must auto-initialize OpenXR.");
            var xr = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (!xr) throw new BuildFailedException("Missing OpenXR settings.");
            var features = xr.GetFeatures<OpenXRFeature>();
            if (!features.Any(f => f && f.enabled && f.GetType().Name == "PICOFeature"))
                throw new BuildFailedException("Enable the PICO Android OpenXR feature in the build copy.");
            return features.Where(f => f && f.enabled &&
                (f.GetType().Name == "EyeGazeInteraction" || f.GetType().Name == "HandTracking")).ToArray();
        }

        public static void Build()
        {
            const BuildTarget target = BuildTarget.Android;
            if (!Application.isBatchMode || EditorUserBuildSettings.activeBuildTarget != target)
                throw new BuildFailedException("Use a dedicated Android build copy in batch mode.");
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-h02Apk");
            if (i < 0 || i+1 >= args.Length || !Path.IsPathRooted(args[i+1]) ||
                !args[i+1].EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                throw new BuildFailedException("Provide -h02Apk and a new absolute .apk path.");
            string path = Path.GetFullPath(args[i+1]);
            if (File.Exists(path) || Directory.Exists(path))
                throw new BuildFailedException("Choose a new APK path.");
            if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(H02PicoProbe.Scene))
                throw new BuildFailedException("Generate H02Studio in the build copy first.");
            var off = CheckXr();
            var pico = Resources.Load<PICOProjectSetting>("PICOProjectSetting");
            if (!pico || AssetDatabase.GetAssetPath(pico) != PicoAsset)
                throw new BuildFailedException("Missing or ambiguous " + PicoAsset);
            Directory.CreateDirectory(Path.GetDirectoryName(path));

            var xrPath = AssetDatabase.GetAssetPath(OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android));
            if (!xrPath.StartsWith("Assets/", StringComparison.Ordinal))
                throw new BuildFailedException("No local Android OpenXR settings asset.");
            var original = File.ReadAllBytes(PicoAsset);
            var xrOriginal = File.ReadAllBytes(xrPath);
            var playerOriginal = File.ReadAllBytes(PlayerAsset);
            try
            {
                SaveProfileSettings(pico);
                BuildPlayer(path, off);
                CheckManifest(path);
            }
            finally
            {
                // Attempt every restoration even if an individual import fails.
                try { Restore(PicoAsset, original); }
                finally
                {
                    try { Restore(xrPath, xrOriginal); }
                    finally { Restore(PlayerAsset, playerOriginal); }
                }
                Debug.Log("[LL01-H02 PERF] Restored the original PICO settings asset, OpenXR and player settings.");
            }
            Debug.Log("[LL01-H02 PERF] Built only, no device run. " + path);
        }

        static void BuildPlayer(string path, OpenXRFeature[] off)
        {
            const BuildTarget target = BuildTarget.Android;
            const BuildTargetGroup group = BuildTargetGroup.Android;
            var originalId = PlayerSettings.GetApplicationIdentifier(group);
            var backend = PlayerSettings.GetScriptingBackend(group);
            var bundle = EditorUserBuildSettings.buildAppBundle;
            var arch = PlayerSettings.Android.targetArchitectures;
            var minimum = PlayerSettings.Android.minSdkVersion;
            var color = PlayerSettings.colorSpace;
            var product = PlayerSettings.productName;
            var graphics = PlayerSettings.GetGraphicsAPIs(target);
            var auto = PlayerSettings.GetUseDefaultGraphicsAPIs(target);
            var stats = PlayerSettings.enableFrameTimingStats;
            var gl = PlayerSettings.enableOpenGLProfilerGPURecorders;
            var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath(PlayerAsset)[0]);
            const string overrideProperty = "overrideDefaultApplicationIdentifier";
            var originalOverride = settings.FindProperty(overrideProperty)?.boolValue;
            try
            {
                foreach (var feature in off) feature.enabled = false;
                PlayerSettings.productName = "Neuralife LL01 H02 Profile";
                PlayerSettings.SetApplicationIdentifier(group, AppId);
                PlayerSettings.SetScriptingBackend(group, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
                PlayerSettings.colorSpace = ColorSpace.Linear;
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
                PlayerSettings.SetGraphicsAPIs(target, new[]{ GraphicsDeviceType.OpenGLES3 });
                PlayerSettings.enableFrameTimingStats = true;
                PlayerSettings.enableOpenGLProfilerGPURecorders = true;
                EditorUserBuildSettings.buildAppBundle = false;
                var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes = new[]{ H02PicoProbe.Scene }, target = target, locationPathName = path,
                    extraScriptingDefines = new[]{ "LL01_H02_PROFILE" }, options = BuildOptions.None
                });
                if (result.summary.result != BuildResult.Succeeded || !File.Exists(path))
                    throw new BuildFailedException("H02 APK build failed: " + result.summary.result);
            }
            finally
            {
                foreach (var feature in off) feature.enabled = true;
                PlayerSettings.enableOpenGLProfilerGPURecorders = gl;
                PlayerSettings.enableFrameTimingStats = stats;
                PlayerSettings.SetGraphicsAPIs(target, graphics);
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, auto);
                PlayerSettings.colorSpace = color;
                PlayerSettings.Android.minSdkVersion = minimum;
                PlayerSettings.Android.targetArchitectures = arch;
                PlayerSettings.SetScriptingBackend(group, backend);
                PlayerSettings.productName = product;
                PlayerSettings.SetApplicationIdentifier(group, originalId);
                if (originalOverride.HasValue)
                {
                    settings.Update();
                    settings.FindProperty(overrideProperty).boolValue = originalOverride.Value;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                EditorUserBuildSettings.buildAppBundle = bundle;
            }
        }
    }
}
