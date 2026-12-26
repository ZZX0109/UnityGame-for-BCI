using System;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using Neuralife.Rehab;
static partial class Check
{
    // Analytical offsets, mm. Use samples 1-4 for development. Freeze 5-20 as a separate series.
    static readonly int[] Offsets={0,8,13,25,-21,4,-18,11,19,-7,22,-15,3,9,-12,23,17,-5,14,24};
    static void Pairs()
    {
        Console.WriteLine("id,split,module,condition,biasMm,valid,success,reason,errorMm,wrong,collisions,restMs,restStarts");
        for(int i=0;i<Offsets.Length;i++)
        {
            var bias=Offsets[i];
            string row=$"S{i+1:00},{(i<4?"dev":"holdout")},";
            foreach(var mode in new[]{"direct","mirror"})
            {
                var m=Run(new Mirror(),"left "+mode);
                var other=new Pose(new Vector3(.18f,.1f,.24f),Quaternion.CreateFromAxisAngle(Vector3.UnitZ,.7f));
                var raw=other.Reflect();raw.P.X+=bias*.001f;
                m.Sample(raw,other,-1,true,.35f,.6f);
                var err=m.Metrics["mirrorErrorMm"];
                Is(Near(err.Value,mode=="direct"?Math.Abs(bias):0,.001),"analytical error");
                Console.WriteLine(row+$"M02,{mode},{bias},1,,,{Lab.Num(err)},,,,");
            }
            foreach(var mode in new[]{"off","fixed"})
            {
                var m=new Imagery{Offset=bias*.001};
                Run(m,mode=="off"?m.Demo.Replace("assist ",""):m.Demo);
                Console.WriteLine(row+$"M12,{mode},{bias},1,{(m.Placed?1:0)},{m.Reason},,,,{m.RestMs},{m.FalseStarts}");
            }
            foreach(var mode in new[]{"manual","fixed","adaptive"})
            {
                var m=new SharedArm{Bias=bias*.001f};
                Run(m,mode+" "+(i%2==0?"a":"b")+m.Demo.Substring(1));
                int wrong=m.Contacts>0 && m.Target!=(i%2==0?"A":"B")?1:0;
                Is(wrong==0 && m.Collisions==0,"no wrong grip or collision");
                Console.WriteLine(row+$"M08,{mode},{bias},1,{(m.Done?1:0)},{m.Reason},{Lab.Num(m.Metrics["errorMm"])},{wrong},{m.Collisions},,");
            }
        }
    }
}
