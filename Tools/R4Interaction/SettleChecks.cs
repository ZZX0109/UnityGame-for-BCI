using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    static void SettlementTrials(string[] args)
    {
        if(args.Length==0) return;
        string root=Path.Combine(args[0],"settling");
        string build=args.Length>1?args[1]:"test";
        foreach(int side in new[]{1,2})
        {
            foreach(bool missing in new[]{false,true})
            {
                var cups=Item.Layout(2,17);
                var trace=new Trace(build,17,missing?"lost_giver":"airborne","Off",.02,"fixture",2,items:cups);
                var state=new Transfer();
                var edges=new List<string>();
                for(int step=1;step<=26;step++)
                {
                    edges.Clear();
                    var sample=new Observation{FixedStep=step,Fresh=true,Bound=step<4,Owner=step<3?side:step==3?3-side:0,
                        PriorLost=missing && step==3,X=step==1?0:.08f,Raised=step<4,Inside=step>=4,
                        IntendedRelease=step==4,Supported=step>=4,Still=step>=4 && step!=6};
                    state.Step(sample,cups[0].SettleSteps,edges.Add);
                    foreach(string kind in edges) trace.ObjectEvent(step,kind,state,side,101,0,0,0,0);
                    Expect(state.Scored==(!missing && step==26),"cup must repeat the full dwell after motion");
                }
                trace.ObjectSummary(26,101,0,state);
                trace.ObjectSummary(26,102,0,new Transfer());
                trace.Finish(26,TrialStop.Manual);
                trace.Export(root);
            }
            foreach(bool fine in new[]{false,true})
            foreach(string scenario in new[]{"overlap","retry","after_score","lost_after_score"})
                TwoReleases(root,build,side,fine,scenario);
        }
    }

    // Both targets advance on every host step. A second acquisition can occur
    // while the first target is still rolling or after its first credit.
    static void TwoReleases(string root,string build,int side,bool fine,string scenario)
    {
        int tool=fine?302:301;
        var shape=fine?Form.Eraser:Form.Fruit;
        var items=new[]{new Item(tool,Form.Handle,0,0),new Item(310,shape,0,0,fine),new Item(311,shape,0,0,fine)};
        var trace=new Trace(build,17,scenario,"Off",.02,"fixture",3,tool,items);
        var states=new[]{new Transfer(),new Transfer()};
        var routes=new[]{new PlateRoute(),new PlateRoute()};
        var grip=new HandleGrip(side,25);
        var spec=new ToolSpec(fine);
        var clamp=new Clamp();
        var edges=new List<string>();
        int delay=scenario=="overlap" || scenario=="retry"?8:24;
        bool loss=scenario=="lost_after_score";
        var freeHand=new Arbiter();
        var attempt=new GraspAttempt();
        var fruit=new[]{new Evidence{Id=310,Mask=3,Fresh=true}};
        for(int step=1;step<=50;step++)
        {
            int phase=step>delay?step-delay:step;
            int id=step>delay && scenario=="overlap"?311:310;
            bool contact=phase>=2 && phase<=8;
            var pair=new Pair{HasTipBatch=true,Grip=grip,Fresh=true,Gap=spec.Min,Distance=spec.Span,
                Left=contact?id:0,Right=contact?id:0,LeftDot=1,RightDot=1,Pinching=contact && phase<8,
                Broken=loss && step==delay+8};
            void Edge(string kind,int target,string reason,bool valid=true) =>
                trace.ToolEvent(step,kind,side,target,tool,valid,pair,clamp.Target,reason);
            if(step==1) Edge("tool_grab",0,"grip");
            int previous=clamp.Target;
            if(!fine && scenario=="overlap" && step>=5 && step<=12)
            {
                // The hand selector sees the prior clamp, before this step's ToolStep.
                Expect(freeHand.Choose(step,fruit,0,previous)==0 && freeHand.Reason=="retry_grip",
                    "held hand press cannot interrupt either fruit's settlement");
                attempt.Observe(trace,step,3-side,true,310,freeHand);
            }
            clamp.Tick(pair,spec);
            if(previous==0 && clamp.Target!=0) Edge("clamp",id,"opposed");
            if(phase==5) Edge("tool_lift",id,"above_rim");
            if(previous!=0 && clamp.Target==0)
            {
                bool released=clamp.Released==previous;
                Edge(released?"unclamp":"lost",previous,clamp.Reason,released);
            }
            for(int i=0;i<2;i++)
            {
                int obj=items[i+1].Id;
                var state=states[i];
                var route=routes[i];
                bool held=clamp.Target==obj, released=clamp.Released==obj;
                bool raised=held && phase>=5;
                var zone=held && phase<=5?PlateZone.Outside:held && phase==6?PlateZone.Lip:PlateZone.Inside;
                route.Observe(step,zone,raised,held,!held,released,grip);
                bool still=!(scenario=="overlap" && i==0 && step<20);
                edges.Clear();
                state.Step(new Observation{FixedStep=step,Owner=held?3:0,Bound=held,Fresh=true,ToolSide=side,
                    Raised=raised,Inside=zone==PlateZone.Inside,SettlementBlocked=!route.CanSettle,
                    Still=still && !held,Supported=!held,Transported=route.Eligible,IntendedRelease=released},
                    items[i+1].SettleSteps,edges.Add);
                foreach(string kind in edges) trace.ObjectEvent(step,kind,state,side,obj,tool,0,0,0,route);
                int due=i==1?31:scenario=="overlap"?35:scenario=="retry"?31:23;
                Expect(state.Scored==(step>=due && (i==0 || scenario=="overlap")),"incorrect credit in "+scenario);
            }
            if(step==50) Edge("reset",0,"reset");
        }
        Expect(states[0].Settled!=loss && states[0].Drops==(loss?1:0),"final placement vs earlier score");
        trace.ObjectSummary(50,tool,tool,new Transfer());
        for(int i=0;i<2;i++) trace.ObjectSummary(50,310+i,tool,states[i]);
        trace.Finish(50,TrialStop.Manual);
        trace.Export(root);
    }
}
