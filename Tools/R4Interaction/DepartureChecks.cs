using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    static void Departures(string[] args)
    {
        foreach(int side in new[]{1,2})
        foreach(string cause in new[]{"unverified_binding","open","unexpected_release","tracking","sample_gap",
            "prior_contact_invalid","physical_slip","invalid_physics"})
        {
            var state=new Transfer();
            var edges=new List<string>();
            var log=new Trace(args.Length>1?args[1]:"test",17,cause,"Off",.02,"fixture",1);
            int tick=0;
            void Observe(Observation o)
            {
                o.FixedStep=++tick;
                edges.Clear();
                state.Step(o,3,edges.Add);
                foreach(var kind in edges) log.ObjectEvent(tick,kind,state,side,101,0,0,0,0);
            }
            var hold=new Observation{Owner=side,Fresh=true,Bound=true,Raised=true};
            Observe(hold);
            hold.X=.1f;
            Observe(hold);
            var end=new Observation{Fresh=cause!="tracking",IntendedRelease=cause!="unexpected_release",
                Inside=true,Supported=true,Still=true,Bound=cause=="unverified_binding",
                PhysicalDrop=cause=="physical_slip"?HandDrop.Slip:cause=="invalid_physics"?HandDrop.InvalidPhysics:HandDrop.None,
                PriorLost=cause=="prior_contact_invalid"};
            if(cause=="sample_gap") tick++;
            Observe(end);
            bool open=cause=="open";
            Expect(string.Join(",",edges)==(open?"release":cause=="unexpected_release" || cause=="physical_slip"?"slip":"lost"),
                cause+" misclassified: "+string.Join(",",edges));
            Expect(state.Departure.HasValue && state.Departure.Value.IntendedRelease==end.IntendedRelease &&
                state.DepartureGap==(cause=="sample_gap"),"release evidence");
            Expect(state.LossReason==(open?null:cause) && state.DroppedBy(side,false)==!open &&
                !state.DroppedBy(3-side,false),"wrong side or loss reason");
            end=new Observation{Inside=true,Supported=true,Still=true,Fresh=true,IntendedRelease=true};
            for(int i=0;i<5;i++) Observe(end);
            Expect(!state.Departure.HasValue && state.Scored==open && state.Drops==(open?0:1) && !state.DroppedBy(side,false),
                "a later open hand cannot repair an earlier loss");
            log.ObjectSummary(tick,101,0,state);
            log.Finish(tick,TrialStop.Manual);
            if(args.Length>0) log.Export(Path.Combine(args[0],"departures"));
        }
    }

    // Force faults at a completed contact batch, both while pinching and
    // while opening. Only a verified release can supply a plate route.
    static void Detachments(string[] args)
    {
        foreach(int side in new[]{1,2})
        foreach(bool fine in new[]{false,true})
        foreach(bool pressing in new[]{false,true})
        foreach(string fault in new[]{"joint_lost","owned","no_batch","no_pair","different_targets","neighbor",
            "wrong_face","spacing","penetration","slip","tracking"})
        {
            if(pressing && fault=="tracking") continue; // Observe cancels before Tick.
            int tool=fine?302:301;
            var spec=new ToolSpec(fine);
            var log=new Trace(args.Length>1?args[1]:"test",17,fault,"Off",.02,"fixture",2,tool);
            var state=new Transfer();
            var changes=new List<string>();
            var clamp=new Clamp();
            var p=new Pair{Left=310,Right=310,LeftDot=1,RightDot=1,HasTipBatch=true,
                Gap=spec.Min,Distance=spec.Span,Grip=new HandleGrip(side,5),Fresh=true};
            for(int tick=1;tick<=5;tick++)
            {
                void Emit(string name,int id,string why,bool ok=true) =>
                    log.ToolEvent(tick,name,side,id,tool,ok,p,clamp.Target,why);
                if(tick==1) Emit("tool_grab",0,"grip");
                p.Pinching=tick>1 && (tick<5 || pressing);
                if(tick==5)
                {
                    Expect(clamp.Target==310,"fault needs an active target");
                    switch(fault)
                    {
                        case "joint_lost": p.Broken=true; break;
                        case "owned": p.CheckReservation(310,true,clamp.Target); break;
                        case "no_batch": p.HasTipBatch=false; p.Left=p.Right=0; break;
                        case "no_pair": if(side==1) p.Left=0; else p.Right=0; break;
                        case "different_targets": p.Left=311; break;
                        // The old host subtracted target 310's lock from 311's
                        // position. Even this untrusted distance must not be logged.
                        case "neighbor": p.Left=p.Right=311; p.Slip=.071f; break;
                        case "wrong_face": p.RightDot=-1; break;
                        case "spacing": p.Distance=.004f; break;
                        case "penetration": p.Penetration=.0035f; break;
                        case "slip": p.Slip=.004f; break;
                        case "tracking": p.Fresh=false; break;
                    }
                }
                clamp.Tick(p,spec);
                bool held=clamp.Target==310;
                if(held) Emit("clamp",310,"opposed");
                if(tick==5)
                {
                    Expect(!held && clamp.Released==0 && clamp.Reason==(fault=="neighbor"?"different_targets":fault),"loss wins over opening: "+fault);
                    Emit("lost",310,clamp.Reason,false);
                }
                // Inject a competing host claim. The miniature target cannot
                // be picked by hand, so its residual binding has no verified owner.
                int next=held?3:p.Reserved && !fine?3-side:0;
                changes.Clear();
                state.Step(new Observation{FixedStep=tick,Fresh=p.Fresh,ToolSide=side,
                    Owner=next,Bound=held || p.Reserved,IntendedRelease=clamp.Released==310},16,changes.Add);
                foreach(var kind in changes) log.ObjectEvent(tick,kind,state,side,310,tool,0,0,0);
                if(tick==5) Emit("reset",0,"reset");
            }
            Expect(!state.Scored && state.Drops==1 && state.DroppedBy(side,true) &&
                !state.DroppedBy(3-side,false),"original jaw gets one loss");
            log.ObjectSummary(5,tool,tool,new Transfer());
            log.ObjectSummary(5,310,tool,state);
            log.Finish(5,TrialStop.Manual);
            if(args.Length>0) log.Export(Path.Combine(args[0],"detachments"));
        }
    }
}
