using System;
using static Neuralife.Rehab.Canvas;

namespace Neuralife.Rehab
{
    public sealed class Pedals : Lab
    {
        public override string Id=>"M01";
        public override string Title=>"坐姿踩踏与步态";
        public override string Controls=>"single=单脚|alternate=交替|swap=换侧|left=左踩|right=右踩|hold=保持|lift=抬脚|heel=脚跟|both=双脚|flex=背屈|invert=内翻|neutral=中立|replay=慢放";
        public override string Demo=>"alternate left hold lift right hold lift";
        public override string Fault=>"both hold lift loss";
        public sealed class Contact
        {
            public bool Down, Qualified;
            internal double? HeightM { get; private set; }
            public double StartX,Slip;
            public int Start,Duration;
            public string Feed(int ms,double height,double x)
            {
                HeightM=height;
                if(!Down)
                {
                    if(height>.004) return "swing";
                    Down=true; Start=ms;StartX=x; Slip=0;Qualified=false;return "down";
                }
                Slip=Math.Max(Slip,Math.Abs(x-StartX)); Duration=ms-Start;
                if(height>=.014) {Down=false;return Qualified?"leave":"brush";}
                if(Duration>=90 && Slip<=.025) Qualified=true;
                return Qualified?"hold":"down";
            }
            public void Reset() {Down=Qualified=false;HeightM=null;}
        }
        public readonly Contact[] Front={new Contact(),new Contact()},Heel={new Contact(),new Contact()};
        public int Hits,Errors,Required=2,Expected,Attempts;
        public bool HasToe, Replay;
        int blocked,first=-1,downMask,replayStart;
        public double TileCenter, TileHalfWidth=.09;
        double neutralPitch,neutralRoll,pitch,roll;
        public Pedals() {Target="left"; Condition="alternate"; Metrics["toeDeg"]=null; }
        public void Angle(int side,double pitchDeg,double rollDeg,bool measured,double? toe=null)
        {
            if(Locked || Done) return;
            pitch=pitchDeg;roll=rollDeg;
            Metrics["ankleDeg"]=Clamp(pitch-neutralPitch,-45,25);
            Metrics["inversionDeg"]=Clamp((side==0?-1:1)*(roll-neutralRoll),-18,30);
            Metrics["toeDeg"]=HasToe && toe.HasValue?Clamp(toe.Value,-20,55):(double?)null;
            Metrics["measured"]=measured?1:0;
        }
        public void GaitFrame(int ms)
        {
            if(!Replay || Done || Locked)return;
            // Two seated cycles, out of phase. Separate synthetic heel and toe clearances.
            double Lift(double phase)=>.055*Math.Max(0,.45+Math.Sin(2*Math.PI*phase));
            double cycle=(ms-replayStart)/1000.0;
            Angle(Expected,12*Math.Sin(2*Math.PI*cycle),0,false);
            Feet(ms,Lift(cycle+.75),Lift(cycle+.25),Lift(cycle+.83),Lift(cycle+.33),0,true);
        }
        public void Feet(int ms,double left,double right,double heelLeft,double heelRight,double x,bool valid)
        {
            if(Locked || Done) return;
            if(!valid || !Finite(left+right+heelLeft+heelRight+x) || ms<Time)
            {Missing=true; Halt("foot_tracking");return;}
            Time=ms;
            string a=Front[0].Feed(ms,left,x),b=Front[1].Feed(ms,right,x);
            Heel[0].Feed(ms,heelLeft,x); Heel[1].Feed(ms,heelRight,x);
            int mask=(Front[0].Down?1:0)|(Front[1].Down?2:0);
            if(mask==3) blocked=3;
            string[] edges={a,b};
            for(int i=0;i<2;i++)
            {
                if(edges[i]!="leave" && edges[i]!="brush") continue;
                Attempts++;
                Metrics["stanceMs"]=Front[i].Duration;
                Metrics["slipMm"]=Front[i].Slip*1000;
                if(Math.Abs(Front[i].StartX-TileCenter)>TileHalfWidth) { Errors++; Reject("off_tile"); continue; }
                if((blocked&(1<<i))!=0 || i!=Expected || edges[i]=="brush" || Front[i].Slip>.025)
                {Errors++;Reject(blocked!=0?"simultaneous":edges[i]=="brush"?"brush":"wrong_or_slip");continue;}
                Hits++;Event=Replay?"replay_contact":"pedal_hit";
                if(first<0) first=ms; else Metrics["intervalMs"]=ms-first;
                Expected=1-Expected; Target=Expected==0?"left":"right";
                if(Hits>=Required) Finish(Replay?"gait_ended":"pedals_complete");
            }
            if(mask==0) blocked=0;
            Metrics["hitRate"]=Replay?null:Ratio(Hits,Attempts);Metrics["errors"]=Errors;
            if(!Done)State=mask==0?"swing":"stance";
            if(!Done && mask!=0) Event=mask==3?"both":mask==1?a:b;
        }
        public override void Halt(string reason)
        { foreach(var c in Front)c.Reset();foreach(var c in Heel)c.Reset();base.Halt(reason); }
        protected override void Act(string key)
        {
            if(key=="swap" || key=="single" || key=="alternate" || key=="replay")
            {
                if(downMask!=0 || Attempts>0) {Reject("reset_first");return;}
                if(key=="swap")Expected=1-Expected;
                else { Required=key=="single"?1:2; Replay=key=="replay";replayStart=Time;Condition=key;Source=Replay?"gait_replay":"synthetic"; }
                Target=Expected==0?"left":"right";return;
            }
            if(key=="neutral") {neutralPitch=pitch;neutralRoll=roll;}
            Angle(Expected,pitch+(key=="flex"?5:0),roll+(key=="invert"?(Expected==0?-5:5):0),false);
            if(key=="left" || key=="right" || key=="both")downMask=key=="both"?3:key=="left"?1:2;
            if(key=="lift" || key=="heel")downMask=0;
            Feet(Time,(downMask&1)!=0?0:.06,(downMask&2)!=0?0:.06,key=="heel"?0:.03,.03,0,true);
        }
        public override void Draw(Canvas c)
        {
            for(int i=0;i<2;i++)
            {
                int x=190+400*i,y=Front[i].Down?320:250;
                c.Box(x-90,340,235,16,i==Expected?Gold:Ink);
                c.Line(x-60,65,x+10,160,Blue,23);c.Line(x+10,160,x-35,y-30,Blue,23);
                c.Line(x-35,Heel[i].Down?320:y-20,x+80,y,Mint,24);
                c.Dot(x-35,Heel[i].Down?320:y-20,14,Heel[i].Down?Gold:White);
                c.Dot(x+80,y,14,Front[i].Down?Gold:White);
                c.Label(x,365,i==0?"左":"右");
            }
            c.Label(20,15,"坐姿    "+Hits+" / "+Required+"     趾骨 "+(HasToe?"可用":"无独立输入")+"   "+State);
        }
    }
}
