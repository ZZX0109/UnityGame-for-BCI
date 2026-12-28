using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // A fresh touch must still earn both samples if the same patch returns
    // immediately, with no intervening step of visible separation.
    static void RestartBriefContact()
    {
        foreach(int side in new[]{1,2})
        foreach(int tool in new[]{0,301,302})
        foreach(int zone in tool==0?new[]{0,5}:new[]{6,7})
        {
            var trace=new Trace("test",17,"restart","Fake",.02,"fixture");
            var hints=new HintObserver(trace,FeedbackMode.Fake,.02);
            var p=new PatchSample{Side=side,Tool=tool,Id=tool==0?101:310,Zone=zone,Gap=0,Held=true};
            hints.Observe(1,p);
            p.Dropped=true;
            p.Held=false;
            hints.Observe(2,p);
            p.Dropped=false;
            p.Held=true;
            Expect(hints.Observe(3,p)==PatchStatus.Pending && hints.AcceptedCount==0,
                   "drop supplied the next binding's first dwell sample");
            Expect(hints.Observe(4,p)==PatchStatus.Held && hints.AcceptedCount==1,
                   "fresh two-sample contact was suppressed");
            hints.Stop();
        }
    }

    // B catches the cup for one step only. Its two regions may have had
    // zero, one or two confirmed contacts at the time it loses the cup.
    static void BriefHold(string[] args)
    {
        RestartBriefContact();
        if(args.Length==0) return;
        int cases=0, phantom=0, late=0, wrong=0;
        foreach(int a in new[]{1,2})
        foreach(bool reverse in new[]{false,true})
        foreach(bool skip in new[]{false,true})
        foreach(int warm in new[]{0,1,2})
        foreach(int hz in new[]{50,100})
        foreach(int offset in new[]{-1,0,1})
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        {
            int b=3-a, interval=hz*180/1000+offset, restored=2+interval, last=5+interval;
            var item=Item.Layout(2,17)[0];
            var cup=new Transfer();
            var edges=new List<string>();
            string layout=$"brief_{a}_{reverse}_{skip}_{warm}_{hz}_{offset}";
            var log=new Trace(args[1],17,layout,mode.ToString(),1f/hz,"fixture",1,0,new[]{item},new[]{cup},true);
            var hints=mode==FeedbackMode.Off?null:new HintObserver(log,mode,1f/hz);
            for(int t=1;t<=last;t++)
            {
                if(skip && t==8) continue;
                int hand=t==last?0:t==5?b:a;
                bool lost=t==5 || t==6 || t==last;
                var sample=new Observation{FixedStep=t,Owner=hand,Fresh=true,Depth=0,Bound=hand!=0,
                    Raised=hand!=0,IntendedRelease=t==7,PhysicalDrop=lost?HandDrop.Slip:HandDrop.None,X=.01f*t};
                edges.Clear();
                cup.Step(sample,item.SettleSteps,edges.Add);
                Expect(cup.Owner==hand && cup.Drops==(t<5?0:t==5?1:t<last?2:3) &&
                       cup.DroppedBy(b,false)==(t==6),"brief catch lost its departure");
                int? wait=!skip && t==8?7:(int?)null;
                int? gap=skip && t==9?7:(int?)null;
                Expect(cup.CancelledOpening==wait && cup.InterruptedOpening==gap && cup.HoldGapAfter==gap,
                       "skipped cancellation was counted as confirmed");
                foreach(string edge in edges) log.ObjectEvent(t,edge,cup,hand,item.Id,0,0,0,0);
                log.Motion(t,cup,item.Id,0,sample.X,0,0);
                if(hints==null) continue;
                hints.BeginStep(t,true,true);
                int before=hints.AcceptedCount;
                for(int j=0;j<2;j++)
                for(int k=0;k<2;k++)
                {
                    int side=reverse?2-j:1+j, region=reverse?1-k:k;
                    bool near=side==a?t<=5 || t>=restored-1:t==5 || t==6 || t==4 && region<warm;
                    var status=hints.Observe(t,new PatchSample{Side=side,Id=item.Id,Zone=5*region,
                        Held=side==hand,Dropped=cup.DroppedBy(side,false),Gap=near?0f:.004f});
                    if(side==b && t==6)
                    {
                        if((status==PatchStatus.Drop)!=(region<warm)) wrong++;
                        if(region>=warm && status==PatchStatus.Touch) phantom++;
                    }
                    if(side==b && t==7 && status==PatchStatus.Released) late++;
                }
                if(t==restored || t==restored+2 || t==last)
                {
                    string reason=t==last?"drop":t==restored?"first":"stable";
                    string result=mode==FeedbackMode.Visual?"visual":offset<0?"cooldown":
                        mode==FeedbackMode.Fake?"simulated":"unsupported";
                    Expect(hints.LastHint[a-1]==reason+"  #101" && hints.Receipts[a-1]==result &&
                        hints.AcceptedCount-before==(mode==FeedbackMode.Visual || offset<0?0:1),
                        "simultaneous region recovery changed the 180 ms boundary");
                }
            }
            hints?.Stop();
            log.ObjectSummary(last,item.Id,0,cup);
            log.Finish(last,TrialStop.Manual);
            log.Export(Path.Combine(args[0],"brief"));
            cases++;
        }
        Console.WriteLine($"Brief holds={cases} phantom touches={phantom} late releases={late} missing or false drops={wrong}");
        Expect(phantom==0 && late==0 && wrong==0,"loss completed an unconfirmed touch");
    }
}
