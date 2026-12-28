using System;
namespace Neuralife.R6
{
    public sealed class VirtualElbow
    {
        public enum Mode { None, Fixed, Need, Teach, Bounded }
        public double Angle=.3490658503988659, Speed, Aid, Positive, Negative;
        public bool Stopped;
        double stall;
        public void Step(double target,double user,Mode mode,bool valid,double offset=0)
        {
            if (!valid || (uint)mode>(uint)Mode.Bounded || !(Math.Abs(offset)<=.015 && target>=0 && target<=2.53 && Math.Abs(user)<20))
                Stopped=true;
            if (Stopped) { Speed=Aid=0; return; }
            // Clear old assistance immediately on withdrawal, direction change or
            // a switch to the unassisted condition. Slew only an active request.
            if (mode!=Mode.Bounded) stall=0;
            if (mode==Mode.None || Math.Abs(user)<=.03 || Aid*user<0) Aid=0;
            if (mode==Mode.Teach) { Angle=target; Speed=Aid=0; return; }
            double e=target-Angle, request=0;
            if (Math.Abs(user)>.03)
            {
                if (mode==Mode.Fixed) request=.42*Math.Sign(user);
                if (mode==Mode.Need && e*user>0 && Math.Abs(e)>.035)
                    request=6*e*Math.Max(0,Math.Min(1,1-Speed*Math.Sign(e)/1.8));
            }
            if(mode==Mode.Bounded){
                stall=Math.Abs(user)>.03&&Speed*Math.Sign(e)<.52?stall+.01:0;
                if(stall>=.06&&Math.Abs(e)>.025&&e*user>0)request=11*e-.55*Speed;
                if(request*user<0)request=0;
            }
            Aid+=Math.Max(-.06,Math.Min(.06,Math.Max(-2,Math.Min(2,request))-Aid));
            Speed+=.01*(user+Aid-1.1*Speed-3*(Angle-Math.PI/9))/.095;
            double next=Angle+.01*Speed;
            if (next<-.08 || next>2.531) { Stopped=true;Speed=Aid=0;return; }
            if(Positive+Math.Max(0,Aid*Speed*.01)>10){Stopped=true;Speed=Aid=0;return;}
            Angle=next;
            Positive+=Math.Max(0,Aid*Speed*.01);
            Negative+=Math.Min(0,Aid*Speed*.01);
        }
    }
}
