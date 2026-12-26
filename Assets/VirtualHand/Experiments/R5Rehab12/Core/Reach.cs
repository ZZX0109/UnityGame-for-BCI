using System;
using System.Numerics;
using System.Collections.Generic;
using static Neuralife.Rehab.Canvas;

namespace Neuralife.Rehab
{
    public sealed class Reach : Lab
    {
        public override string Id=>"M03";
        public override string Title=>"躯干与伸手轨迹";
        public override string Controls=>"near=近处|mid=中距|left=左侧|right=右侧|reach=伸臂|lean=前倾|rotate=转身|head=转头|touch=接触|lift=提起|home=回位|hint=参照|partial=仅头手|missing=缺测";
        public override string Demo=>"mid reach touch lift home";
        public override string Fault=>"near head touch";
        public struct Parts
        {
            public Vector3 Translation,Rotation,Relative;
            public Vector3 Sum=>Translation+Rotation+Relative;
        }
        public static Parts Decompose(Pose initial,Pose current,Vector3 start,Vector3 end)
        {
            var arm0=start-initial.P;
            var rotated=Vector3.Transform(arm0,current.Q*Quaternion.Inverse(initial.Q));
            return new Parts{Translation=current.P-initial.P,Rotation=rotated-arm0,Relative=end-current.P-rotated};
        }
        Pose origin=new Pose(Vector3.Zero,Quaternion.Identity);
        Vector3 home=new Vector3(.18f,0,.2f);
        public Vector3 BodyPosition,Forward=Vector3.UnitZ;
        public readonly List<Vector3> Trace=new List<Vector3>();
        public Vector3 Goal,Wrist;
        public bool Hint=true,Partial,Contact,Lifted;
        int samples,missing,started,pauseAt=-1,paused;
        public Reach() {Calibrate(origin,home);SetGoal("mid",.3f,0); }
        public void Calibrate(Pose chest,Vector3 wrist)
        { if(Locked || Done)return; origin=chest;Wrist=home=wrist;Trace.Clear();Trace.Add(home);Contact=Lifted=false; }
        public void SetGoal(string id,float depth,float lateral)
        {
            if(Locked || Done)return;
            Goal=home+Vector3.Transform(new Vector3(lateral,0,depth),origin.Q);
            Target=id;State="outbound";started=Time;
        }
        public void Observe(Pose? chest,Quaternion? pelvis,Vector3? shoulder,Vector3? wrist,Vector3 head,int ms)
        {
            if(Locked || Done)return;
            if(ms<Time){Halt("clock");return;}
            samples++;Time=ms;
            if(!wrist.HasValue || !Finite(wrist.Value.Length()))
            {
                if(pauseAt<0)pauseAt=ms;
                Missing=true;Lifted=false;
                foreach(var field in new[]{"headWristMm","chestPelvisDeg","shoulderMm","trunkMm","rotationMm","relativeWristMm","residualMm","endpointMm"})
                    Metrics[field]=null;
                missing++;Metrics["missingFraction"]=Ratio(missing,samples);State="paused";
                Contact=false;Event="missing";return;
            }
            Missing=false;
            if(pauseAt>=0) { paused+=ms-pauseAt;pauseAt=-1;State="outbound"; }
            Wrist=wrist.Value;Trace.Add(Wrist);
            Metrics["missingFraction"]=Ratio(missing,samples);
            Metrics["headWristMm"]=1000*Vector3.Distance(Wrist,head);
            Metrics["chestPelvisDeg"]=chest.HasValue && pelvis.HasValue?Pose.Angle(chest.Value.Q,pelvis.Value):(double?)null;
            Metrics["shoulderMm"]=shoulder.HasValue?1000*Vector3.Distance(shoulder.Value,origin.P+Vector3.Transform(Vector3.UnitX*.18f,origin.Q)):(double?)null;
            if(chest.HasValue)
            {
                BodyPosition=chest.Value.P;Forward=Vector3.Transform(Vector3.UnitZ,chest.Value.Q);
                var d=Decompose(origin,chest.Value,home,Wrist);
                Metrics["trunkMm"]=1000*d.Translation.Length(); Metrics["rotationMm"]=1000*d.Rotation.Length();
                Metrics["relativeWristMm"]=1000*d.Relative.Length(); Metrics["residualMm"]=1000*(Wrist-home-d.Sum).Length();
            }
            else Metrics["trunkMm"]=Metrics["rotationMm"]=Metrics["relativeWristMm"]=Metrics["residualMm"]=null;
            Metrics["endpointMm"]=Vector3.Distance(Wrist,Goal)*1000;Event="pose";
        }
        public void GraspEvent(string target,bool lift)
        {
            if(Locked || Done) return;
            if(State=="paused" || target!=Target || Vector3.Distance(Wrist,Goal)>.025 || lift && !Contact)
            {Reject("no_contact");return;}
            if(lift) { Lifted=true;State="return";Event="lift"; }
            else { Contact=true;Event="contact"; }
        }
        protected override void Act(string key)
        {
            if(key=="hint") {Hint=!Hint;return;}
            if(key=="partial") {Partial=true;Condition="head_hand";Observe(null,null,null,Wrist,Vector3.UnitY*.3f,Time);return;}
            if(key=="near" || key=="mid" || key=="left" || key=="right")
            {
                if(Trace.Count>1) {Reject("reset_first");return;}
                SetGoal(key,key=="near"?.18f:.3f,key=="left"?-.23f:key=="right"?.23f:0);return;
            }
            if(key=="touch" || key=="lift") {GraspEvent(Target,key=="lift");return;}
            if(key=="home")
            {
                if(!Lifted || State!="return") {Reject("lift_first");return;}
                Trace.Add(Wrist=home); Metrics["durationMs"]=Time-started-paused;Finish("returned");return;
            }
            var body=origin;
            if(key=="lean")body.P+=(Goal-home)*.6f;
            if(key=="rotate") body.Q=Quaternion.CreateFromAxisAngle(Vector3.UnitY,.42f)*origin.Q;
            var head=body.P+(key=="head"?new Vector3(.1f,.3f,0):new Vector3(0,.3f,0));
            Observe(Partial?null:body,Partial?null:origin.Q,Partial?null:body.P+Vector3.Transform(.18f*Vector3.UnitX,body.Q),
                key=="missing"?null:key=="head"?Wrist:Goal,head,Time);
        }
        public override void Draw(Canvas c)
        {
            double X(Vector3 p)=>400+900*(p.X-home.X);
            double Y(Vector3 p)=>350-770*(p.Z-home.Z);
            if(!Partial)
            {
                double bx=400+BodyPosition.X*900, by=355-BodyPosition.Z*770;
                c.Line(bx-60,by,bx+60,by,Gold,12);
                c.Line(bx,by,bx+Forward.X*56,by-Forward.Z*56,Gold,4);
            }
            c.Dot(400,350,23,Blue);c.Dot(X(Goal),Y(Goal),34,Gold);
            if(Hint)c.Line(400,350,X(Goal),Y(Goal),Blue,3);
            for(int i=1;i<Trace.Count;i++)c.Line(X(Trace[i-1]),Y(Trace[i-1]),X(Trace[i]),Y(Trace[i]),Mint,6);
            c.Dot(X(Wrist),Y(Wrist),13,White);
            if(Metrics.TryGetValue("trunkMm",out var v))
                c.Label(22,390,v==null?"仅头手 · 躯干缺测":"躯干 "+Num(v)+" mm    相对腕 "+Num(Metrics["relativeWristMm"])+" mm");
        }
    }
}
