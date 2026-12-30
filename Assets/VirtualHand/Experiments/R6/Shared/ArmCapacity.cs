using System;
using System.Linq;
using System.Collections.Generic;

namespace Neuralife.Integration
{
    public enum LearningMode { Off, Fixed, Adaptive }

    [Serializable] public sealed class ArmCapacity
    {
        public int side;
        public string task,ability,posture;
        public float cap=.55f;
        public int version,streak;
        public readonly float[] range=new float[23],noise=new float[23],speed=new float[23];
        public readonly int[] arrival=new int[23],returnMs=new int[23];
        readonly Stack<(float cap,int streak)> history=new Stack<(float,int)>();
        public string Key=>side+"/"+task+"/"+ability+"/"+posture;
        public bool Calibrate(List<BCup.Tick> path,int observedSide,bool unaided,bool valid)
        {
            if(!unaided||!valid||side!=observedSide||path.Count<3||path.Any(t=>t.fault!=""||t.request.Length!=20||
                t.aid.sqrMagnitude!=0||t.assist.Any(v=>v!=0)||t.reason=="recovery_limit"))return false;
            for(int j=0;j<23;j++){
                float Read(BCup.Tick t)=>j<3?t.hand[j]:t.q[j-3];
                float Want(BCup.Tick t)=>j<3?t.goal[j]:t.request[j-3];
                var data=path.Select(Read).ToArray();
                range[j]=data.Max()-data.Min();float peak=0,ss=0;int n=0;
                int at=0;
                for(int i=1;i<data.Length;i++){
                    float delta=data[i]-data[i-1];
                    peak=Math.Max(peak,Math.Abs(delta)*100);
                    if(Math.Abs(data[i]-data[0])>Math.Abs(data[at]-data[0]))at=i;
                    if(Want(path[i])==Want(path[i-1])&&Math.Abs(Want(path[i])-data[i])<(j<3?.0007f:.006f)){
                        ss+=delta*delta;n++;
                    }
                }
                noise[j]=n==0?0:(float)Math.Sqrt(ss/n);speed[j]=peak;
                arrival[j]=path[at].ms;returnMs[j]=-1;
                for(int i=at+1;i<data.Length;i++)if(Math.Abs(data[i]-data[0])<(j<3?.0007f:.006f)){
                    returnMs[j]=path[i].ms-path[at].ms;break;
                }
            }
            return true;
        }
        public AdaptiveV2 Start(LearningMode mode)
        {
            var v=new AdaptiveV2();
            if(mode!=LearningMode.Off){v.Cap=cap;noise.CopyTo(v.Noise,0);}
            return v;
        }
        public string Commit(LearningMode mode,string key,bool valid,bool unaided,bool completed,bool success,bool lowError,bool stall)
        {
            if(mode!=LearningMode.Adaptive||key!=Key||!valid||!unaided||!completed)return "frozen";
            history.Push((cap,streak));version++;
            streak=success&&lowError?streak+1:0;
            if(streak>=2){cap=Math.Max(.25f,cap-.015f);streak=0;return "stable success";}
            if(!success&&stall){cap=Math.Min(.55f,cap+.02f);return "observed stall";}
            return "retain";
        }
        public void Undo(){if(history.Count==0)return;(cap,streak)=history.Pop();version++;}
        public void Reset(){history.Clear();cap=.55f;streak=version=0;
            foreach(var a in new Array[]{range,noise,speed,arrival,returnMs})Array.Clear(a,0,23);}
    }
}
