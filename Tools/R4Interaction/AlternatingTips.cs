using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Keep the same tool and hand throughout. One tip stays on the target
    // during loss, then the tips alternate before a blind competing claim.
    static void AlternatingTips(string root,string revision)
    {
        int cases=0;
        foreach(int hand in new[]{1,2})
        foreach(bool fine in new[]{false,true})
        foreach(int kept in new[]{6,7})
        foreach(bool reverse in new[]{false,true})
        foreach(int freeAt in new[]{11,12,13})
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        {
            int tool=fine?302:301;
            string folder=Path.Combine(root,$"{tool}-{hand}-{kept}-{reverse}-{freeAt}-{mode}");
            var items=new[]{new Item(tool,Form.Handle,0,0),new Item(310,fine?Form.Eraser:Form.Fruit,0,0,fine)};
            var states=new[]{new Transfer(),new Transfer()};
            var trace=new Trace(revision,17,"alternating",mode.ToString(),.02,"fixture",2,tool,items,states,motion:true);
            var observer=new HintObserver(trace,mode,.02);
            var spec=new ToolSpec(fine);
            var grip=new HandleGrip(hand,42);
            var input=new JawControl();
            var clamp=new Clamp();
            var jaws=new JawFeedback();
            var edges=new List<string>();
            var pair=new Pair();
            for(int step=1;step<=18;step++)
            {
                if(step==2 || step==10 || step==14 || step==18)
                {
                    input.BeginGesture(hand);
                    Expect(input.TrySet(hand,step==18?0:1),"alternating tip input");
                    input.EndGesture();
                }
                clamp.ObserveInput(input,step,grip,true,false);
                bool occupied=step>=10 && step<freeAt;
                int live=step%2==0?kept:13-kept;
                int Id(int zone) => step<6 || step>=13 || (step<10 || step==12) && live==zone ? 310 : 0;
                pair=new Pair{Fresh=true,Grip=grip,HasTipBatch=true,Left=Id(6),Right=Id(7),Gap=spec.Min,
                    Distance=spec.Span,LeftDot=1,RightDot=1,Penetration=.0001f,Pinching=input.Pinching};
                clamp.ObserveReservation(ref pair,310,occupied);
                int old=clamp.Target;
                clamp.Tick(pair,spec);
                if(clamp.AwaitingOpen) input.Cancel();
                if(step==12) Expect(!input.Pinching && clamp.Reason==(occupied?"owned":"retry_pinch"),
                                   "contact returned before rearm");
                Expect((clamp.Target==310)==(step==4 || step==5 || step==16 || step==17) &&
                       (clamp.Released==310)==(step==18),"alternating contact acquired or released early");
                void Tool(string kind,int id,string reason) =>
                    trace.ToolEvent(step,kind,hand,id,tool,kind!="lost",pair,clamp.Target,reason);
                if(step==1) Tool("tool_grab",0,"grip");
                if(old==0 && clamp.Target==310) Tool("clamp",310,"opposed");
                if(old==310 && clamp.Target==0) Tool(clamp.Released==310?"unclamp":"lost",310,clamp.Reason);
                for(int k=0;k<2;k++)
                {
                    int owner=k==0?hand:clamp.Target==310?3:0;
                    int id=items[k].Id;
                    edges.Clear();
                    states[k].Step(new Observation{FixedStep=step,Fresh=true,ToolSide=hand,Depth=0,Owner=owner,
                        Bound=owner!=0 || k==1 && occupied,IntendedRelease=k==1 && clamp.Released==310,
                        SettlementBlocked=true},16,edges.Add);
                    foreach(var edge in edges)
                        trace.ObjectEvent(step,edge,states[k],hand,id,tool,0,0,0,k==1?new PlateRoute():null);
                    trace.Motion(step,states[k],id,tool,0,0,0);
                }
                int before=observer.AcceptedCount;
                observer.BeginStep(step,true,true);
                jaws.Begin(step,grip,true);
                for(int i=0;i<2;i++)
                {
                    int zone=reverse?7-i:6+i;
                    var sample=jaws.Sample(hand,310,tool,zone,states[1],Id(zone),.0001f,
                                           pair.Left==pair.Right?0f:(float?)null);
                    var status=observer.Observe(step,sample);
                    if(step==6 && mode!=FeedbackMode.Off)
                        Expect(status==PatchStatus.Drop && sample.Proxy.HasValue==(zone==kept),"false drop proxy");
                }
                if(step==6)
                {
                    string receipt=mode==FeedbackMode.Fake?"simulated":mode==FeedbackMode.Visual?"visual":
                                   mode==FeedbackMode.Off?"silent":"unsupported";
                    int count=mode==FeedbackMode.Fake || mode==FeedbackMode.Unsupported?1:0;
                    Expect(observer.AcceptedCount==before+count && observer.Receipts[hand-1]==receipt &&
                           observer.Receipts[2-hand]=="silent","incorrect one-tip receipt "+folder);
                }
                if(step>6 && step<13) Expect(observer.AcceptedCount==before,"stale cue after alternating contact");
                if(step==6 || step==12 || step==16) trace.Snapshot(folder,step);
            }
            Expect(states[1].Drops==1 && !states[1].Scored,"false placement after interruption");
            observer.Stop();
            trace.ToolEvent(18,"reset",hand,0,tool,true,pair,0,"reset");
            for(int k=0;k<2;k++) trace.ObjectSummary(18,items[k].Id,tool,states[k]);
            trace.Finish(18,TrialStop.Manual);
            trace.Export(folder);
            cases++;
        }
        Console.WriteLine($"PASS {cases} alternating jaw contacts and recovery trials");
    }
}
