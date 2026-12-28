using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    [Serializable] public class Sample
    {
        public string source="SYNTHETIC",side="Right",fault;
        public string intentSource,intentCommand;
        public double time;
        public int frame;
        public Vector3[] points;
        public bool[] valid;
        public float[] manual,leftJoints;
        public bool mirror;
    }

    public static class Inputs
    {
        public static float[] Pinch(float t)
        {
            return new[]{.09f,.14f,.24f,0,.77f+.50f*t,.04f+.16f*t,.17f,.16f,.21f,.15f-.09f*t,
                1.074f+.005f*t,.044f+.191f*t,.47f-.143f*t};
        }
        // XR Hands order: wrist, palm, thumb 2..5, finger chains 6..25.
        public static Sample Human(int frame,double time,float c,int single=-1,float spread=0)
        {
            var h=new Sample{time=time,frame=frame,points=new Vector3[26],valid=new bool[26]};
            Array.Fill(h.valid,true);
            var x=h.points;x[1]=Vector3.up*.048f;
            for(int i=0;i<4;i++)
            {
                int k=6+i*5;
                x[k]=new Vector3(.018f-.012f*i,.025f,0);
                x[k+1]=new Vector3(.036f-.024f*i,i==3?.076f:.085f,0);
                float v=single<0?c:(single==i?c:0);
                float a=single<0?.78f+.54f*v:v*1.35f;
                float b=single<0?.19f-.12f*v:v*1.53f;
                if(single<0&&i>0){a=.18f+.15f*c;b=.24f;}
                for(int j=0;j<3;j++)
                {
                    float r=a+(j==0?0:j==1?b:1.65f*b);
                    var d=new Vector3(i<2?spread*(1-i*2):0,Cos(r),-Sin(r)).normalized;
                    x[k+2+j]=x[k+1+j]+d*(j==0?.043f:j==1?.025f:.018f);
                }
            }
            x[2]=new Vector3(.029f,.028f,-.006f);
            x[5]=single<0?x[10]+new Vector3(.26f,-.9656f,0)*(.014f+.064f*(1-c)):new Vector3(.089f,.071f,-.009f);
            x[3]=Vector3.Lerp(x[2],x[5],.39f)+new Vector3(.023f,0,-.003f);
            x[4]=Vector3.Lerp(x[3],x[5],.56f)+new Vector3(.004f,.002f,0);
            return h;
        }
        public static Sample Clip(int f,bool holdout=false)
        {
            int n=f%480;
            float c=n<280?Min(4,n/56)*.25f:Clamp01(1-(n-280)/90f);
            if(holdout)c=Clamp01(.49f-.485f*Cos(n*.029f)+.023f*Sin(n*.089f));
            var h=Human(f,f*.025,c);
            if(!holdout && n>=370&&n<430)h=Human(f,f*.025,n<390?-.22f:.76f,(n-370)/15);
            if(n>=430&&n<440)h.valid[5]=false;
            if(n>=450&&n<460)h.fault="disconnected";
            var rot=Quaternion.Euler(7*Sin(f*.03f),f*.15f,5);
            for(int i=0;i<26;i++)h.points[i]=rot*h.points[i]+new Vector3(.01f*f/480,.02f,.11f);
            return h;
        }
    }

    [Serializable] public class Target
    {
        public bool valid;
        public float[] q;
        public string algorithm,reason="",limits="";
        public float desired,ratio;
    }

    public partial class Retarget
    {
        readonly Mechanism m;
        readonly FK fk;
        readonly int[] pair={4,5,9,10,11,12};
        double time=-1; int frame=-1; string source;
        float[] prior,filtered;
        public float[] raw;
        public Calibration cal=new Calibration();
        public Retarget(Mechanism m){this.m=m;fk=new FK(m);}
        public void Reset(){InvalidateWindow();time=-1;frame=-1;source=null;}
        static bool Good(float[] q,int n)=>q?.Length==n && Array.TrueForAll(q,float.IsFinite);
        public static bool Finite(Vector3 p)=>float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z);
        Target Invalid(string reason){InvalidateWindow();return new Target{reason=reason};}
        bool Angles(Sample s,out float[] q,out float ratio)
        {
            q=new float[13];ratio=0;
            var p=s.points;
            if(p?.Length!=26||s.valid?.Length!=26)return false;
            for(int j=0;j<26;j++)if(j!=1 && (!s.valid[j]||!Finite(p[j])))return false;
            var x=p[7]-p[22];float w=x.magnitude;
            if(w<.035f||w>.135f)return false;
            x/=w;
            var z=Vector3.Cross(p[12]-p[0],x);
            if(z.magnitude<.02f)return false;
            z.Normalize();var y=Vector3.Cross(x,z);
            for(int i=0;i<4;i++)
            {
                int k=7+5*i;
                var a=p[k+1]-p[k];var b=p[k+2]-p[k+1];
                if(a.magnitude<.005f||b.magnitude<.004f||(p[k+3]-p[k+2]).magnitude<.002f)return false;
                q[new[]{4,2,1,0}[i]]=Atan2(Vector3.Dot(a,z),Vector3.Dot(a,y));
                // Carry the palm's lateral direction onto the proximal bone. A cross
                // product with z would vanish at MCP 90 deg and reverse beyond it.
                var along=a.normalized;
                var hinge=Vector3.ProjectOnPlane(-x,along);
                if(hinge.sqrMagnitude<.0625f)return false;
                var toward=Vector3.Cross(hinge.normalized,along);
                float cosine=Vector3.Dot(b,along),sine=Vector3.Dot(b,toward);
                // The index-to-pinky line can slope even on a planar palm. Use this
                // approximate hinge only for the sign, and the actual two links for
                // the bend magnitude. A mostly lateral bend has no reliable sign.
                float bend=Vector3.Cross(along,b).magnitude;
                if(Abs(sine)<.25f*bend)
                {
                    if(cosine<=0 || bend>.01f*b.magnitude)return false;
                    bend=Abs(sine); // sub-degree noise at full extension
                }
                q[9-i]=Atan2(sine<0?-bend:bend,cosine);
                if(i<2)q[5-2*i]=-Atan2(Vector3.Dot(a,x),Vector3.ProjectOnPlane(a,x).magnitude);
            }
            if((p[5]-p[4]).magnitude<.003f || (p[4]-p[3]).magnitude<.003f || (p[3]-p[2]).magnitude<.003f)return false;
            var thumb=p[5]-p[2];
            ratio=(p[5]-p[10]).magnitude/w;
            q[10]=Atan2(Vector3.Dot(thumb,z),Max(.005f,Vector3.Dot(thumb,x)))*.82f;
            q[11]=Vector3.Angle(p[3]-p[2],p[4]-p[3])*Deg2Rad*.32f;
            q[12]=Vector3.Angle(p[4]-p[3],p[5]-p[4])*Deg2Rad;
            return true;
        }
        public Target Map(Sample s,double now,bool optimize)
        {
            if(s==null||string.IsNullOrEmpty(s.source))return Invalid("missing");
            if(source!=s.source){Reset();source=s.source;}
            if(!double.IsFinite(now)||!double.IsFinite(s.time)||s.time<0||s.time>now+.00001||now-s.time>.15)return Invalid("stale");
            if(s.frame<=frame||s.time<=time)return Invalid("order");
            double interval=s.time-time;
            float dt=(float)interval;time=s.time;frame=s.frame;
            if(interval>.150000001)InvalidateWindow();
            if(cal==null)return Invalid("missing calibration");
            if(!cal.Validate(s.source,out string error))return Invalid(error);
            if(!string.IsNullOrEmpty(s.fault))return Invalid(s.fault);
            bool db=s.source=="DB8_LEFT_MIRRORED",manual=s.source=="MANUAL";
            if(s.side!=(db?"Left":"Right"))return Invalid("side");
            float[] q;float ratio=0;
            if(manual)
            {
                if(!Good(s.manual,13))return Invalid("controls");
                q=(float[])s.manual.Clone();
            }
            else if(db)
            {
                var l=s.leftJoints;
                if(!s.mirror||!Good(l,20)||Array.Exists(l,v=>v<0||v>1))return Invalid("mirror/range");
                q=new[]{l[16],l[12],l[8],1-2*l[11],l[4],1-2*l[7],l[17],l[13],l[9],l[5],l[3],l[0]*.5f+l[1]*.5f,l[2]};
                for(int i=0;i<13;i++)q[i]*=m.hi[i];
            }
            else
            {
                if(!Angles(s,out q,out ratio)||!Good(q,13)||!float.IsFinite(ratio))return Invalid("joints/plane");
                raw=(float[])q.Clone();
                Observe(raw,ratio,s.frame,s.time);
                for(int i=0;i<13;i++)q[i]=cal.Apply(i,q[i],m);
            }
            if(!Good(q,13))return Invalid("nonfinite");
            var result=new Target{valid=true,algorithm=manual?"direct":db?"mirror":"A",ratio=ratio,limits=m.Limit(q)};
            if(filtered!=null&&!manual)
                for(int i=0;i<13;i++)q[i]=Lerp(filtered[i],q[i],1-Exp(-dt/.033f));
            filtered=(float[])q.Clone();
            result.desired=.064f*InverseLerp(cal.closed,cal.open,ratio);
            if(!manual&&!db && optimize && ratio<cal.open+.22f && q[10]>.35f)
            {
                var v=(float[])q.Clone();
                if(Solve(v,q,result.desired,dt)){q=v;result.algorithm="B";}
                else result.reason="A fallback: numerical/limits";
            }
            else if(!manual&&!db&&optimize)result.reason="A: outside pinch";
            prior=(float[])q.Clone();result.q=q;
            return result;
        }
        float Loss(float[] v,float[] a,float goal)
        {
            fk.Set(v,true);float e=(fk.Gap-goal)*1000,op=1-fk.Facing;
            float loss=e*e+25*op*op+4*Pow(Min(0,fk.Gap*1000),2);
            foreach(int i in pair)loss+=2*Pow(v[i]-a[i],2)+(prior==null?0:1.2f*Pow(v[i]-prior[i],2));
            return loss;
        }
        bool Solve(float[] v,float[] a,float goal,float dt)
        {
            float step=Min(.19f,dt*6);
            foreach(int j in pair)if(prior!=null)v[j]=MoveTowards(prior[j],a[j],step);
            float best=Loss(v,a,goal);
            for(int k=0;k<10;k++)
            {
                float h=.16f*Pow(.57f,k);
                foreach(int i in pair)
                {
                    float start=v[i],winner=start;
                    for(int sign=-1;sign<=1;sign+=2)
                    {
                        float x=Clamp(start+h*sign,m.lo[i],m.hi[i]);
                        v[i]=prior==null?x:MoveTowards(prior[i],x,step);
                        float loss=Loss(v,a,goal);
                        if(loss<best){best=loss;winner=v[i];}
                    }
                    v[i]=winner;
                }
            }
            return float.IsFinite(best)&&m.Legal(v);
        }
    }
}
