using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Input snapshots, not PhysX trajectories. Both objects use the same
    // verified handle. Only the second pickup changes in the negative control.
    static void PlateTrials(string[] args)
    {
        foreach(bool fine in new[]{false,true})
        foreach(int side in new[]{1,2})
        foreach(bool partial in new[]{false,true})
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        {
            int tool=fine?302:301;
            var spec=new ToolSpec(fine);
            var log=new Trace(args.Length>1?args[1]:"test",17,partial?"lip":"clear",mode.ToString(),.02,"fixture",3,tool);
            var observer=new HintObserver(log,mode,.02);
            var jaws=new JawFeedback();
            var clamp=new Clamp();
            var grip=new HandleGrip(side,27);
            var pair=new Pair{HasTipBatch=true,Grip=grip,Fresh=true,Gap=spec.Min,Distance=spec.Span,
                LeftDot=1,RightDot=1};
            var states=new[]{new Transfer(),new Transfer()};
            var events=new List<string>();
            int step=0;
            void Edge(string kind,int id,string reason) =>
                log.ToolEvent(step,kind,side,id,tool,true,pair,clamp.Target,reason);
            for(int index=0;index<2;index++)
            {
                int id=310+index;
                var target=states[index];
                var item=new Item(id,fine?Form.Eraser:Form.Fruit,0,0,fine);
                var route=new PlateRoute();
                bool expectScore=index==0 || !partial;
                for(int tick=1;tick<=28;tick++)
                {
                    step++;
                    pair.Left=pair.Right=tick>=2 && tick<=10?id:0;
                    pair.Pinching=tick>=2 && tick<10;
                    if(step==1) Edge("tool_grab",0,"grip");
                    int previous=clamp.Target;
                    clamp.Tick(pair,spec);
                    bool held=clamp.Target==id, released=clamp.Released==id;
                    if(held && previous==0) Edge("clamp",id,"opposed");
                    if(tick==5) Edge("tool_lift",id,"above_rim");
                    if(released) Edge("unclamp",id,"open");
                    bool raised=tick>=5 && tick<=8;
                    float x=tick>=8 ? .023f : (tick>=6 || !expectScore) ? .081f : .106f;
                    var zone=fine?PlateGeometry.Box(x,0,item.Width*.5f,0,0,0,0,item.Depth*.5f):
                        PlateGeometry.Sphere(x,0,item.Width*.5f);
                    route.Observe(step,zone,raised,held,!held,released,grip);
                    events.Clear();
                    target.Step(new Observation{Owner=held?3:0,ToolSide=side,Bound=held,Fresh=true,
                        Raised=raised,Transported=route.Eligible,Inside=route.CanSettle,IntendedRelease=released,
                        Still=tick>=11,Supported=tick>=11},item.SettleSteps,events.Add);
                    foreach(string kind in events) log.ObjectEvent(step,kind,target,side,id,tool,0,0,0,route);
                    Expect(target.Scored==(expectScore && tick>=26),"plate score changed or credited early");
                    jaws.Begin(step,grip,true);
                    for(int zoneId=6;zoneId<=7;zoneId++)
                        observer.Observe(step,jaws.Sample(side,id,tool,zoneId,target,pair.Left,.0001f,0));
                }
            }
            observer.Stop();
            Edge("reset",0,"reset");
            log.ObjectSummary(step,tool,tool,new Transfer());
            for(int i=0;i<2;i++) log.ObjectSummary(step,310+i,tool,states[i]);
            log.Finish(step,TrialStop.Manual);
            if(args.Length>0) log.Export(Path.Combine(args[0],"plates"));
        }
    }
}
