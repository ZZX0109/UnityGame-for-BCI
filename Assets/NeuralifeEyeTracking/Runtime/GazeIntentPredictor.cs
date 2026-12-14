using System;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    // Causal, non-actuating prediction. Keep a dated history so contact cannot label itself.
    public sealed class GazeIntentPredictor
    {
        public readonly struct Estimate
        {
            public readonly string Target;
            public readonly double Time,Since;
            public readonly float Score;
            public Estimate(string target,double time,double since,float score)
            { Target=target; Time=time; Since=since; Score=score; }
        }
        readonly Estimate[] history=new Estimate[128];
        int cursor, count;
        double last=double.NaN, entered, recorded=double.NaN, direct;
        string candidate;
        GazeSource source;
        public Estimate Current {get;private set;}
        public void Clear()
        {
            count=cursor=0; candidate=null; direct=0; last=recorded=double.NaN; Current=default;
        }
        public void Observe(GazeFrame f,string id,Vector3? point,bool rawHit,Vector3? wrist,Vector3 motion)
        {
            double t=f.Time;
            if(!f.Valid || source!=f.Source || t<=last || t-last>.15) Clear();
            if(!f.Valid) return;
            source=f.Source;
            if(id!=candidate){ candidate=id; entered=t; direct=0; }
            else if(rawHit && !double.IsNaN(last)) direct+=t-last;
            last=t;
            float approach=0;
            if(wrist.HasValue && point.HasValue && motion.sqrMagnitude>1e-6f)
            {
                var to=point.Value-wrist.Value;
                approach=Mathf.Clamp01(Vector3.Dot(motion.normalized,to.normalized))*Mathf.Clamp01(1-to.magnitude/.45f);
            }
            float score=.5f*Mathf.Clamp01((float)(t-entered)/.4f)+
                .3f*Mathf.Clamp01((float)direct/.2f)+.2f*approach;
            Current=new Estimate(!string.IsNullOrEmpty(id) && direct>=.075 && score>=.5f?id:null,t,entered,score);
            if(t-recorded<.008) return;
            recorded=t;
            history[cursor]=Current; cursor=(cursor+1)%history.Length;
            count=Math.Min(count+1,history.Length);
        }
        public Estimate Before(double t)
        {
            if(!(t>=last && t-last<=.15)) return default;
            for(int n=1;n<=count;n++)
            {
                var x=history[(cursor-n+history.Length)%history.Length];
                if(t-x.Time<.1) continue;
                return t-x.Time<=.15?x:default;
            }
            return default;
        }
    }

    // Trials are explicitly armed. A physical owner and sustained table clearance are both required.
    public sealed class GazeLiftTrial
    {
        public string Target {get;private set;}
        public string Owner {get;private set;}
        public string Outcome {get;private set;}
        public bool Active=>Target!=null && Outcome==null;
        public double Start {get;private set;}
        public int Attempts {get;private set;}
        public int Successes {get;private set;}
        double lifted,last;
        public void Arm(string target,double now)
        {
            if(Active || string.IsNullOrEmpty(target)) throw new InvalidOperationException();
            Target=target; Owner=Outcome=null; Start=last=now; lifted=double.NaN;
        }
        public bool Step(double now,string id,string side,float gap)
        {
            if(!Active || !(now>=last)) return false;
            if(now-last>.15) lifted=double.NaN;
            last=now;
            if(now-Start>=45) Outcome="timeout";
            else if(id!=null && id!=Target) Outcome="wrong_object";
            else if(Owner!=null && side==null) Outcome="released_early";
            else if(side!=null && id==Target)
            {
                if(Owner!=side || !(gap>=.005f) || float.IsInfinity(gap)) lifted=double.NaN;
                Owner=side;
                if(gap>=.005f && !float.IsInfinity(gap))
                {
                    if(double.IsNaN(lifted)) lifted=now;
                    if(now-lifted>=.25) Outcome="lifted";
                }
            }
            if(Active) return false;
            Attempts++; if(Outcome=="lifted") Successes++;
            return true;
        }
    }
}
