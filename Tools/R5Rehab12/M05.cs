using Neuralife.Rehab;
using System.Numerics;
using System.Linq;
static partial class Check
{
    public static void M05()
    {
        foreach(var mode in Matching.Order(15))
        {
            var n=Run(new Matching(),mode+" show hide match");
            var c=new Canvas();n.Draw(c);
            Is(c.Items.All(m=>m.Type!="dot"),"hidden");
            Run(n,"sample confirm confirm reveal");
            Is(n.Done && n.Metrics["errorMm"]==0,"display != match "+mode);
        }
        var b=Run(new Matching(),new Matching().Demo);
        Is(Near(b.Metrics["dxMm"].Value,30),"30mm");
        Quaternion Q(float angle)=>Quaternion.CreateFromAxisAngle(Vector3.UnitY,angle*3.14159265f/180);
        Is(Near(Pose.Angle(Q(179),Q(-179)),2),"wrap");
        var a=Run(new Matching(),"delay show hide match sample x");
        Is(a.Display.P!=a.Raw.P,"display delay");Run(a,"off");Is(a.Raw.P==a.Display.P,"off");
        a.Track(new Pose(new Vector3(1,2,3),Quaternion.Identity),700,true);
        Is(a.Locked && a.Missing && !a.Metrics.ContainsKey("errorMm"),"invalid");
        Is(Matching.Order(7).SequenceEqual(Matching.Order(7)),"order");
        Is(!Run(new Matching(),"show hide match confirm reveal").Done,"no inferred match");
    }
}
