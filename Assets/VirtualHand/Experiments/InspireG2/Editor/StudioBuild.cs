using System.Linq;
using System;
using System.IO;
using System.Collections.Generic;
using Neuralife.G2;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine.XR.Management;

public static class StudioBuild
{
    const string Lab="Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
    public const string Scene="Assets/VirtualHand/Experiments/InspireG2/EEGStudio.unity";
    public static void Prepare()
    {
        var s=EditorSceneManager.OpenScene(Lab);
        foreach(var root in s.GetRootGameObjects())
        {
            foreach(var c in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(!c)continue;
                var type=c.GetType().Name;
                Debug.Log("[Studio] "+root.name+" / "+type);
                if(type.StartsWith("UpperLimbLab")||type=="UpperLimbTraceRecorder"||type=="UpperLimbReplayPlayer"||type=="UpperLimbPhysicalGraspPort")c.enabled=false;
            }
            if(root.name=="LabFloor"||root.name.Contains("Goal"))root.SetActive(false);
        }
        var app=new GameObject("Neuralife EEG Studio").AddComponent<EEGStudio>();
        app.body=UnityEngine.Object.FindObjectOfType<BilateralUpperLimbController>();
        app.cam=UnityEngine.Object.FindObjectOfType<Camera>();
        if(!app.cam||!app.body||!EditorSceneManager.SaveScene(s,Scene))throw new Exception("Missing rig");
    }
    public static void Windows()
    {
        if(!File.Exists(Scene))Prepare();
        foreach(string n in new[]{"ArmModel","G2Model"})if(!Resources.Load<TextAsset>(n))throw new Exception("Missing "+n);
        EditorBuildSettings.TryGetConfigObject<XRGeneralSettingsPerBuildTarget>(XRGeneralSettings.k_SettingsKey,out var settings);
        var xr=settings?settings.SettingsForBuildTarget(BuildTargetGroup.Standalone):null;
        var manager=xr?xr.AssignedSettings:null;
        var original=manager?new List<XRLoader>(manager.activeLoaders):null;
        var product=PlayerSettings.productName;var mode=PlayerSettings.fullScreenMode;var version=PlayerSettings.bundleVersion;
        int w=PlayerSettings.defaultScreenWidth,h=PlayerSettings.defaultScreenHeight;
        // Build only the Studio scene. Never relocate shared assets from the unified project.
        if(Directory.Exists("Assets/StreamingAssets") && Directory.EnumerateFiles("Assets/StreamingAssets","*",SearchOption.AllDirectories)
            .Any(path=>!path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Studio requires an isolated build copy without StreamingAssets.");
        try
        {
            if(manager&&!manager.TrySetLoaders(new List<XRLoader>()))throw new Exception("XR isolation");
            PlayerSettings.productName="Neuralife EEG Studio";PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
            PlayerSettings.bundleVersion=Environment.GetEnvironmentVariable("STUDIO_VERSION")??"1.0-dev";
            PlayerSettings.defaultScreenWidth=1440;PlayerSettings.defaultScreenHeight=900;
            var result=BuildPipeline.BuildPlayer(new[]{Scene},"BuildOutput/EEGStudio/NeuralifeEEGStudio.exe",BuildTarget.StandaloneWindows64,BuildOptions.None);
            if(result.summary.result!=UnityEditor.Build.Reporting.BuildResult.Succeeded)throw new Exception(result.summary.result.ToString());
        }
        finally
        {
            PlayerSettings.productName=product;PlayerSettings.fullScreenMode=mode;
            PlayerSettings.defaultScreenWidth=w;PlayerSettings.defaultScreenHeight=h;PlayerSettings.bundleVersion=version;
            if(manager&&!manager.TrySetLoaders(original))throw new Exception("Restore XR");
        }
    }
}
