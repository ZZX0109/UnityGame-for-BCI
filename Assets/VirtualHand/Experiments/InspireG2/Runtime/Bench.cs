using System;
using UnityEngine;
using System.Collections.Generic;
using static UnityEngine.Mathf;
namespace Neuralife.G2
{
    public enum Fixture { Air,Foam,OneSide,Missing,Cylinder,Probe }
    [Serializable] public class Setup
    {
        public Fixture fixture;
        public Arena arena;
        public float launch,spin;
        public float thickness=.026f,rate=4,delay=.06f,baseline=.03f;
        public float diameter=.038f,eccentricity;
        public bool stall,offline,wrap,selfTest,movable,freeReturn;
        public float mass=.06f,friction=.85f;
        public Vector3 handGoal,spawn;
        public Quaternion attitude=Quaternion.identity;
        public int profile;
        public float heading, wrapOffset, wrapYaw;
        public bool barrier,aboutWrist;
        public bool arm,armJoint,armPlate,planSweep;
        public int armLocks,armEpoch;
        public float[] armQ;
        public Vector3 wristGoal;
        public int dropEvery,probe;
        public string request="";
        public Setup Copy()
        {
            var c=(Setup)MemberwiseClone();
            if(armQ!=null)c.armQ=(float[])armQ.Clone();
            return c;
        }
    }
    [Serializable] public class Zone
    {
        public bool valid,hasNormal,hasShear,hasDirection,hasProximity;
        public float level,normal,shear,direction,proximity,seconds;
        public string state;
    }
    [Serializable] public class Feedback
    {
        public string source="SIM",reason="",limits="";
        public bool valid,arrived,bilateral,supported,tripod,wrapContact;
        public double stamp;
        public float[] q;
        public Zone[] zones=new Zone[8];
        public ContactSample[] contacts;
    }
    public class Bench
    {
        Transport body;
        DexterityWorld solids;
        public SolidFrame Solid {get;private set;}
        public MotionFrame Motion {get;private set;}
        readonly FK fk;
        readonly Queue<(double time,float[] q)> pending=new Queue<(double,float[])>();
        public readonly float[] current=new float[13];
        readonly float[] durations=new float[8];
        float[] drive;
        int seq;
        double last=-1,lastPacket=-1;
        public Vector3 center=ContactGeometry.Center(new Setup());
        public Vector3 axis=ContactGeometry.Inclined;
        public Bench(Mechanism model){fk=new FK(model);}
        public void ResetSegment()
        {
            body?.Interrupt();pending.Clear(); drive=null;last=-1;seq=0;
            Array.Clear(durations,0,durations.Length);
        }
        public static Zone Measure(bool valid,float level,float dt,ref float duration)
        {
            bool was=duration>0,hit=valid && level>0;
            duration=hit?duration+dt:0;
            return new Zone{valid=valid,level=valid?Clamp01(level):0,seconds=duration,
                state=!valid?"missing":hit?(was?"hold":"start"):was?"release":"idle"};
        }
        public float Separation(Vector3 p,Setup s)=>ContactGeometry.Distance(p,s,
            s.fixture==Fixture.Probe||s.movable?center:ContactGeometry.Center(s),FK.Radius,out _,out _);
        public static readonly int[][] Drives={new[]{10,11,12},new[]{4,5,9},new[]{2,3,8},new[]{1,7},new[]{0,6}};
        // Each proximal and middle segment is sampled by three 5 mm spheres. No mesh collision is inferred.
        const int Pieces=6;
        internal const float SegmentRadius=.005f;
        internal static Vector3 Joint(FK f,int i,int k)
        {
            int j=f.sensors[i]-3+k/3;
            return Vector3.Lerp(f.p[j],f.p[j+1],.25f*(1+k%3));
        }
        internal static float Clearance(FK f,int i,Setup s,Vector3 c,float[] all=null)
        {
            float best=ContactGeometry.Distance(f.pad[i],s,c,FK.Radius,out _,out _);
            if(all!=null)all[i]=best;
            if(i<5&&ContactGeometry.Wrap(s))
                for(int k=0;k<Pieces;k++)
                {
                    float gap=ContactGeometry.Distance(Joint(f,i,k),s,c,SegmentRadius,out _,out _);
                    if(all!=null)all[8+i*Pieces+k]=gap;
                    best=Min(best,gap);
                }
            return best;
        }
        void Trace(Feedback y,Setup s,float[] planned,float dt,bool driveValid,bool targetValid)
        {
            bool probe=s.fixture==Fixture.Probe;
            bool[] digit=new bool[5];
            y.contacts=new ContactSample[planned.Length];
            for(int i=0;i<8;i++)
            {
                bool valid=y.valid&&targetValid&&!(s.fixture==Fixture.Missing&&i==1);
                var sample=ContactGeometry.Sample(fk.pad[i],fk.normal[i],i,i<5?"pad":"palm",FK.Radius,s,center,planned[i],valid);
                y.contacts[i]=sample;
                // A dedicated channel self-test never claims physical contact.
                float amount=0;
                if(probe)
                {
                    amount=s.selfTest?(i==s.probe?1:0):Max(0,-sample.gap/ContactGeometry.ProbeRadius);
                    sample.touching=!s.selfTest&&valid&&sample.gap<=0;
                    if(s.selfTest)sample.valid=false;
                }
                else if(sample.touching && driveValid)amount=sample.compression/.003f;
                y.zones[i]=Measure(valid,amount-s.baseline,dt,ref durations[i]);
                if(i<5)digit[i]=sample.touching&&sample.facing>.2f;
            }
            if(ContactGeometry.Wrap(s))
            {
                for(int i=0;i<5;i++)for(int k=0;k<Pieces;k++)
                {
                    int j=8+i*Pieces+k;
                    var sample=ContactGeometry.Sample(Joint(fk,i,k),Vector3.zero,i,k<3?"proximal":"middle",
                        SegmentRadius,s,center,planned[j],y.valid&&targetValid);
                    y.contacts[j]=sample;
                }
                y.wrapContact=SideWrap(y.contacts,axis);
            }
            var thumb=y.contacts[0];var index=y.contacts[1];var middle=y.contacts[2];
            bool Opposed(ContactSample a,ContactSample b)=>Vector3.Dot(a.normal,b.normal)<-.4f&&
                Vector3.Distance(a.point,b.point)>.006f;
            y.bilateral=!probe&&y.zones[0].level>0&&y.zones[1].level>0&&Opposed(thumb,index);
            y.tripod=y.bilateral&&digit[0]&&digit[1]&&digit[2]&&y.zones[2].level>0&&
                Opposed(thumb,middle)&&Vector3.Distance(index.point,middle.point)>.010f;
            y.supported=!probe&&s.fixture!=Fixture.Air;
        }
        // Only the lateral surface counts. A thumb obstructed by an end cap or edge
        // provides no evidence of a grasp opposing the palm.
        public static bool SideWrap(ContactSample[] contacts,Vector3 axis)
        {
            if(contacts==null || axis.sqrMagnitude<.99f)return false;
            bool Side(ContactSample p)=>p!=null&&p.valid&&p.touching&&Abs(Vector3.Dot(p.normal,axis))<.2f;
            foreach(var palm in contacts)
            {
                if(!Side(palm)||palm.part!="palm"||palm.facing<=.2f)continue;
                int mask=0;
                foreach(var p in contacts)
                {
                    if(!Side(p)||p.finger<0||p.finger>=5||p.part=="pad"&&p.facing<=.2f)continue;
                    if(Vector3.Dot(palm.normal,p.normal)<-.4f)mask|=1<<p.finger;
                }
                int others=0;
                for(int i=1;i<5;i++)others+=(mask>>i)&1;
                if((mask&1)!=0&&others>=3)return true;
            }
            return false;
        }
        public Feedback Tick(Target x,double t,Setup s)
        {
            if(last>=0&&(t<=last||t-last>.150000001))ResetSegment();
            float dt=last<0?.025f:Clamp((float)(t-last),.0001f,.05f);
            last=t;
            Solid=null;
            if(s.arena==Arena.None)solids=null;
            else if(solids==null)
            {
                solids=new DexterityWorld(fk.m,s);
                if(s.arena==Arena.Adaptive)Array.Copy(new AdaptiveGrip(fk.m,s).Next(null),current,13);
                else if(FingerWalk.Active(s.arena))Array.Copy(new FingerWalk(fk.m,s.arena).Next(null),current,13);
                else if(DexterityWorld.HandScene(s.arena))Array.Copy(DexterousPose.Neutral(),current,13);
            }
            if(!s.movable)body=null;
            else
            {
                if(!MotionFrame.Legal(s))throw new ArgumentException("Movable body parameters");
                if(body==null)body=new Transport(s);
                else if(!body.SameBody(s))throw new InvalidOperationException("Reset before changing the body");
            }
            Motion=null;
            center=body?.Center??ContactGeometry.Center(s);axis=ContactGeometry.Axis(s);
            bool lost=s.offline||!x.valid;
            if(lost){pending.Clear();drive=null;}
            else
            {
                pending.Enqueue((t,(float[])x.q.Clone()));
                while(pending.Count>0&&pending.Peek().time<=t-s.delay+1e-7)drive=pending.Dequeue().q;
            }
            float[] next=(float[])current.Clone();
            float Goal(int j)=>s.stall?Clamp(drive[j],fk.m.lo[j]*.5f,fk.m.hi[j]*.5f):drive[j];
            if(drive!=null)for(int i=0;i<13;i++)next[i]=MoveTowards(current[i],Goal(i),dt*s.rate);
            if(drive!=null&&ContactGeometry.Wrap(s))
            {
                // Synchronize the thumb axes along the line to the commanded pose.
                // Equal angular speeds fold the shorter axes too soon and hit the end cap.
                float span=0;
                for(int j=10;j<=12;j++)span=Max(span,Abs(Goal(j)-current[j]));
                if(span>dt*s.rate)
                    for(int j=10;j<=12;j++)next[j]=Lerp(current[j],Goal(j),dt*s.rate/span);
            }
            if(solids!=null)
            {
                bool online=!lost&&!(s.dropEvery>0&&++seq%s.dropEvery==0);
                if(!online)Array.Copy(current,next,13);
                Solid=solids.Advance(current,next,s,dt,online);
                Array.Copy(next,current,13);
                if(online)lastPacket=t;
                var reaction=new Feedback{valid=online,stamp=lastPacket,q=online?next:null,arrived=online,
                    reason=online?"":lost?"offline":"packet loss"};
                solids.Feedback(Solid,reaction,durations,dt,online);
                if(online)for(int j=0;j<13;j++)if(Abs(next[j]-x.q[j])>.002f)reaction.arrived=false;
                return reaction;
            }
            var trialPose=body==null?null:(float[])next.Clone();
            var planned=new float[ContactGeometry.Wrap(s)?8+5*Pieces:8];
            fk.Set(next);
            if(s.fixture==Fixture.Probe)
            {
                int k=Clamp(s.probe,0,7);
                center=ContactGeometry.ProbeCenter(fk,k);
            }
            var end=new float[8];
            for(int i=0;i<8;i++)end[i]=Clearance(fk,i,s,center,planned);
            if(s.fixture!=Fixture.Air&&s.fixture!=Fixture.Probe)
            {
                // Each digit has disjoint drivers. Check the full segment so a fast step cannot pass an edge.
                var trial=(float[])next.Clone();
                fk.Set(current);
                var old=new float[5];
                for(int i=0;i<5;i++)old[i]=Clearance(fk,i,s,center);
                for(int i=0;i<5;i++)
                {
                    float sweep=0;
                    foreach(int j in Drives[i])sweep+=Abs(next[j]-current[j]);
                    if(sweep<1e-8f)continue;
                    // Conservative arc bound includes mimic joints. Quick reject for distant digits.
                    if(old[i]>.26f*sweep&&end[i]>=0)continue;
                    int steps=Clamp(CeilToInt(sweep/.05f),1,64);
                    float a=0;
                    for(int step=1;step<=steps;step++)
                    {
                        float b=(float)step/steps;
                        void PoseAt(float ratio)
                        {
                            foreach(int j in Drives[i])trial[j]=Lerp(current[j],next[j],ratio);
                            fk.Set(trial);
                        }
                        PoseAt(b);
                        float gap=Clearance(fk,i,s,center);
                        if(gap>=Min(old[i],0)){old[i]=gap;a=b;continue;}
                        for(int k=0;k<12;k++)
                        {
                            float mid=(a+b)*.5f;PoseAt(mid);
                            if(Clearance(fk,i,s,center)<Min(old[i],0))b=mid;else a=mid;
                        }
                        foreach(int j in Drives[i])next[j]=Lerp(current[j],next[j],a);
                        break;
                    }
                }
            }
            Array.Copy(next,current,13);
            fk.Set(current);
            bool drop=s.dropEvery>0&&++seq%s.dropEvery==0;
            bool ok=!s.offline&&!drop;
            if(ok)lastPacket=t;
            var y=new Feedback{stamp=lastPacket,valid=ok,q=ok?next:null,arrived=ok&&x.valid,
                reason=s.offline?"offline":drop?"packet loss":""};
            var before=body==null?null:(float[])durations.Clone();
            Trace(y,s,planned,dt,drive!=null,x.valid);
            if(body!=null)
            {
                Motion=body.Advance(s,y,!lost,dt,drive,current);
                var moved=body.Center;
                if((moved-center).sqrMagnitude>1e-16f)
                {
                    center=moved;
                    Array.Copy(before,durations,8);
                    fk.Set(trialPose);
                    for(int i=0;i<8;i++)Clearance(fk,i,s,center,planned);
                    fk.Set(current);Trace(y,s,planned,dt,drive!=null,x.valid);
                }
                y.supported=Motion.supported;
            }
            if(y.arrived)for(int i=0;i<13;i++)if(Abs(x.q[i]-next[i])>.002f)y.arrived=false;
            for(int j=0;j<13&&x.valid;j++)if(Abs(x.q[j]-fk.m.hi[j])<1e-5f||
                (fk.m.lo[j]<0&&Abs(x.q[j]-fk.m.lo[j])<1e-5f))y.limits+=(j+1)+" ";
            return y;
        }
    }
}
