using System;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    static void RegionTransition(string root)
    {
        int cases=0;
        foreach(int side in new[]{1,2})
        foreach(int tool in new[]{0,301,302})
        foreach(bool reverse in new[]{false,true})
        foreach(bool deep in new[]{false,true})
        foreach(int lost in new[]{13,14,15,16})
        {
            // The incoming region confirms first, slip and stable on steps
            // 14, 15 and 16. Vary which cue coincides with losing the anchor.
            int id=tool==0?101:310;
            var log=new Trace("test",17,"region-transition","Fake",.02f,"fixture");
            var hints=new HintObserver(log,FeedbackMode.Fake,.02f);
            for(int t=1;t<=16;t++)
            {
                hints.BeginStep(t,true,true);
                int before=hints.AcceptedCount;
                for(int j=0;j<2;j++)
                {
                    bool anchor=(j==0)!=reverse;
                    int zone=tool==0?(anchor?0:5):(anchor?6:7);
                    bool seen=anchor?t<lost:t>=13;
                    var sample=new PatchSample{Side=side,Id=id,Tool=tool,Zone=zone,
                        Gap=seen?0f:anchor && deep?-.003f:null,Held=seen,
                        Slip=seen && t>=(anchor?3:15)?.002f:null};
                    hints.Observe(t,sample);
                }
                if(t<14) continue;
                string reason=t==14?"first":t==15?"slip":"stable";
                string show=t==lost?"invalid":reason;
                string receipt=t==lost?"no_data":t<lost?"continuing":"simulated";
                Expect(hints.AcceptedCount-before==(t>lost?1:0) && hints.Receipts[side-1]==receipt &&
                       hints.LastHint[side-1]==show+"  #"+id,"region switch at "+lost+" misread on "+t);
            }
            hints.Stop();
            if(root!=null) log.Export(Path.Combine(root,"region-transition"));
            cases++;
        }
        Console.WriteLine($"PASS {cases} same-step region transitions");
    }

    // Both regions initially confirm a contact. The second then loses its
    // samples. Compare continuous support with a genuine break of both.
    static void RegionRecovery(string path=null,string root=null)
    {
        RegionTransition(root);
        using var rows=new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        rows.WriteLine("source,hz,step_delta,side,tool,anchor,returning,reverse,mode,continuous,sliding,requests,first,slip,stable");
        int cases=0, extra=0, missing=0, receipts=0;
        foreach(int hz in new[]{50,100})
        foreach(int offset in new[]{-1,0,1,6})
        foreach(int side in new[]{1,2})
        foreach(int tool in new[]{0,301,302})
        foreach(bool flip in new[]{false,true})
        foreach(bool reverse in new[]{false,true})
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        foreach(bool continuous in new[]{false,true})
        foreach(bool sliding in new[]{false,true})
        {
            int delta=hz*180/1000+offset, second=delta+2;
            int id=tool==0?101:310, low=tool==0?0:6, high=tool==0?5:7;
            int anchor=flip?high:low, returning=flip?low:high;
            double dt=1f/hz;
            var log=new Trace("test",17,$"regions-{hz}-{offset}-{continuous}-{sliding}",mode.ToString(),dt,"fixture");
            var hints=new HintObserver(log,mode,dt);
            bool enabled=mode==FeedbackMode.Fake || mode==FeedbackMode.Unsupported;
            bool request=enabled && !continuous && offset>=0;
            string expected=mode==FeedbackMode.Off?"":mode==FeedbackMode.Visual?"visual":
                offset<0?"cooldown":continuous?"continuing":mode==FeedbackMode.Fake?"simulated":"unsupported";
            string first="", slip="", stable="";
            int count=0;
            for(int tick=1;tick<=second+4;tick++)
            {
                hints.BeginStep(tick,true,true);
                int before=hints.AcceptedCount;
                for(int j=0;j<2;j++)
                {
                    int zone=(j==0)!=reverse?anchor:returning;
                    bool seen=tick<=5 || tick>=second-1 || continuous && zone==anchor;
                    bool moving=sliding && (tick>=3 && tick<=5 || tick>=second+1 || continuous && tick>=3);
                    // On recovery, motion at the supporting region continues.
                    // Give the returning region its own slip onset one step later.
                    var p=new PatchSample{Side=side,Id=id,Tool=tool,Zone=zone,Gap=seen?0f:null,
                        Held=seen,Slip=seen && moving && (zone==anchor || tick!=second)?.002f:null};
                    var status=hints.Observe(tick,p);
                    if(mode!=FeedbackMode.Off && zone==returning && tick==second-1)
                        Expect(status==PatchStatus.Pending,"recovery skipped the two-sample dwell");
                }
                if(tick<second) continue;
                count+=hints.AcceptedCount-before;
                if(mode==FeedbackMode.Off) continue;
                string receipt=hints.Receipts[side-1];
                if(tick==second) first=receipt;
                if(tick==second+1 && sliding) slip=receipt;
                if(tick==second+2) stable=receipt;
            }
            int wanted=request?(sliding?3:2):0;
            if(count>wanted) extra+=count-wanted;
            if(count<wanted) missing+=wanted-count;
            if(first!=expected || stable!=expected || sliding && slip!=expected) receipts++;
            rows.WriteLine($"synthetic,{hz},{delta},{side},{tool},{anchor},{returning},{reverse},{mode},{continuous},{sliding},{count},{first},{slip},{stable}");
            hints.Stop();
            if(root!=null && !flip && !reverse && side==1 && mode==FeedbackMode.Fake)
                log.Export(Path.Combine(root,"regions"));
            cases++;
        }
        if(path!=null) File.WriteAllText(path,rows.ToString());
        Expect(extra+missing+receipts==0,$"region cases={cases} excess requests={extra} missing={missing} wrong receipts={receipts}");
        Console.WriteLine($"PASS {cases} staggered region recoveries and true interruptions");
    }

    // Concurrency fixture only. These are patch observations, not claims
    // that the simulated hand can physically carry all five props.
    static void ConcurrentCues()
    {
        int cases=0;
        int[] order={0,1,2,3,4};
        void Permute(int start)
        {
            if(start<order.Length)
            {
                for(int i=start;i<order.Length;i++)
                {
                    (order[start],order[i])=(order[i],order[start]);
                    Permute(start+1);
                    (order[start],order[i])=(order[i],order[start]);
                }
                return;
            }
            foreach(int side in new[]{1,2})
            foreach(bool measured in new[]{false,true})
            foreach(bool stop in new[]{false,true})
            foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
            {
                var log=new Trace("test",17,"concurrent-cues",mode.ToString(),.02f,"fixture");
                var hints=new HintObserver(log,mode,.02f);
                int before=0, seq=0;
                for(int t=1;t<=4;t++)
                {
                    before=hints.AcceptedCount;
                    seq=log.Sequence;
                    bool lost=t==4 && stop;
                    if(!hints.BeginStep(t,!lost || side!=1,!lost || side!=2)) break;
                    foreach(int item in order)
                    {
                        if(item==4 && t<3) continue;
                        var p=new PatchSample{Side=side,Id=101+item,Zone=item,Gap=0,Held=item<4};
                        if(t==4)
                        {
                            p.Held=item==1;
                            p.Dropped=item==0;
                            if(item==0 && !measured || item==2) p.Gap=null;
                            if(item==1) p.Slip=.002f; // stability and slide onset together
                            if(item==3) p.Gap=.004f;
                        }
                        hints.Observe(t,p);
                    }
                }
                int requests=stop || mode==FeedbackMode.Off || mode==FeedbackMode.Visual?0:measured?4:3;
                int observations=mode==FeedbackMode.Off?0:stop?4:6;
                string summary=mode==FeedbackMode.Off?"—":stop?"invalid  #101":measured?"drop  #101":"slip  #102";
                string receipt=mode==FeedbackMode.Off?"silent":stop?"no_data":mode==FeedbackMode.Visual?"visual":
                               mode==FeedbackMode.Fake?"simulated":"unsupported";
                Expect(hints.LastHint[side-1]==summary && hints.Receipts[side-1]==receipt &&
                       hints.LastHint[2-side]=="—" && hints.AcceptedCount-before==requests &&
                       log.Sequence-seq==observations+2*requests,"concurrent cues changed with traversal order");
                hints.Stop();
                cases++;
            }
        }
        Permute(0);
        Expect(cases==3840,"incomplete concurrent cue matrix");
        Console.WriteLine($"PASS {cases} concurrent cue combinations across all 120 reading orders");
    }
}
