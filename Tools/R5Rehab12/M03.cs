using Neuralife.Rehab;
using System.Numerics;
static partial class Check
{
    public static void M03()
    {
        var a=Run(new Reach(),"reach");
        var b=Run(new Reach(),"lean");
        Is(a.Wrist==b.Wrist && a.Metrics["trunkMm"]==0 && b.Metrics["trunkMm"]>150,"same target");
        Is(Run(new Reach(),"head").Metrics["trunkMm"]==0,"no head inference");
        Is(Run(new Reach(),"partial lean").Metrics["relativeWristMm"]==null,"missing chest");
        Is(Run(new Reach(),"reach missing touch").State=="paused","no catch up");
        Is(!Run(new Reach(),"reach lift home").Done,"contact first");
        Is(Run(new Reach(),"rotate").Metrics["residualMm"]<.001,"composition");
        var q=Quaternion.CreateFromAxisAngle(Vector3.UnitY,.8f);
        var p=new Pose(Vector3.Zero,q);var t=new Pose(Vector3.UnitX,q);
        var d=Reach.Decompose(p,t,Vector3.UnitY,Vector3.UnitY+Vector3.UnitX);
        Is(d.Relative.Length()<.0001 && d.Translation.X==1,"translation only");
        a.GraspEvent("wrong",false);Is(!a.Contact,"wrong cup");
        Is(!Run(new Reach(),"bogus touch lift home").Done,"unknown must not move");
        var missing=Run(new Reach(),"mid reach missing");
        Is(missing.Missing && missing.Metrics["endpointMm"]==null,"clear stale wrist");
        Is(Run(new Reach(),"lean partial").Metrics["trunkMm"]==null,"clear stale chest");
    }
}
