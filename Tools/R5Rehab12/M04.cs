using Neuralife.Rehab;
static partial class Check
{
    public static void M04()
    {
        foreach(var dir in new[]{"left","right","center"})
        {
            var n=Run(new Search(),"show "+dir+" skip "+dir+" skip "+dir+" skip "+dir+" skip");
            Is(n.Metrics["leftOpportunities"]==2 && n.Metrics["rightOpportunities"]==2,"balance");
            Is(n.Metrics["leftMinusRight"]==(dir=="left"?-1:dir=="right"?1:0),dir);
        }
        var mask=Run(new Search(0,true),"show left skip right skip right skip left skip");
        Is(mask.Metrics["leftOpportunities"]==1 && mask.Metrics["rightOpportunities"]==1,"matched occlusions");
        var b=Run(new Search(),"flip cue show head");
        Is(b.Current.Body==20 && b.Current.Screen==-45 && b.Current.Fix<0 && b.Hints==1,"frame boundary");
        foreach(var path in new[]{"show head","show cover left","show drift left","show"})
        {
            var n=Run(new Search(),path);n.Sample(0,0,false,600);
            Is(n.Metrics["leftMiss"]==null && n.Current.Fix<0,"missing "+path);
        }
        Is(Run(new Search(),"mode show left").Current.Complete,"look only");
        Is(Run(new Search(),"mode mode show left confirm").Current.Complete,"confirm");
        Is(!Run(new Search(),"show left").Current.Complete,"separate reach");
        var fresh=Run(new Search(),"show left touch show");
        Is(fresh.Metrics["firstFixMs"]==null && fresh.Metrics["bodyDeg"]==null,"new item");
        Is(Run(new Search(),"show drift left").Missing,"exclude invalid");
    }
}
