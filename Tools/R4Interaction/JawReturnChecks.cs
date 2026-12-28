using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Drive the clamp directly so a stale close can be replayed even when
    // JawControl would normally cancel it on the first interruption.
    static void InterruptedJawReturn()
    {
        int cases=0;
        foreach(bool fine in new[]{false,true})
        foreach(int first in new[]{1,2})
        foreach(bool swap in new[]{false,true})
        foreach(bool reverse in new[]{false,true})
        foreach(int dwell in new[]{1,2})
        foreach(string fault in new[]{"substitute","ambiguous","blind","unilateral"})
        foreach(int retry in new[]{310,311})
        {
            var clamp=new Clamp();
            var spec=new ToolSpec(fine);
            var slip=new JawSlip();
            var grip=new HandleGrip(first,41);
            int step=0;
            void Tick(int a,int b,bool close=true,bool batch=true,bool claim=false)
            {
                var pair=new Pair{Grip=grip,Fresh=true,HasTipBatch=batch,Pinching=close,
                    Left=reverse?b:a,Right=reverse?a:b,LeftDot=1,RightDot=1,Gap=spec.Min,Distance=spec.Span};
                clamp.ObserveReservation(ref pair,310,claim);
                slip.Measure(++step,clamp.Target,ref pair,0,0,0);
                clamp.Tick(pair,spec);
            }
            for(int i=0;i<3;i++) Tick(310,310);
            Expect(clamp.Target==310,"initial grip did not attach");
            Tick(310,310,close:false,claim:true);
            Expect(clamp.Target==0 && clamp.Released==0 && clamp.Reason=="owned","claim lost to opening");
            for(int i=0;i<18;i++) Tick(0,0,close:false,batch:false);
            grip=new HandleGrip(swap?3-first:first,42);
            Tick(310,0);
            for(int i=0;i<dwell;i++) Tick(310,310);
            Expect(clamp.Dwell==dwell && clamp.Target==0,"wrong pending approach");
            string reason="no_pair";
            if(fault=="substitute") { Tick(311,311); reason="different_targets"; }
            else if(fault=="blind") { Tick(0,0,batch:false); reason="no_batch"; }
            else Tick(fault=="ambiguous"?-1:0,310);
            Expect(clamp.Reason==reason && clamp.AwaitingOpen && clamp.Target==0 &&
                   clamp.Dwell==0 && clamp.Released==0,"interrupted dwell credited as a hold");
            for(int i=0;i<3;i++)
            {
                Tick(retry,retry);
                Expect(clamp.Reason=="rearm" && clamp.Dwell==0 && clamp.Target==0,"stale pinch recovered");
            }
            Tick(retry,retry,close:false);
            Expect(!clamp.AwaitingOpen && clamp.Released==0,"spurious second release");
            for(int i=1;i<=3;i++)
            {
                Tick(retry,retry);
                Expect(clamp.Dwell==i && clamp.Target==(i==3?retry:0),"retry inherited old dwell");
            }
            Tick(retry,retry,close:false);
            Expect(clamp.Released==retry && clamp.Target==0,"recovered grip failed to release");
            cases++;
        }
        Console.WriteLine($"PASS {cases} interrupted jaw returns with stale close and fresh retry");
    }

    // A one-step claim coincides with opening. Keep the handle bound while
    // the tips go blind, then replace the binding just before they return.
    static void JawReturn(string[] args)
    {
        InterruptedJawReturn();
        if(args.Length==0) return;
        string sequenceRoot=Path.Combine(args[0],"jaw-sequence");
        var delayed=new RetryBatch(sequenceRoot);
        int cases=0, restarts=0, cutoffs=0;
        foreach(bool fine in new[]{false,true})
        foreach(int first in new[]{1,2})
        foreach(bool swap in new[]{false,true})
        foreach(int next in new[]{310,311})
        foreach(int lead in new[]{6,7})
        foreach(int lag in new[]{1,2})
        foreach(int hz in new[]{50,100})
        foreach(string variant in new[]{"Fake","Visual","Off","Unsupported","Stop"})
        foreach(var (interruption,dwell) in new[]{("none",0),("open",1),("open",2),("spacing",1),("spacing",2)})
        foreach(string cutoff in new[]{"full","cancel","pending","held"})
        {
            bool restart=interruption!="none", rejected=interruption=="spacing";
            // For stop boundaries keep the same object, left tip one step ahead.
            bool early=cutoff!="full";
            if(early && (!restart || next!=310 || lead!=6 || lag!=1)) continue;
            if(restart && variant!="Off" && variant!="Fake") continue;
            bool stop=variant=="Stop";
            var mode=stop?FeedbackMode.Fake:Enum.Parse<FeedbackMode>(variant);
            int tool=fine?302:301, incoming=swap?3-first:first;
            int resume=8+hz*360/1000, both=resume+lag;
            // The tip IDs and grip stay fixed. A rejected pending closure
            // needs an observed open step before the next press is accepted.
            int interrupt=restart?both+dwell:-1;
            int retry=restart?interrupt+(rejected?2:1):-1;
            int close=(restart?retry:both)+2, end=close+3;
            int last=cutoff switch {
                "cancel"=>interrupt, "pending"=>close-1, "held"=>close, _=>end
            };
            var shape=fine?Form.Eraser:Form.Fruit;
            var items=new[]{new Item(tool,Form.Handle,0,0),new Item(310,shape,0,0,fine),new Item(311,shape,0,0,fine)};
            var states=new[]{new Transfer(),new Transfer(),new Transfer()};
            string layout=$"return_{tool}_{first}_{incoming}_{next}_{lead}_{lag}_{hz}_{variant}";
            if(restart) layout+=$"_{interruption}_{dwell}";
            if(early) layout+=$"_{cutoff}";
            var trace=new Trace(args[1],17,layout,mode.ToString(),1f/hz,"fixture",3,tool,items,states,true);
            // Save at cancellation, then once per renewed dwell sample. At
            // attachment keep both sides of the feedback stop, even in Off.
            bool sequence=cutoff=="held";
            void SaveApproach(int step)
            {
                if(!sequence || step!=interrupt && step!=retry && step!=retry+1) return;
                delayed.Save(trace,step);
                trace.Snapshot(Path.Combine(sequenceRoot,"reference"),step);
            }
            var hints=mode==FeedbackMode.Off?null:new HintObserver(trace,mode,1f/hz);
            var spec=new ToolSpec(fine);
            var clamp=new Clamp();
            var input=new JawControl();
            var jaws=new JawFeedback();
            var slip=new JawSlip();
            var edges=new List<string>();
            var route=new PlateRoute();
            var pair=new Pair();
            int stoppedAt=-1;
            for(int t=1;t<=last;t++)
            {
                int side=t<resume-1?first:incoming;
                var grip=new HandleGrip(side,t<resume-1?41:42);
                bool open=t==7 || t==end || t==interrupt && !rejected;
                if(open || t==2 || t==resume || t==retry)
                {
                    input.BeginGesture(side);
                    Expect(input.TrySet(side,open?0:1),"new binding rejected a fresh gesture");
                    input.EndGesture();
                }
                clamp.ObserveInput(input,t,grip,true,false);
                int Tip(int zone) => t<8?310:t>=both || t>=resume && zone==lead?next:0;
                int old=clamp.Target;
                pair=new Pair{Grip=grip,Fresh=true,HasTipBatch=t<8 || t>=resume,
                    Left=Tip(6),Right=Tip(7),LeftDot=1,RightDot=1,Gap=spec.Min,Distance=spec.Span,
                    Penetration=.0001f,Pinching=input.Pinching};
                if(t==interrupt && rejected) pair.Distance+=.005f;
                clamp.ObserveReservation(ref pair,310,t==7);
                float x=t<8?0:.06f, z=t==5 || t==6 || t==close+1 || t==close+2?.002f:0;
                slip.Measure(t,old,ref pair,x,0,z);
                void Tool(string kind,int actor,int obj,string why,bool ok=true) =>
                    trace.ToolEvent(t,kind,actor,obj,tool,ok,pair,clamp.Target,why);
                if(t==resume-1) Tool("tool_release",first,0,"release");
                if(t==1 || t==resume-1) Tool("tool_grab",side,0,"grip");
                if(t==1 || t==8 || t==resume || t==both)
                    Tool("tip_contact",side,pair.Left==pair.Right?pair.Left:0,"change");
                clamp.Tick(pair,spec);
                if(clamp.AwaitingOpen) input.Cancel();
                if(old==0 && clamp.Target!=0) Tool("clamp",side,clamp.Target,"opposed");
                if(old!=0 && clamp.Target==0) Tool(t==7?"lost":"unclamp",side,old,clamp.Reason,t!=7);
                if(restart)
                {
                    if(t==interrupt && rejected)
                    {
                        Expect(clamp.AwaitingOpen && clamp.Reason=="spacing" && !input.Pinching,
                               "bad spacing kept the old press");
                        Tool("rejected",side,0,clamp.Reason,false);
                    }
                    if(t==retry-1 || t==end)
                    {
                        Expect(clamp.Reason=="open" && !clamp.AwaitingOpen,"open step missing after interruption");
                        Tool("tool_open",side,0,"slider");
                    }
                    if(t>=both && t<=close)
                    {
                        int expected=t<interrupt?t-both+1:t<retry?0:t-retry+1;
                        Expect(clamp.Dwell==expected,"unchanged tip IDs retained cancelled dwell");
                    }
                }
                Expect(clamp.Target==(t>=4 && t<7?310:t>=close && t<end?next:0) &&
                       clamp.Released==(t==end?next:0),"blind or unilateral contact acquired a target");
                if(t>=resume && t<=both) Expect(!pair.SlipFor(next).HasValue,"stale displacement after rebind");
                if(t==close+1) Expect(pair.SlipFor(next)==.002f,"wrong displacement reference");
                for(int i=0;i<3;i++)
                {
                    int id=items[i].Id, prior=states[i].Owner;
                    bool claim=id==310 && t==7;
                    int owner=i==0?side:clamp.Target==id?3:claim && items[i].AllowsHand?3-first:0;
                    edges.Clear();
                    states[i].Step(new Observation{FixedStep=t,Owner=owner,ToolSide=side,Fresh=true,
                        Bound=owner!=0 || claim,Depth=0,SettlementBlocked=true,
                        IntendedRelease=prior==3?clamp.Released==id:prior!=0 && prior!=owner},
                        items[i].SettleSteps,edges.Add);
                    foreach(string edge in edges)
                        trace.ObjectEvent(t,edge,states[i],side,id,tool,0,0,0,prior==3?route:null);
                    trace.Motion(t,states[i],id,tool,i==0?0:x,0,i==0?0:z);
                }
                if(hints==null) { SaveApproach(t); continue; }
                jaws.Begin(t,grip,true);
                int before=hints.AcceptedCount;
                bool active=hints.BeginStep(t,true,true);
                Expect(active==(!stop || t<=close),"feedback restarted after stop");
                for(int hand=1;hand<=2;hand++)
                for(int i=1;i<=2;i++)
                for(int zone=6;zone<=7;zone++)
                {
                    int id=items[i].Id;
                    var patch=jaws.Sample(hand,id,tool,zone,states[i],Tip(zone),.0001f,pair.SlipFor(id));
                    var status=hints.Observe(t,patch);
                    if(t<8) continue;
                    int start=zone==lead?resume:both;
                    if(!active || t<start || id!=next || hand!=incoming)
                        Expect(status==PatchStatus.NoData,"contact leaked across blind target or grip");
                    else if(t==start) Expect(status==PatchStatus.Pending,"first sample confirmed a tip");
                    else if(t==start+1) Expect(status==PatchStatus.Touch,"second sample missed a tip");
                }
                if(t>=8)
                {
                    bool cue=t==resume+1 || t==close+1 || t==close+2;
                    Expect(hints.AcceptedCount-before==(active && cue && mode!=FeedbackMode.Visual?1:0),
                           "duplicate or missing cue after staggered return");
                }
                if(stop && t==close) { hints.Stop(FeedbackStop.User); stoppedAt=hints.AcceptedCount; }
                SaveApproach(t);
            }
            if(stop) Expect(hints.AcceptedCount==stoppedAt,"post-stop request");
            string output=early?Path.Combine(args[0],"jaw-cutoff",trace.Id):
                Path.Combine(args[0],restart?"jaw-restart":"jaw-return");
            if(early)
            {
                Expect(clamp.Target==(cutoff=="held"?next:0) &&
                       clamp.Dwell==(cutoff=="cancel"?0:cutoff=="pending"?2:3),"wrong state at cutoff");
                if(sequence) delayed.Save(trace,last);
                trace.Snapshot(output,last);
                if(sequence && dwell==2) delayed.Partial();
            }
            hints?.Stop();
            if(early)
            {
                int seq=trace.Sequence;
                hints?.Stop();
                if(sequence && dwell==1) delayed.SaveAhead(trace,last);
                if(sequence) delayed.Save(trace,last);
                trace.Snapshot(output,last);
                Expect(trace.Sequence==seq && !trace.Finished,"repeat stop or snapshot changed the trial");
            }
            trace.ToolEvent(last,"reset",incoming,0,tool,true,pair,0,"reset");
            for(int i=0;i<3;i++) trace.ObjectSummary(last,items[i].Id,tool,states[i]);
            trace.Finish(last,early?TrialStop.FocusLost:TrialStop.Manual);
            if(sequence) delayed.End(trace);
            trace.Export(output);
            if(early) cutoffs++;
            else if(restart) restarts++;
            else cases++;
        }
        delayed.Recover(640,128,64);
        Console.WriteLine("PASS 64 partial retries with nested notification and another same-step save");
        Console.WriteLine($"PASS {cutoffs} jaw interruptions with snapshots before and after feedback stop");
        Console.WriteLine($"PASS {restarts} jaw restarts without a change of contact IDs");
        Console.WriteLine($"PASS {cases} staggered jaw returns with new bindings and long gaps");
    }
}
