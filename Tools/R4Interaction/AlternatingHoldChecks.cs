using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Three one-step catches alternate with sustained holds of the same cup.
    // On the middle departure either, both or neither patch may be missing.
    static void AlternatingHolds(string[] args)
    {
        if(args.Length==0) return;
        int cases=0;
        foreach(int a in new[]{1,2})
        foreach(bool reverse in new[]{false,true})
        foreach(int missing in new[]{0,1,2,3})
        foreach(int hz in new[]{50,100})
        foreach(int offset in new[]{-1,0,1})
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        {
            int b=3-a, middle=5+hz*180/1000+offset, third=middle+5, last=third+3;
            var item=Item.Layout(2,17)[0];
            var cup=new Transfer();
            var edges=new List<string>();
            string layout=$"alternating_{a}_{reverse}_{missing}_{hz}_{offset}";
            var log=new Trace(args[1],17,layout,mode.ToString(),1f/hz,"fixture",1,0,new[]{item},new[]{cup},true);
            var hints=mode==FeedbackMode.Off?null:new HintObserver(log,mode,1f/hz);
            int sent=-hz, losses=0;
            for(int t=1;t<=last;t++)
            {
                bool catchStep=t==5 || t==middle || t==third;
                bool returnStep=t==6 || t==middle+1 || t==third+1;
                bool wait=t==7 || t==middle+2 || t==third+2;
                bool cancel=t==8 || t==middle+3 || t==last;
                int hand=catchStep?b:a;
                var sample=new Observation{FixedStep=t,Owner=hand,Fresh=true,Depth=0,Bound=true,Raised=true,
                    IntendedRelease=wait,PhysicalDrop=catchStep || returnStep?HandDrop.Slip:HandDrop.None,X=.01f*t};
                edges.Clear();
                cup.Step(sample,item.SettleSteps,edges.Add);
                if(catchStep || returnStep) losses++;
                Expect(cup.Owner==hand && cup.Drops==losses && cup.DroppedBy(a,false)==catchStep &&
                    cup.DroppedBy(b,false)==returnStep && cup.CancelledOpening==(cancel?t-1:(int?)null),
                    "loss or cancellation assigned to another hold");
                foreach(string edge in edges) log.ObjectEvent(t,edge,cup,hand,item.Id,0,0,0,0);
                log.Motion(t,cup,item.Id,0,sample.X,0,0);
                if(hints==null) continue;
                hints.BeginStep(t,true,true);
                int before=hints.AcceptedCount;
                for(int j=0;j<2;j++)
                for(int k=0;k<2;k++)
                {
                    int side=reverse?2-j:1+j, region=reverse?1-k:k;
                    bool absent=side==a && t==middle && (missing & (1<<region))!=0;
                    var status=hints.Observe(t,new PatchSample{Side=side,Id=item.Id,Zone=5*region,
                        Held=side==hand,Dropped=cup.DroppedBy(side,false),Slip=t==last && side==a?.002f:null,
                        Gap=absent?null:side==a || catchStep || returnStep?0f:.004f});
                    Expect((status==PatchStatus.Drop)==(side==a && catchStep) && status!=PatchStatus.Released,
                        "a brief hand or missing region created a release");
                }
                if(catchStep)
                {
                    bool empty=t==middle && missing==3;
                    bool request=!empty && mode!=FeedbackMode.Visual && (t-sent)*1000>=180*hz;
                    string result=empty?"no_data":mode==FeedbackMode.Visual?"visual":!request?"cooldown":
                        mode==FeedbackMode.Fake?"simulated":"unsupported";
                    Expect(hints.Receipts[a-1]==result && hints.LastHint[a-1]=="drop  #101" &&
                        hints.AcceptedCount-before==(request?1:0),"missing region displaced a measured drop or reset cooldown");
                    if(request) sent=t;
                }
                if(t==last) Expect(hints.LastHint[a-1]=="slip  #101","stable hid concurrent slip");
            }
            hints?.Stop();
            log.ObjectSummary(last,item.Id,0,cup);
            log.Finish(last,TrialStop.Manual);
            log.Export(Path.Combine(args[0],"alternating"));
            cases++;
        }
        Console.WriteLine($"PASS {cases} alternating holds with missing patches at cooldown");
    }
}
