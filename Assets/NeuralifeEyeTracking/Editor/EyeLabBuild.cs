using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using Unity.XR.OpenXR.Features.PICOSupport;

namespace Neuralife.EyeTracking.Editor
{
    public static class EyeLabBuild
    {
        public const string Scene = "Assets/NeuralifeEyeTracking/NeuralifeEyeTrackingLab.unity";
        public const string AppId = "com.neuralife.eyetrackinglab";
        public static void CreateScene()
        {
            if (File.Exists(Scene)) throw new BuildFailedException("Scene already exists");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var origin = new GameObject("OpenXR tracking origin");
            var head = new GameObject("Eye lab camera", typeof(Camera), typeof(AudioListener));
            head.tag = "MainCamera";
            head.transform.SetParent(origin.transform, false);
            var camera = head.GetComponent<Camera>();
            camera.nearClipPlane = .03f;
            camera.farClipPlane = 50;
            camera.fieldOfView = 44;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.038f, .092f, .135f);
            var lab = new GameObject("NeuralifeEyeTrackingLab").AddComponent<NeuralifeEyeTrackingLab>();
            lab.sensor = lab.GetComponent<GazeSensor>();
            lab.sensor.trackingOrigin = origin.transform;
            lab.sensor.driveHead = true;
            lab.sensor.view = camera;
            lab.sensor.source = GazeSource.SimulatedMouse;
            if (!EditorSceneManager.SaveScene(scene, Scene)) throw new BuildFailedException("Cannot save eye lab");
            if (!EditorBuildSettings.scenes.Any(s => s.path == Scene))
                EditorBuildSettings.scenes = EditorBuildSettings.scenes.Concat(new[] { new EditorBuildSettingsScene(Scene, true) }).ToArray();
            AssetDatabase.SaveAssets();
        }
        [MenuItem("Neuralife/Eye Tracking/Open lab")]
        public static void Open()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(Scene);
        }

        [MenuItem("Neuralife/Eye Tracking/Configure OpenXR")]
        public static void Configure()
        {
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget settings))
                throw new BuildFailedException("Missing project XR settings");
            foreach (var group in new[] { BuildTargetGroup.Android, BuildTargetGroup.Standalone })
            {
                if (!settings.HasSettingsForBuildTarget(group)) settings.CreateDefaultSettingsForBuildTarget(group);
                if (!settings.HasManagerSettingsForBuildTarget(group)) settings.CreateDefaultManagerSettingsForBuildTarget(group);
                var general = settings.SettingsForBuildTarget(group);
                general.InitManagerOnStart = group == BuildTargetGroup.Android;
                general.Manager.automaticLoading = general.Manager.automaticRunning = general.InitManagerOnStart;
                if (!XRPackageMetadataStore.AssignLoader(general.Manager, typeof(OpenXRLoader).FullName, group))
                    throw new BuildFailedException("Cannot assign OpenXR to " + group);
                FeatureHelpers.RefreshFeatures(group);
                var xr = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
                var names = group == BuildTargetGroup.Android ?
                    new[] { "EyeGazeInteraction", "PICOFeature", "PICO4ControllerProfile", "HandTracking" } :
                    new[] { "EyeGazeInteraction", "HandTracking" };
                foreach (var name in names)
                {
                    var feature = xr.GetFeatures<OpenXRFeature>().SingleOrDefault(f => f && f.GetType().Name == name);
                    if (!feature) throw new BuildFailedException("Missing XR feature " + name);
                    feature.enabled = true;
                    EditorUtility.SetDirty(feature);
                }
                xr.renderMode = OpenXRSettings.RenderMode.SinglePassInstanced;
                xr.depthSubmissionMode = OpenXRSettings.DepthSubmissionMode.None;
                EditorUtility.SetDirty(general.Manager); EditorUtility.SetDirty(general); EditorUtility.SetDirty(xr);
            }
            var pico = PICOProjectSetting.GetProjectConfig();
            pico.isEyeTracking = true;
            pico.isHandTracking = true;
            pico.isEyeTrackingCalibration = false; // Eye Lab performs its own calibration without a PUI activity.
            EditorUtility.SetDirty(pico);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            VerifyAndroid();
            Debug.Log("[EyeLab] OpenXR configured for Android and opt-in PCVR");
        }

        [MenuItem("Neuralife/Eye Tracking/Verify PICO configuration")]
        public static void VerifyAndroid()
        {
            var xr=OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            if(!xr) throw new BuildFailedException("No Android OpenXR settings");
            foreach(string expected in new[]{"EyeGazeInteraction","PICOFeature","PICO4ControllerProfile","HandTracking"})
                if(!xr.GetFeatures<OpenXRFeature>().Any(f=>f && f.enabled && f.GetType().Name==expected))
                    throw new BuildFailedException(expected+" missing or disabled after configuration");
            var pico=PICOProjectSetting.GetProjectConfig();
            if(!pico.isEyeTracking || !pico.isHandTracking || pico.isEyeTrackingCalibration)
                throw new BuildFailedException("Require eye and hand tracking with in-app calibration");
            Debug.Log("[EyeLab] PICO configuration OK. Runtime permission and tracked samples still required.");
        }

        [MenuItem("Neuralife/Eye Tracking/Build Windows demo")]
        public static void BuildWindows()
        {
            string product = PlayerSettings.productName;
            var mode = PlayerSettings.fullScreenMode;
            int width = PlayerSettings.defaultScreenWidth, height = PlayerSettings.defaultScreenHeight;
            try
            {
                PlayerSettings.productName = "Neuralife Eye Lab";
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                PlayerSettings.defaultScreenWidth = 1440;
                PlayerSettings.defaultScreenHeight = 810;
                Directory.CreateDirectory("BuildOutput/EyeLab/Windows");
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes = new[] { Scene, "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
                        "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity" },
                    target = BuildTarget.StandaloneWindows64,
                    locationPathName = "BuildOutput/EyeLab/Windows/NeuralifeEyeTrackingLab.exe"
                });
                if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException(report.summary.result.ToString());
            }
            finally
            {
                PlayerSettings.productName = product;
                PlayerSettings.fullScreenMode = mode;
                PlayerSettings.defaultScreenWidth = width; PlayerSettings.defaultScreenHeight = height;
                AssetDatabase.SaveAssets();
            }
        }

        [MenuItem("Neuralife/Eye Tracking/Build PICO APK")]
        public static void BuildAndroid() => BuildEyeApk(false);

        [MenuItem("Neuralife/Eye Tracking/Build side-by-side PICO calibration test")]
        public static void BuildCalibrationTest() => BuildEyeApk(true);

        [MenuItem("Neuralife/Eye Tracking/Build Eye 01")]
        public static void BuildStudy() => BuildEyeApk(false,true);
        [MenuItem("Neuralife/Eye Tracking/Build Eye 01 HandsOnly")]
        public static void BuildStudyHands() => BuildEyeApk(false,true,true);

        static void BuildEyeApk(bool trial,bool study=false,bool hands=false)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new BuildFailedException("Switch to Android before building the PICO lab");
            Configure();
            var group = BuildTargetGroup.Android;
            var id = PlayerSettings.GetApplicationIdentifier(group);
            var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            var originalOverride = settings.FindProperty("overrideDefaultApplicationIdentifier");
            bool overrideId = originalOverride != null && originalOverride.boolValue;
            var backend = PlayerSettings.GetScriptingBackend(group);
            var architectures = PlayerSettings.Android.targetArchitectures;
            var min = PlayerSettings.Android.minSdkVersion;
            var color = PlayerSettings.colorSpace;
            var apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            var useDefault = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android);
            var bundle = EditorUserBuildSettings.buildAppBundle;
            var product = PlayerSettings.productName;
            var originalCode = PlayerSettings.Android.bundleVersionCode;
            var pico=PICOProjectSetting.GetProjectConfig();
            var support=pico.handTrackingSupportType;
            try
            {
                if(study){
                    pico.handTrackingSupportType=hands?Unity.XR.PXR.HandTrackingSupport.HandsOnly:Unity.XR.PXR.HandTrackingSupport.ControllersAndHands;
                    EditorUtility.SetDirty(pico);AssetDatabase.SaveAssets();
                }
                if (trial) PlayerSettings.Android.bundleVersionCode=Math.Max(originalCode,8);
                PlayerSettings.productName = hands ? "Neuralife Eye 01 Hands" : study ? "Neuralife Eye 01" : trial ? "Neuralife Eye Check" : "Neuralife Eye Lab";
                PlayerSettings.SetApplicationIdentifier(group, hands ? AppId+".study01.hands" : study ? AppId+".study01" : trial ? AppId+".check" : AppId);
                PlayerSettings.SetScriptingBackend(group, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
                PlayerSettings.colorSpace = ColorSpace.Linear;
                EditorUserBuildSettings.buildAppBundle = false;
                var dir=study?Environment.GetEnvironmentVariable("NL_EYE01_OUTPUT"):null;
                var candidate=!string.IsNullOrWhiteSpace(dir);
                dir=candidate?Path.GetFullPath(dir):"BuildOutput/EyeLab";
                Directory.CreateDirectory(dir);
                var apk=Path.Combine(dir,hands?"NeuralifeEye01Hands.apk":study?"NeuralifeEye01.apk":
                    trial?"NeuralifeEyeCheck.apk":"NeuralifeEyeTrackingLab.apk");
                if(candidate && File.Exists(apk))throw new BuildFailedException("Choose a new candidate folder: "+apk);
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes = new[] { Scene }, target = BuildTarget.Android,
                    locationPathName = apk
                });
                if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException(report.summary.result.ToString());
            }
            finally
            {
                PlayerSettings.productName = product;
                PlayerSettings.SetApplicationIdentifier(group, id);
                settings.Update();
                if (originalOverride!=null)
                {
                    settings.FindProperty("overrideDefaultApplicationIdentifier").boolValue = overrideId;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                PlayerSettings.SetScriptingBackend(group, backend);
                if(study){
                    // The Android build can unload the original ScriptableObject.
                    var restored = PICOProjectSetting.GetProjectConfig();
                    restored.handTrackingSupportType = support;
                    EditorUtility.SetDirty(restored);
                }
                PlayerSettings.Android.bundleVersionCode = originalCode;
                PlayerSettings.Android.targetArchitectures = architectures;
                PlayerSettings.Android.minSdkVersion = min;
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, useDefault);
                PlayerSettings.colorSpace = color;
                EditorUserBuildSettings.buildAppBundle = bundle;
                AssetDatabase.SaveAssets();
            }
        }
    }
}
