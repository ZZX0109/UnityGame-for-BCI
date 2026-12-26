using System;
using System.Numerics;
using System.Collections.Generic;

namespace Neuralife.Rehab
{
    // Re-sample the validated path at 50 Hz for the independent rigid-body checks.
    public static class ArmTrack
    {
        public readonly struct Point
        {
            public readonly int Ms;
            public readonly Vector2 Tool;
            public readonly string Phase;
            public readonly bool Grip;
            public Point(int ms,Vector2 tool,string phase,bool grip)
            {Ms=ms;Tool=tool;Phase=phase;Grip=grip;}
        }
        public static List<Point> Generate(string trial)
        {
            var arm=new SharedArm{Bias=0};
            var track=new List<Point>();
            void Append(Vector2 p)=>track.Add(new Point(track.Count*20,p,arm.State,arm.Holding));
            for(int i=0;i<25;i++)Append(arm.End);
            string script=trial=="cancel"?"a confirm next next next next cancel":
                (trial=="B"?"b":"a")+" confirm next next next next next next next next";
            foreach(string key in Catalog.Keys(script))
            {
                arm.Sweep.Clear();
                var from=arm.End;
                arm.Step(key,arm.Time+100);
                foreach(var to in arm.Sweep)
                {
                    int steps=(int)Math.Ceiling(Vector2.Distance(from,to)/.003);
                    for(int i=1;i<=steps;i++)Append(Vector2.Lerp(from,to,i/(float)steps));
                    from=to;
                }
                for(int i=0;i<25;i++)Append(arm.End);
            }
            if(trial=="cancel"?!arm.Supported:!arm.Done)throw new InvalidOperationException(arm.Reason);
            for(int i=0;i<50;i++)Append(arm.End);
            return track;
        }
    }
}
