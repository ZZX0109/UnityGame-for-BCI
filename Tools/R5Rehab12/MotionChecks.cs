using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Neuralife.Rehab;

static partial class Check
{
    static void MotionTests(string folder)
    {
        var pedals=new Pedals {Required=20};
        double maxBone=0,low=180,high=0;
        int frames=0;
        using var csv=new StreamWriter(Path.Combine(folder,"legs.csv"));
        csv.WriteLine("ms,side,hipY,hipZ,kneeY,kneeZ,ankleY,ankleZ,heelY,heelZ,foreY,foreZ,toeY,toeZ");
        SeatedLeg Solve(int ms,int side)
        {
            double cycle=(ms/1200.0+(side<0?0:.5))%1;
            double swing=Math.Max(0,Math.Min(1,(cycle-.28)/.72));
            float lift=.082f*(float)Math.Pow(Math.Sin(Math.PI*swing),2);
            float pitch=9*(float)Math.Sin(2*Math.PI*swing);
            float x=side*.12f;
            var hip=new Vector3(x,.52f,0);
            var ok=SeatedLeg.Solve(hip,new Vector2(x,.43f),lift,pitch,0,.43f,.44f,Vector3.UnitZ,out var leg);
            Is(ok && leg.HasToe && leg.Heel.Y>=-1e-6 && leg.Forefoot.Y>=-1e-6 && leg.Toe.Y>=-1e-6,"ground");
            maxBone=Math.Max(maxBone,Math.Max(Math.Abs(Vector3.Distance(hip,leg.Knee)-.43),
                Math.Abs(Vector3.Distance(leg.Knee,leg.Ankle)-.44)));
            low=Math.Min(low,leg.KneeFlexion);high=Math.Max(high,leg.KneeFlexion);
            if(ms<1200)
                csv.WriteLine($"{ms},{side},"+string.Join(",",new[]{hip,leg.Knee,leg.Ankle,leg.Heel,leg.Forefoot,leg.Toe}
                    .Select(p=>$"{p.Y:F6},{p.Z:F6}")));
            return leg;
        }
        for(int ms=0;ms<12000;ms+=10)
        {
            var a=Solve(ms,-1);var b=Solve(ms,1);
            pedals.Feet(ms,a.Forefoot.Y,b.Forefoot.Y,a.Heel.Y,b.Heel.Y,0,true);frames++;
        }
        Is(maxBone<1e-6 && pedals.Hits==20 && pedals.Errors==0 && pedals.Done,"pedals "+pedals.Hits+" "+pedals.Errors);
        bool Case(float z,Vector3 pole,float? toe)=>SeatedLeg.Solve(new Vector3(0,.52f,0),new Vector2(0,z),0,0,
            toe,.43f,.44f,pole,out var leg) && leg.HasToe==toe.HasValue;
        Is(!Case(2,Vector3.UnitZ,0) && !Case(.4f,Vector3.Zero,0) && !Case(.4f,Vector3.UnitZ,56)
            && Case(.4f,Vector3.UnitZ,null),"unreachable or missing toe");
        Is(!SeatedLeg.Solve(new Vector3(0,.30f,0),new Vector2(0,.55f),0,0,0,.43f,.44f,-Vector3.UnitY,out _),"knee through floor");
        results["M01"]=new{frames,pedals.Hits,pedals.Errors,minKneeDeg=Round(low),maxKneeDeg=Round(high),
            maxLengthErrorMicrons=Round(maxBone*1e6)};

        var rng=new Random(503);
        var a0=new ReachChain{Pelvis=new Pose(Vector3.Zero,Quaternion.Identity),
            Chest=new Pose(.44f*Vector3.UnitY,Quaternion.Identity),Shoulder=new Vector3(.2f,.48f,0),Wrist=new Vector3(.18f,.4f,.28f)};
        Is(!a0.Compare(null).HasValue && !a0.Compare(default(ReachChain)).HasValue,"missing segments");
        double residual=0;
        for(int i=0;i<1000;i++)
        {
            var b=a0;
            var rot=Rot(Vector3.UnitY,rng.NextDouble()*100-50);
            var local=Rot(Vector3.UnitX,-rng.NextDouble()*20);
            var shift=.08f*(float)rng.NextDouble()*Vector3.UnitZ;
            var shoulder=Vector3.UnitZ*(float)rng.NextDouble()*.04f;
            b.Pelvis=new Pose(shift,rot);
            b.Chest=new Pose(shift+Vector3.Transform(a0.Chest.P,rot),rot*local);
            b.Shoulder=b.Chest.P+Vector3.Transform(a0.Shoulder-a0.Chest.P,b.Chest.Q)+shoulder;
            b.Wrist+=.30f*Vector3.UnitZ;
            var d=a0.Compare(b).Value;
            var arm=b.Wrist-b.Shoulder-Vector3.Transform(a0.Wrist-a0.Shoulder,b.Chest.Q);
            var turn=Vector3.Transform(a0.Wrist,rot)-a0.Wrist;
            residual=Math.Max(residual,(d.Total-(b.Wrist-a0.Wrist)).Length());
            Is((d.Shoulder-shoulder).Length()<1e-6 && (d.Arm-arm).Length()<1e-6 &&
                (d.PelvicShift-shift).Length()<1e-6 && (d.PelvicTurn-turn).Length()<1e-6,"independent chain");
        }
        Is(residual<1e-6,"closure");
        results["M03"]=new{sameEndpoint=1000,endpointMm=300,peakClosureMicrons=Round(residual*1e6)};
    }
}
