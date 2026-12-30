using System;
using System.Linq;
using System.Collections.Generic;
using Neuralife.VirtualHand;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Neuralife.Integration
{
    // Private right-arm replica with only the resting transforms, two skins and the
    // project's finger profile. No host, animator, input provider, colliders or IK.
    public sealed class BWearPreview : IDisposable
    {
        readonly Dictionary<Transform,Transform> nodes=new Dictionary<Transform,Transform>();
        readonly GameObject root;
        readonly Camera camera;
        readonly List<Material> skinMaterials=new List<Material>();
        readonly Renderer[] skin;
        readonly Transform forearm,wrist,elena;
        readonly HandRigDriver driver;
        readonly Quaternion rest,frame;
        readonly Vector3 restOrigin;
        readonly Transform[] tracked;
        readonly Transform source;
#if UNITY_EDITOR
        public Transform ReferenceRoot=>root.transform;
        public Quaternion NeutralBasis=>frame;
#endif
        public readonly BBrace Brace;
        public readonly H39Mount Linkage;
        public int Station=-1;
        public readonly RenderTexture Image;
        public const int Layer=31;
        public const string Label="Elena FF   /   右臂   ·   代理件   ·   仅仿真";
        public static readonly string[] Gestures={"张手","转腕","食指弯曲","柱握","松开"};
        public static readonly string[] Modes={"裸手","旧代理","旧轴线","实件食指","检查食指","五指","五指检查"};

        Transform Copy(Transform t)
        {
            if(!t)return null;
            if(nodes.TryGetValue(t,out var found))return found;
            if(!t.IsChildOf(source))throw new InvalidOperationException("骨架越界 "+t.name);
            Transform parent=t==source?root.transform:Copy(t.parent);
            var x=new GameObject(t.name).transform;
            x.SetParent(parent,false);
            x.localPosition=t.localPosition;x.localRotation=t.localRotation;x.localScale=t.localScale;
            nodes.Add(t,x);
            return x;
        }
        SkinnedMeshRenderer Skin(SkinnedMeshRenderer src)
        {
            var r=Copy(src.transform).gameObject.AddComponent<SkinnedMeshRenderer>();
            r.bones=src.bones.Select(Copy).ToArray();
            r.rootBone=Copy(src.rootBone);r.sharedMesh=src.sharedMesh;var original=src.sharedMaterial;
            var mat=new Material(Resources.Load<Shader>("BWearStudio"));
            skinMaterials.Add(mat);
            bool fore=original.HasProperty("_ElenaColor");
            mat.SetTexture("_Skin",original.GetTexture(fore?"_ElenaColor":"baseColorTexture"));
            if(fore){mat.SetTexture("_Arm",original.GetTexture("_DonorColor"));mat.SetFloat("_Forearm",1);}
            r.sharedMaterial=mat;
            r.localBounds=src.localBounds;r.updateWhenOffscreen=true;r.quality=SkinQuality.Bone4;
            r.gameObject.layer=Layer;r.enabled=false;
            return r;
        }
        public BWearPreview()
        {
            var data=Resources.Load<BWearRig>("BWearRig");
            if(!data||!data.avatar)throw new InvalidOperationException("缺少 Elena 右臂资源");
            source=data.avatar.transform;
            var all=source.GetComponentsInChildren<Transform>(true);
            Transform Bone(Transform anchor,string id)=>all.FirstOrDefault(t=>t.IsChildOf(anchor)&&t.name==id)
                ??throw new InvalidOperationException("缺少右臂骨骼 "+id);
            var fore=Bone(source,"lowerarm_r");
            var hand=Bone(fore,"ElenaHand_R");
            var palm=Bone(hand,"hand.R_02");
            var src=hand.GetComponent<HandRigDriver>();
            var armSkin=Bone(source,"Bare forearm skin R").GetComponent<SkinnedMeshRenderer>();
            var handSkin=hand.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if(!armSkin||!handSkin||!src||!src.nativeProfile)throw new InvalidOperationException("右臂蒙皮或关节标定缺失");
            root=new GameObject("B · 右臂仿真副本");
            root.SetActive(false);
            try
            {
                forearm=Copy(fore);wrist=Copy(Bone(fore,"hand_r"));elena=Copy(palm);
                foreach(var t in hand.GetComponentsInChildren<Transform>(true))Copy(t);
                skin=new Renderer[]{Skin(armSkin),Skin(handSkin)};
                driver=Copy(hand).gameObject.AddComponent<HandRigDriver>();
                driver.nativeProfile=src.nativeProfile;driver.detectSelfIntersection=false;
                driver.nativeOppositionStrength=src.nativeOppositionStrength;
                tracked=nodes.Where(p=>p.Key.IsChildOf(fore)).Select(p=>p.Value).ToArray();
                camera=new GameObject("B · 检查相机").AddComponent<Camera>();
                camera.transform.SetParent(root.transform,false);
                camera.enabled=false;camera.cullingMask=1<<Layer;
                camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=new Color(.058f,.096f,.15f);
                camera.nearClipPlane=.01f;camera.farClipPlane=2;
                camera.stereoTargetEye=StereoTargetEyeMask.None;
                Image=new RenderTexture(960,520,24,RenderTextureFormat.ARGB32){antiAliasing=4};
                camera.targetTexture=Image;
                root.SetActive(true);
                if(!driver.HasNativeProfileBindings&&!driver.CacheBones())throw new InvalidOperationException("右手通道未绑定");
                var q=new float[20];BHandRig.Gesture(0,q);driver.SetControls(q);
                rest=wrist.localRotation;
                restOrigin=wrist.position;
                Transform Find(string id)=>Copy(Bone(hand,id));
                Linkage=new H39Mount(Copy(Bone(source,"upperarm_r")),forearm,Copy(hand));
                var index=Find("index_01.R_017");
                var forward=Find("middle_01.R_025").position-elena.position;
                var dorsal=Vector3.Cross(index.position-Find("pinky_01.R_041").position,forward);
                frame=Quaternion.LookRotation(forward,dorsal);
                Brace=new BBrace(root.transform,forearm,elena,index,Find("index_02.R_018"),
                    Find("index_03.R_019"),frame);
            }
            catch{Dispose();throw;}
        }
        // Only the independent hand controls are driven here. The hardware reads the settled transforms.
        public void Pose(float[] controls,Quaternion turn)
        {
            BHandRig.Check(controls);
            var rotation=frame*turn*Quaternion.Inverse(frame);
            wrist.localRotation=Quaternion.Inverse(wrist.parent.rotation)*rotation*wrist.parent.rotation*rest;
            driver.SetControls(controls);
        }
        public void Sample(int n)
        {
            var q=new float[20];
            BHandRig.Gesture(n==2?7:n==3?3:0,q);
            Pose(q,Quaternion.Euler(n==1?-25:0,0,n==1?15:0));
        }
        public Matrix4x4[] BoneState()=>tracked.Select(t=>t.localToWorldMatrix).ToArray();

        public void Render(int mode,bool seated,bool draw=true)
        {
            Brace.Follow();
            if(!draw)return;
            Vector3 focus=restOrigin+frame*Vector3.forward*(seated?.052f:.032f);
            var gaze=seated?new Vector3(-.48f,1,-.67f):new Vector3(-1,.52f,.035f);
            camera.transform.position=focus+frame*gaze.normalized*(seated?.612f:.51f);
            camera.transform.rotation=Quaternion.LookRotation(focus-camera.transform.position,
                frame*(seated?Vector3.forward:Vector3.up));
            camera.fieldOfView=seated?35:31;
            if(Station>=0&&Station<4)
            {
                var dir=Station==0?Vector3.up:Station==1?Vector3.down:Station==2?Vector3.left:Vector3.right;
                var a=elena.position+Linkage.Frame*Vector3.forward*.095f;
                camera.transform.position=a+Linkage.Frame*dir*.49f;
                camera.transform.rotation=Quaternion.LookRotation(a-camera.transform.position,Linkage.Frame*(Station<2?Vector3.forward:Vector3.up));
            }
            try
            {
                foreach(var r in skin)r.enabled=mode!=2;
                Brace.Visible(mode==1||mode==2,mode==2);
                if(mode>=3)Linkage.Update(mode>=5?5:1,mode==4||mode==6);
                camera.Render();
            }
            finally
            {
                foreach(var r in skin)r.enabled=false;
                Brace.Visible(false,false);Linkage.Clear();
            }
        }
        public Matrix4x4 BakeHand(Mesh baked)
        {
            var r=(SkinnedMeshRenderer)skin[1];
            r.BakeMesh(baked,true);
            return r.transform.localToWorldMatrix;
        }
        public float BoxGapMm(Mesh baked)=>Brace.SkinBoxGap(baked,BakeHand(baked));
        // Optional diagnostic only. Vertex samples do not certify triangle clearance.
        public float VertexGapMm(Mesh baked)
        {
            var world=BakeHand(baked);
            Vector3 a=Brace.IndexPin,b=Brace.EndPin,c=Brace.DistalPin;
            float min=float.PositiveInfinity;
            foreach(var point in baked.vertices)
            {
                var p=world.MultiplyPoint3x4(point);
                float Gap(Vector3 u,Vector3 v)
                {
                    var axis=v-u;
                    float t=Mathf.Clamp01(Vector3.Dot(axis,p-u)/Mathf.Max(axis.sqrMagnitude,1e-10f));
                    return (p-u-t*axis).sqrMagnitude;
                }
                min=Mathf.Min(min,Mathf.Min(Gap(a,b),Gap(b,c)));
            }
            return 1000*Mathf.Sqrt(min)-3;
        }
        public static void Release(Object obj)
        {
            if(!obj)return;
            if(Application.isPlaying)Object.Destroy(obj);else Object.DestroyImmediate(obj);
        }
        public void Dispose()
        {
            if(root)root.SetActive(false);
            if(camera)camera.targetTexture=null;
            if(Image){Image.Release();Release(Image);}
            foreach(var mat in skinMaterials)Release(mat);
            Linkage?.Dispose();Brace?.Dispose();Release(root);
        }
    }
}
