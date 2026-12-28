using System;
using System.IO;
using System.Linq;
using Neuralife.LowerLimb;
using UnityEngine;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine.Rendering;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using Unity.XR.OpenXR.Features.PICOSupport;
using Object=UnityEngine.Object;

namespace Neuralife.VirtualHand.Editor
{
    public static class UnifiedHumanBuild
    {
        const string Root="Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/";
        const string Models=Root+"Models/";
        static Material Paint(string name,int rgb)
        {
            string path="Assets/Resources/Motion/"+name+".mat";
            var m=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(!m){m=new Material(Shader.Find("Standard"));AssetDatabase.CreateAsset(m,path);}
            m.color=new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
            if(name=="Porcelain")m.shader=Shader.Find("Neuralife/SatinStudy");
            else m.SetFloat("_Glossiness",.21f);
            EditorUtility.SetDirty(m);
            return m;
        }
        [MenuItem("Neuralife/LL01/Rebuild bound avatars")]
        public static void Bind()
        {
            foreach(string name in new[]{"Atlas","Iris"}){
                string path=Models+name+".fbx";
                var importer=(ModelImporter)AssetImporter.GetAtPath(path);
                importer.animationType=ModelImporterAnimationType.Generic;
                importer.avatarSetup=ModelImporterAvatarSetup.NoAvatar;
                importer.importAnimation=false;importer.isReadable=true;
                importer.optimizeGameObjects=false;importer.SaveAndReimport();
                var go=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
                go.name=name;
                var skin=go.AddComponent<HumanSkin>();
                var rig=go.GetComponentsInChildren<Transform>();
                Transform Bone(string key)=>rig.Single(t=>t.name==key);
                skin.pelvis=Bone("pelvis");skin.spine=Bone("spine_01");skin.head=Bone("head");
                skin.leftWrist=Bone("hand_l");skin.rightWrist=Bone("hand_r");
                skin.left=new LegBinding(rig,-1); skin.right=new LegBinding(rig,1);
                skin.matte=Paint("Porcelain",0xe6ecf1);skin.graphite=Paint("Graphite",0x7a92a9);
                Material Fabric(Material m){
                    switch(m.name){
                        case "Skin":return Paint(name+"Skin",name=="Atlas"?0xc78863:0xe4ac89);
                        case "Compression":return Paint(m.name,0x253553);
                        case "Jersey":return Paint(name+m.name,name=="Atlas"?0x147688:0x4269ad);
                        case "Panel":return Paint(m.name,0x192f4b);
                        case "Trim":return Paint(m.name,0x56dfca);
                        case "Crop":return Paint(m.name,0x30232a);
                        case "Copper":return Paint(m.name,0x392a31);
                        case "Ice":return Paint(m.name,0xeaf7fc);
                        case "Brow":return Paint(m.name,0x422d2b);
                        case "Line":return Paint(m.name,0x211c22);
                        case "Light":return Paint(m.name,0xfffdfa);
                        case "Lips":
                            var face=Paint(name+m.name,name=="Atlas"?0xc78863:0xe4ac89);
                            face.mainTexture=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/Motion/"+name+"Face.png");
                            return face;
                        case "Sclera":return Paint(m.name,0xd3cabd);
                        case "Iris":return Paint("Pupil",0x3c2824);
                        default:throw new InvalidDataException(m.name);
                    }
                }
                foreach(var sm in go.GetComponentsInChildren<SkinnedMeshRenderer>()){
                    Debug.Log($"[LL01] {name} {sm.name} {sm.sharedMesh.vertexCount} {string.Join(",",sm.sharedMaterials.Select(m=>m.name))} {sm.transform.lossyScale}");
                    sm.updateWhenOffscreen=true;
                    sm.sharedMaterials=sm.sharedMaterials.Select(Fabric).ToArray();
                    switch(sm.name){
                        case "Performance":skin.surface=sm;break;
                        case "Portrait":skin.portrait=sm;break;
                        case "Gaze":skin.eyes=sm;break;
                        case "Form":skin.form=sm;break;
                    }
                }
                if(!skin.surface||!skin.eyes||!skin.portrait||!skin.form)throw new InvalidDataException(name);
                skin.form.enabled=false;
                PrefabUtility.SaveAsPrefabAsset(go,Models+name+".prefab");
                Object.DestroyImmediate(go);
            }
            AssetDatabase.SaveAssets();
        }

