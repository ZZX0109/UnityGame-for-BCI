using System;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Move 2.2 mm on the last approach step, then measure displacement
    // from the actual attachment. Repeat on the same hand and target.
    static void Regrip(string path=null)
    {
        using var rows=new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        rows.WriteLine("source,tool,hand,hz,mode,prior_sliding,free_at,contact_at,rejection,first_exit,grabs,approach_slips,warning_steps,held_slip_step,receipt,requests_at_onset,drops");
        int cases=0, falseSlips=0, missingOnsets=0, wrongReceipts=0, wrongSamples=0;
        foreach(bool fine in new[]{false,true})
        foreach(int hand in new[]{1,2})
        foreach(int hz in new[]{50,90,100})
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        foreach(bool prior in new[]{false,true})
        foreach(int freeAt in new[]{10,11,12})
        foreach(bool lost in new[]{false,true})
        {
            int tool=fine?302:301;
            double dt=1d/hz;
            var hints=new HintObserver(new Trace("test",17,"regrip",mode.ToString(),dt,"fixture"),mode,dt);
            var grip=new HandleGrip(hand,42);
            var spec=new ToolSpec(fine);
            var input=new JawControl();
            var clamp=new Clamp();
            var motion=new JawSlip();
            var trend=new SlipTrend();
            var jaws=new JawFeedback();
            var state=new Transfer();
            string refusal="", departure="", receipt="", warnings="", grabs="";
            int approaches=0, requests=0;
            int? onset=null;
            for(int step=1;step<=20;step++)
            {
                if(step==2 || step==7 || step==9 || step==13 || step==20)
                {
                    input.BeginGesture(hand);
                    Expect(input.TrySet(hand,step==7 || step==20?0:1),"regrip input rejected");
                    input.EndGesture();
                }
                bool fresh=clamp.ObserveInput(input,step,grip,true,false);
                int tip=step>=8 && step<=10?0:310;
                var pair=new Pair{Grip=grip,Fresh=fresh,HasTipBatch=true,Pinching=input.Pinching,
                    Left=tip,Right=tip,LeftDot=1,RightDot=1,Gap=spec.Min,Distance=spec.Span};
                bool occupied=step>=9 && step<freeAt;
                clamp.ObserveReservation(ref pair,310,occupied);
                float z=step switch {
                    4 or 15 => .0022f, 5 or 18 => .0033f, 6 => prior?.0043f:.0037f,
                    7 => lost?.0058f:.0033f, 16 => .0043f, 17 => .0047f,
                    19 => .0027f, 20 => .0058f, _ => 0
                };
                int old=clamp.Target;
                motion.Measure(step,old,ref pair,0,0,z);
                clamp.Tick(pair,spec);
                if(clamp.AwaitingOpen) input.Cancel();
                bool held=clamp.Target==310;
                bool attached=held && old==0;
                if(attached) grabs+=(grabs==""?"":"|")+step;
                if(step==7) departure=clamp.Reason;
                if(step==11) refusal=clamp.Reason;
                Expect(held==(step>=4 && step<=6 || step>=15 && step<=19) &&
                       (clamp.Released==310)==(step==7 && !lost),"unexpected possession or release");
                if(trend.Observe(step,(float)dt,clamp.Target,grip,old!=0?pair.Slip:0))
                    warnings+=(warnings==""?"":"|")+step;
                Expect(trend.Warning==(step==6 || step==17 || step==18),"stale or missing slip trend");
                state.Step(new Observation{FixedStep=step,Fresh=fresh,Owner=held?3:0,Bound=held || occupied,
                    ToolSide=hand,IntendedRelease=clamp.Released==310},16,_=>{});
                jaws.Begin(step,grip,fresh);
                hints.BeginStep(step,true,true);
                int before=hints.AcceptedCount;
                for(int zone=6;zone<=7;zone++)
                {
                    var p=jaws.Sample(hand,310,tool,zone,state,tip,.0001f,pair.SlipFor(310));
                    var status=hints.Observe(step,p);
                    if(attached)
                    {
                        Expect(pair.SlipFor(310)==.0022f,"lost approach displacement");
                        if(p.Slip.HasValue) wrongSamples++;
                        if(status==PatchStatus.Sliding) approaches++;
                    }
                    if(step==16 && status==PatchStatus.Sliding) onset=step;
                    if(step>=16 && mode!=FeedbackMode.Off)
                        Expect((status==PatchStatus.Sliding)==(step<=18),"slide hysteresis or hard loss");
                }
                if(step==16)
                {
                    receipt=hints.Receipts[hand-1];
                    requests=hints.AcceptedCount-before;
                    bool cool=prior && 10*dt<.18;
                    string expected=mode==FeedbackMode.Off?"silent":mode==FeedbackMode.Visual?"visual":
                                    cool?"cooldown":mode==FeedbackMode.Fake?"simulated":"unsupported";
                    if(receipt!=expected || requests!=(expected=="simulated" || expected=="unsupported"?1:0))
                        wrongReceipts++;
                    if((mode!=FeedbackMode.Off)!=onset.HasValue) missingOnsets++;
                }
            }
            Expect(grabs=="4|15" && warnings=="6|17" && refusal==(freeAt>11?"owned":"retry_pinch") &&
                   departure==(lost?"slip":"open") && state.Drops==(lost?2:1) && !state.Scored &&
                   hints.Receipts[2-hand]=="silent","incorrect regrip history");
            hints.Stop();
            rows.WriteLine($"synthetic,{tool},{hand},{hz},{mode},{prior},{freeAt},11,{refusal},{departure},{grabs},{approaches},{warnings},{onset},{receipt},{requests},{state.Drops}");
            falseSlips+=approaches;
            cases++;
        }
        Expect(falseSlips+missingOnsets+wrongReceipts+wrongSamples==0,
            $"regrips={cases} false jaw cues={falseSlips} missing onsets={missingOnsets} wrong receipts={wrongReceipts} invalid samples={wrongSamples}");
        if(path!=null) File.WriteAllText(path,rows.ToString());
        Console.WriteLine($"PASS {cases} same-target regrips, slip onset, cooldown and hard loss");
    }
}
