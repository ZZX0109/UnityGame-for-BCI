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
        public float thickness=.026f,rate=4,delay=.06f,baseline=.03f;
        public bool stall,offline;
        public int dropEvery,probe;
    }
    [Serializable] public class Zone
    {
        public bool valid,hasNormal,hasShear,hasDirection,hasProximity;
        public float level,normal,shear,direction,proximity,seconds;
        public string state;
        public float attemptedGapM,finalGapM,blockedM,simulatedLevel;
        public bool hasGeometry;
    }
    [Serializable] public class Feedback
    {
        public string source="SIM",reason="";
        public bool valid,arrived,bilateral;
        public double stamp;
        public float[] q;
        public Zone[] zones=new Zone[8];
    }
    public class Bench
    {
        readonly FK fk;
        readonly Queue<(double time,float[] q)> pending=new Queue<(double,float[])>();
        public readonly float[] current=new float[13];
        readonly float[] durations=new float[8];
        float[] drive;
        int seq;
        double last=-1,lastPacket=-1;
        public Vector3 center;
        public readonly Vector3 axis=new Vector3(-.38f,-.23f,.90f).normalized;
        public Bench(Mechanism model){fk=new FK(model);}
        public static Zone Measure(bool valid,float level,float dt,ref float duration)
        {
            bool was=duration>0, hit=valid && level>0;
            duration=hit?duration+dt:0;
            return new Zone{valid=valid,level=valid?Clamp01(level):0,seconds=duration,
                state=!valid?"missing":hit?(was?"hold":"start"):was?"release":"idle"};
        }
        public const float ProbeRadius=.003f;
        public float Separation(Vector3 p,Setup s)
        {
            if(s.fixture==Fixture.Air)return 1;
            if(s.fixture==Fixture.Probe)return Vector3.Distance(p,center)-ProbeRadius-FK.Radius;
            var d=p-center;
            float z=Vector3.Dot(d,axis);
            Vector3 u=Vector3.Cross(Vector3.up,axis).normalized;
            float x=Vector3.Dot(d,u), y=Vector3.Dot(d,Vector3.Cross(axis,u));
            Vector3 q=s.fixture==Fixture.Cylinder
                ? new Vector3(Sqrt(x*x+y*y)-.019f,float.NegativeInfinity,Abs(z)-s.thickness*.5f)
                : new Vector3(Abs(x)-.019f,Abs(y)-.019f,Abs(z)-s.thickness*.5f);
            return Vector3.Max(q,Vector3.zero).magnitude+Min(Max(q.x,Max(q.y,q.z)),0)-FK.Radius;
        }
        static readonly int[][] Drives={new[]{10,11,12},new[]{4,5,9},new[]{2,3,8},new[]{1,7},new[]{0,6}};
        public Feedback Tick(Target x,double t,Setup s)
        {
            float dt=last<0?.025f:Clamp((float)(t-last),.0001f,.05f);
            last=t;
            center=new Vector3(.11f,.036f,.152f)+(s.fixture==Fixture.OneSide?axis*.025f:Vector3.zero);
            bool lost=s.offline||!x.valid;
            if(lost){pending.Clear();drive=null;}
            else
            {
                pending.Enqueue((t,x.q));
                while(pending.Count>0&&pending.Peek().time<=t-s.delay+1e-7)drive=pending.Dequeue().q;
            }
            float[] next=(float[])current.Clone();
            if(drive!=null)for(int i=0;i<13;i++)
            {
                float v=drive[i];
                if(s.stall)v=Clamp(v,fk.m.lo[i]*.5f,fk.m.hi[i]*.5f);
                next[i]=MoveTowards(current[i],v,dt*s.rate);
            }
            var attempted=new float[8];
            fk.Set(next);
            for(int i=0;i<8;i++) attempted[i]=Separation(fk.pad[i],s);
            float[] pressure=new float[8];
            if(s.fixture!=Fixture.Air && s.fixture!=Fixture.Probe)
            {
                fk.Set(current);
                var old=new float[5];
                for(int i=0;i<5;i++)old[i]=Separation(fk.pad[i],s);
                for(int i=0;i<5;i++)
                {
                    fk.Set(next);
                    float gap=Separation(fk.pad[i],s);
                    if(gap>=0)continue;
                    pressure[i]=-gap/.003f;
                    if(gap>=old[i])continue;
                    var trial=(float[])next.Clone();
                    float a=0,b=1;
                    for(int k=0;k<10;k++)
                    {
                        float mid=(a+b)*.5f;
                        foreach(int j in Drives[i])trial[j]=Lerp(current[j],next[j],mid);
                        fk.Set(trial);
                        if(Separation(fk.pad[i],s)<Min(old[i],0))b=mid;else a=mid;
                    }
                    foreach(int j in Drives[i])next[j]=Lerp(current[j],next[j],a);
                }
            }
            Array.Copy(next,current,13);
            fk.Set(current);
            if(s.fixture==Fixture.Probe)
            {
                int k=Clamp(s.probe,0,7);
                center=fk.pad[k]+fk.normal[k]*.0075f;
            }
            bool drop=s.dropEvery>0&&++seq%s.dropEvery==0;
            bool ok=!s.offline&&!drop;
            if(ok)lastPacket=t;
            var y=new Feedback{stamp=lastPacket,valid=ok,q=ok?next:null,arrived=ok&&x.valid,
                reason=s.offline?"offline":drop?"packet loss":""};
            for(int i=0;i<8;i++)
            {
                bool valid=ok&&x.valid&&!(s.fixture==Fixture.Missing&&i==1);
                float level=Max(pressure[i],-Separation(fk.pad[i],s)/.003f)-s.baseline;
                var z=y.zones[i]=Measure(valid,level,dt,ref durations[i]);
                z.hasGeometry=s.fixture!=Fixture.Air;
                z.finalGapM=Separation(fk.pad[i],s);
                z.attemptedGapM=s.fixture==Fixture.Probe?z.finalGapM:attempted[i];
                z.blockedM=Max(0,z.finalGapM-z.attemptedGapM);
                z.simulatedLevel=z.level;
            }
            y.bilateral=s.fixture!=Fixture.Probe&&y.zones[0].level>0 && y.zones[1].level>0 &&
                Vector3.Dot(fk.pad[0]-center,axis)<0 && Vector3.Dot(fk.pad[1]-center,axis)>0;
            if(y.arrived)for(int i=0;i<13;i++)if(Abs(x.q[i]-next[i])>.002f)y.arrived=false;
            return y;
        }
    }
}
