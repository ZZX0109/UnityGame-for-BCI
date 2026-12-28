using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine.XR.Management;
using UnityEngine;

namespace Neuralife.G2.Editor
{
    public static class HandSyncBuild
    {
        const string PathRoot="Assets/VirtualHand/Experiments/InspireG2/";
        public const string Scene=PathRoot+"HandSyncLab.unity";
        [MenuItem("Neuralife/Hand Sync/Build offline bench scene")]
        public static void SceneOnly()
        {
            if(!Application.isBatchMode&&!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            var s=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            var cam=new GameObject("Preview surface").AddComponent<Camera>();
            cam.clearFlags=CameraClearFlags.SolidColor;
            cam.backgroundColor=new Color(.035f,.067f,.103f);cam.cullingMask=0;
            cam.tag="MainCamera";
            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight=new Color(.72f,.75f,.8f);
            foreach(int dir in new[]{1,-1})
            {
                var key=new GameObject("Studio "+dir).AddComponent<Light>();
                key.type=LightType.Directional;key.intensity=dir>0?1.13f:.72f;
                key.transform.rotation=Quaternion.Euler(dir*34,dir>0?28:203,0);
            }
            var lab=new GameObject("Three models | HS03").AddComponent<HandSyncLab>();
            lab.elenaPair=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab");
            lab.intentDemo=AssetDatabase.LoadAssetAtPath<TextAsset>(PathRoot+"HandSyncIntent.csv");
            lab.revision="HS03.1";
            if(!lab.intentDemo || !lab.elenaPair || !EditorSceneManager.SaveScene(s,Scene))
                throw new InvalidOperationException("Cannot create offline scene");
            Debug.Log("HS03 scene written");
        }
        public static void Windows()
        {
            EditorBuildSettings.TryGetConfigObject<XRGeneralSettingsPerBuildTarget>(
                XRGeneralSettings.k_SettingsKey,out var settings);
            var xr=settings?settings.SettingsForBuildTarget(BuildTargetGroup.Standalone):null;
            var manager=xr?xr.AssignedSettings:null;
            var original=manager?new List<XRLoader>(manager.activeLoaders):null;
            var product=PlayerSettings.productName;
            var mode=PlayerSettings.fullScreenMode;
            try
            {
                // The offline bench must never start the desktop XR loader.
                if(manager && !manager.TrySetLoaders(new List<XRLoader>()))
                    throw new InvalidOperationException("Could not isolate XR providers");
                PlayerSettings.productName="Neuralife HandSync";
                PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
                var build=BuildPipeline.BuildPlayer(new[]{Scene},Environment.GetEnvironmentVariable("NL_HS_EXE")??"BuildOutput/HandSync/Windows/HandSync.exe",
                    BuildTarget.StandaloneWindows64,BuildOptions.None);
                if(build.summary.result!=UnityEditor.Build.Reporting.BuildResult.Succeeded)
                    throw new InvalidOperationException(build.summary.result.ToString());
                Debug.Log("HS03 windows "+build.summary.guid+" "+build.summary.totalSize);
            }
            finally
            {
                PlayerSettings.productName=product;PlayerSettings.fullScreenMode=mode;
                if(manager && !manager.TrySetLoaders(original))
                    throw new InvalidOperationException("Could not restore original XR providers");
            }
        }
    }
}
