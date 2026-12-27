using System;
using System.Linq;
using System.Collections.Generic;
using Neuralife.R4Interaction;

partial class Check
{
    static void JawReceipts()
    {
        foreach(int hand in new[]{1,2})
        foreach(int tool in new[]{301,302})
        foreach(int live in new[]{6,7})
        foreach(bool reverse in new[]{false,true})
        foreach(bool bothHeld in new[]{false,true})
        foreach(bool bothVisible in new[]{false,true})
        {
            var log=new Trace("test",17,"jaw-receipts","Fake",.02,"fixture");
            var observer=new HintObserver(log,FeedbackMode.Fake,.02);
            for(int tick=1;tick<=3;tick++)
            for(int i=0;i<2;i++)
            {
                int zone=reverse?7-i:6+i;
                bool visible=tick<3?bothHeld || zone==live:bothVisible || zone==live;
                var patch=new PatchSample{Side=hand,Tool=tool,Id=310,Zone=zone,
                    Gap=visible?0f:(float?)null,Held=tick<3 && visible,Dropped=tick==3};
                var status=observer.Observe(tick,patch);
                if(tick==3)
                    Expect((status==PatchStatus.Drop)==(bothHeld || zone==live),
                           "jaw drop credited without prior hold");
            }
            Expect(observer.Fake.Received.Count==2 && observer.Receipts[hand-1]=="simulated" &&
                   observer.LastHint[hand-1]=="drop  #310" && observer.Receipts[2-hand]=="silent",
                   $"jaw receipt hidden by second tip live={live} bothHeld={bothHeld} bothVisible={bothVisible} reverse={reverse}");
            observer.Stop();
        }
    }

