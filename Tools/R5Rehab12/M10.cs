using Neuralife.Rehab;
using System.Numerics;
using System.Linq;
static partial class Check
{
    public static void M10()
    {
        var n=Run(new Face(),"smile"); Is(n.Metrics["leftMinusRight"]==0,"symmetric");
        Run(n,"left mirror");Is(n.Metrics["leftMinusRight"]==.8,"anatomical");
        Run(n,"hide");Is(n.Metrics["leftMinusRight"]==null && n.Missing && n.Values[2]>.3,"occlusion");
        Run(n,"freeze smile");Is(n.Missing,"frozen");
        var points=Enumerable.Range(0,5).Select(i=>new Vector3(.01f*i,.02f,0)).ToArray();
        var f=new Face();f.Calibrate(points,new Pose(Vector3.Zero,Quaternion.Identity),.15f);
        var pose=new Pose(new Vector3(.1f,.2f,.3f),Quaternion.CreateFromAxisAngle(Vector3.UnitX,.55f));
        var world=points.Select(p=>(Vector3?)(pose.P+Vector3.Transform(p,pose.Q))).ToArray();
        f.Track(world,pose,.95,100);Is(f.Values.All(v=>v<.0001),"head only");
        f.Track(world,pose,.45,200);Is(f.Values.All(v=>v==null),"low confidence");
        foreach(var v in new[]{-1,1.1,double.NaN,double.PositiveInfinity})
        {var b=new Face();b.Feed(0,v,0,0,0,0);Is(b.Locked,"bad coefficient");}
    }
}
