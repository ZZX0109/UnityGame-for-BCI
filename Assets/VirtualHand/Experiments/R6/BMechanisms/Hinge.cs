using System;
namespace Neuralife.R6
{
    public sealed class Hinge
    {
        public float Lever, Angle;
        public bool Unlocked, Stopped;
        int samples;
        public void Move(bool valid,bool handle,bool grip,float twist,float pull)
        {
            if (!valid || !(Math.Abs(twist)<=180 && Math.Abs(pull)<=1)) Stopped=true;
            if (Stopped) { samples=0; Unlocked=false; return; }
            if (!handle || !grip)
            {
                samples=0; Lever*=.7f;
                if (Angle<1) Unlocked=false;
                return;
            }
            if (++samples<3) return;
            Lever=Math.Min(55,Math.Max(0,Lever+twist));
            if (Lever>=30) Unlocked=true;
            if (Unlocked) Angle=Math.Min(90,Math.Max(0,Angle+pull*90/.65f));
        }
    }
}
