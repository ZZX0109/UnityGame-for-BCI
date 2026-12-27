using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Neuralife.Rehab;

static partial class Check
{
    static readonly Dictionary<string,object> results=new Dictionary<string,object>();
    static void Research(string folder)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        Directory.CreateDirectory(folder);
        RetargetTests(folder);
        MatchTests();
        MotionTests(folder);
        RouteTests(folder);
        GazeTests(folder);
        HomeTrials();
        SignalChecks(folder);
        ClockSoak();
        results["checks"]=assertions;
        var json=JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true});
        File.WriteAllText(Path.Combine(folder,"research.json"),json+"\n");
        Console.WriteLine(json);
    }
    static double Round(double x)=>Math.Round(x,5);
    static Quaternion Rot(Vector3 axis,double deg)=>Quaternion.CreateFromAxisAngle(axis,(float)(deg*Math.PI/180));
    static Pose[] HandBind(int side)
    {
        var p=new Pose[HandRetarget.Count];
        for(int i=0;i<p.Length;i++)
        {
            bool root=HandRetarget.Parent(i)==HandRetarget.Wrist;
            float offset=i==HandRetarget.Palm?0:i==2?.044f:.026f-.017f*((i-6)/5);
            var position=root?new Vector3(side*offset,0,.04f):.026f*Vector3.UnitZ;
            p[i]=new Pose(position,i==2?Rot(Vector3.UnitY,side*43):Quaternion.Identity);
        }
        return p;
    }
    static void RetargetTests(string folder)
    {
        const uint all=HandRetarget.All;
        var rng=new Random(502);
        var src=HandBind(1); var dst=HandBind(-1);
        var frame=(Pose[])src.Clone();
        HandRetarget New()=>new HandRetarget(1,.03f,src,dst);
        var model=New();
        double raw=0,filtered=0,peak=0; int n=0,missing=0;
        using var csv=new StreamWriter(Path.Combine(folder,"mirror.csv"));
        csv.WriteLine("ms,reference_mm,raw_mm,filtered_mm,valid_mask,eligible");
        for(int k=0;k<10000;k++)
        {
            double phase=2*Math.PI*k/330;
            float x=.19f+.042f*(float)Math.Sin(phase);
            float dx=.008f*(float)(2*rng.NextDouble()-1);
            frame[0]=new Pose(new Vector3(x+dx,0,.25f),Rot(Vector3.UnitZ,42*Math.Cos(phase)));
            for(int i=2;i<frame.Length;i++)
                frame[i].Q=src[i].Q*Rot(Vector3.UnitX,(i%6+1)*10*(1+Math.Sin(phase)));
            bool occluded=k%200>=190;
            model.Push(10*k,1,frame,occluded?all^(1u<<7):all);
            Is(model.Available==(occluded?all&~(15u<<7):all),"child validity");
            Is(model.CanScore==(!occluded && k%200!=0),"reacquire");
            if(k<660)csv.WriteLine($"{k*10},{(.06-x)*1000:F3},{(.06-x-dx)*1000:F3},{model.World[0].P.X*1000:F3},{model.Available},{(model.CanScore?1:0)}");
            if(!model.CanScore){missing++;continue;}
            double e=1000*(model.World[0].P.X-(.06f-x));
            raw+=1e6*dx*dx; filtered+=e*e;peak=Math.Max(peak,Math.Abs(e));n++;
            Is(Pose.Angle(model.World[2].Q,model.World[0].Q*dst[2].Q)<50.001,"thumb limit");
            Is(Near(Vector3.Distance(model.World[10].P,model.World[9].P),dst[10].P.Length()),"length");
        }
        Is(n==9450 && filtered<.8*raw,"paired RMS");
        foreach(int fault in Enumerable.Range(0,6))
        {
            var m=New();m.Push(0,1,frame,all);m.Push(10,1,frame,all);
            var f=(Pose[])frame.Clone();
            if(fault==0)m.Stop();
            if(fault==1)f[0].P.X=float.NaN;
            m.Push(fault==2?10:fault==3?131:20,fault==4?-1:1,f,fault==5?all^1:all);
            m.Push(140,1,frame,all);
            Is(m.Stopped!=null && m.Available==0 && !m.CanScore,"latched "+fault);
        }
        var partial=New();partial.Push(0,1,frame,all^2);
        Is(partial.Stopped==null && partial.Available==(all^2) && !partial.CanScore,"missing only palm");
        var global=(Pose[])frame.Clone();
        for(int i=1;i<global.Length;i++)
        {
            var p=global[HandRetarget.Parent(i)];
            global[i]=new Pose(p.P+Vector3.Transform(frame[i].P,p.Q),p.Q*frame[i].Q);
        }
        Is(HandRetarget.Localize(global,all,global)==all,"in-place body conversion");
        for(int i=0;i<global.Length;i++)
            Is(Vector3.Distance(global[i].P,frame[i].P)<1e-6 &&
                Pose.Angle(global[i].Q,frame[i].Q)<1e-4,"local pose round trip");
        Is(HandRetarget.Localize(global,all^1,global)==0,"lost root invalidates all");
        var back=new HandRetarget(-1,.03f,dst,src);
        var opposite=(Pose[])dst.Clone();opposite[0]=frame[0].Reflect(.03f);
        back.Push(0,-1,opposite,all);
        Is(Vector3.Distance(back.World[0].P,frame[0].P)<1e-6,"opposite side");
        results["M02"]=new {frames=n+missing,eligible=n,excluded=missing,rawRmsMm=Round(Math.Sqrt(raw/n)),
            filteredRmsMm=Round(Math.Sqrt(filtered/n)),peakMm=Round(peak),latchedFaults=6};
    }
    static void MatchTests()
    {
        var paired=new List<object>();
        foreach(var factor in Matching.Order(505))
        {
            var rng=new Random(505);
            double pos=0,deg=0,bias=0,ang=0;int n=0;
            for(int trial=0;trial<250;trial++)
            {
                var m=new Matching{Reference=new Pose(new Vector3(-.18f,.17f,.2f),Rot(Vector3.UnitY,28))};
                Run(m,factor+(trial%2==0?" same":" mirror")+" show hide match");
                int start=m.Time;
                for(int step=0;step<=50;step++)
                {
                    float Jitter()=>(float)(rng.NextDouble()-.5);
                    var target=m.Expected;
                    var v=.01f*new Vector3(Jitter(),Jitter(),Jitter())+.1f*(1-step/50f)*Vector3.UnitZ;
                    var p=new Pose(target.P+v,target.Q*Rot(Vector3.UnitY,5*Jitter()+40*(1-step/50f)));
                    m.Track(p,start+step*20,true);
                }
                m.Step("confirm",m.Time+1);
                Is(m.State=="confirmed" && m.Hidden,"match");
                double mm=m.Metrics["errorMm"].Value,angle=m.Metrics["errorDeg"].Value;
                pos+=mm*mm;deg+=angle*angle;n++;
                bias+=Vector3.Distance(m.Display.P,m.Raw.P)*1000;
                ang+=Pose.Angle(m.Display.Q,m.Raw.Q);
                Is(mm<8.67 && angle<2.501,"raw endpoint independent of display");
            }
            paired.Add(new {factor,n,rawRmsMm=Round(Math.Sqrt(pos/n)),rawRmsDeg=Round(Math.Sqrt(deg/n)),
                meanDisplayDeltaMm=Round(bias/n),meanDisplayDeltaDeg=Round(ang/n)});
        }
        results["M05"]=paired;
    }
}
