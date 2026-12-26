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
    }
}
