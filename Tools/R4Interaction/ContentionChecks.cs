using System;
using System.Linq;
using Neuralife.R4Interaction;

partial class Check
{
    static void DenseAttempts(string[] args)
    {
        int runs=0;
        foreach(int seed in new[]{17,81})
        foreach(int count in new[]{2,6,12})
        foreach(int side in new[]{1,2})
        foreach(int order in new[]{0,1,2})
        {
            var items=Item.Layout(count,seed);
            var gate=new Arbiter();
            var attempts=new GraspAttempt();
            var trial=new Trace(args.Length>1?args[1]:"test",seed,"dense-"+order,"Off",.02,
                "fixture",count,items:items);
            var random=new Random(seed);
            var samples=items.Select(item=>new Evidence{Id=item.Id,Fresh=true}).ToArray();
            for(int tick=1;tick<=11;tick++)
            {
                bool closing=tick!=1 && tick!=4;
                if(tick==6)
                {
                    attempts.Observe(trial,tick,side,true,102,null);
                    continue;
                }
                if(tick==7)
                    for(int i=0;i<samples.Length;i++) samples[i].Mask=items[i].Wrap?31:3;
                if(tick==11) samples[1].Gap=.003f;
                var batch=order==0?samples:order==1?samples.Reverse().ToArray():
                    samples.OrderBy(_=>random.Next()).ToArray();
                int selected=gate.Choose(tick,batch,0);
                attempts.Observe(trial,tick,side,closing,closing?102:0,gate);
                Expect(selected==(tick==11?101:0),"actual winner is independent of the requested cup");
                Expect(gate.QualifiedCount==(tick>=7?count:0) && gate.ReadyCount==(tick>=9?count:0),
                    "candidate counts at maturity");
                if(tick==9 || tick==10)
                    Expect(gate.Leaders.SequenceEqual(new[]{101,102}),"equal leaders reported in canonical order");
            }
            Expect(trial.Sequence==6,"air grips, loss, dwell and tie are distinct onsets");
            var held=new Transfer();
            held.Step(new Observation{Fresh=true,Bound=true,Owner=side,FixedStep=11},20,
                _=>{});
            trial.ObjectEvent(11,"grab",held,side,101,0,1,0,0,reference:102);
            foreach(var item in items) trial.ObjectSummary(11,item.Id,0,item.Id==101?held:new Transfer());
            trial.Finish(11,TrialStop.Manual);
            if(args.Length>0) trial.Export(System.IO.Path.Combine(args[0],"dense"));
            runs++;
        }
        Console.WriteLine($"PASS {runs} dense selection runs across both hands and three orders");
    }

    static void Contention()
    {
        foreach(int seed in new[]{17,81})
        foreach(int size in new[]{2,6,12})
        {
            var clean=Item.Layout(size,seed).Select(x=>new Evidence{
                Id=x.Id,Fresh=true,Mask=x.Id==101?31:x.Id==102?15:0}).ToArray();
            var conflict=clean[0];
            conflict.Blocked=true;
            var random=new Random(seed);
            foreach(var duplicate in new[]{conflict,clean[0]})
            {
                var batch=clean.Append(duplicate).ToArray();
                foreach(var order in new[]{batch,batch.Reverse().ToArray(),batch.OrderBy(_=>random.Next()).ToArray()})
                {
                    var gate=new Arbiter();
                    gate.Choose(1,clean,0);
                    gate.Choose(2,clean,0);
                    Expect(gate.Choose(3,order,0)==0,"conflicting snapshot must not select either cup");
                    Expect(gate.Reason=="duplicate_candidate","duplicate reason");
                    Expect(gate.Choose(4,clean,0)==0 && gate.Choose(5,clean,0)==0 &&
                        gate.Choose(6,clean,0)==101,"require three clean steps after conflict");
                    Expect(gate.Choose(7,order,101)==0 && gate.Reason=="duplicate_candidate",
                        "held target cannot keep support from conflicting samples");
                    Expect(gate.Choose(8,clean,101)==101,"retain verified binding on clean batch");
                }
            }
            foreach(int stale in new[]{1,2})
            {
                var gate=new Arbiter();
                gate.Choose(1,clean,0);
                gate.Choose(2,clean,0);
                Expect(gate.Choose(stale,clean,0)==0 && gate.Reason=="stale_step","stale snapshot");
                Expect(gate.Choose(3,clean,0)==0 && gate.Choose(4,clean,0)==0 &&
                    gate.Choose(5,clean,0)==101,"cannot carry dwell across replay");
            }
        }
        foreach(var invalid in new[]{new Evidence{Id=-4,Mask=31,Fresh=true},new Evidence{Id=0,Mask=31,Fresh=true},
            new Evidence{Id=1,Mask=-1,Fresh=true},new Evidence{Id=1,Mask=63,Fresh=true}})
        {
            var gate=new Arbiter();
            Expect(!invalid.Qualified,"malformed support");
            Expect(gate.Choose(1,new[]{invalid},0)==0 && gate.Reason=="invalid_candidate","invalid sample reason");
        }
    }
}
