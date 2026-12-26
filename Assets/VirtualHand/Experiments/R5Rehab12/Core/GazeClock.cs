using System;

namespace Neuralife.Rehab
{
    // Input system time is checked against itself only, never subtracted from app time.
    public sealed class GazeClock
    {
        int app=-1;
        double last=double.NaN;
        string source;
        public enum Result { Fresh, Duplicate, Reset }
        public Result Sample(string origin,int appMs,double inputMs,bool valid,bool headTracked)
        {
            bool eye=origin=="OpenXREye";
            bool ok=valid && appMs>=0 && (eye?headTracked && double.IsFinite(inputMs):
                origin=="SimulatedMouse" || origin=="HeadDirection" && headTracked);
            double stamp=eye?inputMs:appMs;
            if(!ok || origin!=source || appMs<app || appMs-app>150 || stamp<last || stamp-last>150)
            {
                source=origin;app=appMs;last=ok?stamp:double.NaN;return Result.Reset;
            }
            if(stamp==last) return Result.Duplicate;
            app=appMs; last=stamp;return Result.Fresh;
        }
    }
}
