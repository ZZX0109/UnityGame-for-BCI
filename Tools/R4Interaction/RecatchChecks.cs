using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // One cup changes hands four times. Keep both palms near it so a
    // cancellation cannot get a free reset from a contact interruption.
    static void Recatch(string[] args)
    {
        if(args.Length==0) return;
        int cases=0;
        foreach(int first in new[]{1,2})
        foreach(bool reverse in new[]{false,true})
        foreach(bool delayed in new[]{false,true})
        foreach(int hz in new[]{50,100})
        foreach(int offset in new[]{-1,0,1})
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        {
            int other=3-first, boundary=hz*180/1000, third=5+boundary+offset, last=third+6;
            var items=new[]{Item.Layout(2,17)[0]};
            var states=new[]{new Transfer()};
            var cup=states[0];
            var edges=new List<string>();
            string layout=$"recatch_{first}_{reverse}_{delayed}_{hz}_{offset}";
            var log=new Trace(args[1],17,layout,mode.ToString(),1f/hz,"fixture",1,0,items,states,true);
            var hints=mode==FeedbackMode.Off?null:new HintObserver(log,mode,1f/hz);
            int[] sent={0,0,0};
            int losses=0;
            for(int t=1;t<=last;t++)
            {
                bool loss=t==5 || t==9 || t==third || t==third+3 || t==last;
                int hand=t==last || delayed && t==5?0:t<5?first:t<9?other:t<third?first:t<third+3?other:first;
                bool wait=t==7 || t==10;
                int prior=cup.Owner;
                var sample=new Observation{FixedStep=t,Fresh=true,Owner=hand,Bound=hand!=0,
                    Raised=hand!=0,IntendedRelease=wait,Depth=0,X=t*.011f,
                    PhysicalDrop=loss?HandDrop.Slip:HandDrop.None};
                edges.Clear();
                cup.Step(sample,items[0].SettleSteps,edges.Add);
                if(loss) losses++;
                Expect(cup.Owner==hand && cup.Drops==losses && cup.DroppedBy(first,false)==(prior==first && loss)
                    && cup.DroppedBy(other,false)==(prior==other && loss),"recatch lost its outgoing hand");
                Expect(cup.CancelledOpening==((t==8 || t==11)?t-1:(int?)null) &&
                    cup.OpeningSince==(wait?t:(int?)null),"recatch opening cancellation crossed holds");
                foreach(string edge in edges) log.ObjectEvent(t,edge,cup,hand,101,0,0,0,0);
                log.Motion(t,cup,101,0,sample.X,0,0);
                if(hints==null) continue;
                hints.BeginStep(t,true,true);
                int before=hints.AcceptedCount;
                for(int j=0;j<2;j++)
                {
                    int side=reverse?2-j:j+1;
                    for(int k=0;k<2;k++)
                    {
                        var status=hints.Observe(t,new PatchSample{Side=side,Id=101,Zone=reverse?5-5*k:5*k,
                            Gap=0,Held=side==hand,Dropped=cup.DroppedBy(side,false)});
                        Expect((status==PatchStatus.Drop)==(loss && side==prior) && status!=PatchStatus.Released,
                               "recatch misclassified a departure");
                    }
                }
                if(!loss) continue;
                bool request=mode!=FeedbackMode.Visual && (sent[prior]==0 || t-sent[prior]>=boundary);
                string result=mode==FeedbackMode.Visual?"visual":!request?"cooldown":
                    mode==FeedbackMode.Fake?"simulated":"unsupported";
                Expect(hints.LastHint[prior-1]=="drop  #101" && hints.Receipts[prior-1]==result &&
                       hints.AcceptedCount-before==(request?1:0),"recatch advanced or reset the cooldown");
                if(request) sent[prior]=t;
            }
            hints?.Stop();
            log.ObjectSummary(last,items[0].Id,0,cup);
            log.Finish(last,TrialStop.Manual);
            log.Export(Path.Combine(args[0],"recatch"));
            cases++;
        }
        Console.WriteLine($"PASS {cases} repeated catches with cancellations and cooldown boundaries");
    }
}
