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
}
