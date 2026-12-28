using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Inject a one-step stale held flag while the departing hand is still
    // touching. Its later separation must not produce a second release.
    static void StaleHoldAtDrop()
    {
        int cases=0, duplicates=0, stale=0;
        foreach(int side in new[]{1,2})
        foreach(int zone in new[]{0,5,6,7})
        foreach(var mode in new[]{FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        {
            var log=new Trace("test",17,"stale",mode.ToString(),.02,"fixture");
            var hints=new HintObserver(log,mode,.02);
            var p=new PatchSample{Id=101,Side=side,Zone=zone,Tool=zone<6?0:301,Gap=0,Held=true};
            hints.Observe(1,p);
            hints.Observe(2,p);
            p.Dropped=true;
            p.Slip=.002f;
            var display=new PatchDisplay();
            display.Include(p,hints.Observe(3,p));
            Expect(display.Status==PatchStatus.Drop,"a confirmed drop must win over stale contact");
            if(display.Sample.Held || display.Sample.Slip.HasValue || display.Sample.Proxy!=.5f) stale++;
            int before=log.Sequence;
            p.Dropped=p.Held=false;
            p.Gap=.004f;
            if(hints.Observe(4,p)!=PatchStatus.Separated || log.Sequence!=before) duplicates++;
            hints.Stop();
            cases++;
        }
        Console.WriteLine($"Drop precedence cases={cases} duplicate releases={duplicates} stale displays={stale}");
        Expect(duplicates==0 && stale==0,"old hold survived a confirmed drop");
    }

    // Two independent bindings. A catch on the departure step must not
    // promote a physical loss to a clean handoff or inherit old carry credit.
    static void DoubleLoss(string[] args)
    {
        StaleHoldAtDrop();
        if(args.Length==0) return;
        int cases=0;
        string root=Path.Combine(args[0],"double-loss");
        foreach(int side in new[]{1,2})
        foreach(bool reverse in new[]{false,true})
        foreach(bool motion in new[]{false,true})
        foreach(var mode in new[]{FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        foreach(string scenario in new[]{"both","swap","late","one","mixed","clean","tracking"})
        {
            var items=Item.Layout(2,17);
            var states=new[]{new Transfer(),new Transfer()};
            var edges=new List<string>();
            string layout=$"dual-{side}-{reverse}-{motion}-{scenario}";
            var log=new Trace(args[1],17,layout,mode.ToString(),.02,"fixture",2,0,items,states,motion);
            var hints=new HintObserver(log,mode,.02);
            int Old(int i)=>i==0?side:3-side;
            bool Loss(int i)=>scenario!="clean" && (i==0 || scenario!="mixed");
            int Owner(int i,int step)
            {
                if(step<6) return Old(i);
                if(scenario=="swap" || scenario=="clean" || scenario=="late" && step>=7 ||
                    i==0 && (scenario=="one" || scenario=="mixed")) return 3-Old(i);
                return 0;
            }
            for(int step=1;step<=9;step++)
            {
                bool change=step==6, fresh=scenario!="tracking" || step<6;
                for(int j=0;j<2;j++)
                {
                    int i=reverse?1-j:j, owner=Owner(i,step);
                    bool lost=change && Loss(i);
                    var sample=new Observation{FixedStep=step,Fresh=fresh,Owner=owner,
                        Bound=owner!=0,IntendedRelease=change && !lost,Depth=0,Raised=owner!=0,
                        X=.012f*Math.Min(step,6),PhysicalDrop=lost && fresh?HandDrop.Slip:HandDrop.None};
                    edges.Clear();
                    var state=states[i];
                    state.Step(sample,items[i].SettleSteps,edges.Add);
                    Expect(state.Owner==owner && state.Drops==(step>=6 && Loss(i)?1:0) &&
                           state.DroppedBy(Old(i),false)==lost && !state.DroppedBy(3-Old(i),false),
                           "dual departure attributed to the wrong hand");
                    if(change)
                    {
                        string exit=lost?(fresh?"slip":"lost"):"release";
                        Expect(string.Join(",",edges)==exit+(owner!=0?",grab,lift":""),
                               "catch must follow the old owner's departure");
                    }
                    if(step>=6 && owner!=0)
                        Expect(state.Carried==(scenario=="clean"),"lost hold donated transport to a catch");
                    foreach(string edge in edges) log.ObjectEvent(step,edge,state,Old(i),items[i].Id,0,0,0,0);
                    log.Motion(step,state,items[i].Id,0,sample.X,0,0);
                }
                int before=hints.AcceptedCount;
                if(hints.BeginStep(step,fresh,fresh))
                for(int j=0;j<2;j++)
                {
                    int i=reverse?1-j:j;
                    for(int k=0;k<2;k++)
                    {
                        int hand=reverse?2-k:k+1;
                        bool held=states[i].Owner==hand;
                        foreach(int zone in new[]{0,5})
                        {
                            bool dropped=states[i].DroppedBy(hand,false);
                            // The palm still reports the previous load, the fingertip has cleared it.
                            bool stale=dropped && zone==5;
                            var status=hints.Observe(step,new PatchSample{Id=items[i].Id,Side=hand,Zone=zone,
                                Held=held || stale,Dropped=dropped,Slip=stale?.002f:null,
                                Gap=held || hand==Old(i)?0f:null});
                            if(change && hand==Old(i)) Expect(status==(Loss(i)?PatchStatus.Drop:PatchStatus.Released),
                                "departure cue changed on immediate catch");
                        }
                    }
                }
                if(change)
                {
                    int expected=mode==FeedbackMode.Visual || !fresh?0:(Loss(0)?1:0)+(Loss(1)?1:0);
                    Expect(hints.AcceptedCount-before==expected,"simultaneous losses merged or repeated");
                }
                if(step>=5 && step<=7) log.Snapshot(root,step);
            }
            hints.Stop();
            for(int i=0;i<2;i++) log.ObjectSummary(9,items[i].Id,0,states[i]);
            log.Finish(9,TrialStop.Manual);
            log.Export(root);
            cases++;
        }
        Console.WriteLine($"PASS {cases} dual departures and immediate or delayed catches");
    }
}
