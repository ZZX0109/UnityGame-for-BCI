using System;
using System.Runtime.CompilerServices;
using Neuralife.R4Interaction;

partial class Check
{
    // One simulated contact per hand every 16 ticks. No scene, device or pose solver.
    // Warm the same methods before sampling retained and cumulative managed bytes.
    static Trace RecordContacts(int steps,FeedbackMode mode,out HintObserver observer)
    {
        var items=Item.Layout(12,17);
        var log=new Trace("offline-probe",17,"12 件 · 双手",mode.ToString(),.02,"fixture",items.Length);
        observer=new HintObserver(log,mode,.02);
        for(int tick=1;tick<=steps;tick++)
        {
            int phase=(tick-1)%16;
            observer.BeginStep(tick,true,true);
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
        return log;
    }

    static void FinishProbe(Trace log,int steps)
    {
        foreach(var item in Item.Layout(12,17)) log.ObjectSummary(steps,item.Id,0,new Transfer());
        log.Finish(steps,TrialStop.Manual);
    }

    static Trace VisualContacts(int steps)
    {
        var trace=RecordContacts(steps,FeedbackMode.Visual,out var observer);
        observer.Stop();
        FinishProbe(trace,steps);
        return trace;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Trace ActiveFeedback(int steps,out long live,out int kept)
    {
        var trace=RecordContacts(steps,FeedbackMode.Fake,out var observer);
        kept=observer.Fake.Received.Count;
        Expect(observer.Recorder.Received.Count==kept,"sink histories aligned");
        Expect(observer.AcceptedCount==steps/8 && kept==Math.Min(steps/8,HintObserver.HistoryLimit),
            "bounded diagnostics with complete totals");
        for(int i=0;i<kept;i++)
        {
            var cmd=observer.Fake.Received[i];
            int ordinal=observer.AcceptedCount-kept+i;
            Expect(ReferenceEquals(cmd,observer.Recorder.Received[i]) &&
                cmd.BodyTarget==(ordinal%2==0?"left-hand":"right-hand") &&
                cmd.Timestamp==(ordinal/2*16+2)*.02,"newest commands in order across dispatcher batches");
        }
        live=GC.GetTotalMemory(true);
        observer.Stop();
        GC.KeepAlive(observer);
        return trace;
    }

    static void FeedbackProbe(int steps,string folder)
    {
        ActiveFeedback(256,out _,out _);
        var trace=ActiveFeedback(steps,out long live,out int kept);
        // Do not finalize or change the trace until the second measurement.
        long observerBytes=live-GC.GetTotalMemory(true);
        FinishProbe(trace,steps);
        Expect(trace.Sequence==14+steps/16*10,"all requests and receipts remain in the trace");
        Console.WriteLine($"Fake {steps} steps, {trace.Sequence} rows: {kept} commands per sink, observer delta {observerBytes} bytes");
        if(folder!=null) trace.Export(folder);
        GC.KeepAlive(trace);
    }

    static void TraceProbe(int steps,string folder)
    {
        VisualContacts(256);
        long baseline=GC.GetTotalMemory(true);
        long start=GC.GetAllocatedBytesForCurrentThread();
        var trace=VisualContacts(steps);
        long allocated=GC.GetAllocatedBytesForCurrentThread()-start;
        long retained=GC.GetTotalMemory(true)-baseline;
        Expect(trace.Sequence==14+steps/16*6,"one touch, first cue and separation per hand per cycle");
        Console.WriteLine($"Trace {steps} steps, {trace.Sequence} rows: retained {retained}, allocated {allocated} managed bytes");
        if(folder!=null) trace.Export(folder);
        GC.KeepAlive(trace);
    }
}
