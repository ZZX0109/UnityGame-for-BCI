using System;
using System.Globalization;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Feed both jaw zones on both hands every tick. Each binding change
    // invalidates the current batch, then two observed contacts are needed.
    static void Cooldown(string path=null,string root=null)
    {
        HeldRebind();
        using var rows=new StringWriter(CultureInfo.InvariantCulture);
        rows.WriteLine("source,tool,initial_hand,final_hand,reverse,mode,scenario,clock,dt_s,steps,receipt,requests,total_requests");
        int cases=0, mismatches=0, duplicate=0;
        foreach(var (clock,dt,steps,ready) in new (string,double,int,bool)[]{
            ("50_early",.02f,8,false), ("50_exact",.02f,9,true), ("50_late",.02f,10,true),
            ("100_early",.01f,17,false), ("100_exact",.01f,18,true), ("100_late",.01f,19,true),
            ("90_early",1f/90,16,false), ("90_late",1f/90,17,true),
            ("double_early",.179999999/9,9,false), ("double_exact",.02,9,true),
            ("double_late",.180000001/9,9,true), ("float_early",.019999998f,9,false)})
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        foreach(string scenario in new[]{"rebind","swap","return","chatter"})
        foreach(int tool in new[]{301,302})
        foreach(int side in new[]{1,2})
        foreach(bool reverse in new[]{false,true})
        {
            int end=3+steps, final=scenario=="swap"?3-side:side;
            var history=new Trace("test",17,clock+"-"+scenario,mode.ToString(),dt,"fixture");
            var hints=new HintObserver(history,mode,dt);
            var jaws=new JawFeedback();
            var state=new Transfer();
            int requests=0;
            bool enabled=mode==FeedbackMode.Fake || mode==FeedbackMode.Unsupported;
            for(int tick=1;tick<=end+3;tick++)
            {
                var grip=new HandleGrip(side,1);
                if(tick>=end-2) grip=new HandleGrip(final,100);
                else if(tick>=4 && scenario=="return") grip=new HandleGrip(3-side,2);
                else if(tick>=4 && scenario=="chatter") grip=new HandleGrip(tick%2==0?3-side:side,tick);
                jaws.Begin(tick,grip,true);
                hints.BeginStep(tick,true,true);
                int before=hints.AcceptedCount;
                for(int h=0;h<2;h++)
                for(int z=0;z<2;z++)
                {
                    int hand=reverse?2-h:1+h, zone=reverse?7-z:6+z;
                    var sample=jaws.Sample(hand,310,tool,zone,state,310,.0001f,0);
                    hints.Observe(tick,sample);
                    if(hints.Observe(tick,sample)!=PatchStatus.NoData) duplicate++;
                }
                int count=hints.AcceptedCount-before;
                if(tick==end) requests=count;
                else if(count!=(enabled && (tick==3 || tick==6 && scenario=="return")?1:0)) duplicate++;
            }
            string expected=mode==FeedbackMode.Off?"silent":mode==FeedbackMode.Visual?"visual":
                            !ready && final==side?"cooldown":mode==FeedbackMode.Fake?"simulated":"unsupported";
            string receipt=hints.Receipts[final-1];
            if(receipt!=expected || requests!=(enabled && (ready || final!=side)?1:0)) mismatches++;
            Expect(hints.Fake.Received.Count==(mode==FeedbackMode.Fake?hints.AcceptedCount:0),
                   "wrong feedback sink");
            hints.Stop();
            if(root!=null && !reverse && side==1 && tool==301 && mode==FeedbackMode.Fake)
                history.Export(Path.Combine(root,"cooldown"));
            rows.WriteLine(FormattableString.Invariant($"synthetic,{tool},{side},{final},{reverse},{mode},{scenario},{clock},{dt:R},{steps},{receipt},{requests},{hints.AcceptedCount}"));
            cases++;
        }
        Expect(mismatches==0 && duplicate==0,
               $"cooldown cases={cases} boundary mismatches={mismatches} duplicate or mistimed cues={duplicate}");
        if(path!=null) File.WriteAllText(path,rows.ToString());
        Console.WriteLine($"PASS {cases} feedback cooldown and jaw rebind sequences");
    }

    // Two host-confirmed holds of the same object. First contact, slip
    // and stable each have their own last request and their own clock.
    static void HeldRebind()
    {
        int cases=0;
        foreach(int hz in new[]{50,100})
        foreach(int offset in new[]{-1,0,1})
        foreach(int side in new[]{1,2})
        foreach(int tool in new[]{301,302})
        foreach(bool reverse in new[]{false,true})
        foreach(string scenario in new[]{"rebind","swap","return"})
        {
            int incoming=scenario=="swap"?3-side:side;
            int again=4+hz*180/1000+offset;
            double dt=1f/hz;
            bool ready=incoming!=side || offset>=0;
            var observer=new HintObserver(new Trace("test",17,"held-rebind","Fake",dt,"fixture"),
                                          FeedbackMode.Fake,dt);
            var jaws=new JawFeedback();
            var state=new Transfer();
            for(int tick=1;tick<=again+6;tick++)
            {
                int hand=tick<7?side:scenario=="return" && tick<again-3?3-side:incoming;
                var grip=new HandleGrip(hand,tick<7?1:tick<again-3?2:3);
                bool held=tick>=4 && tick<=6 || tick>=again;
                int tip=tick>=7 && tick<again-2?0:310;
                state.Step(new Observation{FixedStep=tick,Owner=held?3:0,Fresh=true,Bound=held,ToolSide=hand},
                           16,_=>{});
                jaws.Begin(tick,grip,true);
                observer.BeginStep(tick,true,true);
                int before=observer.AcceptedCount;
                bool sliding=tick==5 || tick==again+1;
                for(int h=0;h<2;h++)
                for(int z=0;z<2;z++)
                {
                    int actor=reverse?2-h:1+h, zone=reverse?7-z:6+z;
                    var sample=jaws.Sample(actor,310,tool,zone,state,tip,.0001f,sliding?.002f:0);
                    var status=observer.Observe(tick,sample);
                    if((status==PatchStatus.Drop)!=(tick==7 && actor==side) ||
                       (status==PatchStatus.Sliding)!=(sliding && actor==hand))
                        throw new Exception($"misattributed rebind cue {scenario} at {tick}");
                }
                bool original=tick==3 || tick==5 || tick==6;
                bool repeat=tick==again-1 || tick==again+1 || tick==again+2;
                Expect(observer.AcceptedCount-before==(original || repeat && ready?1:0),
                       $"duplicate or missing request {hz} Hz {scenario} offset {offset} tick {tick}");
                if(repeat)
                {
                    string reason=tick==again-1?"first":sliding?"slip":"stable";
                    Expect(observer.LastHint[hand-1]==reason+"  #310" &&
                           observer.Receipts[hand-1]==(ready?"simulated":"cooldown"),
                           "wrong rebind receipt "+reason);
                }
            }
            Expect(state.Drops==1 && observer.Fake.Received.Count==(ready?6:3),
                   "lost owner or duplicate after a sustained hold");
            observer.Stop();
            cases++;
        }
        Console.WriteLine($"PASS {cases} held rebind sequences with independent first, slip and stable cooldown");
    }
}
