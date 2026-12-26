using System.Collections.Generic;
using Neuralife.R4Interaction;

partial class Check
{
    static void RepeatPlacements()
    {
        foreach(int owner in new[]{1,2,3})
        foreach(int settle in new[]{16,20})
        {
            var state=new Transfer();
            var events=new List<string>();
            void Observe(Observation s) => state.Step(s,settle,events.Add);
            void Take()
            {
                Observe(new Observation{Owner=owner,ToolSide=1,Fresh=true,Bound=true,Raised=true});
                Observe(new Observation{Owner=owner,ToolSide=1,Fresh=true,Bound=true,Raised=true,X=.075f,Transported=true});
                Expect(state.Owner==owner && state.Carried,"repeat carry");
            }
            var rest=new Observation{Fresh=true,IntendedRelease=true,Inside=true,Supported=true,Still=true};
            Take();
            for(int i=0;i<settle;i++) Observe(rest);
            Expect(state.Scored && state.Settled && !state.AwaitingRest && state.Stable==settle,"initial settle");
            var noGrip=rest;
            noGrip.SettlementBlocked=true;
            Observe(noGrip);
            Expect(state.Settled,"ending the grip after placement does not move the object");
            var bounce=new Observation{Fresh=true,Inside=true,Moving=true,Raised=true};
            Observe(bounce);
            Expect(state.UnownedLift && !state.Settled,"fresh unowned lift after credit");
            Observe(bounce);
            Expect(!state.UnownedLift,"unowned lift is an edge");
            Observe(rest);
            Observe(bounce);
            Expect(state.UnownedLift,"each new elevation counted");
            Expect(state.Scored && state.Stable==0,"movement after credit must invalidate current stability");
            Take();
            Observe(new Observation{Fresh=true,Inside=true});
            Expect(state.Scored && state.Dropped && !state.Settled && state.Drops==1,"slip after credit");
            Take();
            for(int i=0;i<settle-1;i++) Observe(rest);
            Expect(state.Stable==settle-1 && state.AwaitingRest && state.Scored && !state.Dropped,"second placement still pending");
            Take();
            Expect(state.Stable==0 && !state.AwaitingRest,"re-grasp cancels partial dwell");
            Observe(noGrip);
            for(int i=0;i<settle;i++) Observe(rest);
            Expect(!state.Settled && !state.AwaitingRest,"disqualified release cannot resume");
            Take();
            for(int i=0;i<settle+5;i++) Observe(rest);
            Expect(state.Settled && state.Stable==settle && events.FindAll(e=>e=="placed").Count==1,"only one score per instance");
        }
    }
}
