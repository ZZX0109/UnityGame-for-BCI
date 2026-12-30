using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.LowerLimb
{
    [Serializable] public struct H02Arm
    {
        public Transform shoulder, elbow, wrist;
    }

    [Serializable] public struct H02ArmCommand
    {
        // Positive swing moves the humerus forward. Reach opens it laterally.
        public float swing, reach, elbow;
        public Vector3 wristLocal;
    }

    public struct H02UpperBody
    {
        public H02ArmCommand left, right;
        public Vector3 head;
    }

    // External scene anchors may translate or yaw during a study. LL01 always
    // solves in the calibrated standing frame. No FBX Euler convention is assumed.
    [DisallowMultipleComponent]
    public sealed class AvatarRigAdapter : MonoBehaviour, ISoleProbe
    {
        public HumanSkin skin;
        public H02Arm leftArm, rightArm;
        public LODGroup detail;
        public IBodySource InputSource { get; set; }
        public H02UpperBody UpperBody { get; set; }
        public float Height { get; private set; }
        public float NominalHeight { get; private set; }
        public float LegFactor { get; private set; }
        public bool InputValid { get; private set; }
        public bool Initialized => soles!=null && chains[0]!=null && chains[1]!=null;
        public int ShapeCount => shapes.Count;
        public int CorrectiveCount { get; private set; }
        public ISoleProbe ContactSensor=>this;

        readonly LegChain[] chains=new LegChain[2];
        readonly LegBinding[] proxies=new LegBinding[2];
        readonly Quaternion[] shoulderRest=new Quaternion[2], elbowRest=new Quaternion[2];
        readonly Vector3[] kneeStart=new Vector3[2], ankleStart=new Vector3[2];
        readonly Vector3[] targets=new Vector3[2];
        readonly Dictionary<Transform,Quaternion> rest=new Dictionary<Transform,Quaternion>();
        readonly List<Channel> shapes=new List<Channel>();
        Vector3 sourceScale, sourceOrigin, standing;
        H02Soles soles;
        Transform solver;

        struct Channel
        {
            public SkinnedMeshRenderer mesh;
            public int index, side, driver;
            public float full;
            public string key;
        }

        public LegBinding Leg(int side)=>side==0?skin.left:skin.right;
        public float UpperLength(int side)=>chains[side].upper;
        public float LowerLength(int side)=>chains[side].lower;
        public Vector3 RestAnkle(int side)=>chains[side].restAnkle;
        public float Requested(int side,int axis)=>chains[side].requested[axis];
        public float Actual(int side,int axis)=>chains[side].angles[axis];
        public bool HasFk(int side)=>chains[side].hasFkSample;
        public bool Limited(int side)=>chains[side].limited;
        public int Mask(int side)=>chains[side].limitMask;
        public float IkError(int side)=>chains[side].error;
        public Vector3 ExpectedAnkle(int side)=>transform.TransformPoint(targets[side]);
        public int SoleLandmark(int side)=>soles.LowestIndex(side);
        public Vector3 Landmark(int index)=>soles.Landmark(index);
        public float Measure(int side,out Vector3 lowest)=>soles.Measure(side,out lowest);
        public void RefreshSoles()=>soles.Bake();

        void Awake()=>Initialize();

        void LateUpdate()
        {
            if(InputSource!=null) SampleInput(Time.timeAsDouble);
        }

        public bool SampleInput(double time)
        {
            BodyCommand pose=default;
            bool valid=InputSource!=null && InputSource.TrySample(time,out pose) && Valid(pose);
            Apply(new H02Frame { command=valid?pose:default },valid?UpperBody:default);
            return InputValid=valid && InputValid;
        }

        static bool Valid(BodyCommand c)=>c.left.Valid && c.right.Valid &&
            float.IsFinite(c.pelvisDegrees.sqrMagnitude+c.pelvisOffset.sqrMagnitude+c.trunkDegrees.sqrMagnitude);

        static bool Valid(H02ArmCommand c)=>float.IsFinite(c.swing+c.reach+c.elbow+c.wristLocal.sqrMagnitude);

        static Quaternion Bounded(Vector3 v,float degrees)=>Quaternion.Euler(
            Mathf.Clamp(v.x,-degrees,degrees),Mathf.Clamp(v.y,-degrees,degrees),Mathf.Clamp(v.z,-degrees,degrees));

        static string Key(string value)=>value.Replace("_","").Replace(".","").Replace("-","").ToLowerInvariant();

        void DiscoverChannels()
        {
            foreach(var renderer in skin.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh=renderer.sharedMesh;
                for(int i=0;i<mesh.blendShapeCount;i++)
                {
                    string key=Key(mesh.GetBlendShapeName(i));
                    int side=key.EndsWith("l",StringComparison.Ordinal)?0:1;
                    int driver=0;
                    if(key.EndsWith("l",StringComparison.Ordinal)||key.EndsWith("r",StringComparison.Ordinal))
                    {
                        string stem=key.Substring(0,key.Length-1);
                        if(stem.EndsWith("kneeflex",StringComparison.Ordinal))driver=1;
                        else if(stem.EndsWith("hipflex",StringComparison.Ordinal))driver=2;
                        else if(stem.EndsWith("ankleflex",StringComparison.Ordinal))driver=3;
                    }
                    int last=mesh.GetBlendShapeFrameCount(i)-1;
                    if(last<0) continue;
                    shapes.Add(new Channel {mesh=renderer,index=i,side=side,driver=driver,key=key,
                        full=mesh.GetBlendShapeFrameWeight(i,last)});
                    if(driver!=0) CorrectiveCount++;
                }
            }
        }

        // Use the FBX shape name, without an optional Blender object prefix.
        public bool SetExpression(string name,float amount)
        {
            if(string.IsNullOrWhiteSpace(name) || !float.IsFinite(amount)) return false;
            string key=Key(name);
            if(key.Length==0) return false;
            bool changed=false;
            foreach(var channel in shapes)
            {
                if(channel.driver!=0 || !channel.key.EndsWith(key,StringComparison.Ordinal))continue;
                channel.mesh.SetBlendShapeWeight(channel.index,Mathf.Clamp01(amount)*channel.full);
                changed=true;
            }
            return changed;
        }

        void Correct()
        {
            foreach(var c in shapes)
            {
                if(c.driver==0)continue;
                var leg=chains[c.side];
                float angle;
                if(c.driver==1)angle=Quaternion.Angle(leg.ThighFrame,leg.CalfFrame)/130;
                else if(c.driver==2)
                {
                    var forward=leg.ThighFrame*Vector3.down;
                    angle=Mathf.Atan2(forward.z,-forward.y)*Mathf.Rad2Deg/110;
                }
                else
                {
                    var foot=Quaternion.Inverse(leg.CalfFrame)*leg.FootFrame*Vector3.forward;
                    angle=Mathf.Atan2(foot.y,foot.z)*Mathf.Rad2Deg/25;
                }
                c.mesh.SetBlendShapeWeight(c.index,Mathf.SmoothStep(0,1,Mathf.Clamp01(angle))*c.full);
            }
        }

        static Transform Node(string name,Transform parent)
        {
            var t=new GameObject(name).transform;
            t.SetParent(parent,false);
            return t;
        }

        public void Initialize()
        {
            if(Initialized)return;
            if(!skin || skin.transform.parent!=transform || !skin.surface)
                throw new InvalidOperationException("H02 requires a direct HumanSkin child and a skinned surface");
            if((transform.lossyScale-Vector3.one).sqrMagnitude>1e-6f)
                throw new InvalidOperationException("H02 expects a metre-scale parent. Use Calibrate to resize the body.");
            sourceScale=skin.transform.localScale;
            sourceOrigin=skin.transform.localPosition;
            void Remember(Transform t)
            {
                if(!t || !t.IsChildOf(skin.transform))throw new InvalidOperationException("H02 unbound joint");
                rest[t]=t.localRotation;
            }
            Remember(skin.pelvis); Remember(skin.spine); Remember(skin.head);
            solver=Node("LL01 calibrated frame",transform);
            solver.gameObject.hideFlags=HideFlags.DontSave;
            for(int i=0;i<2;i++)
            {
                var limb=Leg(i);
                Remember(limb.hip); Remember(limb.knee); Remember(limb.ankle); Remember(limb.toe);
                if(limb.knee.parent!=limb.hip || limb.ankle.parent!=limb.knee || limb.toe.parent!=limb.ankle)
                    throw new InvalidOperationException("H02 unsupported leg hierarchy on "+limb.hip.name);
                kneeStart[i]=limb.knee.localPosition; ankleStart[i]=limb.ankle.localPosition;
                var arm=i==0?leftArm:rightArm;
                Remember(arm.shoulder); Remember(arm.elbow); Remember(arm.wrist);
                int sign=i==0?-1:1;
                Vector3 upper=transform.InverseTransformDirection(arm.elbow.position-arm.shoulder.position);
                Vector3 fore=transform.InverseTransformDirection(arm.wrist.position-arm.elbow.position);
                Vector3 neutral=new Vector3(sign*.19f,-1,-.04f).normalized;
                Quaternion drop=Quaternion.FromToRotation(upper,neutral);
                shoulderRest[i]=drop*Quaternion.Inverse(transform.rotation)*arm.shoulder.rotation;
                elbowRest[i]=Quaternion.FromToRotation(drop*fore,neutral)*drop*
                             Quaternion.Inverse(transform.rotation)*arm.elbow.rotation;
                Transform h=Node(i==0?"Left hip":"Right hip",solver), k=Node("Knee",h), a=Node("Ankle",k);
                proxies[i]=new LegBinding(h,k,a,Node("Toe",a));
            }
            DiscoverChannels();
            soles=new H02Soles(skin);
            soles.Bake();
            float low=Mathf.Min(soles.Measure(0,out _),soles.Measure(1,out _));
            float high=float.NegativeInfinity;
            foreach(var v in skin.surface.sharedMesh.vertices)
                high=Mathf.Max(high,skin.surface.transform.TransformPoint(v).y);
            NominalHeight=high-low;
            if(NominalHeight<1.25f || NominalHeight>2.3f)
                throw new InvalidOperationException("H02 expected adult geometry in metres. Measured "+NominalHeight);
            Calibrate(NominalHeight,1);
        }

        public void Calibrate(float height,float legFactor)
        {
            if(!float.IsFinite(height) || !float.IsFinite(legFactor))
                throw new ArgumentOutOfRangeException(nameof(height));
            if(soles==null)Initialize();
            Height=Mathf.Clamp(height,1.4f,2.05f);
            LegFactor=Mathf.Clamp(legFactor,.94f,1.06f);
            foreach(var item in rest)item.Key.localRotation=item.Value;
            foreach(var c in shapes)if(c.driver!=0)c.mesh.SetBlendShapeWeight(c.index,0);
            skin.transform.localPosition=sourceOrigin;
            skin.transform.localScale=sourceScale;
            for(int side=0;side<2;side++)
            {
                Leg(side).knee.localPosition=kneeStart[side];
                Leg(side).ankle.localPosition=ankleStart[side];
            }
            float vertical=skin.left.hip.position.y-skin.left.ankle.position.y;
            skin.transform.localScale=sourceScale*(Height/(NominalHeight+vertical*(LegFactor-1)));
            for(int i=0;i<2;i++)
            {
                Leg(i).knee.localPosition=kneeStart[i]*LegFactor;
                Leg(i).ankle.localPosition=ankleStart[i]*LegFactor;
            }
            soles.Bake();
            float floor=Mathf.Min(soles.Measure(0,out _),soles.Measure(1,out _));
            standing=sourceOrigin+Vector3.up*(transform.position.y-floor);
            skin.transform.localPosition=standing;
            solver.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
            void Place(Transform dst,Transform src)=>dst.SetPositionAndRotation(
                transform.InverseTransformPoint(src.position),Quaternion.Inverse(transform.rotation)*src.rotation);
            for(int i=0;i<2;i++)
            {
                var limb=Leg(i);
                var p=proxies[i];
                Place(p.hip,limb.hip); Place(p.knee,limb.knee);
                Place(p.ankle,limb.ankle); Place(p.toe,limb.toe);
                if(Vector3.Angle(p.knee.position-p.hip.position,p.ankle.position-p.knee.position)<.1f)
                    throw new InvalidOperationException("H02 degenerate knee plane "+limb.knee.name);
                chains[i]=new LegChain(p,i==0?-1:1);
            }
            Apply(default,default);
        }

        void Arm(int side,H02Arm arm,H02ArmCommand c,Quaternion chest)
        {
            float sign=side==0?-1:1;
            var swing=chest*Quaternion.AngleAxis(sign*Mathf.Clamp(c.reach,-10,150),Vector3.forward)*
                Quaternion.AngleAxis(-Mathf.Clamp(c.swing,-45,165),Vector3.right);
            arm.shoulder.rotation=swing*shoulderRest[side];
            arm.elbow.rotation=swing*Quaternion.AngleAxis(-Mathf.Clamp(10+c.elbow,0,145),Vector3.right)*elbowRest[side];
            arm.wrist.localRotation=rest[arm.wrist]*Bounded(c.wristLocal,60);
        }

        public void ApplyTrial(int trial,float t,bool right=false)
        {
            var f=H02Motion.Sample(trial,t,right);
            var arms=new H02UpperBody();
            if(trial==11)
            {
                float swing=-18*Mathf.Cos(2*Mathf.PI*t);
                arms.left.swing=swing; arms.right.swing=-swing;
                arms.left.elbow=arms.right.elbow=12;
            }
            if(trial==10 || trial==1 || trial==2)
            {
                float bend=f.command.left.knee;
                arms.left.swing=arms.right.swing=trial==10?bend*.42f:bend*.13f;
                arms.left.reach=arms.right.reach=bend*.085f;
                arms.left.elbow=arms.right.elbow=bend*.09f;
            }
            Apply(f,arms);
        }

        public void Apply(H02Frame frame,H02UpperBody arms=default)
        {
            if(!Initialized)Initialize();
            InputValid=Valid(frame.command) && float.IsFinite(frame.leftOffset.sqrMagnitude+frame.rightOffset.sqrMagnitude)
                && Valid(arms.left) && Valid(arms.right) && float.IsFinite(arms.head.sqrMagnitude);
            if(!InputValid){frame=default;arms=default;}
            var c=frame.command;
            var anchor=transform.rotation;
            skin.transform.localPosition=standing+Vector3.ClampMagnitude(c.pelvisOffset,.45f);
            skin.pelvis.localRotation=rest[skin.pelvis]; skin.spine.localRotation=rest[skin.spine];
            var pelvis=Bounded(c.pelvisDegrees,20);
            var trunk=Bounded(c.trunkDegrees,48);
            skin.pelvis.rotation=anchor*pelvis*Quaternion.Inverse(anchor)*skin.pelvis.rotation;
            skin.spine.rotation=anchor*trunk*Quaternion.Inverse(anchor)*skin.spine.rotation;
            skin.head.localRotation=rest[skin.head];
            skin.head.rotation=anchor*Bounded(arms.head,55)*Quaternion.Inverse(anchor)*skin.head.rotation;
            var chest=anchor*trunk*pelvis;
            Arm(0,leftArm,arms.left,chest); Arm(1,rightArm,arms.right,chest);

            // Only the proxy chains run LL01's original solver. Transfer the
            // resulting calibrated rotations, never overwrite skin bindposes.
            solver.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
            for(int i=0;i<2;i++)
            {
                chains[i].hip.position=transform.InverseTransformPoint(Leg(i).hip.position);
                targets[i]=chains[i].restAnkle+(i==0?frame.leftOffset:frame.rightOffset);
            }
            if(frame.ik)
            {
                float drop=0;
                for(int i=0;i<2;i++)drop=Mathf.Max(drop,chains[i].RequiredDrop(targets[i]));
                var shift=Vector3.down*Mathf.Min(drop,.28f);
                skin.transform.localPosition+=shift;
                for(int i=0;i<2;i++)
                {
                    chains[i].hip.position+=shift;
                    chains[i].Inverse(targets[i]);
                }
            }
            else
            {
                c.left.Write(chains[0].angles); c.right.Write(chains[1].angles);
                foreach(var l in chains)l.Forward();
                var shift=Vector3.zero;
                if(frame.lockLeft && frame.lockRight)
                {
                    shift=.5f*(chains[0].restAnkle+chains[1].restAnkle-
                        chains[0].ankle.position-chains[1].ankle.position);
                    skin.transform.localPosition+=shift;
                }
                for(int i=0;i<2;i++)targets[i]=chains[i].ankle.position+shift;
            }
            for(int i=0;i<2;i++)
            {
                var l=chains[i]; var bones=Leg(i);
                bones.hip.rotation=anchor*l.hip.rotation;
                bones.knee.rotation=anchor*l.knee.rotation;
                bones.ankle.rotation=anchor*l.ankle.rotation;
                bones.toe.rotation=anchor*l.toe.rotation;
            }
            Correct();
            soles.Bake();
        }
    }
}
