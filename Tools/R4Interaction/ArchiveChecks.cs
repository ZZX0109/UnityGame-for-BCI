using System;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    static void Archives(string[] args)
    {
        if(args.Length==0) return;
        string root=Path.Combine(args[0],"archives");
        var existing=new Trace("test",17,"collision","Off",.02,"fixture");
        string path=Path.Combine(root,existing.Id);
        Directory.CreateDirectory(Path.Combine(path,"feedback.jsonl"));
        string first=Path.Combine(path,"events.jsonl");
        File.WriteAllText(first,"keep");
        bool failed=false;
        try { existing.Export(root); }
        catch(IOException) { failed=true; }
        catch(UnauthorizedAccessException) { failed=true; }
        Expect(failed && File.ReadAllText(first)=="keep","must never overwrite existing evidence on export failure");

        // A single line larger than a standard chunk, including multi-byte text.
        string wide=new string('界',9000)+"🖐\u2028\u0085\u2029\n\"\\";
        var unicode=new Trace(wide,17,"双杯","Off",.02,"fixture",1);
        unicode.Event(1,"O","rejected",1,101,0,false,
            Trace.Fields("reason","test","missing",double.NaN,"unavailable",double.PositiveInfinity));
        unicode.ObjectSummary(2,101,0,new Transfer());
        unicode.Finish(2,TrialStop.Manual);
        unicode.Export(Path.Combine(root,"utf8"));

        string blocked=Path.Combine(root,"blocked");
        File.WriteAllText(blocked,"read only fixture");
        string destination=Path.Combine(root,"published");
        var queue=new ExportQueue();
        var trials=(TrialStop[])Enum.GetValues(typeof(TrialStop));
        string conflict=null;
        foreach(var reason in trials)
        {
            var log=new Trace(args.Length>1?args[1]:"test",17,"archive-"+reason,"Visual",.02f,"fixture",2);
            var observer=new HintObserver(log,FeedbackMode.Visual,.02);
            for(int tick=1;tick<=5;tick++)
                observer.Observe(tick,new PatchSample{Side=2,Id=102,Zone=0,Gap=0});
            observer.Stop();
            if(reason==TrialStop.Manual)
            {
                int before=log.Sequence;
                string a=log.Snapshot(destination,5);
                string b=log.Snapshot(destination,5);
                Expect(a!=b && log.Sequence==before,"repeat snapshot cannot overwrite or affect sequence");
                Expect(File.ReadAllText(Path.Combine(a,"events.jsonl"))==File.ReadAllText(Path.Combine(b,"events.jsonl")),
                    "snapshot must be reproducible");
                bool unsealed=false;
                try { queue.Add(log); }
                catch(InvalidOperationException) { unsealed=true; }
                Expect(unsealed && queue.Count==0,"do not queue a live trial");
            }
            log.ObjectSummary(100001,101,0,new Transfer());
            log.ObjectSummary(100001,102,0,new Transfer());
            log.Finish(100001,reason);
            int end=log.Sequence;
            bool sealedLog=false;
            try { log.Event(100002,"O","touch",1,101,0,true); }
            catch(InvalidOperationException) { sealedLog=true; }
            Expect(sealedLog && log.Sequence==end,"no stale input after end");
            queue.Add(log);
            if(reason==TrialStop.FocusLost)
            {
                conflict=Path.Combine(destination,log.Id);
                Directory.CreateDirectory(conflict);
            }
        }
        bool RetryFails(string folder)
        {
            try { queue.Flush(folder,null); }
            catch(IOException) { return true; }
            catch(UnauthorizedAccessException) { return true; }
            return false;
        }
        Expect(RetryFails(blocked) && queue.Count==trials.Length,"unwritable path retains all trial buffers");
        Expect(RetryFails(destination) && queue.Count==1,"one collision cannot starve unrelated writes");
        Directory.Delete(conflict); // Empty placeholder made by this test.
        int saved=0;
        queue.Flush(destination,_=>saved++);
        queue.Flush(destination,_=>saved++);
        Expect(queue.Count==0 && saved==1,"flush exactly once after recovery");
        Expect(Directory.GetDirectories(destination,".partial-*").Length==0,"no leaked staging directories");
    }
}
