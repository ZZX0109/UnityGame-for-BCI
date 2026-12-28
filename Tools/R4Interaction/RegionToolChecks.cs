using System;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Synthetic observer inputs only. Switch one region's tool ID while
    // the other recovers. The desktop host normally has one tool per trial.
    static void RegionTools(string path=null,string root=null,string revision="test")
    {
        using var rows=new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        rows.WriteLine("source,side,hz,original_tool,incoming_tool,reverse,boundary_offset,switch_step,first_step,slip_step,stable_step,prior,requests,first_step_summary,slip_step_summary,stable_step_summary");
        int cases=0, extra=0, missing=0, summaries=0;
        foreach(int side in new[]{1,2})
        foreach(int hz in new[]{50,100})
        foreach(int original in new[]{301,302})
        foreach(bool different in new[]{false,true})
        foreach(bool reverse in new[]{false,true})
        foreach(int offset in new[]{-1,0,1})
        foreach(int shift in new[]{-1,0,1,2,3})
        foreach(bool together in new[]{false,true})
        foreach(string prior in new[]{"fresh","memory","gap"})
        {
            int next=original==301?302:301, incoming=different?next:original;
            int first=2+hz*180/1000+offset, change=first+shift;
            int stable=first+2, slip=together?stable:first+1;
            string layout=$"toolchange-{incoming}-{reverse}-{offset+1}-{change}-{slip}-{prior}";
            var log=new Trace(revision,17,layout,"Fake",1f/hz,"fixture");
            var hints=new HintObserver(log,FeedbackMode.Fake,1f/hz);
            int count=0;
            string firstReceipt="",slipReceipt="",stableReceipt="";
            for(int t=1;t<=stable;t++)
            {
                hints.BeginStep(t,true,true);
                int before=hints.AcceptedCount;
                for(int j=0;j<2;j++)
                {
                    bool anchor=(j==0)!=reverse;
                    if(anchor && t==change-1 && prior=="gap") continue;
                    bool visible=anchor?t<change:t>=first-1;
                    int tool=anchor?(t<change?original:next):incoming;
                    bool absent=anchor && t==change-1 && prior=="memory";
                    hints.Observe(t,new PatchSample{Side=side,Id=310,Tool=tool,Zone=anchor?6:7,
                        Gap=visible?0f:null,Held=visible,Slip=!visible || absent?null:
                            t>=(anchor?3:slip)?.002f:0f});
                }
                if(t<first) continue;
                int actual=hints.AcceptedCount-before;
                count+=actual;
                bool supported=!different && (t<change || t==change && prior!="gap");
                int cues=(t==first || t==stable?1:0)+(t==slip?1:0);
                bool slideReady=t==slip && t-3>=hz*180/1000;
                int ready=((t==first || t==stable) && offset>=0?1:0)+(slideReady?1:0);
                int expected=supported?0:ready;
                extra+=Math.Max(0,actual-expected);
                missing+=Math.Max(0,expected-actual);
                if(cues==0) continue;
                string receipt=expected>0?"simulated":ready<cues?"cooldown":"continuing";
                // At the early boundary a cooling stable cue outranks a
                // continuing slip, but a fresh slip request outranks both.
                bool showSlip=t==slip && !(receipt=="cooldown" && slideReady);
                string reason=t==first?"first":showSlip?"slip":"stable";
                string shown=hints.Receipts[side-1];
                if(shown!=receipt || hints.LastHint[side-1]!=reason+"  #310") summaries++;
                if(t==first) firstReceipt=shown;
                if(t==slip) slipReceipt=shown;
                if(t==stable) stableReceipt=shown;
            }
            hints.Stop();
            rows.WriteLine($"synthetic,{side},{hz},{original},{incoming},{reverse},{offset},{change},{first},{slip},{stable},{prior},{count},{firstReceipt},{slipReceipt},{stableReceipt}");
            if(root!=null && side==1 && hz==50 && original==301)
                log.Export(Path.Combine(root,"tool-change"));
            cases++;
        }
        if(path!=null) File.WriteAllText(path,rows.ToString());
        string result=$"tool transitions={cases} extra requests={extra} missing={missing} wrong summaries={summaries}";
        Expect(cases==2880 && extra+missing+summaries==0,result);
        Console.WriteLine("PASS "+result);
    }
}
