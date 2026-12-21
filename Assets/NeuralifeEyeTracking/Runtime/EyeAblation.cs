using System;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    [Flags] internal enum Layers { Raw=0, Correct=1, Smooth=2, Lock=4, Assist=8, Score=16 }
    internal sealed class EyeAblation
    {
        internal const float Dwell=.8f;
        internal static Layers Plan(char arm) => arm switch {
            'A'=>Layers.Score,'B'=>Layers.Score|Layers.Correct,
            'C'=>Layers.Score|Layers.Correct|Layers.Smooth,
            'D'=>Layers.Score|Layers.Correct|Layers.Smooth|Layers.Lock|Layers.Assist,
            _=>throw new ArgumentException("arm") };
        internal sealed class Channel
        {
            internal readonly Layers Request;
            internal readonly GazeFilter Filter;
            readonly GazeSelection gate=new GazeSelection(), acquire=new GazeSelection();
            internal Ray Ray;
            internal string Hit,Locked,Event,Reason;
            internal Layers Used;
            internal float Error;
            internal double Seconds=>gate.Seconds;
            double lastHit;
            internal Channel(Layers layers,float hz=6){
                Request=layers;Filter=new GazeFilter{mode=Smoothing.EMA,emaHz=hz};
            }
            internal void Clear(){
                Filter.Reset();gate.Reset();acquire.Reset();Locked=Hit=Event=null;
                lastHit=double.NaN;Reason="";Used=0;Error=float.NaN;Ray=default;
            }
            static GazeFrame At(GazeFrame f,Ray ray,bool valid=true)=>
                new GazeFrame(f.InputTime,f.Source,ray,f.Head,valid,true,f.Status,f.InputTime);
            internal void Step(GazeFrame f,VrEyeCheck map,Vector3 goal,Func<Ray,string> hit){
                Used=Request;Reason="";Event=null;Ray=f.Ray;
                if((Request&Layers.Correct)!=0){
                    if(map==null||map.Failed||!map.Measured||map.RawTrial||(!map.Correcting&&!map.Trimmed)||
                       (Quaternion.Inverse(f.Head.rotation)*Ray.direction).z<.6f){
                        Used &= ~Layers.Correct;
                        Reason=map!=null&&map.Strict&&!map.Correcting&&!map.Trimmed?"verified_identity":"no_usable_map";
                    }else Ray=map.Apply(f,Ray);
                }
                if((Used&Layers.Smooth)!=0)Ray=Filter.Apply(At(f,Ray));
                var v=goal-Ray.origin;
                Error=v.sqrMagnitude>.000001f?Vector3.Angle(Ray.direction,v):float.NaN;
                Hit=hit(Ray);
                // Hysteresis only after a real hit. No fabricated hit or dwell during a miss.
                var sample=At(f,Ray);
                if(Hit==null&&Locked!=null&&(Used&Layers.Assist)!=0&&f.InputTime-lastHit<=.10){
                    gate.Step(At(f,Ray,false),null,ConfirmMode.Dwell,Dwell,false);
                    return;
                }
                if(Hit!=Locked)Locked=null;
                if(Hit!=null)lastHit=f.InputTime;
                if((Used&Layers.Lock)!=0){
                    acquire.Step(sample,Hit,ConfirmMode.Dwell,.12f,false);
                    if(acquire.Confirmed)Locked=Hit;
                }
                if((Used&Layers.Score)!=0 && gate.Step(sample,Hit,ConfirmMode.Dwell,Dwell,false)
                   && ((Used&Layers.Lock)==0 || Locked==Hit)) Event=Hit;
            }
            internal string Fields(string name){
                string N(double x)=>GazeLog.Number(x);
                var d=Ray.direction;
                return ";"+name+"="+string.Join("|",N(d.x),N(d.y),N(d.z),N(Error),Hit??"",Locked??"",
                    Event??"",((int)Used).ToString(),Reason,N(Seconds));
            }
        }
        internal readonly Channel[] Channels;
        internal const string Names="ABCDSX";
        internal EyeAblation(Layers extra){
            Channels=new[]{new Channel(Plan('A')),new Channel(Plan('B')),new Channel(Plan('C')),
                new Channel(Plan('D')),new Channel(Plan('C'),1.5f),new Channel(extra)};
        }
        double last=double.NaN;
        internal string Quality {get;private set;}
        internal void Break(){foreach(var c in Channels)c.Clear();}
        internal bool Push(GazeFrame f,VrEyeCheck map,Vector3 goal,Func<Ray,string> hit){
            double t=f.InputTime;
            if(!f.Valid||!f.HeadTracked||f.Source!=GazeSource.OpenXREye||!double.IsFinite(t)||
               !GazeSensor.PoseValid(f.Head.position,f.Head.rotation)){
                Break();Quality="invalid";return false;
            }
            if(t<=last){Quality=t==last?"duplicate":"out_of_order";return false;}
            bool gap=t-last>.15;
            if(gap)Break();
            last=t;Quality=gap?"gap":"ok";
            foreach(var c in Channels)c.Step(f,map,goal,hit);
            return true;
        }
        internal string Fields(){
            var b=new System.Text.StringBuilder(520);
            for(int i=0;i<Channels.Length;i++)b.Append(Channels[i].Fields(Names[i].ToString()));
            return b.ToString();
        }
    }
}
