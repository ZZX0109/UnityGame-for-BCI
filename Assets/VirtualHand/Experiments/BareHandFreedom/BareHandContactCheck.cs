using System;
using System.IO;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    // This package has no desktop grasp authority. All observations are read-only.
    [DefaultExecutionOrder(200)]
    public sealed class BareHandContactCheck : MonoBehaviour
    {
        public BareHandFreedomLab lab;
        public Transform space,cup;
        static readonly XRHandJointID[] Tips={XRHandJointID.ThumbTip,XRHandJointID.IndexTip,XRHandJointID.MiddleTip,
            XRHandJointID.RingTip,XRHandJointID.LittleTip};
        [Serializable] class Row
        {
            public string schema="bare-check/2",source="XRHands",basis="tip_sphere",phase,side,status;
            public int step,frame,objectId=601,count;
            public long epoch,dynamicSequence,renderSequence;
            public double t;
            public Matrix4x4 origin;
            public Pose target;
            public bool pinch,valid;
            public float sameGap,crossGap,width;
            public float[] gaps=new float[5],radii=new float[5];
        }
        internal sealed class Gate
        {
            long epoch=-1,last=-1;
            public bool Pinch { get; private set; }
            public bool Accept(long origin,long sample,bool valid,float width,float separation)
            {
                if(origin!=epoch){last=-1;epoch=origin;Pinch=false;}
                if(!valid || !(width>.01f && width<.25f) || !(separation>=0 && separation<.5f))
                { Pinch=false; last=Math.Max(last,sample); return false; }
                if(sample<=last) return false;
                last=sample;
                Pinch=separation<width*(Pinch?.38f:.28f);
                return true;
            }
        }
        internal static float CupGap(Vector3 p,float radius)
        {
            float rho=new Vector2(p.x,p.z).magnitude;
            float Box(float a,float b)=>new Vector2(Mathf.Max(0,a),Mathf.Max(0,b)).magnitude+Mathf.Min(0,Mathf.Max(a,b));
            float wall=Box(Mathf.Abs(rho-.036f)-.0015f,Mathf.Abs(p.y)-.05f);
            float bottom=Box(rho-.0375f,Mathf.Abs(p.y+.0485f)-.0015f);
            return Mathf.Min(wall,bottom)-radius;
        }
        readonly Gate[] gate={new Gate(),new Gate()};
        StreamWriter writer;
        int step;
        long last=-1,display=-1;
        bool leftValid,rightValid;
        Vector3 origin;
        Quaternion rotation;
        long originId;
        BareHandTrackingSource Source=>lab.source;
        void OnEnable()
        {
            writer=new StreamWriter(Path.Combine(Application.persistentDataPath,"contact-check-"+DateTime.UtcNow.Ticks+".ndjson"));
            origin=space.position; rotation=space.rotation;
            Application.onBeforeRender+=Render;
        }
        void OnDisable()
        {
            Application.onBeforeRender-=Render;
            writer?.Dispose();
            writer=null;
        }
        Row Stamp(string phase)=>new Row{phase=phase,step=step,frame=Time.frameCount,t=Time.realtimeSinceStartupAsDouble,
            dynamicSequence=Source.DynamicSequence,renderSequence=Source.RenderSequence,epoch=originId+Source.Epoch,
            origin=space.localToWorldMatrix,target=new Pose(cup.position,cup.rotation)};
        void Render()
        {
            if(writer!=null && display!=Source.RenderSequence)
            { display=Source.RenderSequence; writer.WriteLine(JsonUtility.ToJson(Stamp("BeforeRender"))); }
        }
        void LateUpdate()
        {
            if(!lab.dualArms || (!Source.LeftFresh && !Source.RightFresh) || lastDisplay==Source.DynamicSequence) return;
            lastDisplay=Source.DynamicSequence;
            writer.WriteLine(JsonUtility.ToJson(Stamp("Dynamic")));
            lab.dualArms.WriteContactFrame(writer,Source.Left,Source.Right,Time.realtimeSinceStartupAsDouble);
        }
        long lastDisplay=-1;
        void FixedUpdate()
        {
            step++;
            bool moved=space.position!=origin || space.rotation!=rotation;
            if(moved){origin=space.position;rotation=space.rotation;originId++;}
            bool l=Source.Left.IsTracked && Source.LeftFresh;
            bool r=Source.Right.IsTracked && Source.RightFresh;
            if(!moved && l==leftValid && r==rightValid && last==Source.DynamicSequence) return;
            last=Source.DynamicSequence; leftValid=l;rightValid=r;
            Probe(0,Source.Left,Source.Right,l&&!moved,r&&!moved);
            Probe(1,Source.Right,Source.Left,r&&!moved,l&&!moved);
            if(step%50==0) writer.Flush();
        }
        void Probe(int h,BareHandJointFrame input,BareHandJointFrame other,bool fresh,bool otherFresh)
        {
            var row=Stamp("FixedUpdate");
            row.side=h==0?"Left":"Right";
            row.count=input.ValidJointCount;
            row.status=!input.IsTracked?"lost":!fresh?"missing_or_origin_changed":"invalid_joint";
            input.TryGetJoint(XRHandJointID.IndexMetacarpal,out var a);
            input.TryGetJoint(XRHandJointID.LittleMetacarpal,out var b);
            row.width=Vector3.Distance(a.position,b.position);
            bool valid=fresh && input.ValidJointCount==BareHandJointFrame.JointCount &&
                Time.realtimeSinceStartupAsDouble-input.UpdatedAt<.15;
            row.valid=gate[h].Accept(row.epoch,input.Sequence,valid,row.width,input.PinchDistanceM);
            row.pinch=gate[h].Pinch;
            row.crossGap=row.sameGap=-1;
            if(row.valid)
            {
                row.status="observed";
                row.sameGap=row.crossGap=1;
                for(int i=0;i<5;i++)
                {
                    input.TryGetJoint(Tips[i],out var finger);
                    float radius=input.Radius[Tips[i].ToIndex()];
                    if(radius<=0){radius=.008f;row.basis="tip_sphere_with_8mm_fallback";}
                    row.radii[i]=radius;
                    row.gaps[i]=CupGap(cup.InverseTransformPoint(space.TransformPoint(finger.position)),radius);
                    for(int j=0;j<5;j++)
                    {
                        float r=input.Radius[Tips[j].ToIndex()];
                        if(i!=j && input.TryGetJoint(Tips[j],out var s))
                            row.sameGap=Mathf.Min(row.sameGap,Vector3.Distance(s.position,finger.position)-radius-(r>0?r:.008f));
                        if(otherFresh && other.TryGetJoint(Tips[j],out var t))
                        {
                            r=other.Radius[Tips[j].ToIndex()];
                            row.crossGap=Mathf.Min(row.crossGap,Vector3.Distance(t.position,finger.position)-radius-(r>0?r:.008f));
                        }
                    }
                }
                if(!otherFresh) row.crossGap=-1;
            }
            writer.WriteLine(JsonUtility.ToJson(row));
        }
    }
}
