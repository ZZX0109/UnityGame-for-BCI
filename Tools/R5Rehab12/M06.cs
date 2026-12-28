using Neuralife.Rehab;
static partial class Check
{
    public static void M06()
    {
        for(int seed=0;seed<20;seed++)
        {
            var n=new Navigation(seed);
            double d=n.Shortest;
            n.Configure("detour");Is(n.Shortest>d,"detour length");
            Run(n,"south east east north pick south west west north");
            Is(n.Done && Near(n.Travel,n.Shortest),"feasible");
        }
        var b=Run(new Navigation(),"north west east west east");
        Is(b.Repeats>=2 && b.WrongTurns==2,"dead end");
        Run(b,"pause");var ms=b.ActiveMs; b.Step("resume",9000);Is(ms==b.ActiveMs,"pause");
        Is(Run(new Navigation(),"north resetpos").Locked,"teleport");
        var a=new Navigation{Width=1};a.Configure("guide");Is(a.Locked && a.Metrics["pathRatio"]==null,"unreachable");
        var t=new Navigation();t.P[3]=t.P[0];t.Configure("guide");Is(t.Locked,"overlap");
        Is(Run(new Navigation(),"north east east wrong").WrongItems==1,"selection");
        Is(Run(new Navigation(),"recall hint").Event=="hidden","no cue");
        Is(Run(new Navigation(),"recall north foo").Node==1,"unknown input");
        var e50=Run(new Navigation(),"e50");
        Is(e50.E50 && Near(e50.Width,.64),"E50 preview width");
        Is(e50.CheckOpening(.60f)==Navigation.Passage.Contact,"too narrow");
        Is(e50.CheckOpening(.64f)==Navigation.Passage.Contact,"touching");
        Is(e50.CheckOpening(.65f)==Navigation.Passage.Margin,"geometry fits, margin fails");
        Is(e50.CheckOpening(.74f)==Navigation.Passage.Open,"exact margin");
        Is(Run(e50,"north east south").Reason=="geometry_contact","cross-edge contact");
        Is(Run(e50,"orbit").Reason=="reset_first" && e50.E50,"freeze profile after start");
        Is(Run(e50,"east pick west west south").Done,"E50 return");
        var policy=new Navigation{Width=.755f};
        policy.Configure("guide");
        Is(Run(policy,"south").Reason=="clearance_policy" && policy.Collisions==0,"separate policy refusal");
        Is(Run(new Navigation(),"e50 orbit").CheckOpening(.74f)==Navigation.Passage.Margin,"restore Orbit");
    }
}
