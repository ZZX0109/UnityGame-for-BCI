using System;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Build.Reporting;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand;
using System.IO;
using System.Reflection;
namespace Neuralife.G2.Editor
{
    public static class Build
    {
        public const string PathName="Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity";
        // Stamp the built scene only. Never attribute new sessions to the serialized R6 scene revision.
        [UnityEditor.Callbacks.PostProcessScene]
        public static void StampLab()
        {
            if(!BuildPipeline.isBuildingPlayer)return;
            var lab=UnityEngine.Object.FindObjectOfType<InspireLab>();
            if(lab!=null)lab.revision=Environment.GetEnvironmentVariable("G2_SHA")??"local";
        }
        [MenuItem("Neuralife/Inspire G2/Open Lab")]
        public static void Open(){if(EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())EditorSceneManager.OpenScene(PathName);}
        [MenuItem("Neuralife/Inspire G2/Rebuild Lab")]
        public static void Generate()
        {
            if(!Application.isBatchMode&&!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            var s=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var root=new GameObject("Inspire G2");
            root.AddComponent<BareHandTrackingSource>().enabled=false;
            var lab=root.AddComponent<InspireLab>();lab.revision=Environment.GetEnvironmentVariable("G2_SHA")??"local";
            var cam=new GameObject("Bench Camera").AddComponent<Camera>();cam.transform.SetParent(root.transform);
            cam.tag="MainCamera";cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color(.11f,.15f,.21f);
            cam.nearClipPlane=.01f;cam.farClipPlane=5;cam.orthographic=true;cam.orthographicSize=.19f;cam.transform.position=new Vector3(0,.13f,-.6f);
            void Sun(Vector3 dir,float strength)
            {
                var light=new GameObject("Studio").AddComponent<Light>();light.type=LightType.Directional;
                light.transform.SetParent(root.transform);light.transform.rotation=Quaternion.Euler(dir);light.intensity=strength;
            }
            Sun(new Vector3(32,36,0),1.1f);Sun(new Vector3(-25,-120,0),.72f);
            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;RenderSettings.ambientLight=new Color(.55f,.6f,.68f);
            if(!EditorSceneManager.SaveScene(s,PathName))throw new IOException();
        }
        public static void Twice(){Generate();Generate();}
        [MenuItem("Neuralife/Inspire G2/Build Windows")]
        public static void Windows()
        {
            var name=PlayerSettings.productName;var mode=PlayerSettings.fullScreenMode;
            try
            {
                PlayerSettings.productName="Neuralife Inspire G2";PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
                var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=new[]{PathName},target=BuildTarget.StandaloneWindows64,locationPathName="Builds/InspireG2/Windows/InspireG2Lab.exe"});
                if(report.summary.result!=BuildResult.Succeeded)throw new Exception(report.summary.result.ToString());
            }
            finally{PlayerSettings.productName=name;PlayerSettings.fullScreenMode=mode;}
        }
        public static void Pico()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Batch build only");
            Environment.SetEnvironmentVariable("NEURALIFE_BARE_HAND_APK_PATH",System.IO.Path.GetFullPath("Builds/InspireG2/InspireG2.apk"));
            var builder=typeof(Neuralife.VirtualHand.Editor.BareHandFreedomLabBuilder);
            builder.GetMethod("BuildPicoScene",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{PathName,"com.neuralife.inspireg2","Neuralife Inspire G2","InspireG2.apk"});
        }
    }
}
