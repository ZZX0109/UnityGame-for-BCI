using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    // Observation-only. Freeze the latest prediction available at least 100 ms
    // before the first published Down. No ownership or hand command interface.
    public sealed class PrecontactComparison
    {
        public const string Uncertain="?", Abstain="-";
        readonly Queue<(double time,string eye,string hand)> past=new();
        public void Reset()=>past.Clear();
        public static string Fusion(string eye,string hand)=>
            eye==Abstain||hand==Abstain?Abstain:eye==hand?eye:Uncertain;

        public static string Project(Vector3 position,Vector3 velocity,IEnumerable<(string id,Vector3 center)> candidates){
            if(!GazeFrame.Finite(position)||!GazeFrame.Finite(velocity)||velocity.magnitude<.03f)return Abstain;
            float best=float.MaxValue,second=float.MaxValue;
            string id=Abstain;
            foreach(var target in candidates){
                var d=target.center-position;
                if(d.magnitude>.48f||Vector3.Dot(d.normalized,velocity.normalized)<.45f)continue;
                float error=(d-Vector3.ClampMagnitude(velocity*.18f,.24f)).magnitude;
                if(error<best){second=best;best=error;id=target.id;}
                else second=Mathf.Min(second,error);
            }
            if(best>.24f)return Abstain;
            return second-best<.025f?Uncertain:id;
        }
        public void Observe(double t,string eye,string hand){
            while(past.Count>0&&t-past.Peek().time>.3)past.Dequeue();
            past.Enqueue((t,eye??Abstain,hand??Abstain));
        }
        public string Freeze(double down){
            string eye=Abstain,hand=Abstain;double stamp=double.NaN;
            foreach(var p in past){
                if(down-p.time<.1||down-p.time>.15)continue;
                stamp=p.time;eye=p.eye;hand=p.hand;
            }
            return $";eye_only={eye};hand_only={hand};fusion={Fusion(eye,hand)};cut_s={GazeLog.Number(stamp)};lead_observed_s={GazeLog.Number(down-stamp)}";
        }
    }
}