    static void Feedback(string[] args)
    {
        var trace=new Trace("test",17,"contact","Fake",.02,"fixture");
        var recorder=new HintObserver(trace,FeedbackMode.Fake,.02);
        var s=new PatchSample{Side=1,Id=22,Zone=2,Gap=0};
        for(int i=1;i<=25;i++) recorder.Observe(i,s);
        Expect(recorder.Fake.Received.Count==1,"single first contact");
        s.Gap=.002f; recorder.Observe(26,s);
        s.Gap=.0004f; recorder.Observe(27,s);
        Expect(recorder.Fake.Received.Count==1,"hysteresis");
        s.Held=true;
        for(int i=28;i<=50;i++) recorder.Observe(i,s);
        Expect(recorder.Fake.Received.Count==2,"stable once");
        s.Slip=.002f; recorder.Observe(51,s);
        s.Slip=.001f; recorder.Observe(52,s);
        s.Slip=.002f; recorder.Observe(53,s);
        Expect(recorder.Fake.Received.Count==3,"slip once");
        s.Held=false; s.Dropped=true; recorder.Observe(54,s);
        Expect(recorder.Fake.Received.Count==4,"drop");
        s.Dropped=false; s.Side=2; recorder.Observe(55,s); recorder.Observe(56,s);
        Expect(recorder.Fake.Received.Count==5 && recorder.Fake.Received.Last().BodyTarget=="right-hand","side");
        s.Zone=1; recorder.Observe(57,s); recorder.Observe(58,s);
        Expect(recorder.Fake.Received.Count==5,"per object cooldown");
        Expect(recorder.Receipts[1]=="cooldown","cooldown must not show an earlier simulated receipt");
        s.Id++; recorder.Observe(59,s); recorder.Observe(60,s);
        Expect(recorder.Fake.Received.Count==6,"object isolation");
        s.Gap=null; recorder.Observe(61,s);
        Expect(s.Proxy==null && recorder.Fake.Received.Count==6,"missing");
        Expect(recorder.Receipts[1]=="no_data","missing sample cannot inherit a receipt");
        recorder.Stop();
        s.Gap=0;
        recorder.Observe(90,s); recorder.Observe(91,s);
        Expect(recorder.Fake.Received.Count==6,"stopped");
        Expect(recorder.Recorder.Received.All(c=>c.DoseNormalized && c.Dose<=.45 && c.DoseUnit==null),"normalized");
        Expect(!new Measurement(MeasureSource.Simulated,"fixture","proxy",true,.5,1).Calibrated,"no calibration spoof");

        JawReceipts();
        FeedbackFaults();
        FeedbackWindow();
        var ordered=new HintObserver(new Trace("test",17,"delayed","Fake",.02),FeedbackMode.Fake,.02);
        var delayed=new PatchSample{Id=101,Side=1,Gap=0};
        ordered.Observe(20,delayed);
        ordered.Observe(21,delayed);
        delayed.Side=2;
        ordered.Observe(5,delayed);
        ordered.Observe(6,delayed);
        Expect(ordered.Fake.Received.Count==1,"an old second-hand stream cannot emit");
        ordered.Observe(21,delayed);
        ordered.Observe(22,delayed);
        Expect(ordered.Fake.Received.Count==2,"concurrent hands may share a current step");
        if(args.Length>0)
        {
            var cueLog=new Trace(args.Length>1?args[1]:"test",17,"cue_fixture","Fake",.02,"fixture");
            var cues=new HintObserver(cueLog,FeedbackMode.Fake,.02);
            var patch=new PatchSample{Side=1,Id=101,Gap=0,Held=true};
            for(int tick=1;tick<=2;tick++)
                for(int zone=0;zone<2;zone++) { patch.Zone=zone; cues.Observe(tick,patch); }
            patch.Gap=null; patch.Held=false; patch.Dropped=true;
            cues.Observe(3,patch);
            patch.Zone=0; patch.Gap=.006f; patch.Dropped=false;
            cues.Observe(3,patch);
            cueLog.Export(System.IO.Path.Combine(args[0],"decisions"));
        }
        string first=null;
        foreach(bool archived in new[]{false,true})
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        {
            var stream=new Trace(args.Length>1?args[1]:"test",81,"pair_fixture",mode.ToString(),.02,"fixture",archived?3:(int?)null);
            var observer=new HintObserver(stream,mode,.02);
            var state=new Transfer();
            var spec=new ToolSpec(false);
            var clamp=new Clamp();
            var log=new List<string>();
            var changes=new List<string>();
            for(int tick=1;tick<=35;tick++)
            {
                var pair=new Pair{HasTipBatch=true,Left=310,Right=310,Gap=spec.Min,Distance=.03f,
                    Grip=new HandleGrip(2,17),Fresh=true,Pinching=tick<10,LeftDot=1,RightDot=1};
                int old=clamp.Target;
                clamp.Tick(pair,spec);
                bool held=clamp.Target!=0;
                if(old!=clamp.Target)
                {
                    var change=held?"clamp":"unclamp";
                    log.Add(tick+change);
                    stream.Event(tick,"T",change,2,310,301,true,Trace.Fields("left_tip",pair.Left,
                        "right_tip",pair.Right,"gap_mm",pair.Gap*1000,"handle_owner",2,"clamp_owner",clamp.Target,
                        "reason",clamp.Reason));
                }
                changes.Clear();
                state.Step(new Observation{Fresh=true,ToolSide=2,Owner=held?3:0,Bound=held,Raised=tick>=5 && held,
                    Transported=tick>=8,Inside=tick>=8,IntendedRelease=tick>=10,
                    Depth=tick>=5 && tick<=7?.001f:(float?)null,Still=tick>=12,Supported=tick>=12},16,changes.Add);
                foreach(string kind in changes)
                {
                    stream.ObjectEvent(tick,kind,state,2,310,301,0,0,0);
                    log.Add(tick+kind);
                }
                var sample=new PatchSample{Side=2,Id=310,Tool=301,Zone=6,
                    Gap=tick<=10?0f:(float?)null,Held=held,Slip=tick==8?.002f:0};
                observer.Observe(tick,sample);
                if(tick==8 && mode==FeedbackMode.Unsupported)
                    Expect(observer.Receipts[1]=="unsupported","optical fallback");
                if(tick==8 && mode==FeedbackMode.Visual)
                    Expect(observer.Receipts[1]=="visual","visual cue has no command");
                log.Add($"{tick}/{pair.Pinching}/{pair.Gap}/{state.Owner}/{state.Scored}");
            }
            string output=string.Join(",",log);
            if(first==null) first=output;
            Expect(first==output && state.Scored,"feedback must not affect inputs, clamp, motion or score");
            Expect((observer.Fake.Received.Count>0)==(mode==FeedbackMode.Fake),"fake isolation");
            Expect(observer.Receipts[1]=="silent","release and off do not show an earlier receipt");
            if(archived)
            {
                observer.Stop();
                stream.Event(35,"T","reset",2,0,301,true,Trace.Fields("handle_owner",2,"gap_mm",spec.Max*1000));
                stream.ObjectSummary(35,301,301,new Transfer());
                stream.ObjectSummary(35,310,301,state);
                stream.ObjectSummary(35,311,301,new Transfer());
                stream.Finish(35,TrialStop.Manual);
            }
            if(args.Length>0) stream.Export(archived?System.IO.Path.Combine(args[0],"scored"):args[0]);
        }
    }

