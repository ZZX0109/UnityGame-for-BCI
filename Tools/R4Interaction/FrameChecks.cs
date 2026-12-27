using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Keep the same live Transfer instances for all snapshots and for shutdown.
    // These are input fixtures. A stop must never stand in for a manual release.
    static void FrameTrials(string[] args)
    {
        if(args.Length==0) return;
        string output=Path.Combine(args[0],"frames");
        foreach(int tool in new[]{0,301,302})
        foreach(int side in new[]{1,2})
        foreach(int end in new[]{0,5,10,30})
        {
            bool fine=tool==302;
            int holder=tool==0?3-side:side;
            var items=tool==0?Item.Layout(2,17):new[]{new Item(tool,Form.Handle,0,0),
                new Item(310,fine?Form.Eraser:Form.Fruit,0,0,fine)};
            int target=items[1].Id;
            var states=new[]{new Transfer(),new Transfer()};
            var log=new Trace(args.Length>1?args[1]:"test",17,"boundary-"+tool+"-"+side,"Off",.02,"fixture",2,tool,items,states);
            var grip=new HandleGrip(side,71);
            var spec=new ToolSpec(fine);
            var clamp=new Clamp();
            var route=new PlateRoute();
            var edges=new List<string>();
            var pair=new Pair{Gap=spec.Max};
            void Snapshot(int step)
            {
                int before=log.Sequence;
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
                if(step==5 || step==10 || step==30) Snapshot(step);
            }
            if(tool!=0) log.ToolEvent(end,"reset",pair.Grip.Side,0,tool,true,pair,0,"reset");
            for(int i=0;i<2;i++) log.ObjectSummary(end,items[i].Id,tool,states[i]);
            log.Finish(end,end==0?TrialStop.Restart:end==5?TrialStop.FocusLost:end==10?TrialStop.Disabled:TrialStop.Manual);
            // A queued archive cannot borrow state from the next trial.
            states[0].Owner=0;
            states[1].Drops=99;
            log.Export(output);
        }
    }
}
