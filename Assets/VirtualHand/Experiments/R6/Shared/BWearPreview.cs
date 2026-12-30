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
        readonly Quaternion rest,frame,upperRest,lowerRest;
        public readonly bool Left;
        public readonly H39Visual[] Visuals=new H39Visual[3];
        public float Appearance{get;private set;}
        readonly SkinnedMeshRenderer armBody;
        public Transform Wrist=>wrist;
        public Camera Lens=>camera;
        public void ArmPose(float lift,float curl,float roll=0)
        {
            var upper=Linkage.Upper;
            upper.localRotation=upperRest;forearm.localRotation=lowerRest;
            var direction=Vector3.Lerp((forearm.position-upper.position).normalized,
                new Vector3(Left?-.31f:.31f,-.42f,.85f).normalized,lift);
            upper.rotation=Quaternion.FromToRotation(forearm.position-upper.position,direction)*upper.rotation;
            var low=(wrist.position-forearm.position).normalized;
            var end=Vector3.Lerp(low,new Vector3(Left?.12f:-.12f,.65f,.75f).normalized,curl);
            var steer=Quaternion.FromToRotation(low,end);
            forearm.rotation=Quaternion.AngleAxis(roll,end)*steer*forearm.rotation;
        }
        public void Shape(float value)
        {
            Appearance=Mathf.Clamp01(value);
            foreach(var v in Visuals)v?.Weight(Appearance);
        }
        public void Animate(float lift,float curl,float roll,float[] controls,Quaternion turn)
        {
            ArmPose(0,0);Pose(controls,turn);ArmPose(lift,curl,roll);
        }
        readonly Vector3 restOrigin;
        readonly Transform[] tracked;
        readonly Transform source;
#if UNITY_EDITOR
        public Transform ReferenceRoot=>root.transform;
        public Quaternion NeutralBasis=>frame;
