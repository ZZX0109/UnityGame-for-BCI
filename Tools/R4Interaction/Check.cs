using System;
using System.Linq;
using System.Collections.Generic;
using Neuralife.R4Interaction;

partial class Check
{
    static int count;
    static void Expect(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        count++;
    }
    static void Refuses(Action action)
    {
        try { action(); }
        catch(ArgumentException) { count++; return; }
        throw new Exception("duplicate registration accepted");
    }
    static int Pick(Evidence[] samples,int held=0)
    {
        var gate=new Arbiter();
        for (int step=1;step<=2;step++)
            Expect(gate.Choose(step,samples,held)==(held==0?0:held),"premature acquisition");
        return gate.Choose(3,samples,held);
    }
    static void Objects()
    {
        Contention();
        var depth=new Transfer();
        foreach(float? reading in new float?[]{null,float.NaN,float.PositiveInfinity,float.NegativeInfinity,-.003f})
        {
            depth.Step(new Observation{Depth=reading},2,_=>{});
            Expect(depth.Peak==null && depth.MeasuredPenetrationSteps==null,"unknown penetration must remain absent");
        }
        depth.Step(new Observation{Depth=0},2,_=>{});
        Expect(depth.Peak==0 && depth.MeasuredPenetrationSteps==0,"verified clearance must preserve measured zero");
        var cup=Item.Layout(2,17)[0];
        Expect(!cup.AllowsGrip(3) && cup.AllowsGrip(15),"wrap policy");
        Expect(!new Item(1,Form.Eraser,0,0,true).AllowsGrip(31),"instrument-only small target");
        var reg=new Registry();
        var rb=new object();
        reg.Add(1,rb,"cup","handle");
        Refuses(()=>reg.Add(1,new object(),"b"));
        Refuses(()=>reg.Add(2,rb,"b"));
        Refuses(()=>reg.Add(2,new object(),"handle"));
        Refuses(()=>reg.Add(2,new object(),"a","a"));
        foreach(int seed in new[]{17,81})
        foreach(int size in new[]{2,6,12})
        foreach(int target in new[]{101,102})
        {
            var layout=Item.Layout(size,seed);
            var samples=layout.Select(x=>new Evidence{Id=x.Id,Fresh=true,Mask=x.Id==target?31:3}).ToArray();
            var r=new Random(seed);
            foreach(var order in new[]{samples,samples.Reverse().ToArray(),samples.OrderBy(_=>r.Next()).ToArray()})
                Expect(Pick(order)==target,"selection must be invariant");
            Expect(Pick(samples,target==101?102:101)!=target,"brush switch");
            var events=new List<string>();
            var state=new Transfer();
            var sample=new Observation{Fresh=true,Owner=target-100,Bound=true,Touch=true};
            state.Step(sample,20,events.Add);
            sample.Raised=true;
            state.Step(sample,20,events.Add);
            sample.X=.125f; sample.Inside=true;
            state.Step(sample,20,events.Add);
            sample.IntendedRelease=true; sample.Bound=false; sample.Owner=0;
            for(int i=0;i<45;i++) state.Step(sample,20,events.Add);
            Expect(!state.Scored,"air release");
            sample.Still=sample.Supported=true;
            for(int i=0;i<19;i++) state.Step(sample,20,events.Add);
            Expect(!state.Scored,"early settle");
            sample.Still=false;
            state.Step(sample,20,events.Add);
            sample.Still=true;
            for(int i=0;i<40;i++) state.Step(sample,20,events.Add);
            Expect(string.Join(",",events)=="touch,grab,lift,release,placed","placement sequence");
        }
        var e=new Evidence{Id=8,Mask=3,Fresh=true};
        var other=e; other.Id=1;
        Expect(Pick(new[]{e,other})==0,"equal support");
        Expect(Pick(Array.Empty<Evidence>())==0,"empty");
        e.Mask=2; Expect(Pick(new[]{e})==0,"one-sided");
        e.Mask=3; e.Gap=-.0021f; Expect(Pick(new[]{e})==0,"deep");
        e.Gap=0; e.Fresh=false; Expect(Pick(new[]{e})==0,"stale");
        e.Fresh=true; e.RelativeStep=.01f; Expect(Pick(new[]{e})==0,"slip");
        e.RelativeStep=0; e.Blocked=true; Expect(Pick(new[]{e})==0,"tool owned");
        var gate=new Arbiter();
        e.Blocked=false;
        gate.Choose(1,new[]{e},0);
        gate.Choose(2,new[]{e},0);
        Expect(gate.Choose(4,new[]{e},0)==0,"missing step resets dwell");
        var brush=new Arbiter();
        for(int step=1;step<=4;step++)
            Expect(brush.Choose(step,new[]{e,other},e.Id)==e.Id,"keep the current owner");
        Expect(brush.Choose(5,new[]{other},0)==0,"brush must not preload next acquisition");
        Expect(brush.Choose(6,new[]{other},0)==0,"fresh dwell after brush");
        Expect(brush.Choose(7,new[]{other},0)==other.Id,"new acquisition after release");
        Expect(brush.Choose(7,new[]{other},0)==0 && brush.Reason=="stale_step","duplicate sample");
        Expect(brush.Choose(6,new[]{other},0)==0,"old sample");
        Expect(brush.Choose(8,new[]{other},e.Id)==0 && brush.Reason=="lost_support","no fallback");
        var log=new List<string>();
        var exchange=new Transfer();
        exchange.Step(new Observation{Bound=true,Fresh=true,Owner=1},10,log.Add);
        exchange.Step(new Observation{Bound=true,Fresh=true,Owner=2},10,log.Add);
        Expect(exchange.Owner==2 && exchange.Drops==0 && string.Join("/",log)=="grab/release/grab","handoff");
        log.Clear();
        var t=new Transfer();
        t.Step(new Observation{Touch=true,Moving=true},3,log.Add);
        Expect(log.SequenceEqual(new[]{"touch","push"}),"push");
        foreach(var reason in new[]{"lost","slip","roll","reset"})
        {
            t=new Transfer();
            var obs=new Observation{Fresh=true,Bound=true,Owner=1,Raised=true};
            t.Step(obs,3,log.Add);
            obs.Z=.05f;
            t.Step(obs,3,log.Add);
            obs.Bound=false; obs.Owner=0; obs.Inside=true; obs.Supported=obs.Still=true;
            obs.IntendedRelease=reason!="slip"; obs.Fresh=reason!="lost";
            t.Step(obs,3,log.Add);
            if(reason=="reset") t=new Transfer();
            if(reason=="roll") { obs.Inside=false; t.Step(obs,3,log.Add); obs.Inside=true; }
            for(int i=0;i<6;i++) t.Step(obs,3,log.Add);
            Expect(!t.Scored,reason);
        }
    }
    static void Main(string[] args)
    {
        if(args.Length>0 && args[0]=="--rejection-probe")
        {
            RejectionProbe(16384,args.Length>1?args[1]:null);
            return;
        }
        if(args.Length>0 && args[0]=="--retry-probe")
        {
            RetryProbe(32768,512,args.Length>1?args[1]:null);
            return;
        }
        if(args.Length>0 && args[0]=="--feedback-probe")
        {
            FeedbackProbe(32768,args.Length>1?args[1]:null);
            return;
        }
        if(args.Length>0 && args[0]=="--trace-probe")
        {
            TraceProbe(32768,args.Length>1?args[1]:null);
            return;
        }
        if(args.Length>0 && args[0]=="--region-tools")
        {
            RegionTools(args[1]);
            return;
        }
        if(args.Length>0 && args[0]=="--support-demo")
        {
            SlipSupport(args[1],"synthetic-support-demo");
            return;
        }
        if(args.Length>0 && args[0]=="--slip-continuity")
        {
            SlipContinuity(args[1]);
            return;
        }
        if(args.Length>0 && args[0]=="--regions")
        {
            ConcurrentCues();
            RegionRecovery(args[1]);
            return;
        }
        if(args.Length>0 && args[0]=="--multi-contact")
        {
            MultiContact(args[1]);
            return;
        }
        if(args.Length>0 && args[0]=="--cooldown")
        {
            Cooldown(args[1]);
            return;
        }
        if(args.Length>0 && args[0]=="--regrip")
        {
            Regrip(args[1]);
            return;
        }
        if(args.Length>0 && args[0]=="--staggered")
        {
            Staggered(args[1]);
            return;
        }
        if(args.Length>0 && args[0]=="--jaw-gap-demo")
        {
            JawGaps(args[1],"synthetic-jaw-gap-demo",true);
            return;
        }
        if(args.Length>0 && args[0]=="--jaw-demo")
        {
            JawExchanges(args[1],"synthetic-jaw-demo",true);
            return;
        }
        if(args.Length>0 && args[0]=="--swap-demo")
        {
            RepeatedExchanges(args[1],"synthetic-swap-demo",true);
            return;
        }
        if(args.Length>0 && args[0]=="--gap-demo")
        {
            OpeningGaps(args[1],"synthetic-gap-demo",true);
            return;
        }
        if(args.Length>0 && args[0]=="--concurrent-demo")
        {
            ConcurrentHolds(args[1],"synthetic-concurrent-demo",true);
            return;
        }
        if(args.Length>0 && args[0]=="--exchange-demo")
        {
            StudyExchanges(args[1],"synthetic-exchange-demo");
            return;
        }
        if(args.Length>0 && args[0]=="--study-demo")
        {
            StudyBatch(args[1],"synthetic-study-demo");
            return;
        }
        if(args.Length>0 && (args[0]=="--stress" || args[0]=="--stress-claims" || args[0]=="--stress-rapid"))
        {
            Stress(int.Parse(args[1]),int.Parse(args[2]),args.Length>3?args[3]:null,
                   claims:args[0]=="--stress-claims",rapid:args[0]=="--stress-rapid");
            return;
        }
        if(args.Length>0 && args[0]=="--replay")
        {
            string error=Replay(args[3],bool.Parse(args[1]),int.Parse(args[2]));
            if(error!=null) throw new Exception(error);
            Console.WriteLine("PASS replay");
            return;
        }
        Stress(1710,2048);
        Stress(1348,2048,claims:true);
        Stress(1406,2048,rapid:true);
        SlipChecks(args);
        TargetSlip();
        Regrip();
        Cooldown(root:args.Length>0?args[0]:null);
        MultiContact(root:args.Length>0?args[0]:null);
        ConcurrentCues();
        RegionTools(root:args.Length>0?args[0]:null,revision:args.Length>1?args[1]:"test");
        SlipSupport(args.Length>0?args[0]:null,args.Length>1?args[1]:"test");
        SlipContinuity(root:args.Length>0?args[0]:null);
        RegionRecovery(root:args.Length>0?args[0]:null);
        Objects();
        RepeatPlacements();
        Continuity();
        Handoffs(args);
        Archives(args);
        Tools();
        Feedback(args);
        DisplayFeedback();
        TipSamples();
        JawInput();
        RapidJawChecks();
        Recovery();
        Staggered(args.Length>0?System.IO.Path.Combine(args[0],"staggered.csv"):null);
        Departures(args);
        ReleaseDelays(args);
        Detachments(args);
        JawLoss(args);
        PlateTrials(args);
        SettlementTrials(args);
        FrameTrials(args);
        FeedbackStops(args);
        ExitFeedback(args);
        DoubleLoss(args);
        Recatch(args);
        BriefHold(args);
        AlternatingHolds(args);
        JawCatch(args);
        JawReturn(args);
        DenseAttempts(args);
        DesktopBoxes();
        LayoutProbe();
        if(args.Length>0)
        {
            StudyBatch(System.IO.Path.Combine(args[0],"study"),args[1]);
            StudyExchanges(System.IO.Path.Combine(args[0],"cross"),args[1]);
            ConcurrentHolds(System.IO.Path.Combine(args[0],"concurrent"),args[1]);
            OpeningGaps(System.IO.Path.Combine(args[0],"gaps"),args[1]);
            RepeatedExchanges(System.IO.Path.Combine(args[0],"swaps"),args[1]);
            JawExchanges(System.IO.Path.Combine(args[0],"jaw-exchanges"),args[1]);
            JawGaps(System.IO.Path.Combine(args[0],"jaw-gaps"),args[1]);
            AlternatingTips(System.IO.Path.Combine(args[0],"alternating"),args[1]);
            RejectionProbe(256,System.IO.Path.Combine(args[0],"refusals"));
            RetryProbe(1024,128,System.IO.Path.Combine(args[0],"retry-probe"));
            TraceProbe(512,System.IO.Path.Combine(args[0],"contact-probe"));
            FeedbackProbe(4096,System.IO.Path.Combine(args[0],"feedback-probe"));
        }
        Console.WriteLine("PASS "+count+" assertions");
    }
}
