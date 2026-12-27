using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Both tips switch tool identities twice in each direction. An old
    // binding cannot confirm a fresh touch or donate a loss to the new one.
    static void ToolReturns()
    {
        int cases=0;
        foreach(int tool in new[]{301,302})
        foreach(int side in new[]{1,2})
        foreach(bool reverse in new[]{false,true})
        foreach(int hz in new[]{50,100})
        foreach(int offset in new[]{-1,0,1})
        foreach(bool gap in new[]{false,true})
        foreach(bool loss in new[]{false,true})
        {
            var trace=new Trace("test",17,"return","Fake",1f/hz,"fixture");
            var hints=new HintObserver(trace,FeedbackMode.Fake,1f/hz);
            int first=2+hz*180/1000+offset, end=first+3;
            int otherTool=tool==301?302:301;
            for(int t=1;t<=end;t++)
            {
                if(gap && t==first-2) continue;
                hints.BeginStep(t,true,true);
                int before=hints.AcceptedCount;
                bool other=t==5 || t>=7 && t<first-1;
                for(int j=0;j<2;j++)
                {
                    var p=new PatchSample{Side=side,Id=310,Tool=other?otherTool:tool,
                        Zone=reverse?7-j:6+j,Gap=0,Held=t<end,Dropped=loss && t==end,
                        Slip=t==3 || t>=first+1?.002f:0f};
                    var status=hints.Observe(t,p);
                    if(t==5 || t==6 || t==7 || t==first-1)
                        Expect(status==PatchStatus.Pending,"tool reused a previous dwell");
                    if(t==end) Expect(status==(loss?PatchStatus.Drop:PatchStatus.Released),"wrong final tip state");
                }
                if(t<first) continue;
                int requests=(t==end?loss:offset>=0)?1:0;
                string receipt=t==end && !loss?"silent":requests>0?"simulated":"cooldown";
                Expect(hints.AcceptedCount-before==requests && hints.Receipts[side-1]==receipt,
                       "rapid tool returns changed cooldown or repeated a cue");
            }
            hints.Stop();
            cases++;
        }
        Console.WriteLine($"PASS {cases} repeated tool returns, two tips and terminal departures");
    }

    // Cup 102 is still held and starts slipping on the last step. Cup 101
    // may also still be held, or leave its original hand on that same step.
    static void ExitFeedback(string[] args)
    {
        ToolReturns();
        if(args.Length==0) return;
        int cases=0;
        string root=Path.Combine(args[0],"exit-feedback");
        foreach(int side in new[]{1,2})
        foreach(bool reverse in new[]{false,true})
        foreach(var stop in new[]{TrialStop.Manual,TrialStop.FocusLost})
        foreach(var mode in new[]{FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        foreach(string end in new[]{"held","waiting","cancel","release","slip","invalid","gap"})
        {
            var items=Item.Layout(2,17);
            var states=new[]{new Transfer(),new Transfer()};
            var edges=new List<string>();
            string layout=$"exit-{side}-{reverse}-{stop}-{end}";
            var log=new Trace(args[1],17,layout,mode.ToString(),.02,"fixture",2,0,items,states);
            var hints=new HintObserver(log,mode,.02);
            bool loss=end=="slip" || end=="invalid" || end=="gap";
            bool departed=loss || end=="release";
            for(int step=1;step<=6;step++)
            {
                bool final=step==6;
                bool skipped=step==5 && end=="gap";
                for(int j=0;j<2;j++)
                {
                    int i=reverse?1-j:j;
                    if(i==0 && skipped) continue;
                    int hand=i==0?side:3-side;
                    bool leaving=final && i==0 && departed;
                    bool open=i==0 && step>=5 && (end=="waiting" || end=="release" ||
                        end=="slip" || end=="invalid" || end=="cancel" && !final);
                    var sample=new Observation{FixedStep=step,Fresh=true,Owner=leaving?0:hand,
                        Bound=!leaving,IntendedRelease=open,Depth=0,Raised=!leaving,X=.01f*step,
                        PhysicalDrop=!leaving?HandDrop.None:end=="slip"?HandDrop.Slip:
                            end=="invalid"?HandDrop.InvalidPhysics:HandDrop.None};
                    edges.Clear();
                    states[i].Step(sample,items[i].SettleSteps,edges.Add);
                    foreach(string edge in edges) log.ObjectEvent(step,edge,states[i],hand,items[i].Id,0,0,0,0);
                    log.Motion(step,states[i],items[i].Id,0,sample.X,0,0);
                }
                hints.BeginStep(step,true,true);
                int before=hints.AcceptedCount;
                for(int j=0;j<2;j++)
                {
                    int i=reverse?1-j:j;
                    if(i==0 && skipped) continue;
                    int hand=i==0?side:3-side;
                    foreach(int zone in new[]{0,5})
                        hints.Observe(step,new PatchSample{Id=items[i].Id,Side=hand,Zone=zone,
                            Held=states[i].Owner==hand,Dropped=states[i].DroppedBy(hand,false),
                            Gap=final && i==0 && end=="invalid"?null:0f,
                            Slip=final && i==1?.002f:0f});
                }
                if(!final) continue;
                int expected=mode==FeedbackMode.Visual?0:end=="slip"?2:1;
                Expect(hints.AcceptedCount-before==expected && states[0].Drops==(loss?1:0) &&
                       states[1].Owner==3-side && states[1].Drops==0,"loss or repeated final request");
                log.Snapshot(root,step);
            }
            hints.Stop();
            int frozen=log.Sequence;
            hints.Stop(FeedbackStop.Disconnected);
            Expect(!hints.BeginStep(7,true,true) && log.Sequence==frozen,"restarted terminal feedback");
            for(int i=0;i<2;i++) log.ObjectSummary(6,items[i].Id,0,states[i]);
            log.Finish(6,stop);
            log.Export(root);
            cases++;
        }
        Console.WriteLine($"PASS {cases} final-step cup holds, confirmed departures and concurrent feedback");
    }
}
