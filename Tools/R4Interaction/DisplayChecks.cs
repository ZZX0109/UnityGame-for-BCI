using Neuralife.R4Interaction;

partial class Check
{
    static void DisplayFeedback()
    {
        foreach(var mode in new[]{FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        foreach(int side in new[]{1,2})
        foreach(int zone in new[]{0,5,6,7})
        {
            var log=new Trace("test",17,"display",mode.ToString(),.02,"fixture");
            var observer=new HintObserver(log,mode,.02);
            var s=new PatchSample{Id=101,Side=side,Zone=zone,Held=true,Gap=.0005f};
            Expect(observer.Observe(1,s)==PatchStatus.Pending,"display awaits real contact dwell");
            Expect(observer.Observe(2,s)==PatchStatus.Held,"held after valid dwell");
            s.Gap=.0019f;
            Expect(observer.Observe(3,s)==PatchStatus.Held,"contact exit hysteresis");
            Expect(observer.Observe(4,s)==PatchStatus.Stable,"stable even outside entry gap");
            s.Slip=.0019f;
            Expect(observer.Observe(5,s)==PatchStatus.Sliding,"slide onset");
            int before=log.Sequence;
            s.Slip=.001f;
            Expect(observer.Observe(6,s)==PatchStatus.Sliding && log.Sequence==before,"no repeated slip cue");
            s.Slip=.0007f;
            Expect(observer.Observe(7,s)==PatchStatus.Stable,"sliding exit");
            s.Gap=.0026f;
            Expect(observer.Observe(8,s)==PatchStatus.Released,"single display release");
            Expect(observer.Observe(9,s)==PatchStatus.Separated,"display separation");
            s.Gap=0;
            observer.Observe(10,s); observer.Observe(11,s);
            s.Held=false; s.Dropped=true; s.Gap=null;
            Expect(observer.Observe(12,s)==PatchStatus.Drop && s.Proxy==null,"drop without invented intensity");
            Expect(observer.Observe(13,s)==PatchStatus.NoData,"unobserved after drop");
            s.Dropped=false;
            s.Gap=-.003f;
            int prior=log.Sequence, accepted=observer.AcceptedCount;
            Expect(observer.Observe(14,s)==PatchStatus.Penetrating && s.Proxy==null,"warn on deep penetration");
            Expect(log.Sequence==prior+1 && observer.LastHint[side-1]=="invalid  #101" &&
                observer.Receipts[side-1]=="no_data","deep contact after missing must update the warning");
            observer.Observe(15,s);
            observer.Observe(16,s);
            Expect(log.Sequence==prior+1,"one warning per uninterrupted deep contact");
            s.Gap=float.NegativeInfinity;
            Expect(observer.Observe(17,s)==PatchStatus.NoData && log.Sequence==prior+1,"nonfinite depth is missing");
            s.Gap=-.004f;
            observer.Observe(18,s);
            Expect(log.Sequence==prior+2 && observer.AcceptedCount==accepted,"new deep contact with no request");
            observer.Observe(20,s);
            Expect(log.Sequence==prior+3 && observer.AcceptedCount==accepted,"step gap ends a warning episode");
            s.Gap=-.002f;
            Expect(observer.Observe(21,s)==PatchStatus.Pending,"valid boundary restarts dwell");
            Expect(observer.Observe(22,s)==PatchStatus.Touch,"new contact requires two valid samples");
            observer.Stop();
            Expect(observer.Observe(23,s)==PatchStatus.NoData,"no display after stop");
        }
        foreach(bool reverse in new[]{false,true})
        {
            var a=new PatchSample{Id=101,Gap=0};
            var b=new PatchSample{Id=102,Gap=0};
            var view=new PatchDisplay();
            view.Include(reverse?b:a,PatchStatus.Touch);
            view.Include(reverse?a:b,PatchStatus.Touch);
            Expect(view.Multiple && !view.Sample.Valid && view.Sample.Id==0,"tie has no fabricated winner");
            view.Include(a,PatchStatus.Stable);
            Expect(!view.Multiple && view.Sample.Id==101,"stable beats ordinary touch");
            b.Gap=-.001f;
            view.Include(b,PatchStatus.Touch);
            Expect(view.Sample.Id==101,"incidental brush cannot hide active grip");
            view.Include(b,PatchStatus.Sliding);
            Expect(view.Sample.Id==102,"show active slip");
            a.Gap=-.003f;
            view.Include(a,PatchStatus.Penetrating);
            Expect(view.Sample.Id==101 && view.Sample.Proxy==null,"deep warning takes precedence");
        }
    }
}
