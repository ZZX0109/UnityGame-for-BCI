using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    static void JawLoss(string[] args)
    {
        foreach(int side in new[]{1,2})
        foreach(bool fine in new[]{false,true})
        foreach(string scenario in new[]{"switch","rebind","abandon","broken","open","hand_open"})
        {
            int tool=fine?302:301;
            var spec=new ToolSpec(fine);
            var log=new Trace(args.Length>1?args[1]:"test",17,"jaw-"+scenario,"Fake",.02,"fixture",2,tool);
            var observer=new HintObserver(log,FeedbackMode.Fake,.02);
            var clamp=new Clamp();
            var input=new JawControl();
            var route=new JawFeedback();
            var target=new Transfer();
            var plate=new PlateRoute();
            var changes=new List<string>();
            var grip=new HandleGrip(side,42);
            var pair=new Pair{HasTipBatch=true,Grip=grip,Left=310,Right=310,Gap=spec.Min,Distance=spec.Span,
                LeftDot=1,RightDot=1,Fresh=true};
            bool changed=scenario=="switch" || scenario=="rebind" || scenario=="abandon";
            int before=0;
            for(int tick=1;tick<=8;tick++)
            {
                void Edge(string name,int obj,int actor,bool valid,string reason) =>
                    log.ToolEvent(tick,name,actor,obj,tool,valid,pair,clamp.Target,reason);
                if(tick==1) Edge("tool_grab",0,side,true,"grip");
                if(tick==2 || tick==7)
                {
                    input.BeginGesture(side);
                    Expect(input.TrySet(side,tick==2?1:0),"slider owned by original holder");
                }
                if(tick==7)
                {
                    before=observer.Fake.Received.Count;
                    Expect(clamp.Target==310 && before>0,"fixture held by jaws before transition");
                    pair.Broken=scenario=="broken";
                    pair.HandleOpening=scenario=="hand_open";
                    if(changed)
                    {
                        pair.Grip=scenario=="abandon"?default:new HandleGrip(scenario=="switch"?3-side:side,43);
                        Edge("tool_release",0,side,true,"release");
                        if(pair.Grip.Valid) Edge("tool_grab",0,pair.Grip.Side,true,"grip");
                    }
                }
                clamp.ObserveInput(input,tick,pair.Grip,pair.Fresh,pair.HandleOpening);
                pair.Pinching=input.Pinching;
                int prior=clamp.Target;
                clamp.Tick(pair,spec);
                if(clamp.AwaitingOpen) input.Cancel();
                if(prior==0 && clamp.Target!=0) Edge("clamp",310,side,true,"opposed");
                if(prior!=0 && clamp.Target==0)
                    Edge(clamp.Released==310?"unclamp":"lost",310,side,clamp.Released==310,clamp.Reason);
                changes.Clear();
                bool clamped=clamp.Target==310;
                target.Step(new Observation{Fresh=true,Bound=clamped,Owner=clamped?3:0,ToolSide=pair.Grip.Side,
                    IntendedRelease=clamp.Released==310},16,changes.Add);
                foreach(var kind in changes) log.ObjectEvent(tick,kind,target,pair.Grip.Side,310,tool,0,0,0,plate);
                route.Begin(tick,pair.Grip,pair.Fresh && !pair.HandleOpening);
                for(int hand=1;hand<=2;hand++)
                for(int zone=6;zone<=7;zone++)
                {
                    var sample=route.Sample(hand,310,tool,zone,target,310,.0001f,0);
                    Expect(sample.Dropped==(tick==7 && hand==side && scenario!="open"),"loss attributed once to former holder");
                    if(tick==7 && changed || tick==8 && scenario=="abandon" || pair.HandleOpening)
                        Expect(!sample.Valid && !sample.Proxy.HasValue,"unheld/rebound tool must not transfer contact");
                    observer.Observe(tick,sample);
                }
                if(tick==7)
                {
                    Expect(target.Drops==(scenario=="open"?0:1) && !target.Scored,"only valid opening avoids drop");
                    Expect(observer.Fake.Received.Count==before+(scenario=="broken"?1:0),"only live contacts permit drop cues");
                    if(changed || pair.HandleOpening) Expect(observer.Receipts[side-1]=="no_data","no inherited receipt at handoff");
                }
            }
            observer.Stop();
            log.ToolEvent(8,"reset",pair.Grip.Side,0,tool,true,pair,0,"reset");
            log.ObjectSummary(8,tool,tool,new Transfer());
            log.ObjectSummary(8,310,tool,target);
            log.Finish(8,TrialStop.Manual);
            if(args.Length>0) log.Export(Path.Combine(args[0],"jaw"));
        }
    }
}
