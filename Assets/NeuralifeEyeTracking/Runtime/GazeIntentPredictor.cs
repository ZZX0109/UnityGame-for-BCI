using System;
using System.Collections.Generic;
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

    // Groups the already-confirmed edges emitted by the host. Gaze loss can clear
    // the predictor without replacing an abstention or a prediction frozen at Down.
    public sealed class GazeContactEpisodes
    {
        public sealed class Episode
        {
            public readonly long Id;
            public readonly double Start;
            public readonly GazeIntentPredictor.Estimate Prediction;
            public bool HasStart => !double.IsNaN(Start);
            internal readonly HashSet<int> Fingers =
                new HashSet<int>();
            public int Remaining => Fingers.Count;
            internal bool Reported;
            internal Episode(long id,double start,GazeIntentPredictor.Estimate prediction)
            { Id=id; Start=start; Prediction=prediction; }
        }

        readonly Dictionary<(string,string),Episode> active =
            new Dictionary<(string,string),Episode>();
        long sequence;
        public void Clear() => active.Clear();

        public Episode Observe(string hand,string obj,int finger,string edge,double time,
                               GazeIntentPredictor intent,out bool first)
        {
            first=false;
            var key=(hand,obj);
            active.TryGetValue(key,out var episode);
            if(edge=="Up" || edge=="Cancel")
            {
                if(episode!=null && episode.Fingers.Remove(finger) && episode.Remaining==0)
                    active.Remove(key);
                return episode;
            }
            if(edge!="Down" && edge!="Held") return null;
            if(episode==null)
            {
                // Recording may begin while a finger is already on the object.
                first=edge=="Down";
                episode=new Episode(++sequence,first?time:double.NaN,first?intent.Before(time):default);
                active.Add(key,episode);
            }
            episode.Fingers.Add(finger);
            return episode;
        }

        public Episode FirstHold(string hand,string obj)
        {
            if(!active.TryGetValue((hand,obj),out var episode) || episode.Reported) return null;
            episode.Reported=true;
            return episode;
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
        // Keep the original lift endpoint. The optional return observation continues after it.
        public bool Observing=>Target!=null && Result==null;
        public string Result {get;private set;}
        public string Reason {get;private set;}
        public string HeldId {get;private set;}
        public string HeldBy {get;private set;}
        public string ContactId {get;private set;}
        public string Prior {get;private set;}
        public string Comparison {get;private set;}
        public bool GazeMissing {get;private set;}
        public bool Released {get;private set;}
        public double StableSeconds {get;private set;}
        const float LiftGapM=.005f;
        const double HoldSeconds=.25;
        HandEyeMetrics looks;
        double lifted,last,settled,lastLook;
        public void Arm(string target,double now,double? gazeStart=null)
        {
            if(Active || string.IsNullOrEmpty(target)) throw new InvalidOperationException();
            Target=target; Owner=Outcome=null; Start=last=now; lifted=settled=double.NaN;
            HeldId=HeldBy=ContactId=Prior=Result=Reason=null;
            Comparison="unscored"; Released=GazeMissing=false; StableSeconds=0;
            lastLook=gazeStart??now;
            looks=new HandEyeMetrics(lastLook);
        }

        // Use the same direct-ray 100 ms criterion as the segment, with no pre-arm history.
        public bool Look(double time,bool valid,string raw)
        {
            if(!Observing) return false;
            GazeMissing|=!valid || time-lastLook>.15;
            lastLook=time;
            return HeldId==null && looks.Observe(time,valid,raw);
        }

        public void Contact(string id)
        {
            if(Observing && ContactId==null) ContactId=id;
        }

        public void EndObservation(string result,string reason)
        {
            if(!Observing) return;
            Result=result; Reason=reason;
            if(result=="missing" || result=="cancelled")
            {
                Comparison="unscored";
                if(Active) Outcome="cancelled";
            }
        }

        // 'placed' is the manual desk's existing over-table, height and low-velocity predicate.
        // Score the gaze once, at the first verified binding. Gaze and physics clocks never mix.
        public bool ObserveBody(double now,string id,string side,float gap,bool placed,double gazeTime,bool gazeValid)
        {
            if(!Observing || !(now>=last)) return false;
            if(float.IsNaN(gap) || float.IsInfinity(gap))
            { EndObservation("missing","invalid_clearance"); return false; }
            if(!gazeValid || gazeTime-lastLook>.15) Look(gazeTime,false,null);
            if(id!=null && side!=null && HeldId==null)
            {
                HeldId=id; HeldBy=side;
                looks.Grasp(id,side,gazeTime);
                Comparison=looks.LastComparison;
                if(Comparison!="unscored") Prior=looks.Candidate;
            }
            if(Active)
            {
                if(!Step(now,id,side,gap)) return false;
                if(Outcome=="timeout")
                    EndObservation(HeldId!=null?"not_lifted":ContactId!=null?"contact_only":"no_contact","lift_timeout");
                else if(Outcome!="lifted") EndObservation(Outcome,Outcome);
                return true;
            }
            if(now-last>.15) settled=double.NaN;
            last=now;
            if(now-Start>=45) { EndObservation("not_returned","return_timeout"); return false; }
            if(side!=null)
            {
                if(id!=Target || Released) EndObservation("released_early","changed_grasp");
                else HeldBy=side;
                return false;
            }
            if(!Released)
            {
                Released=true;
                // Falling and subsequently coming to rest must not count as a controlled return.
                if(gap>=LiftGapM) { EndObservation("dropped","released_above_table"); return false; }
            }
            if(!placed) { settled=double.NaN; StableSeconds=0; return false; }
            if(double.IsNaN(settled)) settled=now;
            StableSeconds=now-settled;
            if(StableSeconds>=HoldSeconds) EndObservation("placed","stable_on_table");
            return false;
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
                if(Owner!=side || !(gap>=LiftGapM) || float.IsInfinity(gap)) lifted=double.NaN;
                Owner=side;
                if(gap>=LiftGapM && !float.IsInfinity(gap))
                {
                    if(double.IsNaN(lifted)) lifted=now;
                    if(now-lifted>=HoldSeconds) Outcome="lifted";
                }
            }
            if(Active) return false;
            Attempts++; if(Outcome=="lifted") Successes++;
            return true;
        }
    }
}