    static void FeedbackWindow()
    {
        foreach(var mode in new[]{FeedbackMode.Fake,FeedbackMode.Unsupported})
        {
            var trace=new Trace("test",17,"window",mode.ToString(),.02,"fixture",1);
            var observer=new HintObserver(trace,mode,.02);
            var sample=new PatchSample{Side=1,Id=101,Zone=0,Gap=0};
            for(int i=0;i<HintObserver.HistoryLimit;i++)
            {
                observer.Observe(12*i+1,sample);
                observer.Observe(12*i+2,sample);
            }
            int t=12*(HintObserver.HistoryLimit-1)+2;
            Expect(observer.AcceptedCount==HintObserver.HistoryLimit,"warm feedback history");
            string oldest=observer.Recorder.Received[0].CommandId;
            var other=sample; other.Side=2;
            observer.Observe(t+1,other);
            observer.Observe(t+2,other);
            Expect(observer.AcceptedCount==HintObserver.HistoryLimit+1 &&
                observer.Recorder.Received.Count==HintObserver.HistoryLimit &&
                observer.Recorder.Received[0].CommandId!=oldest,"rotate the oldest accepted command");
            Expect(observer.Fake.Received.Count==(mode==FeedbackMode.Fake?HintObserver.HistoryLimit:0),
                "no simulated receipt in unsupported mode");
            sample.Zone=1;
            observer.Observe(t+3,sample);
            observer.Observe(t+4,sample);
            Expect(observer.Receipts[0]=="cooldown" && observer.AcceptedCount==HintObserver.HistoryLimit+1,
                "batch boundary cannot reset the per-hand cooldown");
            int before=trace.Sequence;
            sample.Zone=2;
            observer.Observe(1,sample);
            observer.Observe(2,sample);
            Expect(trace.Sequence==before,"no replay after rotating the dispatcher");
            Expect(!observer.BeginStep(t,true,true) && !observer.BeginStep(t+5,true,true),
                "a reversed frame stops the observer");
            trace.ObjectSummary(t+5,101,0,new Transfer());
            trace.Finish(t+5,TrialStop.Manual);
            var closed=new HintObserver(trace,mode,.02);
            Expect(!closed.BeginStep(t+6,true,true),"never reopen archived feedback");
        }
    }

