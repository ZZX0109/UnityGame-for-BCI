using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.SceneManagement;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.XR.Management;
using UnityEngine.XR.Management;
using UnityEditor.SceneManagement;
using UnityEditor.Build.Reporting;
using Neuralife.VirtualHand.Editor;
using Neuralife.VirtualHand.RehabGlove;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.GloveVR
{
    // Stamp the player copy only. Authoring scenes and the source tree stay reproducible.
    public sealed class VrBuildIdentity : UnityEditor.Build.IProcessSceneWithReport
    {
        public int callbackOrder=>0;
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if(report==null||scene.path!=GloveVrBuild.PathVR)return;
            var lab=scene.GetRootGameObjects().Select(x=>x.GetComponent<GloveVrLab>()).Single(x=>x);
            lab.revision=SessionFiles.Revision();
            Debug.Log("VRLAB source "+lab.revision);
        }
    }
    public static class GloveVrBuild
    {
        const string Folder="Assets/VirtualHand/Experiments/RehabGloveVR/";
        public const string PathVR=Folder+"NeuralifeGloveVRLab.unity";
        const string Menu="Neuralife/Rehab Glove/";
        const string Out="BuildOutput/GloveVR/";
        static string Variant=>System.Environment.GetEnvironmentVariable("NEURALIFE_GRIP_TEST");
        static bool GripBuild=>Variant=="1"||Variant=="2";
        static string Id=>Variant=="2"?"com.neuralife.rehabglove.vr.grip.surface":
            GripBuild?"com.neuralife.rehabglove.vr.grip":"com.neuralife.rehabglove.vr";
        static string Product=>Variant=="2"?"Neuralife Grip VR 2":GripBuild?"Neuralife Grip VR":"Neuralife Glove VR";
        static string OutputApk=>Variant=="2"?"NeuralifeGripVR2.apk":GripBuild?"NeuralifeGripVR.apk":"NeuralifeGloveVR.apk";
        static InputActionProperty Pose(string path)=>new(new InputAction(type:InputActionType.PassThrough,binding:"<XRHMD>/"+path));
        [MenuItem(Menu+"Generate VR scene")]
        public static void Generate()
        {
            if(!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())throw new OperationCanceledException();
            Scene scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var origin=new GameObject("XR Origin").AddComponent<XROrigin>();
            var space=new GameObject("Tracking space").transform;
            space.SetParent(origin.transform,false);
            origin.CameraFloorOffsetObject=space.gameObject;
            origin.RequestedTrackingOriginMode=XROrigin.TrackingOriginMode.Device;
            origin.CameraYOffset=0;
            var cam=new GameObject("HMD",typeof(Camera),typeof(AudioListener)).GetComponent<Camera>();
            cam.transform.SetParent(space,false);
            cam.tag="MainCamera";
            cam.backgroundColor=new Color(.80f,.875f,.94f);
            cam.clearFlags=CameraClearFlags.SolidColor;
            cam.farClipPlane=18;cam.nearClipPlane=.025f;cam.fieldOfView=62;
            origin.Camera=cam;
            var pose=cam.gameObject.AddComponent<TrackedPoseDriver>();
            pose.positionInput=Pose("centerEyePosition");pose.rotationInput=Pose("centerEyeRotation");
            pose.trackingStateInput=Pose("trackingState");pose.updateType=TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
            new GameObject("Head dwell",typeof(EventSystem));
            var lab=new GameObject("Neuralife | Glove VR").AddComponent<GloveVrLab>();
            lab.head=cam;lab.space=space;
            lab.optical=lab.gameObject.AddComponent<BareHandTrackingSource>();
            lab.rig=lab.gameObject.AddComponent<GloveRehabRuntime>();
            lab.rig.enabled=false;
            lab.font=AssetDatabase.LoadAssetAtPath<Font>(Folder+"TrainingSans.ttf");
            lab.build=AssetDatabase.LoadAssetAtPath<TextAsset>(Folder+"Version.txt");
            lab.exampleData=AssetDatabase.LoadAssetAtPath<TextAsset>(Folder+"Example.bytes");
            if(!lab.exampleData)throw new InvalidOperationException("Offline example missing");
            if(!lab.font)throw new InvalidOperationException("Chinese font missing");
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab");
            var pair=Object.Instantiate(prefab,space,false);
            pair.name="Elena | VR hands";
            // The original prefab stays intact. The training instance has no competing input writers.
            foreach(var script in pair.GetComponentsInChildren<MonoBehaviour>(true))
                if(!(script is HandRigDriver))script.enabled=false;
            foreach(var animator in pair.GetComponentsInChildren<Animator>(true))animator.enabled=false;
            foreach(var driver in pair.GetComponentsInChildren<HandRigDriver>(true))
            {
                int i=driver.IsMirrored?0:1;
                if(i==0)lab.rig.leftDriver=driver;else lab.rig.rightDriver=driver;
                Transform w=driver.transform;
                while(w && !w.name.ToLowerInvariant().Contains("wrist"))w=w.parent;
                if(!w)throw new InvalidOperationException("No wrist");
                lab.wrist[i]=w;w.SetParent(space,true);
                w.localScale=Vector3.one;
                w.localPosition=new Vector3((i==0?-1:1)*.14f,-.36f,.29f);
            }
            // Disabled components still run Awake and can claim the exclusive control writer.
            if(pair.GetComponentsInChildren<HandRigDriver>(true).Length!=0)throw new Exception("Undetached wrist");
            Object.DestroyImmediate(pair);
            RenderSettings.ambientMode=AmbientMode.Flat;
            RenderSettings.ambientLight=new Color(.58f,.64f,.71f);
            var sun=new GameObject("Soft daylight").AddComponent<Light>();
            sun.type=LightType.Directional;sun.intensity=.84f;sun.shadows=LightShadows.Soft;
            sun.transform.rotation=Quaternion.Euler(46,-36,0);
            if(!EditorSceneManager.SaveScene(scene,PathVR))throw new IOException(PathVR);
        }
        static string Audit()
        {
            var s=EditorSceneManager.OpenScene(PathVR);
            var all=s.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<Transform>(true)).ToArray();
            int Count<T>() where T:Component=>all.Count(x=>x.GetComponent<T>());
            var lab=Object.FindObjectOfType<GloveVrLab>();
            if(!lab.exampleData||Count<Camera>()!=1||Count<XROrigin>()!=1||Count<EventSystem>()!=1||Count<AudioListener>()!=1||
               Count<HandRigDriver>()!=2||Count<BareHandTrackingSource>()!=1||Count<GloveRehabRuntime>()!=1||
               all.Any(x=>x.GetComponents<Component>().Any(c=>!c))||lab.rig.enabled||
               !lab.rig.leftDriver.IsMirrored||lab.rig.rightDriver.IsMirrored||
               lab.wrist.Any(w=>w.parent!=lab.space)||lab.wrist[0]==lab.wrist[1]||
               !lab.head||!lab.font||!lab.optical||Count<GloveHud>()!=0||Count<HandInputRouter>()!=0)
                throw new Exception("VR graph invalid");
            foreach(var r in all.Select(t=>t.GetComponent<SkinnedMeshRenderer>()).Where(r=>r))
                if(!r.sharedMesh||!r.sharedMaterial||r.bones.Any(x=>!x))throw new Exception("Unbound mesh "+r.name);
            return string.Join("|",all.Select(t=>t.name+"@"+t.parent?.name+":"+string.Join(",",t.GetComponents<Component>().Select(c=>c.GetType().Name))));
        }
        public static void Verify()
        {
            Generate();string a=Audit();Generate();
            if(a!=Audit())throw new Exception("Scene graph changed");
            foreach(string path in new[]{"BareHandFreedomLab","BareHandDualArmsLab","BareHandContactCheck",
                                         "NeuralifeGloveLab","NeuralifeHandAssessmentLab","NeuralifeRehabTrainingLab"})
            {
                var s=EditorSceneManager.OpenScene("Assets/VirtualHand/Experiments/"+(path.StartsWith("Bare")?"BareHandFreedom/":"RehabGlove/")+path+".unity");
                var nodes=s.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<Transform>(true)).ToArray();
                if(nodes.Any(x=>x.GetComponents<Component>().Any(c=>!c))||nodes.Count(x=>x.GetComponent<Camera>())!=1)
                    throw new Exception("Scene invalid "+path);
                Debug.Log("VRLAB open "+path+" nodes "+nodes.Length);
            }
            Audit();Debug.Log("VRLAB V01 two builds identical "+SessionFiles.HashText(a));
            AssetDatabase.SaveAssets();
        }
        [MenuItem(Menu+"Build VR rehearsal (Windows)")]
        public static void Desktop()
        {
            Verify();
            string old=PlayerSettings.productName;
            EditorBuildSettings.TryGetConfigObject<XRGeneralSettingsPerBuildTarget>(XRGeneralSettings.k_SettingsKey,out var perPlatform);
            var xr=perPlatform?.SettingsForBuildTarget(BuildTargetGroup.Standalone);
            bool auto=xr&&xr.InitManagerOnStart;
            try
            {
                if(xr){xr.InitManagerOnStart=false;EditorUtility.SetDirty(xr);AssetDatabase.SaveAssets();}
                PlayerSettings.productName="Neuralife Glove VR Preview";
                var r=BuildPipeline.BuildPlayer(new[]{PathVR},Out+"Preview/GloveVR.exe",BuildTarget.StandaloneWindows64,BuildOptions.None);
                if(r.summary.result!=BuildResult.Succeeded)throw new Exception("Preview "+r.summary.result);
                File.WriteAllText(Out+"Preview/version.txt",SessionFiles.Revision());
                Debug.Log("VRLAB Preview built");
            }
            finally{
                PlayerSettings.productName=old;
                if(xr){xr.InitManagerOnStart=auto;EditorUtility.SetDirty(xr);AssetDatabase.SaveAssets();}
            }
        }
        [MenuItem(Menu+"Build PICO VR")]
        public static void Android()
        {
            if(!Application.isBatchMode&&!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            Audit();
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.Android)throw new Exception("Switch to Android first");
            Directory.CreateDirectory(Out);
            Debug.Log("VRLAB Android "+Id+" "+PathVR+" "+SessionFiles.Revision());
            string[] shared={"Assets/Resources/PICOProjectSetting.asset","Assets/XR/Settings/OpenXR Package Settings.asset",
                             "Assets/XR/XRGeneralSettingsPerBuildTarget.asset"};
            AssetDatabase.SaveAssets();
            var snapshots=shared.Where(File.Exists).ToDictionary(x=>x,File.ReadAllBytes);
            try{BareHandFreedomLabBuilder.BuildPicoScene(PathVR,Id,Product,OutputApk);}
            finally{
                AssetDatabase.SaveAssets();
                foreach(var item in snapshots)if(!File.ReadAllBytes(item.Key).SequenceEqual(item.Value)){
                    File.WriteAllBytes(item.Key,item.Value);
                    AssetDatabase.ImportAsset(item.Key,ImportAssetOptions.ForceUpdate);
                }
            }
        }
    }
}
