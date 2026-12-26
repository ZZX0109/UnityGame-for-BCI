using Neuralife.Rehab;
using System.Numerics;
static partial class Check
{
    public static void M02()
    {
        var limited=Run(new Mirror(),"limited mirror open roll reach close open back");
        Is(limited.Done && limited.Metrics["rawDeg"]==0,"mirror is not active motion");
        Is(!Run(new Mirror(),"limited direct open roll reach close open back").Done,"same limited input");
        var a=new Pose(new Vector3(-.1f,.12f,.29f),Quaternion.CreateFromYawPitchRoll(.3f,.7f,.2f));
        var b=new Pose(new Vector3(.21f,-.01f,.24f),Quaternion.Identity);
        var back=a.Reflect(.03f).Reflect(.03f);
        Is(Vector3.Distance(a.P,back.P)<.00001 && Near(Pose.Angle(a.Q,back.Q),0),"double reflection");
        var thumb=Mirror.Bone(Quaternion.CreateFromAxisAngle(Vector3.UnitY,1.4f),Quaternion.Identity,Quaternion.Identity,true);
        Is(thumb.Y<0 && Near(Pose.Angle(thumb,Quaternion.Identity),65),"thumb axis/limit");
        var m=Run(new Mirror(),"swap undo");
        Is(m.Side==-1 && !m.Swapped,"swap");
        Run(m,"blend less less"); m.Sample(a,b,-1,true,0,0);
        Is(m.Display.P==a.P,"weight 0");
        Run(m,"more more more more");m.Sample(a,b,-1,true,0,0);
        Is(Vector3.Distance(m.Display.P,b.Reflect().P)<.0001 && m.Metrics["rawDeg"]>0,"weight 1");
        m.Sample(a,b,1,true,0,0); Is(m.Locked,"side change");
        foreach (string k in new[]{"left","right"})
        {
            var n=Run(new Mirror(),k+" mirror open roll reach close");
            Is(n.Holding && !n.Done,"requires release");
            Run(n,"cal open back"); Is(n.Locked && !n.Holding && !n.Done,"recalibration");
            Is(Run(new Mirror(),k+" direct open roll reach close open back").Done,"bilateral");
        }
        Is(!Run(new Mirror(),"open roll close open back").Done,"no contact");
        Is(!Run(new Mirror(),"intent open roll reach close open back").Done,"unconfirmed");
        Is(!Run(new Mirror(),"open roll reach close back open reach back").Done,"lost contact");
        Is(!Run(new Mirror(),"open roll reach close open close back").Done,"re-grip cannot reuse release");
        var calibrated=new Mirror(new Vector3(-.15f,0,0),new Vector3(.25f,0,0));
        Is(!calibrated.Locked && Near(calibrated.Plane,.05),"custom calibration");
    }
}
