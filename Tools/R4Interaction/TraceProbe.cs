using System;
using System.Runtime.CompilerServices;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // One simulated contact per hand every 16 ticks. No scene, device or pose solver.
    // Warm the same methods before sampling retained and cumulative managed bytes.
    static Trace RecordContacts(int steps,FeedbackMode mode,out HintObserver observer,Action<Trace,int> capture=null)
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
            capture?.Invoke(log,tick);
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

    // Hold the completed trace across both GC samples. Only the failed
    // snapshots should disappear when the queue goes out of scope.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static Trace PendingCopies(int steps,int interval,string blocked,string destination,out long live)
    {
        var queue=new ExportQueue();
        void Capture(Trace trial,int step)
        {
            if(step%interval!=0) return;
            try { queue.SaveSnapshot(trial,step,blocked); }
            catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException) { }
            Expect(queue.SnapshotCount==step/interval,"lost snapshot during long trial");
        }
        var log=RecordContacts(steps,FeedbackMode.Visual,out var observer,Capture);
        observer.Stop();
        FinishProbe(log,steps);
        observer=null;
        live=GC.GetTotalMemory(true);
        if(destination!=null)
        {
            queue.Add(log);
            queue.Flush(destination,null);
            Expect(queue.Count==0,"pending copies survived successful retry");
        }
        GC.KeepAlive(queue);
        return log;
    }

    static void RetryProbe(int steps,int interval,string destination)
    {
        string blocked=Path.GetTempFileName();
        try
        {
            PendingCopies(256,64,blocked,null,out _);
            var trace=PendingCopies(steps,interval,blocked,destination,out long live);
            long extra=live-GC.GetTotalMemory(true);
            Console.WriteLine($"Retry {steps} steps, {steps/interval} snapshots: retained queue delta {extra} bytes");
            GC.KeepAlive(trace);
        }
        finally { File.Delete(blocked); }
    }

    // Alternate unsupported and one-step contact. No instance ever reaches
    // acquisition dwell. Both hands generate independent refusal evidence.
    static void RejectionProbe(int steps,string root)
    {
        var items=Item.Layout(12,81);
        var trial=new Trace("offline-probe",81,"air-grip-probe","Off",.02,"fixture",12,items:items);
        var samples=new Evidence[12];
        for(int i=0;i<items.Length;i++) samples[i]=new Evidence{Id=items[i].Id,Fresh=true};
        var gates=new[]{new Arbiter(),new Arbiter()};
        var attempts=new[]{new GraspAttempt(),new GraspAttempt()};
        for(int step=1;step<=steps;step++)
        {
            samples[0].Mask=step%2==0?31:0;
            for(int h=0;h<2;h++)
            {
                if(gates[h].Choose(step,samples,0)!=0) throw new InvalidOperationException("air grip bound");
                attempts[h].Observe(trial,step,h+1,true,101,gates[h]);
            }
        }
        foreach(var item in items) trial.ObjectSummary(steps,item.Id,0,new Transfer());
        trial.Finish(steps,TrialStop.Manual);
        Expect(trial.Sequence==steps*2+14,"missing rejection evidence");
        Console.WriteLine($"Refusals {steps} steps, {trial.Sequence} rows");
        if(root!=null) trial.Export(root);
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
