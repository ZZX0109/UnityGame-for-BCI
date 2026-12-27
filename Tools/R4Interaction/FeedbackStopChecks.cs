using System;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    static void FeedbackStops(string[] args)
    {
        if(args.Length==0) return;
        var root=Path.Combine(args[0],"stops");
        var items=Item.Layout(2,17);
        foreach(var mode in new[]{FeedbackMode.Fake,FeedbackMode.Unsupported,FeedbackMode.Visual})
        foreach(FeedbackStop reason in Enum.GetValues(typeof(FeedbackStop)))
        {
            var states=new[]{new Transfer(),new Transfer()};
            var trace=new Trace(args.Length>1?args[1]:"test",17,"stop-"+reason,mode.ToString(),.02,"fixture",2,0,items,states);
            var observer=new HintObserver(trace,mode,.02);
            var sample=new PatchSample{Side=1,Zone=0,Gap=0,Id=101};
            void Frame(int step)
            {
                foreach(var state in states)
                    state.Step(new Observation{FixedStep=step,Fresh=true},20,_=>{});
            }
            for(int step=1;step<=2;step++)
            {
                Frame(step);
                Expect(observer.BeginStep(step,true,true),"start live observation");
                for(int side=1;side<=2;side++)
                {
                    sample.Side=side;
                    observer.Observe(step,sample);
                }
            }
            Expect(observer.Fake.Received.Count==(mode==FeedbackMode.Fake?2:0),"independent initial cues");
            trace.Snapshot(root,2);
            var parallel=new HintObserver(trace,mode,.02);
            Expect(!parallel.BeginStep(2,true,true),"observer replacement cannot reset cooldown");
            Frame(3);
            if(reason==FeedbackStop.StaleFrame)
                Expect(!observer.BeginStep(1,true,true),"reverse clock");
            else if(reason==FeedbackStop.TrackingLeft || reason==FeedbackStop.TrackingRight || reason==FeedbackStop.TrackingBoth)
                Expect(!observer.BeginStep(3,reason==FeedbackStop.TrackingRight,reason==FeedbackStop.TrackingLeft),
                    "tracking interruption stops observation");
            else
            {
                Expect(observer.BeginStep(3,true,true),"frame before stop");
                observer.Stop(reason);
            }
            int frozen=trace.Sequence;
            observer.Stop();
            Frame(4);
            var replacement=new HintObserver(trace,mode,.02);
            foreach(var stopped in new[]{parallel,observer,replacement})
            {
                Expect(!stopped.BeginStep(4,true,true),"stop survives fresh input");
                Expect(stopped.Observe(4,sample)==PatchStatus.NoData,"blocked contact");
                stopped.Observe(5,sample);
            }
            Expect(trace.Sequence==frozen && replacement.AcceptedCount==0,"no prompt replay after stop");
            trace.Snapshot(root,4);
            for(int i=0;i<2;i++) trace.ObjectSummary(4,items[i].Id,0,states[i]);
            trace.Finish(4,TrialStop.Manual);
            trace.Export(root);

            var next=new Trace("test",17,"fresh-trial",mode.ToString(),.02,"fixture");
            var resumed=new HintObserver(next,mode,.02);
            Expect(next.Id!=trace.Id && resumed.Observe(1,sample)==PatchStatus.Pending,"new trial needs dwell");
            Expect(resumed.Observe(2,sample)==PatchStatus.Touch,"second fresh sample confirms contact");
            Expect(resumed.Fake.Received.Count==(mode==FeedbackMode.Fake?1:0),"fresh feedback only");
            resumed.Stop();
        }
    }
}
