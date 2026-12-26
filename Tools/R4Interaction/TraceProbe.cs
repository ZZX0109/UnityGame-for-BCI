using System;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // One simulated contact per hand every 16 ticks. No scene, device or pose solver.
    // Warm the same methods before sampling retained and cumulative managed bytes.
    static Trace RecordContacts(int steps)
    {
        var items=Item.Layout(12,17);
        var log=new Trace("offline-probe",17,"12 件 · 双手","Visual",.02,"fixture",items.Length);
        var observer=new HintObserver(log,FeedbackMode.Visual,.02);
        for(int tick=1;tick<=steps;tick++)
        {
            int phase=(tick-1)%16;
            for(int side=1;side<=2;side++)
            {
                int slot=((tick-1)/16+6*(side-1))%items.Length;
                if(phase==0) log.Event(tick,"O","touch",side,items[slot].Id,0,true);
                for(int i=0;i<items.Length;i++)
                for(int zone=0;zone<6;zone++)
                {
                    bool near=i==slot && zone==slot%6 && phase<12;
                    observer.Observe(tick,new PatchSample{Side=side,Id=items[i].Id,Zone=zone,Gap=near?0f:.03f});
                }
            }
        }
        observer.Stop();
        foreach(var item in items) log.ObjectSummary(steps,item.Id,0,new Transfer());
        log.Finish(steps,TrialStop.Manual);
        return log;
    }

    static void TraceProbe(int steps,string folder)
    {
        RecordContacts(256);
        long baseline=GC.GetTotalMemory(true);
        long start=GC.GetAllocatedBytesForCurrentThread();
        var trace=RecordContacts(steps);
        long allocated=GC.GetAllocatedBytesForCurrentThread()-start;
        long retained=GC.GetTotalMemory(true)-baseline;
        Expect(trace.Sequence==14+steps/16*6,"one touch, first cue and separation per hand per cycle");
        Console.WriteLine($"Trace {steps} steps, {trace.Sequence} rows: retained {retained}, allocated {allocated} managed bytes");
        if(folder!=null) trace.Export(folder);
        GC.KeepAlive(trace);
    }
}