#endif
        public readonly BBrace Brace;
        public readonly H39Mount Linkage;
        public int Station=-1,Prop;
        public void ShapeByPose(float amount,bool[] active,bool follow,float[] q,float roll)
        {
            Shape(amount);
            var joint=Vector3.Angle(forearm.position-Linkage.Upper.position,wrist.position-forearm.position);
            for(int i=0;i<3;i++)
            {
                float factor=i==0?joint/108:i==1?Mathf.Abs(roll)/150:Mathf.Max(q[0],q[4]);
                Visuals[i].Weight(active[i]?amount*(follow?Mathf.Clamp01(factor):1):0);
            }
        }
        Arm7Surface fine;
        public void FineHand(bool enabled)
        {
            if(enabled&&fine==null)fine=new Arm7Surface((SkinnedMeshRenderer)skin[1]);
            fine?.Show(enabled);
        }
        public readonly RenderTexture Image;
        public const int Layer=31;
        public const string Label="Elena FF   /   右臂   ·   代理件   ·   仅仿真";
        public static readonly string[] Gestures={"张手","转腕","食指弯曲","柱握","松开"};
        public static readonly string[] Modes={"裸手","旧代理","旧轴线","实件食指","检查食指","五指","五指检查","整臂","整臂检查"};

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
            if(fore||original.HasProperty("baseColorTexture"))
                mat.SetTexture("_Skin",original.GetTexture(fore?"_ElenaColor":"baseColorTexture"));
            else if(original.mainTexture)mat.SetTexture("_Skin",original.mainTexture);
            else mat.color=new Color(.79f,.57f,.435f);
            if(fore){mat.SetTexture("_Arm",original.GetTexture("_DonorColor"));mat.SetFloat("_Forearm",1);}
            r.sharedMaterial=mat;
            r.localBounds=src.localBounds;r.updateWhenOffscreen=true;r.quality=SkinQuality.Bone4;
            r.gameObject.layer=Layer;r.enabled=false;
            return r;
        }
        public BWearPreview(bool left=false,int lod=0,int size=1,bool playerFit=false)
        {
            var data=Resources.Load<BWearRig>("BWearRig");
            if(!data||!data.avatar)throw new InvalidOperationException("缺少 Elena 右臂资源");
            source=data.avatar.transform;
            var all=source.GetComponentsInChildren<Transform>(true);
            Transform Bone(Transform anchor,string id)=>all.FirstOrDefault(t=>t.IsChildOf(anchor)&&t.name==id)
                ??throw new InvalidOperationException("缺少右臂骨骼 "+id);
            Left=left;
            string side=left?"l":"r";
            var fore=Bone(source,"lowerarm_"+side);
            var hand=Bone(fore,left?"ElenaHand_L":"ElenaHand_R");
            var palm=Bone(hand,"hand.R_02");
            var src=hand.GetComponent<HandRigDriver>();
            var armSkin=Bone(source,left?"Bare forearm skin L":"Bare forearm skin R").GetComponent<SkinnedMeshRenderer>();
            var handSkin=hand.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if(!armSkin||!handSkin||!src||!src.nativeProfile)throw new InvalidOperationException("右臂蒙皮或关节标定缺失");
            root=new GameObject("B · 右臂仿真副本");
            root.SetActive(false);
            try
            {
                forearm=Copy(fore);wrist=Copy(Bone(fore,"hand_"+side));elena=Copy(palm);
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
                // Awake applies the project HandProportions on a player. Mirror it once in
                // the editor fixture before CacheBones so the acceptance rig matches the player.
                if(playerFit&&!Application.isPlaying){
                    var config=Resources.Load<HandProportions>("Rig/ElenaFF/HandProportions");
                    if(config&&!config.IsIdentity)foreach(var part in driver.GetComponentsInChildren<Transform>(true))
                        part.localPosition*=config.ScaleFor(part.name);
                }
                root.SetActive(true);
                if(!driver.HasNativeProfileBindings&&!driver.CacheBones())throw new InvalidOperationException("右手通道未绑定");
                var q=new float[20];BHandRig.Gesture(0,q);driver.SetControls(q);
                rest=wrist.localRotation;
                restOrigin=wrist.position;
                Transform Find(string id)=>Copy(Bone(hand,id));
                var upper=Copy(Bone(source,"upperarm_"+side));
                if(size<0||size>2)throw new ArgumentOutOfRangeException(nameof(size));
                // Synthetic hand proportions are selected once at binding, never adjusted to close a linkage.
                Copy(hand).localScale*=new BFit{size=size}.Scale;
                Linkage=new H39Mount(upper,forearm,Copy(hand),left,lod){LongSocket=size==2,ShortSocket=size==0,NativeFit=playerFit||Application.isPlaying};
                Linkage.BindCableZero();
                upperRest=upper.localRotation;lowerRest=forearm.localRotation;
                var body=Bone(source,"Body").GetComponent<SkinnedMeshRenderer>();
                armBody=Skin(body);
                Visuals[0]=new H39Visual(armBody,upper,forearm,0,left);
                Visuals[1]=new H39Visual((SkinnedMeshRenderer)skin[0],forearm,wrist,1,left);
                Visuals[2]=new H39Visual((SkinnedMeshRenderer)skin[1],elena,Linkage.Fingers[1,0],2,left);
                tracked=nodes.Where(p=>p.Value.IsChildOf(upper)).Select(p=>p.Value).ToArray();
                var index=Find("index_01.R_017");
                var forward=Find("middle_01.R_025").position-elena.position;
                var dorsal=Vector3.Cross((left?-1:1)*(index.position-Find("pinky_01.R_041").position),forward);
                frame=Quaternion.LookRotation(forward,dorsal);
                Brace=new BBrace(root.transform,forearm,elena,index,Find("index_02.R_018"),
                    Find("index_03.R_019"),frame);
            }
            catch{Dispose();throw;}
        }
        Quaternion savedThumb,savedLittle;
        bool opposed;
        void ResetOpposition()
        {
            if(!opposed)return;
            Linkage.Fingers[4,0].parent.localRotation=savedThumb;
            Linkage.Fingers[3,0].localRotation=savedLittle;
            Linkage.Opposition=0;opposed=false;
        }
        // Extra opposition degrees of freedom for the B private demonstration only.
        // Rotate about the existing thumb saddle and little MCP. Do not scale digits,
        // change the source avatar, override a user trace or translate the tips.
        public void Oppose(float blend)
        {
            ResetOpposition();
            if(blend<=0)return;
            var thumb=Linkage.Fingers[4,0].parent;
            var little=Linkage.Fingers[3,0];
            savedThumb=thumb.localRotation;savedLittle=little.localRotation;opposed=true;
            var normal=Linkage.Frame*Vector3.forward*(Left?-1:1);
            float w=Mathf.SmoothStep(0,1,blend);
            Linkage.Opposition=Mathf.Clamp01(blend);
            float angle=22f*w;
            thumb.rotation=Quaternion.AngleAxis(-1.105f*w,Linkage.Frame*Vector3.right)*
                           Quaternion.AngleAxis(angle,normal)*thumb.rotation;
            little.rotation=Quaternion.AngleAxis(-7.35f*w,normal)*little.rotation;
        }
        // Only the independent hand controls are driven here. The hardware reads the settled transforms.
        public void Pose(float[] controls,Quaternion turn)
        {
            ResetOpposition();BHandRig.Check(controls);
            var rotation=frame*turn*Quaternion.Inverse(frame);
            wrist.localRotation=Quaternion.Inverse(wrist.parent.rotation)*rotation*wrist.parent.rotation*rest;
            driver.SetControls(controls);
        }
        public Arm7.Frame Groups;
        public int GroupChannel;
        public bool Exploded,HideSkin,OnlyStock;
        public void ReplayArm(Arm7.Frame sample,float[] controls)
        {
            Arm7.Require(Left==(sample.side==1),"mismatched side");
            var basis=Arm7Export.FK(sample);
            var u=Linkage.Upper;
            u.localRotation=upperRest;forearm.localRotation=lowerRest;
            Pose(controls,Quaternion.identity);
            Quaternion Align(int i,Vector3 dir,Transform segment)=>
                basis[i]*Quaternion.FromToRotation(dir,Vector3.down)*segment.rotation;
            var shoulder=Align(0,forearm.position-u.position,u);
            var elbow=Align(1,wrist.position-forearm.position,forearm);
            var hand=Align(2,Linkage.Frame*Vector3.forward,wrist);
            u.rotation=shoulder;forearm.rotation=elbow;wrist.rotation=hand;
        }
        public void Sample(int n)
        {
            var q=new float[20];
            BHandRig.Gesture(n==2?7:n==3?3:0,q);
            Pose(q,Quaternion.Euler(n==1?-25:0,0,n==1?15:0));
        }
        public Matrix4x4[] BoneState()=>tracked.Select(t=>t.localToWorldMatrix).ToArray();

        public void ReachAcross(float degrees)
        {
            var upper=Linkage.Upper;
            upper.rotation=Quaternion.AngleAxis(Left?degrees:-degrees,Vector3.up)*upper.rotation;
        }
        public void PairView(BWearPreview partner,bool worn,bool showRight=true,bool showLeft=true)
        {
            if(partner.Left==Left)throw new System.ArgumentException("Two distinct sides required");
            try
            {
                foreach(var p in new[]{this,partner})
                {
                    if(p.Left?!showLeft:!showRight){p.Linkage.Clear();continue;}
                    foreach(var s in p.skin)s.enabled=!p.HideSkin;
                    p.armBody.enabled=!p.HideSkin;
                    if(worn)p.Linkage.Update(5,false,true);
                    if(p.Prop>0)p.Linkage.DrawReference(p.Prop);
                }
                var c=(Linkage.Upper.position+partner.Linkage.Upper.position)/2+new Vector3(0,-.10f,.22f);
                camera.transform.position=c+new Vector3(.14f,.64f,1.08f);
                camera.transform.rotation=Quaternion.LookRotation(c-camera.transform.position,Vector3.up);
                camera.fieldOfView=40;camera.Render();
            }
            finally
            {
                foreach(var p in new[]{this,partner})
                {
                    foreach(var s in p.skin)s.enabled=false;
                    p.armBody.enabled=false;p.Linkage.Clear();
                }
            }
        }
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
            bool wide=mode>=7||(Station>=4&&Station<=6);
            if(wide)
            {
                float s=Left?-1:1;
                var joint=Linkage.Upper.position;
                var end=elena.position+Linkage.Frame*Vector3.forward*.13f;
                var target=Vector3.Lerp(joint,end,.54f);
                Vector3 offset=Station==5?new Vector3(s,.13f,.12f):new Vector3(.91f*s,.33f,-.18f);
                camera.transform.position=target+offset.normalized*1.03f;
                camera.transform.rotation=Quaternion.LookRotation(target-camera.transform.position,Vector3.up);
                camera.fieldOfView=46;
                if(Station==6||seated)
                {
                    camera.transform.position=joint+new Vector3(-s*.175f,.16f,.10f);
                    camera.transform.rotation=Quaternion.LookRotation(Vector3.Lerp(forearm.position,end,.64f)-camera.transform.position,Vector3.up);
                    camera.fieldOfView=72;
                }
            }
            if(Station==8||Station==9)
            {
                var centre=Linkage.Centre+Linkage.Frame*Vector3.forward*.031f;
                var dir=Station==8?Vector3.forward:new Vector3(Left?-.64f:.64f,.95f,.47f);
                camera.transform.position=centre+Linkage.Frame*dir.normalized*.51f;
                camera.transform.rotation=Quaternion.LookRotation(centre-camera.transform.position,Linkage.Frame*Vector3.up);
                camera.fieldOfView=38;
            }
            if(Station==7)
            {
                var z=elena.position+Linkage.Frame*Vector3.forward*.103f;
                camera.transform.position=z+Linkage.Frame*new Vector3(-.26f,-.13f,.31f);
                camera.transform.rotation=Quaternion.LookRotation(z-camera.transform.position,Linkage.Frame*Vector3.up);
                camera.fieldOfView=37;
            }
            if(Station>=0&&Station<4)
            {
                var dir=Station==0?Vector3.up:Station==1?Vector3.down:Station==2?Vector3.left:Vector3.right;
                var a=elena.position+Linkage.Frame*Vector3.forward*.095f;
                camera.transform.position=a+Linkage.Frame*dir*(Linkage.LongSocket?.65f:Linkage.ShortSocket?.51f:.576f);
                camera.fieldOfView=32;
                camera.transform.rotation=Quaternion.LookRotation(a-camera.transform.position,Linkage.Frame*(Station<2?Vector3.forward:Vector3.up));
            }
            try
            {
                foreach(var r in skin)r.enabled=!HideSkin&&mode!=2;
                armBody.enabled=!HideSkin&&wide;
                Brace.Visible(mode==1||mode==2,mode==2);
                if(mode>=3)Linkage.Update(mode>=5?5:1,mode==4||mode==6||mode==8,mode>=7);
                if(Prop!=0)Linkage.DrawReference(Prop);
                if(Groups!=null&&wide)Linkage.Groups(Groups,GroupChannel);
                if(OnlyStock||Exploded)Linkage.Inspect(Exploded,OnlyStock);
                camera.Render();
            }
            finally
            {
                foreach(var r in skin)r.enabled=false;
                armBody.enabled=false;Brace.Visible(false,false);Linkage.Clear();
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
            fine?.Dispose();fine=null;
            foreach(var mat in skinMaterials)Release(mat);
            foreach(var v in Visuals)v?.Dispose();
            Linkage?.Dispose();Brace?.Dispose();Release(root);
        }
    }
}
