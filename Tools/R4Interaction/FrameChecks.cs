using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // No ownership changes or feedback events: every copy shares the same
    // event prefix, while the depth evidence continues to evolve.
    static void QuietDepth(string[] args)
    {
        foreach(int seed in new[]{17,91})
        foreach(int count in new[]{2,6,12})
        {
            var items=Item.Layout(count,seed);
            var states=new Transfer[count];
            for(int i=0;i<count;i++) states[i]=new Transfer();
            var log=new Trace(args.Length>1?args[1]:"test",seed,"quiet-"+count,"Off",.02,"fixture",count,0,items,states);
            string output=Path.Combine(args[0],"quiet-depth",log.Id);
            int prefix=log.Sequence;
            for(int t=1;t<=40;t++)
            {
                for(int i=0;i<count;i++)
                {
                    float? depth=t<3 || t==9 || t>=30?null:t==3?0:t<9?.0001f:.0004f;
                    if(i%2!=0) depth=null;
                    states[i].Step(new Observation{FixedStep=t,Fresh=true,Depth=depth},
                        items[i].SettleSteps,kind=>throw new System.Exception("unexpected transition "+kind));
                }
                if(t is 1 or 3 or 6 or 8 or 9 or 12 or 18 or 30 or 40)
                    log.Snapshot(output,t);
                Expect(log.Sequence==prefix,"quiet snapshot advanced the shared event stream");
            }
            for(int i=0;i<count;i++) log.ObjectSummary(40,items[i].Id,0,states[i]);
            log.Finish(40,TrialStop.Manual);
            log.Export(output);
        }
    }

    static void DepthGaps(string[] args)
    {
        foreach(int index in new[]{0,1})
        foreach(int side in new[]{1,2})
        foreach(int skipped in new[]{9,18})
        foreach(string mode in new[]{"retained","lost","repeat","missing","zero"})
        {
            var items=Item.Layout(2,17);
            var states=new[]{new Transfer(),new Transfer()};
            var log=new Trace(args.Length>1?args[1]:"test",17,$"{mode}-{index}-{skipped}",
                "Off",.02,"fixture",2,0,items,states);
            string output=Path.Combine(args[0],"depth-gaps",log.Id);
            var edges=new List<string>();
            int first=7+skipped, resume=mode=="repeat"?first+2+skipped:first, end=resume+12;
            for(int t=1;t<=end;t++)
            {
                for(int i=0;i<2;i++)
                {
                    bool gap=i==index && t>6 && t<resume && (t<first || t>=first+2);
                    if(gap && (mode=="retained" || mode=="lost" || mode=="repeat")) continue;
                    bool held=!(i==index && mode=="lost" && t>=resume);
                    int hand=i==index?side:3-side;
                    var obs=new Observation{FixedStep=t,Fresh=true,Owner=held?hand:0,Bound=held,
                        Touch=i==index && t==resume && side==2 && mode=="retained",
                        Depth=!gap ? .0001f : mode=="zero" ? 0f : null};
                    var state=states[i];
                    edges.Clear();
                    state.Step(obs,items[i].SettleSteps,edges.Add);
                    foreach(string kind in edges)
                        log.ObjectEvent(t,kind,state,hand,items[i].Id,0,0,0,0);
                    log.Motion(t,state,items[i].Id,0,0,0,0);
                    int longest=i!=index || t<=6?t:System.Math.Max(6,t-resume+1);
                    Expect(state.MeasuredPenetrationSteps==longest,"depth streak crossed a break or reset the other object");
                }
                if(t==6 || t==resume || t==resume+2 || t==resume+7 || t==end)
                    log.Snapshot(output,t);
            }
            for(int i=0;i<2;i++) log.ObjectSummary(end,items[i].Id,0,states[i]);
            log.Finish(end,TrialStop.Manual);
            log.Export(output);
        }
    }

    // Keep the same live Transfer instances for all snapshots and for shutdown.
    // These are input fixtures. A stop must never stand in for a manual release.
    static void FrameTrials(string[] args)
    {
        if(args.Length==0) return;
        QuietDepth(args);
        DepthGaps(args);
        var retry=new RetryBatch(args[0]);
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        foreach(int tool in new[]{0,301,302})
        foreach(int side in new[]{1,2})
        foreach(int end in new[]{0,5,10,30})
        {
            bool silent=mode==FeedbackMode.Off;
            string output=Path.Combine(args[0],silent?"frames":"frame-feedback");
            bool fine=tool==302;
            int holder=tool==0?3-side:side;
            var items=tool==0?Item.Layout(2,17):new[]{new Item(tool,Form.Handle,0,0),
                new Item(310,fine?Form.Eraser:Form.Fruit,0,0,fine)};
            int target=items[1].Id;
            var states=new[]{new Transfer(),new Transfer()};
            var log=new Trace(args.Length>1?args[1]:"test",17,"boundary-"+tool+"-"+side,mode.ToString(),.02,"fixture",2,tool,items,states);
            var hints=new HintObserver(log,mode,.02);
            var jaws=new JawFeedback();
            var grip=new HandleGrip(side,71);
            var spec=new ToolSpec(fine);
            var clamp=new Clamp();
            var route=new PlateRoute();
            var edges=new List<string>();
            var pair=new Pair{Gap=spec.Max};
            void Snapshot(int step)
            {
                int before=log.Sequence;
                retry.Save(log,step);
                log.Snapshot(output,step);
                Expect(log.Sequence==before && !log.Finished,"snapshot changed live stream");
            }
            Snapshot(0);
            for(int step=1;step<=end;step++)
            {
                bool raised=step>=5 && step<=7;
                bool held=step>=4 && step<8;
                if(tool!=0)
                {
                    bool contact=step>=2 && step<=8;
                    pair=new Pair{Grip=grip,HasTipBatch=true,Fresh=true,Pinching=contact && step<8,
                        Left=contact?target:0,Right=contact?target:0,Gap=spec.Min,
                        LeftDot=1,RightDot=1,Distance=spec.Span};
                    void Edge(string kind,int id,string reason) =>
                        log.ToolEvent(step,kind,side,id,tool,true,pair,clamp.Target,reason);
                    if(step==1) Edge("tool_grab",0,"grip");
                    clamp.Tick(pair,spec);
                    Expect((clamp.Target==target)==held,"unexpected held interval");
                    if(step==4) Edge("clamp",target,"opposed");
                    if(step==5) Edge("tool_lift",target,"above_rim");
                    if(clamp.Released!=0) Edge("unclamp",target,"open");
                    var zone=step<6?PlateZone.Outside:step==6?PlateZone.Lip:PlateZone.Inside;
                    route.Observe(step,zone,raised,held,!held,clamp.Released!=0,grip);
                }
                for(int i=0;i<2;i++)
                {
                    var obs=i==0?new Observation{Owner=holder,Fresh=true,Bound=true}:
                        new Observation{Owner=held?(tool==0?side:3):0,Fresh=true,Bound=held,ToolSide=side,
                            Raised=raised,X=step>=6?.06f:0,Transported=route.Eligible,Inside=step>=7,
                            SettlementBlocked=tool!=0 && !route.CanSettle,IntendedRelease=step==8,
                            Supported=step>=9,Still=step>=9,Depth=step>=5?.0003f:0};
                    obs.FixedStep=step;
                    edges.Clear();
                    states[i].Step(obs,items[i].SettleSteps,edges.Add);
                    foreach(string kind in edges)
                        log.ObjectEvent(step,kind,states[i],i==0?holder:side,items[i].Id,tool,0,0,0,
                            i==1 && tool!=0?route:null);
                }
                // Simulate a stop of feedback alone during the first lift. Continue
                // the identical solver inputs through release and settlement.
                if(!silent)
                {
                    bool active=hints.BeginStep(step,true,true);
                    Expect(active==(step<=5),"stopped hints cannot resume on the next tool step");
                    if(active)
                    {
                        jaws.Begin(step,grip,true);
                        if(tool==0)
                            hints.Observe(step,new PatchSample{Id=target,Side=side,Zone=0,
                                Gap=step>=2?0f:(float?)null,Held=held});
                        else
                            for(int z=6;z<=7;z++)
                                hints.Observe(step,jaws.Sample(side,target,tool,z,states[1],pair.Left,.0003f,0));
                    }
                    if(step==5 && end>5) hints.Stop(FeedbackStop.User);
                }
                if(step==5 || step==10 || step==30) Snapshot(step);
            }
            hints.Stop();
            if(tool!=0) log.ToolEvent(end,"reset",pair.Grip.Side,0,tool,true,pair,0,"reset");
            for(int i=0;i<2;i++) log.ObjectSummary(end,items[i].Id,tool,states[i]);
            log.Finish(end,end==0?TrialStop.Restart:end==5?TrialStop.FocusLost:end==10?TrialStop.Disabled:TrialStop.Manual);
            retry.End(log);
            // A queued archive cannot borrow state from the next trial.
            states[0].Owner=0;
            states[1].Drops=99;
            log.Export(output);
        }
        retry.Recover(240,96);
    }
}
