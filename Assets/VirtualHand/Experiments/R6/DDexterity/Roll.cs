using System;
namespace Neuralife.R6
{
    public sealed class Roll
    {
        public float PalmDegrees {get; private set;}
        public bool Dropped {get; private set;}
        public Roll(float start) { PalmDegrees=start; }
        public void Step(float thumbSpeed, float fingerSpeed, bool opposed, float dt)
        {
            if (!opposed || !(Math.Abs(thumbSpeed)<=.25 && Math.Abs(fingerSpeed)<=.25 && dt>0 && dt<=.05))
                Dropped=true;
            if (!Dropped) PalmDegrees+=(thumbSpeed-fingerSpeed)*dt/.024f*57.29578f;
        }
    }
}
