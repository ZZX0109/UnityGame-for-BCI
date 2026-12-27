using System;
using System.Numerics;

namespace Neuralife.Rehab
{
    public struct SeatedLeg
    {
        public Vector3 Hip,Knee,Ankle,Heel,Forefoot,Toe;
        public double KneeFlexion;
        public bool HasToe;
        // Floor at Y=0, nominal ankle XZ above the pedal. Positive pitch lifts the toes.
        // Pole is a direction. Reject singular poses instead of selecting a random knee.
        public static bool Solve(Vector3 hip,Vector2 pedal,float clearance,float pitchDeg,
            float? toeDeg,float thigh,float shin,Vector3 pole,out SeatedLeg leg)
        {
            leg=default;
            if(!(clearance>=0 && clearance<.5 && pitchDeg>=-45 && pitchDeg<=25 &&
                thigh>.1 && thigh<1 && shin>.1 && shin<1) ||
                toeDeg.HasValue && !(toeDeg>=-20 && toeDeg<=55))return false;
            var foot=Quaternion.CreateFromAxisAngle(Vector3.UnitX,-pitchDeg*(float)Math.PI/180);
            var heel=Vector3.Transform(new Vector3(0,-.07f,-.055f),foot);
            var front=Vector3.Transform(new Vector3(0,-.07f,.125f),foot);
            var toe=front+Vector3.Transform(.05f*Vector3.UnitZ,foot*
                Quaternion.CreateFromAxisAngle(Vector3.UnitX,-(toeDeg??0)*(float)Math.PI/180));
            var ankle=new Vector3(pedal.X,clearance-Math.Min(Math.Min(heel.Y,front.Y),toe.Y),pedal.Y);
            var d=ankle-hip;
            float length=d.Length();
            if(!(length>Math.Abs(thigh-shin)+1e-5 && length<thigh+shin-1e-5))return false;
            d/=length;
            var bend=pole-d*Vector3.Dot(pole,d);
            if(!(bend.LengthSquared()>1e-7 && bend.LengthSquared()<1e6))return false;
            float u=(thigh*thigh-shin*shin+length*length)/(2*length);
            var knee=hip+d*u+Vector3.Normalize(bend)*(float)Math.Sqrt(Math.Max(0,thigh*thigh-u*u));
            if(!(hip.Y>=0 && knee.Y>=0))return false;
            float dot=Vector3.Dot(knee-hip,ankle-knee)/(thigh*shin);
            leg=new SeatedLeg{Hip=hip,Knee=knee,Ankle=ankle,Heel=ankle+heel,Forefoot=ankle+front,
                Toe=ankle+toe,HasToe=toeDeg.HasValue,KneeFlexion=Math.Acos(Math.Max(-1,Math.Min(1,dot)))*180/Math.PI};
            return true;
        }
    }

    // World-space additive displacement for a pelvis -> thorax -> shoulder -> wrist chain.
    public struct ReachChain
    {
        public Pose Pelvis,Chest;
        public Vector3 Shoulder,Wrist;
        bool Valid=>Pelvis.P.Length()<10 && Chest.P.Length()<10 && Shoulder.Length()<10 &&
            Wrist.Length()<10 && Math.Abs(Chest.Q.LengthSquared()-1)<.001 && Math.Abs(Pelvis.Q.LengthSquared()-1)<.001;
        public struct Change
        {
            public Vector3 PelvicShift,PelvicTurn,Thorax,Shoulder,Arm;
            public Vector3 Total=>PelvicShift+PelvicTurn+Thorax+Shoulder+Arm;
        }
        public Change? Compare(ReachChain? observation)
        {
            if(!Valid || !observation.HasValue || !observation.Value.Valid)return null;
            var b=observation.Value;
            var pelvis=Reach.Decompose(Pelvis,b.Pelvis,Wrist,b.Wrist);
            var trunk=Reach.Decompose(Chest,b.Chest,Wrist,b.Wrist);
            var shift=Reach.Decompose(Chest,b.Chest,Shoulder,b.Shoulder).Relative;
            return new Change{PelvicShift=pelvis.Translation,PelvicTurn=pelvis.Rotation,
                Thorax=pelvis.Relative-trunk.Relative,Shoulder=shift,Arm=trunk.Relative-shift};
        }
    }
}
