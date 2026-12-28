using System;
using System.Numerics;
using static Neuralife.Rehab.Canvas;

namespace Neuralife.Rehab
{
    // Generic planar two-link arm, axes +Z. Positions are metres, q is in radians.
    public sealed class SharedArm : Lab
    {
        public override string Id=>"M08";
        public override string Title=>"双杯选择与共享控制";
        public override string Controls=>"a=杯 A|b=杯 B|ambiguous=歧义|manual=手动|fixed=固定|adaptive=自适应|confirm=确认|next=推进|cancel=取消|obstacle=障碍|move=移杯|unstable=倾斜";
        public override string Demo=>"a confirm next next next next next next next next";
        public override string Fault=>"b confirm next next next next cancel next";
        public static readonly Vector2 Base=new Vector2(0,.125f), Bin=new Vector2(.45f,.075f);
        public Vector2 Q=new Vector2(1.05f,-1.6f), A=new Vector2(.245f,.075f),B=new Vector2(.344f,.075f);
        public Vector2? Obstacle;
        public Vector2 End=>FK(Q);
        public Vector2 Selected=>Target=="A"?A:B;
        Vector2 lockedCup;
        public float Clearance=.18f;
        public float Bias=.008f, Confidence=.9f, StabilitySpeed;
        public bool Holding, Supported, Ambiguous;
        public readonly System.Collections.Generic.List<Vector2> Sweep=new System.Collections.Generic.List<Vector2>();
        public int Checks, Contacts, Collisions;
        public string Confirmed;
        public SharedArm() { Condition="adaptive"; }
        static Vector2 Dir(float a)=>new Vector2((float)Math.Cos(a),(float)Math.Sin(a));
        public static Vector2 Elbow(Vector2 q)=>Base+.28f*Dir(q.X);
        public static Vector2 Flange(Vector2 q)=>Elbow(q)+.235f*Dir(q.X+q.Y);
        public static Vector2 FK(Vector2 q)=>Flange(q)+.045f*Dir(q.X+q.Y);
        public Vector2 Finger(int sign)=>End+new Vector2(sign*(Holding?.03f:.043f),0);
        static float Distance(Vector2 p,Vector2 a,Vector2 b)
        {
            var v=b-a;
            return Vector2.Distance(p,a+v*(float)Clamp(Vector2.Dot(p-a,v)/v.LengthSquared()));
        }
        readonly Vector2[] sweepStep = new Vector2[8];
        bool Blocked(Vector2 q,out Vector2 tip)
        {
            Checks++;
            var e=Elbow(q);
            var dir=Dir(q.X+q.Y);
            tip=e+.235f*dir+.045f*dir;
            if(e.Y<.015 || tip.Y<(Holding?.073f:.035f)) return true;
            var neighbour=Target=="A"?B:A;
            if(Holding && Math.Abs(neighbour.X-tip.X)<.062f && Math.Abs(neighbour.Y-tip.Y)<.152f) return true;
            if(!Obstacle.HasValue) return false;
            var p=Obstacle.Value;
            return Distance(p,Base,e)<.044 || Distance(p,e,tip)<.044 || Vector2.Distance(p,tip)<.065;
        }
        // (J^T J + lambda^2 I)^-1 J^T error. Bound each update and validate the swept path.
        public string Solve(Vector2 goal)
        {
            if(Locked || Done)return "stopped";
            if(!Finite(Q.LengthSquared()) || !Finite(A.LengthSquared()) || !Finite(B.LengthSquared()) ||
                (Obstacle.HasValue && !Finite(Obstacle.Value.LengthSquared()))) return "invalid_geometry";
            if(!Finite(goal.Length()) || Vector2.Distance(goal,Base)>.56f) return "unreachable";
            if(Math.Abs(Math.Sin(Q.Y))<.0001) return "singular";
            for(int k=0;k<96;k++)
            {
                if(Blocked(Q,out var v)) return "collision";
                var error=goal-v;
                if(error.Length()<.0006) return null;
                Vector2 Perp(Vector2 a)=>new Vector2(-a.Y,a.X);
                var u=Perp(v-Base); var w=Perp(v-Elbow(Q));
                float a=u.LengthSquared()+.000225f,b=Vector2.Dot(u,w),d=w.LengthSquared()+.000225f;
                float x=Vector2.Dot(u,error),y=Vector2.Dot(w,error);
                var delta=new Vector2(d*x-b*y,a*y-b*x)/(a*d-b*b);
                if(delta.Length()>.055f) delta=Vector2.Normalize(delta)*.055f;
                var next=Vector2.Clamp(Q+delta,new Vector2(-.5f,-2.85f),new Vector2(2.7f,-.06f));
                if(next==Q) return "joint_limit";
                // Publish only a fully checked step, reusing its eight forward poses.
                for(int i=1;i<=8;i++)
                    if(Blocked(Vector2.Lerp(Q,next,i/8f),out sweepStep[i-1])) return "collision";
                for(int i=0;i<sweepStep.Length;i++) Sweep.Add(sweepStep[i]);
                Q=next;
            }
            return "iteration_limit";
        }
        public override void Halt(string why)
        {
            Confirmed=null; Supported=Holding; base.Halt(why);
            if(Supported) State="supported_pause";
            if(why=="cancel") Metrics["cancelLogicalMs"]=0;
        }
        bool Move(Vector2 destination,string phase)
        {
            string error=Solve(destination);
            Metrics["errorMm"]=1000*Vector2.Distance(End,destination); Metrics["checks"]=Checks;
            if(error!=null)
            {
                if(error=="collision") Collisions++;
                Metrics["collisions"]=Collisions; Halt(error);return false;
            }
            State=phase; Event="motion";return true;
        }
        protected override void Act(string key)
        {
            if(key=="cancel") { Halt("cancel");return; }
            if(key=="manual" || key=="fixed" || key=="adaptive")
            {
                if(Confirmed!=null) { Halt("mode_changed");return; }
                Condition=key;Event="mode";return;
            }
            if(key=="a" || key=="b" || key=="ambiguous")
            {
                if(Holding) { Halt("target_changed");return; }
                Confirmed=null;State="selected";Event="select";
                Ambiguous=key=="ambiguous" || Vector2.Distance(A,B)<.078;
                Target=key=="a"?"A":key=="b"?"B":null;return;
            }
            if(key=="confirm")
            {
                if(State!="selected" || Ambiguous || Target==null || !(Confidence>=.5 && Confidence<=1))
                { Reject("ambiguous_or_stale");return; }
                Confirmed=Target; lockedCup=Selected; State="confirmed"; Event="confirm";
                Assist=Condition=="manual"?0:Condition=="fixed"?.5:Clamp(Confidence*Clamp((Vector2.Distance(A,B)-.07)/.03));
                return;
            }
            if(key=="obstacle") Obstacle=End+new Vector2(0,-.07f);
            if(key=="move") { if(Target=="A") A.X-=.09f;else B.X+=.09f; }
            if(key=="unstable") { StabilitySpeed=.02f;return; }
            if(Confirmed==null || Confirmed!=Target) {Reject("confirm_required");return;}
            if(Selected!=lockedCup) {Halt("target_moved");return;}
            if(key!="next" && key!="obstacle") return;
            Metrics["interventions"]=(Metrics.TryGetValue("interventions",out var n)?n:0)+1;
            var cup=Selected+new Vector2(Bias*(float)(1-Assist.Value),0);
            var up=new Vector2(0,Clearance);
            switch(State)
            {
                case "confirmed": Move(cup+up,"pregrasp");break;
                case "pregrasp": Move(cup,"approach");break;
                case "approach":
                    if(Blocked(Q,out _)) {Collisions++;Halt("collision");return;}
                    if(Vector2.Distance(End,Selected)>.009 || Vector2.Distance(End,Target=="A"?B:A)<.058)
                    { Halt("contact_miss");return; }
                    Holding=true; Contacts++; State="closed";Event="contact";break;
                case "closed": Move(cup+up,"lifted");break;
                case "lifted": Move(Bin+up,"transport");break;
                case "transport": Move(Bin,"lowered");break;
                case "lowered":
                    if(Vector2.Distance(End,Bin)>.002) {Halt("unsupported");return;}
                    Holding=false;State="released";Event="release";break;
                case "released":
                    if(!(StabilitySpeed>=0 && StabilitySpeed<=.005 && Math.Abs(End.Y-.075)<=.002)) Halt("unstable");
                    else Finish("stable");break;
            }
        }
        public override void Draw(Canvas c)
        {
            double X(Vector2 p)=>65+1120*p.X;
            double Y(Vector2 p)=>396-840*p.Y;
            void Link(Vector2 a,Vector2 b)=>c.Line(X(a),Y(a),X(b),Y(b),Blue,13);
            for(int i=0;i<=50;i++)
            {
                var p=Base+.56f*Dir(i*.012f);
                c.Dot(X(p),Y(p),2,Blue);
            }
            c.Box(45,396,700,10); c.Box(X(Bin)-52,390,104,7,Mint);
            foreach(var name in new[]{"A","B"})
            {
                var p=name!=Target || !Holding && State!="released" && !Done?(name=="A"?A:B):End;
                c.Box(X(p)-33,Y(p)-40,66,102,name==Target?Gold:Blue);c.Label(X(p)-8,Y(p)-10,name,Ink);
            }
            Link(Base,Elbow(Q));Link(Elbow(Q),Flange(Q));Link(Flange(Q),End);
            for(int i=-1;i<=1;i+=2) c.Box(X(Finger(i))-4,Y(End)-26,8,52,Mint);
            if(Obstacle.HasValue) c.Dot(X(Obstacle.Value),Y(Obstacle.Value),25,Red);
            c.Label(20,16,"通用仿真臂   /   "+(Confirmed??"待确认")+"    辅助 "+Num(Assist)+"    检查 "+Checks);
        }
    }
}