    static void FeedbackFaults()
    {
        var trace=new Trace("test",17,"feedback_faults","Fake",.02,"fixture");
        var observer=new HintObserver(trace,FeedbackMode.Fake,.02);
        var left=new PatchSample{Id=101,Zone=0,Side=1,Gap=0,Held=true};
        var right=left; right.Side=2; right.Zone=1;
        observer.Observe(1,left);
        observer.Observe(2,left);
        Expect(observer.Receipts[0]=="simulated" && observer.Receipts[1]=="silent","no cross-hand receipt");
        observer.Observe(2,right);
        observer.Observe(3,right);
        observer.Observe(3,left);
        int before=observer.Fake.Received.Count;
        Expect(!observer.BeginStep(4,true,false),"stop before the other hand's stable cue");
        observer.Observe(4,left);
        observer.Observe(4,right);
        Expect(observer.Fake.Received.Count==before && observer.LastHint[1]=="invalid  #101","no cue at tracking loss");
        Expect(!observer.BeginStep(5,true,true),"recovery cannot revive stopped observer");
        observer.Observe(5,left);
        Expect(observer.Fake.Received.Count==before,"no replay");

        var replacement=new HintObserver(trace,FeedbackMode.Fake,.02);
        int prior=trace.Sequence;
        replacement.Observe(5,left);
        replacement.Observe(6,left);
        Expect(replacement.Fake.Received.Count==0 && trace.Sequence==prior,
            "feedback must not restart by replacing a stopped observer on the same trial");

        trace=new Trace("test",17,"jaw_loss","Fake",.02,"fixture");
        observer=new HintObserver(trace,FeedbackMode.Fake,.02);
        var jaw=new PatchSample{Id=310,Tool=301,Side=2,Zone=6,Gap=0,Held=true};
        observer.Observe(6,jaw);
        observer.Observe(7,jaw);
        jaw.Gap=null; jaw.Held=false; jaw.Dropped=true;
        observer.Observe(8,jaw);
        Expect(observer.Receipts[1]=="no_data","unknown drop is never simulated");
        Expect(observer.LastHint[1]=="drop  #310" && observer.Fake.Received.Count==1,
            "missing jaw evidence records drop without synthetic intensity");
        jaw.Gap=.01f;
        observer.Observe(9,jaw);
        Expect(observer.Fake.Received.Count==1,"late contact cannot replay drop");
        jaw.Gap=-.004f;
        Expect(!jaw.Proxy.HasValue,"no proxy on excessive depth");

        observer.Stop();
        trace=new Trace("test",17,"jaw_gap","Fake",.02,"fixture");
        observer=new HintObserver(trace,FeedbackMode.Fake,.02);
        jaw=new PatchSample{Id=310,Tool=301,Side=1,Zone=6,Gap=0,Held=true};
        observer.Observe(1,jaw);
        observer.Observe(2,jaw);
        jaw.Gap=null; jaw.Held=false; jaw.Dropped=true;
        int anchor=trace.Sequence;
        Expect(observer.Observe(5,jaw)==PatchStatus.Drop && trace.Sequence==anchor+1 &&
               observer.LastHint[0]=="drop  #310" && observer.Receipts[0]=="no_data",
               "missing drop evidence after two skipped jaw samples");
        observer.Observe(5,jaw);
        observer.Observe(6,jaw);
        Expect(trace.Sequence==anchor+1 && observer.Fake.Received.Count==1,
               "replayed gap drop or stale command");
        observer.Stop();

        trace=new Trace("test",17,"slip_recovery","Fake",.02,"fixture");
        observer=new HintObserver(trace,FeedbackMode.Fake,.02);
        observer.Observe(10,left);
        observer.Observe(11,left);
        left.Slip=float.PositiveInfinity;
        observer.Observe(12,left);
        Expect(observer.Fake.Received.Count==1,"infinite slip is not sliding");
        left.Slip=.003f;
        observer.Observe(24,left);
        Expect(observer.Fake.Received.Count==1,"missing step invalidates contact and sliding latch");
        left.Slip=0;
        observer.Observe(25,left);
        Expect(observer.Fake.Received.Count==2,"new two-step contact after gap");
        left.Held=false;
        observer.Observe(26,left);
        int released=trace.Sequence;
        left.Gap=.005f;
        observer.Observe(27,left);
        Expect(observer.LastHint[0]=="release  #101" && trace.Sequence==released,"release emitted once");
    }
}
