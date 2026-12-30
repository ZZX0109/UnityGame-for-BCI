using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.Integration
{
    // A separate simulated session. All deltas are per 10 ms, in metres or normalised controls.
    public sealed class AdaptiveV2
    {
        public const float Budget=.16f/18;
        [Serializable] public class Axis
        {
            public float own,request,delivered,removed,progress,gain,raw,demand;
            public int behind;
            public bool on;
            public string why;
            public void Reset(string reason){
                on=false;behind=0;own=request=delivered=removed=progress=gain=raw=demand=0;why=reason;
            }
        }
        public readonly Axis[] axes=Enumerable.Range(0,23).Select(_=>new Axis()).ToArray();
        public bool Limited{get;private set;}
        public float LagMm,OffMm;
        public int Stage=4;
        public float Cap=.55f;
        public readonly float[] Noise=new float[23];
        Vector3 projected,lastGoal,tangent;
        bool allow,held,opening;
        int phase,nearPlane;
        bool settle;
        float descentRate,noiseEnvelope;
        int observed;
        bool approach;
        float quietLo,quietHi;
        float elevation;
        public void Halt(string reason){
            foreach(var a in axes)a.Reset(reason);
            Limited=allow=approach=settle=held=false;
            nearPlane=observed=0;descentRate=noiseEnvelope=quietLo=quietHi=0;
            lastGoal=tangent=projected=Vector3.zero;
        }
        public static Vector3 Project(Vector3 active,Vector3 separation,float slip,bool recovery)
        {
            if(slip<.0035f&&!recovery)return active;
            var n=separation.normalized;
            float outward=Vector3.Dot(active,n);
            if(outward<=Budget)return active;
            var corrected=active-n*(outward-Budget);
            // Never reverse a component or accelerate the unaffected component.
            for(int i=0;i<3;i++)corrected[i]=Mathf.Clamp(corrected[i],Mathf.Min(0,active[i]),Mathf.Max(0,active[i]));
            return corrected;
        }
        public void Begin(int ms,int state,int pads,bool owner,bool open,bool released,float slip,
            Vector3 separation,Vector3 desired,Vector3 goal,Vector3 actual,float anchorY=float.NaN)
        {
            phase=state;Limited=false;opening=open||released;
            int fingers=0;for(int i=1;i<5;i++)fingers+=(pads>>i)&1;
            held=owner&&(pads&1)!=0&&fingers>=3&&state>=5&&state<=7;
            allow=!opening&&phase>=2&&phase<=7&&(phase<5||held);
            if(ms>0&&(goal-lastGoal).sqrMagnitude>1e-12f)tangent=(goal-lastGoal).normalized;
            lastGoal=goal;
            LagMm=1000*Vector3.Dot(goal-actual,tangent);
            OffMm=1000*Vector3.ProjectOnPlane(goal-actual,tangent).magnitude;
            bool recovering=axes[0].on||axes[1].on||axes[2].on;
            // The spring sees the new wrist before the cup moves. Anticipate its
            // separation with the same 0.18 integrator and the existing 3.5 mm warning.
            float imminent=(separation+desired*.18f).magnitude-.005f;
            projected=allow&&held&&Stage>=4?Project(desired,separation,Mathf.Max(slip,imminent>=.00390f?imminent:0),recovering):desired;
            // Only in BCup, after transport and with confirmed support. The wrist
            // sensor can be offset from the grip anchor. The surface is y=0 in this
            // sandbox. No access to future rows, scores, ownership writes or table flags.
            bool low=Stage>=4&&owner&&(pads&1)!=0&&fingers>=3&&!opening&&(state==7||state==8)
                &&Mathf.Abs(goal.y)<=.00035f&&Mathf.Abs(anchorY)<.012f;
            nearPlane=low?nearPlane+1:0;
            // Estimate uncertainty from measured quiet samples on approach, not
            // the moving descent. No identification of trials or known release times.
            approach=allow&&!owner&&state>=2&&state<5&&Mathf.Abs(goal.y)<.00035f;
            if(approach){
                if(observed++==0)quietLo=quietHi=goal.y;
                quietLo=Mathf.Min(quietLo,goal.y);quietHi=Mathf.Max(quietHi,goal.y);
            }
            if(opening){observed=0;quietHi=quietLo=0;}
            // The cup and ownership are never written by this controller.
            noiseEnvelope=observed>=6?Mathf.Min(.00035f,quietHi-quietLo):0;
            float uncertainty=noiseEnvelope>.00004f?noiseEnvelope:0;
            elevation=anchorY+uncertainty;
            settle=nearPlane>=6;
        }
        public float Next(int j,float actual,float goal,float previous,float moved,float raw,bool permitted,
            out float active,out float aid)
        {
            var a=axes[j];float error=goal-actual,d=Mathf.Abs(error);
            float entry=j<3?.0018f:.017f,exit=j<3?.0007f:.006f;
            if(Stage>=2&&j>=3)exit=.012f;
            if(Stage>=2&&j<3)exit=.001f;
            if(Stage>=1)entry=Mathf.Max(entry,3*Noise[j]);
            active=raw;aid=0;
            // Estimate voluntary descent from the actual unassisted signal. Use the
            // predicted residual to avoid continuous intervention for fast, quiet trials.
            if(j==1&&Mathf.Abs(error)>.0007f)descentRate=raw/error;
            // Brake only an approaching downward sample which would consume the
            // observed noise margin at the table. Clipping cannot add velocity.
            if(Stage>=4&&approach&&j==1&&noiseEnvelope>.00004f&&permitted&&raw<0&&error*previous>=0){
                float floor=noiseEnvelope;
                float capDown=Mathf.Min(0,(floor-actual)/.18f);
                if(raw<capDown){
                    active=capDown;
                    a.Reset("approach brake");a.raw=raw;a.removed=(raw-active)*.18f;
                    Limited=true;
                    return actual+active*.18f;
                }
            }
            bool needsContact=noiseEnvelope>.00004f ||
                (nearPlane>=16 && descentRate<.56f && elevation>.00012f);
            if(settle&&j==1&&permitted&&error*previous>=0&&needsContact&&elevation>.00006f){
                // Damped vertical correction, bounded by both remaining travel and
                // the ordinary velocity budget. User reversal and release always win.
                a.own=moved-a.delivered;a.raw=raw;a.removed=0;
                a.gain=Mathf.MoveTowards(a.gain,Mathf.Clamp(Cap,0,.55f),.12f);
                // A sub-mm positive fluctuation after a settled downward approach
                // is damped only while the goal stays in its calibrated noise band.
                // Report rejected effort separately, never modify the input sample.
                if(raw>0&&raw<.001f){
                    active=0;a.removed=raw*.18f;Limited=true;
                }
                a.demand=-elevation*a.gain;
                aid=-Mathf.Min(-a.demand,Mathf.Max(0,Budget-Mathf.Abs(raw)));
                float ownStep=Mathf.Clamp(active*.18f,-d,d);
                float step=Mathf.Min(ownStep,Mathf.Max(-elevation,ownStep+aid*.18f));
                aid=(step-ownStep)/.18f;
                a.request=aid;a.delivered=step-ownStep;a.why="surface";a.on=true;
                return actual+step;
            }
            if(!allow||!permitted||error*previous<0)
            {
                a.Reset(opening?"release":!allow?"phase/support":"reverse/disabled");a.raw=raw;
                return actual+Mathf.Clamp(raw*.18f,-d,d);
            }
            a.raw=raw;a.own=moved-a.delivered;
            a.progress=Mathf.Abs(previous)>exit?
                Mathf.Lerp(a.progress,Mathf.Clamp(a.own/previous,-.2f,.25f),.45f):0;
            bool lowering=Stage>=2&&held&&j==1&&error<0;
            bool stationary=held&&j<3&&a.progress<.025f;
            // During finger pre-shaping, let voluntary closure continue if the
            // previous movement alone is already reducing the remaining error.
            bool shaping=Stage>=2&&j>=3;
            float slow=shaping?.030f:lowering?.090f:.078f;
            bool delayed=d>entry&&a.progress<slow||stationary&&d>exit;
            if(Stage>=2&&j>=3&&phase>=5)delayed=false;
            a.behind=delayed?a.behind+1:0;
            bool prior=a.on;
            if(a.behind>=6&&d>entry)a.on=true;
            if((Stage>=2&&j>=3&&phase>=5)||d<exit||a.progress>(shaping?.040f:lowering?.097f:.09f))a.on=false;
            a.why=a.on?(prior?"lag":"60ms"):prior?"recovered":a.gain>0?"fade":"observe";
            float cap=Mathf.Clamp(Cap,0,.55f);
            if(Stage>=3&&j<3&&OffMm>1&&Mathf.Abs(tangent[j])<.1f)cap*=.75f;
            a.gain=d<exit?0:Mathf.MoveTowards(a.gain,a.on?cap:0,a.on?(stationary?.15f:.12f):.17f);
            if(j<3)active=projected[j];
            a.removed=(raw-active)*.18f;
            if(Mathf.Abs(a.removed)>1e-9f){Limited=true;a.why="outward";}
            a.demand=error*a.gain;aid=a.demand;
            if(j<3)aid=Mathf.Sign(aid)*Mathf.Min(Mathf.Abs(aid),Mathf.Max(0,Budget-Mathf.Abs(active)));
            a.request=aid;
            float next=actual+Mathf.Clamp((active+aid)*.18f,-d,d);
            float ownOnly=actual+Mathf.Clamp(active*.18f,-d,d);
            a.delivered=next-ownOnly;
            return next;
        }
    }

    public sealed class ArmTrials
    {
        public static readonly string[] Policies={"NoAid","Timed","ProgressV1","AdaptiveV2"};
        public readonly List<BCup.Tick>[] paths=Policies.Select(_=>new List<BCup.Tick>()).ToArray();
        public readonly BStudy.Stats[] scores=new BStudy.Stats[4];
        public string Hash;
        public int Side,Size=1;
        public float Strength;
        public static ArmTrials Verified(BCup.Comparison record,byte[] raw){
            var pair=BCup.ReadVerified(record,raw);
            return Run(raw,pair.strength,"verified",-1,-1,null,null,pair.fit);
        }
        public static ArmTrials Run(byte[] input,float strength,string kind,int start,int end,
            Action<BCup.Tick,AdaptiveV2> log=null,AdaptiveV2 v2=null,BFit fit=null)
        {
            if(fit==null)fit=new BFit{subject="B.demo.M"};
            var result=new ArmTrials{Hash=BCup.Digest(input),Side=fit.side,Size=fit.size,Strength=strength};
            for(int k=0;k<4;k++){
                var rows=JsonUtility.FromJson<DualPanel.Snapshot>(System.Text.Encoding.UTF8.GetString(input)).recorded;
                if(rows==null||rows.Count==0)throw new ArgumentException("no motion");
                var cup=BCup.Study(fit,strength,k==3?1:k,60);
                if(k==3)cup.adaptive=v2??new AdaptiveV2();
                int i=0;
                int duration=kind=="verified"?rows[rows.Count-1].ms:5500;
                for(int t=0;t<=duration;t+=10){
                    while(i+1<rows.Count&&rows[i+1].ms<=t)i++;
                    var tick=cup.ReplayStep(rows[i],t,kind=="pause"&&t>=start&&t<end,kind!="tracking"||t<start);
                    result.paths[k].Add(tick);if(k==3)log?.Invoke(tick,cup.adaptive);
                    if(tick.fault!="")break;
                }
                result.scores[k]=new BStudy.Stats(result.paths[k]);
            }
            return result;
        }
    }
}
