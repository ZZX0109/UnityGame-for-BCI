using Neuralife.Rehab;
static partial class Check
{
    public static void M11()
    {
        foreach(var model in new[]{"human","bionic","gripper"})
        {
            var a=Run(new TerminalHand(),model+" narrow open close hold lift place open");
            Is(a.Done && !a.Contact && a.Aperture==a.Current.Max,"release "+model);
            var b=Run(new TerminalHand(),model+" wide open close hold lift place open");
            Is(b.Done==(model!="gripper"),"paired "+model);
            var n=Run(new TerminalHand(),model+" close");
            Is(n.Contact && n.Joints[0]<0 && n.Joints[1]>0,"opposed pads");
            Run(n,"gripper");Is(n.Locked && !n.Contact,"clear constraints");
        }
        var z=new TerminalHand();z.Activation(9,0,20,"synthetic");
        Is(z.Active && z.Contact && z.Metrics["activation"]==1,"saturation");
        z.Activation(.55,40,50,"synthetic");Is(z.Active,"hysteresis");
        z.Activation(null,90,100,"synthetic");Is(z.Locked && !z.Contact,"loss");
        Is(Run(new TerminalHand(),"bionic pinch").Reason=="unsupported","model limits");
        Is(Run(new TerminalHand(),"close hold lift open").Reason=="drop","support");
        Is(!Run(new TerminalHand(),"close lift place open").Done,"stabilize first");
        var late=new TerminalHand();late.Activation(.4,100,110,"synthetic");late.Activation(.5,98,120,"synthetic");
        Is(late.Locked,"reordered EMG");
    }
}
