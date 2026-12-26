using Neuralife.Rehab;
static partial class Check
{
    public static void M09()
    {
        var h=Run(new Home(),"lamp on confirm confirm tick");
        h.Acknowledge(1,1,0,true,600);Is(h.Executed==1 && h.Devices[0].Value==true,"dedupe");
        Run(h,"lamp on confirm tick");Is(h.Devices[0].Value==true,"explicit on");
        var n=Run(new Home(),"tv on confirm offline recover lamp on confirm");
        n.Acknowledge(1,1,2,true,900);n.Acknowledge(2,1,0,true,900);
        Is(n.Pending && n.Executed==0 && n.Devices[2].Value==null,"old ack");
        n.Step("tick",2000);Is(!n.Pending && n.Devices[0].Value==null,"timeout");
        foreach(var k in new[]{"lamp on away","lamp on cancel tv","lamp on tv","lamp on loss","lamp on fault recover","lamp on offline"})
            Is(Run(new Home(),k+" confirm tick tick tick").Executed==0,k);
        Is(Run(new Home(),"scan on intent tick").Executed==1,"intent");
        Is(Run(new Home(),"dwell dwell dwell dwell dwell dwell on confirm tick").Executed==1,"dwell");
        var z=Run(new Home(),"lamp on");z.Confirm(new Intent("1",8,200,"STOP"));Is(z.Locked,"stop");
    }
}
