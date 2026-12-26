using System.Linq;
using Neuralife.Rehab;
static partial class Check
{
    public static void M12()
    {
        Is(Imagery.Order(77).SequenceEqual(Imagery.Order(77)),"seed");
        foreach(var k in new[]{"observe","imagine"})
        {
            var a=Run(new Imagery(),new Imagery().Demo.Replace("feedback",k));
            Is(a.Done && a.Actions==0 && !a.Placed,k);
        }
        foreach(var label in new[]{"OPEN","REST"})
        {
            var a=Run(new Imagery{Cue=label},new Imagery().Demo);
            Is(a.Done && a.Actions==2 && a.Placed,"label independence");
        }
        foreach(var p in new[]{new Intent("fixture",0,100,"CLOSE"),new Intent("old",1,100,"CLOSE"),
            new Intent("fixture",1,0,"CLOSE"),new Intent("fixture",2,100,"CLOSE"),new Intent("fixture",1,400,"CLOSE")})
        {
            var a=Run(new Imagery(),"rest");a.Tick(p.Ms,p);Is(a.Locked && a.Actions==0,"bad stream");
        }
        var refused=Run(new Imagery(),"rest rest rest");
        refused.Tick(300,new Intent("fixture",3,300,"REJECT",true,"CLOSE"));
        Is(refused.Prediction=="CLOSE" && refused.Actions==0,"preserve rejected prediction");
        var stale=Run(new Imagery(),"rest");stale.Tick(401,new Intent("fixture",1,100,"CLOSE"));Is(stale.Locked,"stale");
        var b=Run(new Imagery(),"rest rest rest reject beat rest rest rest rest rest rest");
        Is(b.Rejects==1 && b.Actions==0 && b.Metrics["restStartsPerMin"]==0,"reject and rest");
        Is(Run(new Imagery(),new Imagery().Fault+" close").Actions==0,"same frame stop");
        Is(!Run(new Imagery(),new Imagery().Demo.Replace("assist ","")).Placed,"unassisted miss");
        Is(!Run(new Imagery(),"feedback assist rest rest rest close beat open close beat rest rest rest").Done,"must finish open");
        Is(Run(new Imagery(),"feedback assist rest rest rest close reject open").Locked,"reject holding");
        var bad=Run(new Imagery(),"rest");bad.Tick(100,new Intent("fixture",1,100,"invalid"));
        Is(bad.Locked,"unknown packet");
    }
}
