using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed partial class PracticeStage
    {
        readonly SkinReader[] readers=new SkinReader[2];
        readonly FoamVisual soft;
        readonly Transform[] spots=new Transform[5];
        Transform mount,arm,collar,head,post;
        bool fixedContact;
        int generation;
        public PadContact[] Pads=>readers[side].Pads;
        public float TipDistance=>Vector3.Distance(Pads[0].point+Pads[0].normal*Pads[0].gap*.001f,
            Pads[1].point+Pads[1].normal*Pads[1].gap*.001f)*1000;
        public float MinGap=>readers[side].MinGap;
        public float PeakMm=>soft.PeakMm;
        public float Radius=>target.sphereRadiusM;
        public Vector3 Center=>target.transform.position;
        readonly SkinReader[] unconstrained=new SkinReader[2];
        readonly float[] reference=new float[20];
        void Sample(GloveFrame f,string id,float[] controls,FitProfile fit)
        {
            var sensor=readers[side];
            sensor.Read(target,generation,id,f.Hand,controls);
            // Sample the operator's *unlimited virtual pose* on the same rig. Neither the
            // unconstrained mesh nor the foam shader is a source of scoring evidence.
            FitProfile.Map(f.Bend,reference,fit);
            bool limited=false;
            for(int k=0;k<20;k++)limited|=Mathf.Abs(reference[k]-controls[k])>1e-6f;
            var probe=unconstrained[side];
            if(limited && !probe.Current(target,generation,reference))
            {
                try
                {
                    hands[side].SetControls(reference);
                    probe.Read(target,generation,id,f.Hand,reference);
                }
                finally { hands[side].SetControls(controls); }
            }
            for(int j=0;j<6;j++)
            {
                ref var pad=ref sensor.Pads[j];
                var original=limited?probe.Pads[j]:pad;
                pad.priorGap=original.gap;
                pad.boundDelta=0;
                if(j<5)for(int k=j*4;k<j*4+4;k++)
                    pad.boundDelta=Mathf.Max(pad.boundDelta,Mathf.Abs(reference[k]-controls[k]));
            }
        }

        internal void Reconstruct(GloveFrame f,FitProfile fit,float[] channels,PadContact[] expected,int step)
        {
            if(!fixedContact || expected[0].target!=(task==Exercise.Ball?"foam72":"pinch32") ||
                f.Hand!=(side==1?SeatedHandSide.Right:SeatedHandSide.Left))
                throw new System.IO.InvalidDataException("回放对象与场景不匹配");
            // Use each sample, even if the player skips a display frame or seeks to an interruption.
            hands[side].SetControls(channels);
            Sample(f,expected[0].target,channels,fit);
            for(int j=0;j<6;j++)
            {
                var actual=Pads[j];var wanted=expected[j];
                if(!wanted.valid||actual.valid!=wanted.valid||Mathf.Abs(actual.gap-wanted.gap)>.05f ||
                    (actual.normal-wanted.normal).sqrMagnitude>.0001f ||
                    Vector3.Distance(actual.point,wanted.point)>.00005f ||
                    Mathf.Abs(actual.priorGap-wanted.priorGap)>.05f || Mathf.Abs(actual.boundDelta-wanted.boundDelta)>1e-5f)
                    throw new System.IO.InvalidDataException($"contacts.csv 第 {step} 步区域 {j} 虚拟网格不符");
            }
        }
        public void Measure(ExerciseSession session,GloveFrame f)
        {
            Sample(f,session.ObjectId,owner.Channels(side),owner.Fit[side]);
            session.Sense(f,Pads,MinGap);
        }
        static Mesh Revolve(string name,params Vector2[] profile)
        {
            const int n=120;
            var vertices=new Vector3[(n+1)*profile.Length];
            var triangles=new int[n*(profile.Length-1)*6];
            int at=0;
            for(int i=0;i<=n;i++)
            {
                float a=i*Mathf.PI*2/n;
                for(int j=0;j<profile.Length;j++)
                {
                    int k=i*profile.Length+j;
                    vertices[k]=new Vector3(Mathf.Cos(a)*profile[j].x,profile[j].y,Mathf.Sin(a)*profile[j].x);
                    if(i==n||j==profile.Length-1)continue;
                    triangles[at++]=k;triangles[at++]=k+1;triangles[at++]=k+profile.Length;
                    triangles[at++]=k+1;triangles[at++]=k+profile.Length+1;triangles[at++]=k+profile.Length;
                }
            }
            var mesh=new Mesh{name=name,vertices=vertices,triangles=triangles};
            mesh.RecalculateNormals();return mesh;
        }
        static void Rounded(Transform t)
        {
            t.GetComponent<MeshFilter>().sharedMesh=Revolve(t.name,
                new Vector2(0,-1),new Vector2(.484f,-1),new Vector2(.5f,-.78f),new Vector2(.5f,.78f),
                new Vector2(.498f,.95f),new Vector2(.493f,1),new Vector2(0,1));
        }
        void CreateMount()
        {
            var ceramic=new Color(.82f,.89f,.95f);
            var accent=new Color(.055f,.29f,.55f);
            mount=Part("Station",PrimitiveType.Cylinder,new Vector3(.073f,.004f,.073f),accent);
            Rounded(mount);
            Transform Cylinder(string name,float radius,float height,Color color)
            {
                var t=Part(name,PrimitiveType.Cylinder,new Vector3(2*radius,height/2,2*radius),color);
                Rounded(t);return t;
            }
            collar=Cylinder("Inset",.033f,.005f,ceramic);
            post=Cylinder("Post",.006f,.1f,ceramic);
            head=Part("Joint",PrimitiveType.Sphere,Vector3.one*.016f,accent);
            arm=Cylinder("Support bridge",.004f,.06f,ceramic);
            for(int i=0;i<5;i++)
            {
                var t=Part("Pad "+i,PrimitiveType.Sphere,Vector3.one*.004f,new Color(1,.72f,.13f));
                t.GetComponent<Renderer>().shadowCastingMode=ShadowCastingMode.Off;
                spots[i]=t;t.gameObject.SetActive(false);
            }
        }
        static void Segment(Transform t,Vector3 a,Vector3 b)
        {
            t.position=(a+b)*.5f;t.up=(a-b).normalized;
            t.localScale=new Vector3(t.localScale.x,(a-b).magnitude*.5f,t.localScale.z);
        }
        void PlaceMount()
        {
            foreach(var t in new[]{mount,arm,collar,head,post})t.gameObject.SetActive(fixedContact);
            foreach(var t in spots)t.gameObject.SetActive(false);
            if(!fixedContact)return;
            Vector3 axis=new Vector3(side==1?1:-1,0,task==Exercise.Opposition?1:0).normalized;
            Vector3 joint=ball.position+axis*.114f;
            head.position=joint;
            mount.position=new Vector3(joint.x,-.085f,joint.z);
            collar.position=mount.position+Vector3.up*.0065f;
            Segment(post,collar.position,head.position);
            Segment(arm,head.position,ball.position+axis*(target.sphereRadiusM-.001f));
        }
        public void Draw(float[] bend,ExerciseSession score=null,bool replay=false)
        {
            if(guide.activeSelf!=Guide)guide.SetActive(Guide);
            if(task==Exercise.Ball&&!fixedContact)
            {
                // Reference only: move off the metacarpals during flexion without changing its diameter.
                float f=Mathf.Clamp01(Mathf.Max(bend)*1.65f);
                var rest=new Vector3(side==1?.005f:-.005f,-.0611f,.090f);
                ball.position=target.transform.position=wrists[side].TransformPoint(Vector3.Lerp(rest,BallPoint(),f));
            }
            if(task==Exercise.Ball||task==Exercise.Opposition)
            {
                if(fixedContact && (replay||score==null))
                    readers[side].Read(target,generation,task==Exercise.Ball?"foam72":"pinch32",side==1?SeatedHandSide.Right:SeatedHandSide.Left,owner.Channels(side));
                var support=fixedContact?score?.Support:null;
                soft.Draw(support,Pads,!fixedContact,score?.Stage==Phase.Release);
                if(fixedContact)
                {
                    for(int j=0;j<5;j++)
                    {
                        bool active=support!=null && (support.Mask&(1<<j))!=0 && Pads[j].valid;
                        if(spots[j].gameObject.activeSelf!=active)spots[j].gameObject.SetActive(active);
                        if(active)spots[j].position=Pads[j].point+Pads[j].normal*.001f;
                    }
                    if(Time.unscaledTime>=sampleAt)
                    {
                        sampleAt=Time.unscaledTime+.05f;
                        string fingers="";
                        for(int j=0;j<5;j++)if(spots[j].gameObject.activeSelf)fingers+="拇食中环小"[j]+" ";
                        Contact=(fingers.Length==0?"未触及":fingers)+"   拇 "+Pads[0].gap.ToString("F1")+"  食 "+Pads[1].gap.ToString("F1")+" mm";
                    }
                    return;
                }
            }
            if(Time.unscaledTime<sampleAt)return;
            bool change=sampleAt==0;
            for(int i=0;i<5;i++)change|=Mathf.Abs(sampled[i]-bend[i])>.00005f;
            if(!change)return;
            Array.Copy(bend,sampled,5);sampleAt=Time.unscaledTime+.1f;
            if(!ball.gameObject.activeSelf&&!cup.gameObject.activeSelf){Contact="手型估算";return;}
            if(skin[side].TrySampleAllClosestSurfaces(target,out var samples))
                Contact=$"虚拟间距   拇 {samples[0].Surface.SignedDistanceM*1000:F1}   食 {samples[1].Surface.SignedDistanceM*1000:F1} mm";
            else Contact="表面接触待验证";
        }
        Vector3 BallPoint()=>new Vector3(side==1?.003f:-.003f,-.072f,.096f);
    }
}