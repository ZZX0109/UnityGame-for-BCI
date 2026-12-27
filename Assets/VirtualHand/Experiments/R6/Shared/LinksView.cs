using System;
namespace Neuralife.R6
{
    // Button hole cross-section. Compression against the lip of a compliant ring.
    public sealed class Eyelet
    {
        public bool Crossed,Blocked,AtPlane;
        public double Z=-.03,Radius=.013,Peak;
        double speed;
        public void Tick(bool cut,bool support,bool forward,double offset)
        {
            if(Blocked||Crossed||!cut)return;
            if(!support||!(Math.Abs(offset)<.04)){Blocked=true;return;}
            double before=Z;
            Z=Math.Max(-.03,Math.Min(.03,Z+(forward?.0006:-.0006)));
            double r=Math.Max(0,Radius-Math.Abs(offset));
            double overlap=Math.Max(0,.01-Math.Sqrt(r*r+Z*Z));
            Peak=Math.Max(Peak,overlap);
            if(overlap>.003){Blocked=true;return;}
            speed=.72*speed+.01*(400*(.013-Radius)+700*overlap)/.09;
            Radius+=speed*.01;
            if(before<0 && Z>=0) {
                if(Math.Abs(offset)>=Radius){Blocked=true;return;}
                AtPlane=true;
            }
            if(before>=0 && Z<0) AtPlane=false;
            if(AtPlane && Z>=.010 && forward)Crossed=true;
        }
    }
}
