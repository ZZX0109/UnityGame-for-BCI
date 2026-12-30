using System;
using System.Numerics;
using static Neuralife.Rehab.Canvas;

namespace Neuralife.Rehab
{
    // Body-local axes: X anatomical right, Y up, Z forward. No camera transform is used.
    public struct Pose
    {
        public Vector3 P;
        public Quaternion Q;
        public Pose(Vector3 p, Quaternion q) { P=p; Q=Quaternion.Normalize(q); }
        // S R S, S = diag(-1,1,1). S is never applied to colliders.
        public Pose Reflect(float plane=0) => new Pose(new Vector3(2*plane-P.X,P.Y,P.Z),new Quaternion(Q.X,-Q.Y,-Q.Z,Q.W));
        public static Pose Blend(Pose a,Pose b,float t) => new Pose(Vector3.Lerp(a.P,b.P,t), Quaternion.Slerp(a.Q,b.Q,t));
        public static double Angle(Quaternion a,Quaternion b)
        {
            var d=Quaternion.Normalize(Quaternion.Inverse(a)*b);
            return 360/Math.PI*Math.Atan2(new Vector3(d.X,d.Y,d.Z).Length(),Math.Abs(d.W));
        }
    }

    public sealed class Mirror : Lab
    {
        public override string Id => "M02";
        public override string Title => "镜像与双侧协同";
        public override string Controls => "left=练左|right=练右|swap=互换|undo=撤销|direct=直通|mirror=镜像|blend=混合|less=辅助 −|more=辅助 +|intent=意图|confirm=确认|open=张开|roll=翻掌|reach=碰杯|close=握住|back=返回|cal=重标定|limited=单侧受限";
        public override string Demo => "left mirror open roll reach close open back";
        public override string Fault => "right intent open roll reach close loss";
        public Pose Raw, Other, Display;
        public int Side= -1;
        public bool Holding, Swapped;
        public float Plane, Width;
        public int CalibrationMs;
        bool limited,confirmed, opened, turned, released, contact;
        float weight=.5f, curl;
        float rawGrip, oppositeGrip;
        int unexpected;
        Vector3 Start => new Vector3(Width*.5f*Side+Plane,0,.1f);
        Vector3 Cup => Start + new Vector3(0,0,.24f);
        public Mirror() : this(new Vector3(-.18f,0,.1f),new Vector3(.18f,0,.1f)) {}
        public Mirror(Vector3 left,Vector3 right) { Calibrate(left,right); Condition="direct"; }
        public void Calibrate(Vector3 left,Vector3 right)
        {
            if (Locked || Done) return;
            if (right.X-left.X<.1 || !Finite((right-left).Length())) { Halt("invalid_reference");return; }
            Plane=(left.X+right.X)*.5f; Width=right.X-left.X; CalibrationMs=Time;
            Metrics["wristSpanM"]=Width; Metrics["planeX"]=Plane; Metrics["calibrationMs"]=Time;
            if (State!="ready") Halt("recalibrated"); else ResetPose();
        }
        void ResetPose()
        {
            Target=Side<0?"left":"right";
            Raw=Display=new Pose(Start,Quaternion.Identity); Other=Raw.Reflect(Plane);
            Holding=confirmed=opened=turned=contact=released=false; Assist=0; rawGrip=oppositeGrip=curl=0; State="neutral";
        }
        // Convert an observed source-local bone into the destination bind frame, then limit.
        public static Quaternion Bone(Quaternion source,Quaternion sourceBind,Quaternion targetBind,bool thumb)
        {
            var q=Quaternion.Normalize(Quaternion.Inverse(sourceBind)*source);
            var reflected=new Quaternion(q.X,-q.Y,-q.Z,q.W);
            double angle=Pose.Angle(Quaternion.Identity,reflected);
            float k=(float)Math.Min(1,(thumb?65:100)/Math.Max(angle,1e-6));
            return Quaternion.Normalize(targetBind*Quaternion.Slerp(Quaternion.Identity,reflected,k));
        }
        public void Sample(Pose active,Pose opposite,int side,bool valid,float grip,float otherGrip)
        {
            if (Locked || Done) return;
            if (!valid || !Finite(active.P.Length()+opposite.P.Length()+active.Q.Length()+opposite.Q.Length()+grip+otherGrip)
                || active.Q.LengthSquared()<.99 || opposite.Q.LengthSquared()<.99)
            { Missing=true; Halt("tracking");return; }
            if (side!=Side) { Halt("side_changed");return; }
            Raw=active; Other=opposite;
            rawGrip=grip; oppositeGrip=otherGrip;
            float w=Condition=="mirror"?1:Condition=="blend"?weight:Condition=="intent" && confirmed?weight:0;
            Assist=w;
            var mirrored=Other.Reflect(Plane);
            Display=Pose.Blend(active,mirrored,w); curl=(float)Clamp(grip*(1-w)+otherGrip*w);
            Metrics["rawDeg"]=Pose.Angle(Quaternion.Identity,active.Q);
            Metrics["mirrorErrorMm"]=1000*Vector3.Distance(Display.P,mirrored.P);
            Metrics["rawX"]=Raw.P.X; Metrics["rawZ"]=Raw.P.Z;
            Metrics["displayX"]=Display.P.X; Metrics["displayZ"]=Display.P.Z;
            bool hit=Vector3.Distance(Display.P,Cup)<=.037f;
            if (!contact && hit) { if (!turned) unexpected++; Event="cup_contact"; }
            if (Holding && !hit) { Halt("contact_lost");return; }
            contact=hit; Metrics["unexpected"]=unexpected;
            if (Condition=="intent" && !confirmed) { Reject("confirm_required");return; }
            if (!Holding && !contact && curl<.15f) opened=true;
            if (opened && Pose.Angle(Quaternion.Identity, Display.Q)>55) turned=true;
            if (contact && turned && curl>.75f && !Holding) { Holding=true; released=false; State="grasp"; Event="grip_contact"; }
            if (Holding && contact && curl<.2f) { Holding=false; released=true; State="release"; Event="released"; }
            if (released && !Holding && Vector3.Distance(Display.P,Start)<.02f) Finish("returned");
        }
        public override void Halt(string why) { Holding=confirmed=false; base.Halt(why); }
        protected override void Act(string key)
        {
            if (key=="limited") { limited=!limited; ResetPose();Event="limited";return;}
            if (key=="cal") { Calibrate(new Vector3(-.18f,0,0),new Vector3(.18f,0,0));return; }
            if (key=="swap" || key=="undo" || key=="left" || key=="right")
            {
                if (Holding) { Halt("side_changed");return; }
                if (key=="left" || key=="right") Side=key=="left"?-1:1;
                else if (key=="swap" || Swapped) { Swapped=!Swapped; Side*=-1; }
                ResetPose(); Event="side";return;
            }
            if (key=="direct" || key=="mirror" || key=="intent" || key=="blend")
            { Condition=key; ResetPose(); Event="mode"; }
            if (key=="confirm") confirmed=Condition=="intent";
            if (key=="more" || key=="less") weight=(float)Clamp(weight+(key=="more"?.25:-.25));
            var p=limited?Other.Reflect(Plane):Raw;
            if (key=="roll") p.Q=Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Side*1.25f);
            if (key=="reach") p.P=Cup;
            if (key=="back") p.P=Start;
            float inputGrip=key=="open"?0:key=="close"?1:curl;
            Sample(limited?Raw:p,p.Reflect(Plane),Side,true,limited?0:inputGrip,inputGrip);
        }
        public override void Draw(Canvas c)
        {
            c.Line(400,20,400,410,Ink); c.Label(24,12,"身体中线  /  蓝 · 原始   绿 · 输出   黄 · 目标");
            c.Dot(400+Cup.X*950,380-Cup.Z*800,34,Gold);
            void Hand(Pose p,int s,string color,float observed)
            {
                double x=400+p.P.X*950,y=380-p.P.Z*800;
                if (c.HandModels)
                {
                    c.Hand(x,y,99,s,p.Q,observed,color);
                    c.Dot(x,y,5,color);
                    return;
                }
                c.Dot(x,y,22,color);
                for (int i=0;i<5;i++)
                {
                    var bind=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,s*(i==0?.95f:(2-i)*.21f));
                    var local=Bone(Quaternion.CreateFromAxisAngle(Vector3.UnitX,curl*1.5f),Quaternion.Identity,bind,i==0);
                    var v=Vector3.Transform(Vector3.UnitY,p.Q*local);
                    c.Line(x,y,x+v.X*75,y-v.Y*75,color,7);
                }
            }
            Hand(Raw,Side,Blue,rawGrip); Hand(Other,-Side,Blue,oppositeGrip); Hand(Display,Side,Mint,curl);
            if (c.HandModels)
                c.Label(25,356,Side < 0 ? "输出左手 · 蓝为双侧输入" : "输出右手 · 蓝为双侧输入",Mint,16);
            c.Label(25,388,"输入 "+Condition+"   辅助 "+Num(Assist)+"   主动 "+Num(Metrics.TryGetValue("rawDeg",out var deg)?deg:null)+"°");
        }
    }
}
