using System;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Region-level synthetic inputs. The desktop host can share a single
    // displacement across fingers, so these are observer tests only.
    static void SlipSupport(string root, string revision)
    {
        int cases=0;
        foreach(int side in new[]{1,2})
        foreach(int hz in new[]{50,100})
        foreach(int incoming in new[]{0,2,5})
        foreach(string order in new[]{"025","052","205","250","502","520"})
        foreach(string fault in new[]{"measured","lower","higher","both","fallback","expired"})
        foreach(bool lose in new[]{false,true})
        {
            int low=incoming==0?2:0, high=incoming==5?2:5;
            int end=3+hz*180/1000+2;
            string layout=$"support-{side}-{hz}-{incoming}-{order}-{fault}-{lose}";
            var trace=new Trace(revision,17,layout,"Fake",1f/hz,"fixture");
            var hints=new HintObserver(trace,FeedbackMode.Fake,1f/hz);
            for(int t=1;t<=end;t++)
            {
                hints.BeginStep(t,true,true);
                int before=hints.AcceptedCount;
                foreach(char digit in order)
                {
                    int zone=digit-'0';
                    bool arrives=zone==incoming;
                    bool visible=arrives?t>=end-2:!lose || t<end;
                    float? slip=arrives?(t==end?.0018f:0f):t<3?0f:t==3?.002f:.0008f;
                    if(!arrives)
                    {
                        // Alternate the missing region; a reading that
                        // recovered at the exit threshold still counts.
                        if(t==end-2 && (fault=="lower" && zone==high || fault=="higher" && zone==low ||
                            fault=="fallback" && zone==low || fault=="expired")) slip=null;
                        if(t==end-1 && (fault=="lower" && zone==low || fault=="higher" && zone==high ||
                            fault=="both" || fault=="fallback" || fault=="expired")) slip=null;
                    }
                    var p=new PatchSample{Side=side,Id=101,Zone=zone,Gap=visible?0f:null,
                                          Held=visible,Slip=visible?slip:null};
                    var status=hints.Observe(t,p);
                    if(arrives && t==end) Expect(status==PatchStatus.Sliding,"valid slip onset lost");
                }
                if(t==end)
                {
                    bool restart=fault=="expired";
                    Expect(hints.AcceptedCount-before==(restart?1:0) &&
                           hints.Receipts[side-1]==(restart?"simulated":lose?"no_data":"continuing"),
                           "support selection changed feedback "+layout);
                }
            }
            hints.Stop();
            if(root!=null) trace.Export(Path.Combine(root,"support"));
            cases++;
        }
        Console.WriteLine($"PASS {cases} alternating slip support and simultaneous loss controls");
    }
}