        [MenuItem("Neuralife/LL01/Preview motion models")]
        public static void Preview()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode || !UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(Root+"NeuralifeLowerLimbLab.unity");
            SessionState.SetBool("LL01.MotionPreview",true);
            EditorApplication.isPlaying=true;
        }

        [InitializeOnLoadMethod]
        static void WatchPreview()
        {
            EditorApplication.playModeStateChanged+=state=>{
                if(state!=PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("LL01.MotionPreview",false))return;
                SessionState.EraseBool("LL01.MotionPreview");
                EditorApplication.delayCall+=()=> {
                    var game=EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
                    game.maximized=true;game.Focus();
                };
                var lab=Object.FindObjectOfType<LowerLimbLab>();
                var shelf=Object.FindObjectOfType<Neuralife.VirtualHand.Experiments.PhysicalGrasp.HandTaskShelf>();
                if(lab && shelf && shelf.EnterLoaded("Legs"))
                    Debug.Log("[LL01] Preview "+lab.Avatar.name+" "+lab.gameObject.scene.path);
            };
        }

        public static void Rebuild(){Bind();Build();}
        public static void Build()
        {
            var target=EditorUserBuildSettings.activeBuildTarget;
            bool vr=target==BuildTarget.Android;
            if(!vr && target!=BuildTarget.StandaloneWindows64)throw new InvalidOperationException(target.ToString());
            var group=BuildTargetGroup.Android;
            var id=PlayerSettings.GetApplicationIdentifier(group);
            var backend=PlayerSettings.GetScriptingBackend(group);
            var arch=PlayerSettings.Android.targetArchitectures;
            var min=PlayerSettings.Android.minSdkVersion;
            var apis=PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            var auto=PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android);
            var product=PlayerSettings.productName;
            var colorSpace=PlayerSettings.colorSpace;
            var sdk=EditorUserBuildSettings.buildAppBundle;
            var pico=vr?PICOProjectSetting.GetProjectConfig():null;
            bool eye=vr&&pico.isEyeTracking,hand=vr&&pico.isHandTracking;
            var off=vr?OpenXRSettings.GetSettingsForBuildTargetGroup(group).GetFeatures<OpenXRFeature>()
                .Where(f=>f&&f.enabled&&(f.GetType().Name=="EyeGazeInteraction"||f.GetType().Name=="HandTracking")).ToArray():Array.Empty<OpenXRFeature>();
            try{
                PlayerSettings.productName="Neuralife LL01 Human";
                if(vr){
                    PlayerSettings.colorSpace=ColorSpace.Linear;
                    pico.isEyeTracking=pico.isHandTracking=false;
                    foreach(var f in off)f.enabled=false;
                    PlayerSettings.SetApplicationIdentifier(group,"com.neuralife.ll01.human1224");
                    PlayerSettings.SetScriptingBackend(group,ScriptingImplementation.IL2CPP);
                    PlayerSettings.Android.targetArchitectures=AndroidArchitecture.ARM64;
                    PlayerSettings.Android.minSdkVersion=AndroidSdkVersions.AndroidApiLevel29;
                    PlayerSettings.SetUseDefaultGraphicsAPIs(target,false);
                    PlayerSettings.SetGraphicsAPIs(target,new[]{GraphicsDeviceType.OpenGLES3});
                    EditorUserBuildSettings.buildAppBundle=false;
                }
                var dir=Environment.GetEnvironmentVariable("LL01_OUTPUT")??"BuildOutput/LL01";
                Directory.CreateDirectory(dir);
                var result=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
                    scenes=new[]{Root+"NeuralifeLowerLimbLab.unity"},target=target,
                    locationPathName=Path.Combine(dir,vr?"LL01.apk":"Windows/LL01.exe")});
                if(result.summary.result!=BuildResult.Succeeded)throw new Exception(result.summary.result.ToString());
            }finally{
                PlayerSettings.productName=product;
                if(vr){
                    PlayerSettings.colorSpace=colorSpace;
                    pico.isEyeTracking=eye;pico.isHandTracking=hand;
                    foreach(var f in off)f.enabled=true;
                    PlayerSettings.SetApplicationIdentifier(group,id);PlayerSettings.SetScriptingBackend(group,backend);
                    PlayerSettings.Android.targetArchitectures=arch;PlayerSettings.Android.minSdkVersion=min;
                    PlayerSettings.SetGraphicsAPIs(target,apis);PlayerSettings.SetUseDefaultGraphicsAPIs(target,auto);
                    EditorUserBuildSettings.buildAppBundle=sdk;
                }
            }
        }
    }
}
