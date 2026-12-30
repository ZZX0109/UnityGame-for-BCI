using System;
using System.Numerics;
using System.Collections.Generic;
using System.Linq;
using static Neuralife.Rehab.Canvas;

namespace Neuralife.Rehab
{
    public sealed class Matching : Lab
    {
        public override string Id=>"M05";
        public override string Title=>"隐藏手与位置再现";
        public override string Controls=>"same=同侧|mirror=双侧|show=参考|hide=隐藏|match=匹配|sample=采样|x=右移|y=上移|turn=旋转|confirm=确认|reveal=揭示|offset=偏移|delay=延迟|gain=幅度|off=还原";
        public override string Demo=>"mirror show hide match x confirm reveal";
        public override string Fault=>"show hide loss confirm";
        public Pose Reference=new Pose(new Vector3(-.18f,.17f,.2f),Quaternion.Identity);
        public Pose Raw,Display;
        public bool Bilateral,Hidden,Sampled;
        public string Factor="off";
        readonly List<(int ms,Pose pose)> past=new List<(int,Pose)>();
        public Pose Expected=>Bilateral?Reference.Reflect():Reference;
        public static string[] Order(int seed)
        {
            var r=new Random(seed);
            return new[]{"off","offset","delay","gain"}.OrderBy(_=>r.Next()).ToArray();
        }
        public void Track(Pose p,int ms,bool valid)
        {
            if(Locked || Done || State=="confirmed") return;
            if(!valid || !(p.P.Length()<=.8) || !(Math.Abs(p.Q.LengthSquared()-1)<.001) || ms<Time)
            { Missing=true; Halt("out_of_tracking");return; }
            if(State=="matching") Sampled=true;
            Time=ms; Raw=p; Display=p;
            past.Add((ms,p));
            while(past.Count>1 && past[1].ms<=ms-200) past.RemoveAt(0);
            if(Factor=="offset") Display.P.X+=.03f;
            if(Factor=="delay")
            {
                Display=past[0].pose;
                if(past.Count>1 && past[0].ms<ms-200)
                {
                    float t=(ms-200-past[0].ms)/(float)(past[1].ms-past[0].ms);
                    Display=Pose.Blend(past[0].pose,past[1].pose,t);
                }
            }
            if(Factor=="gain") Display.P*=1.2f;
            Metrics["rawX"]=Raw.P.X; Metrics["displayX"]=Display.P.X;
            Metrics["displayErrorMm"]=Vector3.Distance(Display.P,Raw.P)*1000;
            Metrics["trackingErrorMm"]=null;
        }
        public override void Halt(string why) {Hidden=true;past.Clear();base.Halt(why);}
        protected override void Act(string key)
        {
            if(key=="off" || key=="offset" || key=="delay" || key=="gain")
            {
                if(key!="off" && (State!="ready" || Source!="synthetic")) {Reject("simulation_only");return;}
                Factor=key; Display=Raw;Metrics["displayX"]=Raw.P.X;past.Clear();Metrics["displayErrorMm"]=0; Event="display_reset";
            }
            if(State=="ready")
            {
                if(key=="same" || key=="mirror") Bilateral=key=="mirror";
                if(key=="show")
                {
                    Target=Bilateral?"left_to_right":"left_to_left"; State="reference";
                    Track(Reference,Time,true);Event="reference";
                }
            }
            else if(key=="hide" && State=="reference") {Hidden=true;State="hidden";Event="hidden";}
            else if(key=="match" && State=="hidden")
            { State="matching"; Raw=new Pose(new Vector3(Bilateral?.18f:-.18f,.17f,.2f),Quaternion.Identity);Event="matching"; }
            else if(State=="matching")
            {
                if(key=="confirm")
                {
                    if(!Sampled) { Reject("sample_required");return; }
                    Vector3 e=(Raw.P-Expected.P)*1000;
                    Metrics["dxMm"]=e.X; Metrics["dyMm"]=e.Y; Metrics["dzMm"]=e.Z;
                    Metrics["errorMm"]=e.Length(); Metrics["errorDeg"]=Pose.Angle(Raw.Q,Expected.Q);
                    Event=State="confirmed";
                }
                else if(key=="x" || key=="y" || key=="turn" || key=="sample")
                {
                    var p=Raw;
                    if(key=="x") p.P.X+=.03f;
                    if(key=="y") p.P.Y+=.01f;
                    if(key=="turn") p.Q*=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,.25f);
                    Track(p,Time,true);
                }
            }
            else if(State=="confirmed" && key=="reveal") {Hidden=false;Finish("revealed");}
            else if(key=="confirm") Reject("phase");
            Condition=(Bilateral?"mirror/":"same/")+Factor;
        }
        public override void Draw(Canvas c)
        {
            c.Line(400,30,400,380,Ink);
            c.Label(25,15,"阶段    "+State);
            if(Hidden || State=="ready")
            {
                c.Label(250,200,Hidden?"参考手已隐藏":"选择参考模式",Blue,34);return;
            }
            void Hand(Pose p,string tint)
            {
                double x=400+p.P.X*1100,y=380-p.P.Y*900;
                if (c.HandModels)
                {
                    c.Hand(x,y,155,Done && Bilateral ? 1 : -1,p.Q,0,tint);
                    c.Dot(x,y,5,tint);
                    return;
                }
                c.Dot(x,y,27,tint);
                var d=Vector3.Transform(Vector3.UnitY,p.Q);
                c.Line(x,y,x+d.X*74,y-d.Y*74,tint,12);
            }
            if(c.HandModels)
                c.Label(25,51,(Done && Bilateral ? "右手" : "左手") + " · 静态手型，仅表示位置与朝向" +
                    (Done ? "    黄 · 目标    绿 · 显示" : ""),White,16);
            if(Done) Hand(Expected,Gold);
            Hand(Display,Mint);
            if(Done)c.Label(26,380,"匹配误差   "+Num(Metrics["errorMm"])+" mm    /    "+Num(Metrics["errorDeg"])+"°");
        }
    }
}
