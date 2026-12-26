using Neuralife.Rehab;
using System.Numerics;
static partial class Check
{
    public static void M08()
    {
        foreach(string mode in new[]{"manual","fixed","adaptive"})
        foreach(string side in new[]{"a","b"})
        {
            var n=Run(new SharedArm(),mode+" "+side+" confirm next next next next next next next next");
            Is(n.Done && n.Contacts==1 && n.Checks>32 && n.Collisions==0,mode+side+" "+n.Reason);
        }
        Is(new SharedArm().Solve(new Vector2(2,1))=="unreachable","far");
        Is(new SharedArm{Q=Vector2.Zero}.Solve(new Vector2(.25f,.1f))=="singular","singular");
        Is(Run(new SharedArm(),"ambiguous confirm next").Confirmed==null,"ambiguous");
        Is(Run(new SharedArm(),"a confirm b next").Confirmed==null,"retarget");
        Is(Run(new SharedArm(),"a confirm next move").Reason=="target_moved","moved");
        Is(Run(new SharedArm(),"a confirm next obstacle").Reason=="collision","swept");
        Is(Run(new SharedArm(),"a confirm next next next next cancel").Supported,"cancel support");
        Is(Run(new SharedArm(),"a confirm next next next loss").Holding,"loss support");
        Is(Run(new SharedArm(),"unstable "+new SharedArm().Demo).Reason=="unstable","unstable");
        Is(!Run(new SharedArm{Bias=.022f},"manual "+new SharedArm().Demo).Done,"misalignment");
        Is(Run(new SharedArm{Clearance=.135f},new SharedArm().Demo).Reason=="collision","carried cup sweep");
        var stopped=Run(new SharedArm(),"a confirm stop");
        var q=stopped.Q;
        Is(stopped.Solve(SharedArm.Bin)=="stopped" && stopped.Q==q,"locked solver");
    }
}
