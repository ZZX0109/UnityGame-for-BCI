using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Neuralife.Rehab;

static partial class Check
{
    static void SignalChecks(string folder)
    {
        var rng=new Random(510);
        var landmarks=Enumerable.Range(0,15).Select(k=>new Vector3((k-7)*.005f,.02f*(k/3),.065f)).ToArray();
        var f=new Face();
        var tracker=new FaceRegions(landmarks,new Pose(Vector3.Zero,Quaternion.Identity),.16);
        int n=0,missing=0;double err=0,one=0;
        using var csv=new StreamWriter(Path.Combine(folder,"face.csv"));
        csv.WriteLine("ms,truth_left,truth_right,estimated_left,estimated_right");
        for(int i=0;i<2000;i++)
        {
            var head=new Pose(new Vector3(.04f,.16f,.3f),Rot(Vector3.UnitY,40*Math.Sin(i*.02))*Rot(Vector3.UnitZ,20*Math.Cos(i*.01)));
            var a=.48+.34*Math.Sin(i*.015);
            double[] truth={.4,a,a*.75,.1,.3};
            var points=new Vector3?[15];var confidence=new double[15];
            bool hidden=i%90<10;
            for(int k=0;k<15;k++)
            {
                double dx=(rng.NextDouble()-.5)*.001+(k%3==(i/11)%3 && i%11==0?.009:0);
                double dy=truth[k/3]*.016*(k<3?-1:1)+dx;
                var p=landmarks[k]+Vector3.UnitY*(float)dy;
                points[k]=head.P+Vector3.Transform(p,head.Q);
                confidence[k]=(hidden && k/3==1)?.1:.94;
            }
            tracker.Sample(f,i*20,head,points,confidence);
            Is(f.Values[1].HasValue!=hidden && f.Values[2].HasValue && f.Metrics["leftMinusRight"].HasValue!=hidden,"regional loss");
            csv.WriteLine($"{i*20},{a:F5},{truth[2]:F5},{f.Values[1]:F5},{f.Values[2]:F5}");
            for(int k=0;k<5;k++)
            {
                if(!f.Values[k].HasValue) {missing++;continue;}
                var single=(Face.Local(points[k*3].Value,head)-landmarks[k*3]).Y/.016*(k==0?-1:1);
                one+=Math.Pow(Math.Clamp(single,0,1)-truth[k],2);
                err+=Math.Pow(f.Values[k].Value-truth[k],2);
                n++;
            }
        }
        Is(n+missing==10000 && err<one && f.Curve.Count==240,"robust landmarks");
        Is(!f.Metrics["onsetGapMs"].HasValue,"hidden onset cannot be timed");
        var observed=new Face();
        observed.Feed(0,0,0,0,0,0);observed.Feed(40,0,.4,0,0,0);observed.Feed(80,0,.6,.4,0,0);
        Is(observed.Metrics["onsetGapMs"]==-40,"signed onset delay");
        tracker.Sample(f,40000,default,new Vector3?[15],new double[15]);
        Is(f.Values.All(v=>v==null),"invalid head pose");
        results["M10"]=new{frames=2000,validChannels=n,missing,singlePointRmse=Round(Math.Sqrt(one/n)),regionRmse=Round(Math.Sqrt(err/n))};

        foreach(double dc in new[]{0,999.99,-823.123})
        {
            var rest=new ActivationWindow(0,.00001);
            for(int i=0;i<300;i++)rest.Feed(i,dc);
            Is(rest.Value==0,"DC-only false detection");
        }
        var window=new ActivationWindow(.025,.7);
        var hands=new[]{new TerminalHand(),new TerminalHand{Model=1},new TerminalHand{Model=2}};
        int activated=-1,released=-1;
        using var trace=new StreamWriter(Path.Combine(folder,"activation.csv"));
        trace.WriteLine("ms,signal,envelope,active,human_mm,bionic_mm,jaw_mm");
        for(int i=0;i<1000;i++)
        {
            // Independent DC offset plus noise and a synthetic burst.
            double gain=i>=200 && i<700?1.12:.025;
            double signal=.25+gain*Math.Sin(2*Math.PI*.087*i)+.035*(rng.NextDouble()-.5);
            double? v=window.Feed(i,signal);
            Is(v.HasValue==(i>=49),"warmup");
            foreach(var hand in hands)window.Apply(hand,i+12);
            if(activated<0 && hands[0].Active)activated=i;
            if(activated>=0 && released<0 && !hands[0].Active)released=i;
            if(i<200)Is(!hands.Any(h=>h.Active),"no rest activation");
            if(i==450)Is(hands.All(h=>h.Contact && !h.Locked),"contact all");
            trace.WriteLine($"{i},{signal:F6},{v:F6},{(hands[0].Active?1:0)},"+
                string.Join(",",hands.Select(h=>(1000*h.Aperture).ToString("F4"))));
        }
        Is(activated>=200 && activated<=250 && released>=700 && released<=750 &&
            hands.All(h=>!h.Contact && !h.Locked && h.Metrics["delayMs"]==12),"envelope timing");
        foreach(var fault in new[]{double.NaN,1.0})
        {
            var fresh=new ActivationWindow(.02,.7);var current=Run(new TerminalHand(),"close");
            fresh.Feed(200,0);fresh.Feed(double.IsNaN(fault)?201:203,fault);
            fresh.Apply(current,215);fresh.Feed(204,0);
            Is(fresh.Lost && current.Locked && !current.Contact,"invalid window disarms");
        }
        results["M11"]=new{samples=1000,hz=1000,windowMs=50,processingMs=12,
            onsetLagMs=activated-200,releaseLagMs=released-700,models=3};
    }

    // Advance logical time only. Each 2 s pattern has one long dwell, a broken
    // fixation with no candidate, then a long away interval. Repeat without reset.
    static void ClockSoak()
    {
        var clock=new GazeClock();var gate=new Dwell();
        const int ticks=24*3600*50;
        int previews=0,dropouts=0;
        for(int i=0;i<ticks;i++)
        {
            int ms=i*20,k=i%100;
            bool valid=k!=65;
            var result=clock.Sample("OpenXREye",ms,1800000.0+ms,valid,true);
            if(result!=GazeClock.Result.Fresh){gate.Clear();dropouts++;continue;}
            int cell=k<40?0:k>=50 && k<85?1:-1;
            gate.Feed(cell,ms,true);
            if(gate.Candidate>=0)
            {
                Is(gate.Consume()==0 && (k==25 || i==26),"false candidate or duplicate at "+i);
                previews++;
            }
        }
        Is(previews==43200 && dropouts==43201,"24 h simulated gaze");
        results["acceleratedGaze"]=new{logicalHours=24,ticks,previews,resets=dropouts};
    }
}
