using System;
using System.IO;
using System.Text.Json;
using Neuralife.VirtualHand;

internal static class TrainingChecks
{
    static int count;
    static void Check(bool ok)
    {
        if (!ok) throw new Exception("Observation case "+(count+1));
        ++count;
    }
    static void Block(Action fn)
    {
        try { fn(); }
        catch(IOException) { Check(true); return; }
        Check(false);
    }
    static void Main(string[] args)
    {
        var spec=JsonSerializer.Deserialize<TrainingSpec>(TrainingSpec.ReadChecked(args[0]),
            new JsonSerializerOptions {IncludeFields=true});
        File.AppendAllText(args[0]," ");
        try { TrainingSpec.ReadChecked(args[0]); Check(false); }
        catch(InvalidDataException) { Check(true); }
        long utc=spec.validFrom;
        TrainingRun Start()=>new TrainingRun(spec,"example",utc,1,7);
        Check(spec.Accepts("example",utc) && !spec.Accepts("other",utc));
        Check(!spec.Accepts("example",utc-1) && !spec.Accepts("example",spec.expires));
        spec.source="synthetic";
        Check(!spec.Accepts("example",utc));
        spec.source="local";
        spec.lowMm[0]=float.NaN;
        Check(!spec.Accepts("example",utc));
        spec.lowMm[0]=-300;
        var run=Start();
        Check(run.Left && run.Active && run.Observe(1,utc,7,1,true,-300,0,140));
        Check(run.Observe(1.03,utc+30,7,1,true,300,300,600));
        Check(!run.Observe(1.05,utc+50,7,1,true,0,20,250) && run.Reason=="stale");
        Check(!run.Tick(1.06,utc+60,7) && !run.Active);
        Check(!run.End("task_success") && run.Reason=="stale");
        foreach(var reason in new[]{"paused","disabled","exit","operator","head_tracking","task_changed","focus"})
        {
            run=Start();
            run.End(reason);
            Check(!run.Active && !run.Tick(1,utc,7) && run.Reason==reason);
        }
        Check(!Start().Observe(1,utc,7,1,true,float.NaN,20,250));
        Check(!Start().Observe(1,utc,7,1,true,-301,20,250));
        Check(!Start().Observe(1,utc,7,1,false,0,20,250));
        Check(!Start().Observe(1,utc,7,2,true,0,20,250));
        Check(!Start().Tick(1,utc,8));
        Check(!Start().Tick(1,utc-1,7));
        Check(!Start().Tick(.99,utc,7));
        Check(!Start().Tick(1, spec.expires,7));
        Check(!Start().Tick(1.1,utc,7));
        Check(!Start().Tick(double.NaN,utc,7));
        run=Start();
        Check(!run.Tick(1+spec.limitMs/1000d,utc,7) && run.Reason=="limit");
        string folder=args[1];
        var journal=new RunJournal(folder,spec,utc);
        var path=Path.Combine(folder,"session-71.ndjson");
        Check(JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("complete").GetBoolean()==false);
        spec.session=72;
        Block(()=>new RunJournal(folder,spec,utc+90000)); // crash marker
        journal.Close("operator",utc,1000);
        Block(()=>new RunJournal(folder,spec,utc+999));
        spec.session=71;
        Block(()=>new RunJournal(folder,spec,utc+1000)); // replayed id
        spec.session=72;
        new RunJournal(folder,spec,utc+1000).Close("task_success",utc+1100,1000);
        Check(!JsonDocument.Parse(File.ReadAllLines(path)[1]).RootElement.GetProperty("complete").GetBoolean());
        var closed=File.ReadAllLines(Path.Combine(folder,"session-72.ndjson"));
        Check(JsonDocument.Parse(closed[1]).RootElement.GetProperty("complete").GetBoolean());
        Console.WriteLine($"{count} W02 session checks passed");
    }
}
