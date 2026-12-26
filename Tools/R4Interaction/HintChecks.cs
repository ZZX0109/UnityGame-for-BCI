using System;
using System.Linq;
using System.Collections.Generic;
using Neuralife.R4Interaction;

partial class Check
{
    static void Feedback(string[] args)
    {
        var trace=new Trace("test",17,"contact","Fake",.02,"fixture");
        var recorder=new HintObserver(trace,FeedbackMode.Fake,.02);
        var s=new PatchSample{Side=1,Id=22,Zone=2,Gap=0};
        for(int i=1;i<=25;i++) recorder.Observe(i,s);
        Expect(recorder.Fake.Received.Count==1,"single first contact");
        s.Gap=.002f; recorder.Observe(26,s);
        s.Gap=.0004f; recorder.Observe(27,s);
        Expect(recorder.Fake.Received.Count==1,"hysteresis");
        s.Held=true;
        for(int i=28;i<=50;i++) recorder.Observe(i,s);
        Expect(recorder.Fake.Received.Count==2,"stable once");
        s.Slip=.002f; recorder.Observe(51,s);
        s.Slip=.001f; recorder.Observe(52,s);
        s.Slip=.002f; recorder.Observe(53,s);
        Expect(recorder.Fake.Received.Count==3,"slip once");
        s.Held=false; s.Dropped=true; recorder.Observe(54,s);
        Expect(recorder.Fake.Received.Count==4,"drop");
        s.Dropped=false; s.Side=2; recorder.Observe(55,s); recorder.Observe(56,s);
        Expect(recorder.Fake.Received.Count==5 && recorder.Fake.Received.Last().BodyTarget=="right-hand","side");
        s.Zone=1; recorder.Observe(57,s); recorder.Observe(58,s);
        Expect(recorder.Fake.Received.Count==5,"per object cooldown");
        s.Id++; recorder.Observe(59,s); recorder.Observe(60,s);
        Expect(recorder.Fake.Received.Count==6,"object isolation");
        s.Gap=null; recorder.Observe(61,s);
        Expect(s.Proxy==null && recorder.Fake.Received.Count==6,"missing");
        recorder.Stop();
        s.Gap=0;
        recorder.Observe(90,s); recorder.Observe(91,s);
        Expect(recorder.Fake.Received.Count==6,"stopped");
        Expect(recorder.Recorder.Received.All(c=>c.DoseNormalized && c.Dose<=.45 && c.DoseUnit==null),"normalized");
        Expect(!new Measurement(MeasureSource.Simulated,"fixture","proxy",true,.5,1).Calibrated,"no calibration spoof");

        string first=null;
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        {
            var stream=new Trace(args.Length>1?args[1]:"test",81,"pair_fixture",mode.ToString(),.02,"fixture");
            var observer=new HintObserver(stream,mode,.02);
            var state=new Transfer();
            var spec=new ToolSpec(false);
            var clamp=new Clamp();
            var log=new List<string>();
            for(int tick=1;tick<=35;tick++)
            {
                var pair=new Pair{Left=310,Right=310,Gap=spec.Min,Distance=.03f,
                    Grip=new HandleGrip(2,17),Fresh=true,Pinching=tick<10,LeftDot=1,RightDot=1};
                int old=clamp.Target;
                clamp.Tick(pair,spec);
                bool held=clamp.Target!=0;
                if(old!=clamp.Target)
                {
                    var change=held?"clamp":"unclamp";
                    log.Add(tick+change);
                    stream.Event(tick,"T",change,2,310,301,true,Trace.Fields("left_tip",pair.Left,
                        "right_tip",pair.Right,"gap_mm",pair.Gap*1000,"handle_owner",2,"clamp_owner",clamp.Target,
                        "reason",clamp.Reason));
                }
                state.Step(new Observation{Fresh=true,Owner=held?3:0,Bound=held,Raised=tick>=5 && held,
                    Transported=tick>=8,Inside=tick>=8,IntendedRelease=tick>=10,
                    Still=tick>=12,Supported=tick>=12},16,kind=>{
                    stream.Event(tick,"O",kind,2,310,301,true);
                    log.Add(tick+kind);
                });
                var sample=new PatchSample{Side=2,Id=310,Tool=301,Zone=6,
                    Gap=tick<=10?0f:(float?)null,Held=held,Slip=tick==8?.002f:0};
                observer.Observe(tick,sample);
                log.Add($"{tick}/{pair.Pinching}/{pair.Gap}/{state.Owner}/{state.Scored}");
            }
            string output=string.Join(",",log);
            if(first==null) first=output;
            Expect(first==output && state.Scored,"feedback must not affect inputs, clamp, motion or score");
            Expect((observer.Fake.Received.Count>0)==(mode==FeedbackMode.Fake),"fake isolation");
            if(mode==FeedbackMode.Unsupported) Expect(observer.Receipt=="unsupported","optical fallback");
            if(args.Length>0) stream.Export(args[0]);
        }
    }
}
