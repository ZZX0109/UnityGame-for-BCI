using Neuralife.Rehab;
static partial class Check
{
    public static void M01()
    {
        Is(Run(new Pedals(),"swap single right hold hold hold lift lift").Hits==1,"one edge");
        Is(!Run(new Pedals(),"single left hold hold").Done,"must leave");
        Is(Run(new Pedals(),"heel hold lift").Attempts==0,"heel only");
        Is(Run(new Pedals(),"both hold lift").Hits==0,"simultaneous");
        var offTile=Run(new Pedals{TileCenter=.2},"single left hold lift");
        Is(offTile.Hits==0 && offTile.Errors==1,"off target");
        var gait=Run(new Pedals(),"replay");
        for(int t=100;t<=3000;t+=50)gait.GaitFrame(t);
        Is(gait.Done && gait.Metrics["hitRate"]==null,"automatic replay");
        var p=new Pedals();
        p.Feet(0,0,.1,.1,.1,0,true);p.Feet(30,.009,.1,.1,.1,0,true);
        Is(p.Front[0].Down,"hysteresis");p.Feet(50,.02,.1,.1,.1,0,true);Is(p.Errors==1,"brush");
        p.Feet(80,0,.1,.1,.1,0,true);p.Feet(180,0,.1,.1,.1,.04,true);p.Feet(200,.04,.1,.1,.1,.05,true);
        Is(p.Hits==0 && p.Errors==2,"drag");
        p.Angle(0,55,-7,false,14);Is(p.Metrics["toeDeg"]==null && p.Metrics["ankleDeg"]==25 && p.Metrics["inversionDeg"]==7,"limits");
        p.Angle(1,-90,7,true);Is(p.Metrics["ankleDeg"]==-45 && p.Metrics["inversionDeg"]==7,"right");
        p.Feet(250,0,0,0,0,0,false); Is(p.Locked && p.Missing,"one missing");
        Is(Run(new Pedals(),"replay left hold lift right hold lift").Metrics["hitRate"]==null,"passive");
    }
}
