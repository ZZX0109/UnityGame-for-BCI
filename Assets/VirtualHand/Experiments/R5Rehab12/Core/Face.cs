using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static Neuralife.Rehab.Canvas;

namespace Neuralife.Rehab
{
    public sealed class Face : Lab
    {
        public override string Id=>"M10";
        public override string Title=>"面部动作反馈";
        public override string Controls=>"neutral=中立|jaw=张口|smile=微笑|left=左侧|right=右侧|brow=抬眉|hide=遮挡|mirror=镜像|freeze=冻结|follow=跟随|slow=慢放|end=结束";
        public override string Demo=>"neutral jaw neutral smile brow left freeze end";
        public override string Fault=>"neutral hide end";
        public static readonly string[] Channels={"JawOpen","SmileLeft","SmileRight","BrowLeft","BrowRight"};
        public readonly double?[] Values=new double?[5];
        public readonly List<(int time,double? left,double? right)> Curve=new List<(int,double?,double?)>();
        public bool Mirror, Frozen;
        int observed,total;
        int? leftOn,rightOn;
        int previousMs=-1;
        bool onsetUnknown;
        Vector3[] neutral;
        float size;
        public static Vector3 Local(Vector3 point,Pose head)=>Vector3.Transform(point-head.P,Quaternion.Inverse(head.Q));
        public void Calibrate(Vector3[] points,Pose head,float span)
        {
            if(Locked || Done)return;
            if(points==null || points.Length!=5 || !(span>.01 && span<.6)) {Halt("calibration");return;}
            neutral=points.Select(p=>Local(p,head)).ToArray();size=span;Event="calibrated";
        }
        public void Track(Vector3?[] points,Pose head,double confidence,int ms)
        {
            if(Locked || Done)return;
            if(neutral==null || points==null || points.Length!=5) {Halt("channels");return;}
            var a=new double?[5];
            for(int i=0;i<5;i++)
            {
                if(!points[i].HasValue || !(confidence>=.7 && confidence<=1))continue;
                double dy=(Local(points[i].Value,head).Y-neutral[i].Y)/size*(i==0?-1:1);
                a[i]=Finite(dy)?Clamp(dy/.1):(double?)null;
            }
            Feed(ms,a);
        }
        public void Feed(int ms,params double?[] values)
        {
            if(Frozen || Locked || Done)return;
            if(ms<Time){Halt("clock");return;}
            if(values.Length!=5 || values.Any(v=>v.HasValue && !(v>=0 && v<=1))) {Halt("invalid_weights");return;}
            // A first onset is only identifiable at a continuous, observed rising edge.
            if((!leftOn.HasValue || !rightOn.HasValue) &&
                (previousMs>=0 && (ms-previousMs>150 || ms<=previousMs) ||
                !leftOn.HasValue && (!values[1].HasValue || previousMs<0 && values[1]>.1) ||
                !rightOn.HasValue && (!values[2].HasValue || previousMs<0 && values[2]>.1)))
                onsetUnknown=true;
            if(!onsetUnknown && previousMs>=0)
            {
                if(Values[1]<=.1 && values[1]>.1 && leftOn==null)leftOn=ms;
                if(Values[2]<=.1 && values[2]>.1 && rightOn==null)rightOn=ms;
            }
            previousMs=Time=ms; Array.Copy(values,Values,5);
            total+=5;observed+=values.Count(v=>v.HasValue);
            Missing=values.Any(v=>!v.HasValue);
            Metrics["coverage"]=Ratio(observed,total);
            Metrics["leftMinusRight"]=values[1]-values[2];Metrics["onsetGapMs"]=leftOn-rightOn;
            for(int i=0;i<5;i++)Metrics[Channels[i]]=values[i];
            Curve.Add((ms,values[1],values[2])); if(Curve.Count>240)Curve.RemoveAt(0);
            State="follow";Event=Missing?"partial":"coefficients";
        }
        protected override void Act(string key)
        {
            if(key=="freeze" || key=="follow") {Frozen=key=="freeze";State=key;return;}
            if(key=="mirror") {Mirror=!Mirror;Event="view_only";return;}
            if(key=="slow") {Condition="slow";return;}
            if(key=="end")
            {
                if(Missing || observed==0)Reject("missing_channels");else Finish("comparison");return;
            }
            if(key=="hide") {Feed(Time,0,null,.35,null,.2);return;}
            Feed(Time,key=="jaw"?1:0,key=="left" || key=="smile"?.8:0,key=="right" || key=="smile"?.8:0,
                key=="brow"?1:0,key=="brow"?1:0);
        }
        public override void Draw(Canvas c)
        {
            c.Dot(200,206,145,Gold);
            for(int i=1;i<=2;i++)
            {
                int s=(i==1?1:-1)*(Mirror?-1:1);
                c.Dot(200+54*s,170,13,Ink);
                if(Values[i+2].HasValue)
                {
                    double y=142-22*Values[i+2].Value;
                    c.Line(200+32*s,y,200+76*s,y,Ink,9);
                }
                if(Values[i].HasValue)c.Line(200,267+33*(Values[0]??0),200+60*s,263-30*Values[i].Value,Ink,8);
            }
            c.Label(415,55,"左侧   /   右侧   ·   解剖坐标",White);
            for(int i=1;i<Curve.Count;i++)
            {
                var a=Curve[i-1];var b=Curve[i];
                double scale=328.0/Math.Max(1,Curve[Curve.Count-1].time-Curve[0].time);
                double x=416+(a.time-Curve[0].time)*scale,step=(b.time-a.time)*scale;
                if(a.left.HasValue && b.left.HasValue)c.Line(x,192-85*a.left.Value,x+step,192-85*b.left.Value,Mint);
                if(a.right.HasValue && b.right.HasValue)c.Line(x,307-85*a.right.Value,x+step,307-85*b.right.Value,Blue);
                c.Box(x,330,step,7,b.left.HasValue && b.right.HasValue?Mint:Red);
            }
            c.Label(28,387,(Mirror?"镜像":"正面")+"     "+(Missing?"局部缺测":"仅合成动作")+"    "+(Frozen?"冻结":""));
        }
    }
}
