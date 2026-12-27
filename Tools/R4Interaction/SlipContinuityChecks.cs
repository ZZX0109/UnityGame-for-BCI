using System;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    static void SlipHysteresis()
    {
        int cases=0;
        foreach(int hz in new[]{50,100})
        foreach(int side in new[]{1,2})
        foreach(var region in new[]{(0,0),(0,5),(301,6),(301,7),(302,6),(302,7)})
        foreach(string fault in new[]{"missing","nan","infinite","negative","twice","exit","release","drop","gap","invalid"})
        foreach(float recovery in new[]{.00079f,.0008f,.00179f,.0018f})
        {
            int resume=7+hz*180/1000;
            var log=new Trace("test",17,"hysteresis","Fake",1f/hz,"fixture");
            var hints=new HintObserver(log,FeedbackMode.Fake,1f/hz);
            bool shortLoss=fault=="missing" || fault=="nan" || fault=="infinite" || fault=="negative";
            var p=new PatchSample{Side=side,Id=region.Item1==0?101:310,Tool=region.Item1,
                                  Zone=region.Item2,Held=true,Gap=0};
            for(int t=1;t<resume;t++)
            {
                if(t==resume-2 && fault=="gap") continue;
                p.Slip=t<3?0:t==3?.0018f:.0008f;
                if(t==resume-2 && fault=="twice") p.Slip=null;
                p.Gap=t==resume-2 && fault=="invalid"?null:0f;
                if(t==resume-1)
                {
                    p.Slip=fault switch {"nan"=>float.NaN,"infinite"=>float.PositiveInfinity,
                        "negative"=>-.001f,"exit"=>.00079f,_=>(float?)null};
                    p.Held=fault!="release" && fault!="drop";
                    p.Dropped=fault=="drop";
                }
                var observed=hints.Observe(t,p);
                if(shortLoss && t==resume-1)
                    Expect(observed==PatchStatus.Held,"a missing sample cannot confirm or end a slide");
            }
            int before=hints.AcceptedCount;
            p.Slip=recovery; p.Held=true; p.Dropped=false;
            bool sliding=hints.Observe(resume,p)==PatchStatus.Sliding;
            bool onset=!shortLoss && recovery>=.0018f;
            int first=fault=="gap" || fault=="invalid"?1:0;
            Expect(sliding==(shortLoss?recovery>=.0008f:onset) && hints.AcceptedCount-before==first+(onset?1:0),
                   $"slip memory {fault} tool={p.Tool} zone={p.Zone} restored={recovery}");
            hints.Stop();
            cases++;
        }
        Console.WriteLine($"PASS {cases} short displacement losses, threshold and reset controls");
    }

    // One prop passes from thumb to middle finger to palm. The next
    // region confirms contact one tick before a renewed sample at the entry threshold.
    static void SlipContinuity(string path=null,string root=null)
    {
        SlipHysteresis();
        int cases=0, extra=0, missed=0, falseSlides=0, wrong=0;
        using var rows=new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        rows.WriteLine("source,hz,side,step_delta,order,mode,interruption,middle_requests,palm_requests");
        foreach(int hz in new[]{50,100})
        foreach(int side in new[]{1,2})
        foreach(int offset in new[]{-1,0,1})
        foreach(string order in new[]{"025","052","205","250","502","520"})
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        foreach(string fault in new[]{"intact","missing","nan","infinite","negative","twice","exit","contact"})
        {
            int delta=hz*180/1000+offset, middle=3+delta, palm=middle+delta;
            var log=new Trace("test",17,$"rotate-{fault}-{delta}",mode.ToString(),1f/hz,"fixture");
            var hints=new HintObserver(log,mode,1f/hz);
            bool restart=fault=="twice" || fault=="exit" || fault=="contact";
            bool enabled=mode==FeedbackMode.Fake || mode==FeedbackMode.Unsupported;
            int first=0, last=0;
            for(int t=1;t<=palm+4;t++)
            {
                hints.BeginStep(t,true,true);
                int before=hints.AcceptedCount;
                bool transfer=t==middle || t==palm;
                bool boundary=t==middle-1 || t==palm-1;
                float? slip=t<3?0:t==3 || transfer?.0018f:.0008f;
                if(boundary)
                    slip=fault switch {
                        "missing" or "twice"=>null, "nan"=>float.NaN, "infinite"=>float.PositiveInfinity,
                        "negative"=>-.001f, "exit"=>.00079f, _=>slip
                    };
                if(fault=="twice" && (t==middle-2 || t==palm-2)) slip=null;
                foreach(char digit in order)
                {
                    int zone=digit-'0';
                    bool old=t==middle-1 && zone==0 || t==palm-1 && zone==2;
                    bool seen=zone==0?t<middle+4:zone==2?t>=middle-2 && t<palm+4:t>=palm-2;
                    if(old && fault=="contact") seen=false;
                    var p=new PatchSample{Side=side,Id=101,Zone=zone,Gap=seen?0f:null,
                                          Held=seen,Slip=seen?slip:null};
                    var status=hints.Observe(t,p);
                    if(old && fault!="intact" && status==PatchStatus.Sliding) falseSlides++;
                }
                if(!transfer) continue;
                int sent=hints.AcceptedCount-before;
                if(t==middle) first=sent;
                else last=sent;
                bool cool=t==middle && offset<0;
                int expected=enabled && restart && !cool?1:0;
                extra+=Math.Max(0,sent-expected);
                missed+=Math.Max(0,expected-sent);
                string receipt=mode==FeedbackMode.Off?"silent":mode==FeedbackMode.Visual?"visual":
                    cool?"cooldown":!restart?"continuing":mode==FeedbackMode.Fake?"simulated":"unsupported";
                if(hints.Receipts[side-1]!=receipt || mode!=FeedbackMode.Off && hints.LastHint[side-1]!="slip  #101")
                    wrong++;
            }
            hints.Stop();
            rows.WriteLine($"synthetic,{hz},{side},{delta},{order},{mode},{fault},{first},{last}");
            if(root!=null && order=="025" && mode==FeedbackMode.Fake && side==1)
                log.Export(Path.Combine(root,"slip-continuity"));
            cases++;
        }
        if(path!=null) File.WriteAllText(path,rows.ToString());
        Expect(extra+missed+falseSlides+wrong==0,
               $"rotation cases={cases} excess={extra} missing={missed} invented={falseSlides} wrong receipts={wrong}");
        Console.WriteLine($"PASS {cases} three-region rotations across the slip cooldown");
    }
}
