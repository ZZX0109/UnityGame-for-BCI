using Neuralife.Rehab;
static partial class Check
{
    public static void M09()
    {
        var h=Run(new Home(),"lamp on confirm confirm tick");
        h.Acknowledge(h.Session,1,0,true,600);Is(h.Executed==1 && h.Devices[0].Value==true,"dedupe");
        Run(h,"lamp on confirm tick");Is(h.Devices[0].Value==true,"explicit on");
        var n=Run(new Home(),"tv on confirm offline recover lamp on confirm");
        n.Acknowledge(n.Session-1,1,2,true,900);n.Acknowledge(n.Session,1,0,true,900);
        Is(n.Pending && n.Executed==0 && n.Devices[2].Value==null,"old ack");
        n.Step("tick",2000);Is(!n.Pending && n.Devices[0].Value==null,"timeout");
        foreach(var k in new[]{"lamp on away","lamp on cancel tv","lamp on tv","lamp on loss","lamp on fault recover","lamp on offline"})
            Is(Run(new Home(),k+" confirm tick tick tick").Executed==0,k);
        Is(Run(new Home(),"scan on intent tick").Executed==1,"intent");
        Is(Run(new Home(),"dwell dwell dwell dwell dwell dwell on confirm tick").Executed==1,"dwell");
        var timed=Run(new Home(),"lamp on");
        timed.Confirm(new Intent(timed.Session.ToString(),5,150,"CLOSE"));
        Is(!timed.Pending,"intent predates arming");
        var fresh=Run(new Home(),"lamp on confirm");
        fresh.Acknowledge(timed.Session,1,0,true,500);
        Is(fresh.Pending && fresh.Executed==0,"new trial rejects stale ACK");
        var look=new Home();
        for(int i=0;i<=5;i++)look.Look(2,i*100,true,"OpenXREye");
        Is(look.Selected==2,"eye preview");
        look.Step("on",600);look.Look(-1,650,false,"OpenXREye");Run(look,"confirm tick tick");
        Is(look.Executed==0,"eye loss clears request");
        var z=Run(new Home(),"lamp on");z.Confirm(new Intent("1",8,200,"STOP"));Is(z.Locked,"stop");
    }
}
