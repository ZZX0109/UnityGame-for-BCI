using System.Collections.Generic;
using Neuralife.R4Interaction;

partial class Check
{
    static void Continuity()
    {
        foreach(int giver in new[]{1,2})
        {
            var state=new Transfer();
            var events=new List<string>();
            var hold=new Observation{Fresh=true,Owner=giver,Bound=true,Raised=true};
            var rest=new Observation{Fresh=true,IntendedRelease=true,Inside=true,Supported=true,Still=true};
            void Observe(int step,Observation frame)
            {
                frame.FixedStep=step;
                state.Step(frame,3,events.Add);
            }
            void Start()
            {
                state=new Transfer();
                events.Clear();
                Observe(1,hold);
                var moved=hold;
                moved.X=.06f;
                Observe(2,moved);
                Expect(state.Carried,"carry before interruption");
            }
            Start();
            Observe(3,rest);
            Observe(3,rest);
            Observe(2,rest);
            Expect(state.Stable==1 && !state.Scored,"old observations duplicated a settling step");
            Observe(4,rest);
            Observe(5,rest);
            Expect(state.Scored && state.ReleaseStep==3 && state.StableFrom==3,"valid release lineage");

            Start();
            Observe(3,rest);
            for(int step=5;step<=10;step++) Observe(step,rest);
            Expect(!state.AwaitingRest && !state.Scored && !state.StableFrom.HasValue,
                "unobserved interval cannot prove a continuous stay inside");

            Start();
            Observe(4,hold);
            Expect(!state.Carried,"carry across a gap");
            Observe(5,rest); Observe(6,rest); Observe(7,rest);
            Expect(!state.Scored,"release relied on an interrupted carry");

            foreach(string reason in new[]{"giver_missing","gap","verified"})
            {
                Start();
                var recipient=hold;
                recipient.Owner=3-giver;
                recipient.PriorLost=reason=="giver_missing";
                int tick=reason=="gap"?4:3;
                events.Clear();
                Observe(tick,recipient);
                bool intact=reason=="verified";
                Expect(string.Join(",",events)==(intact?"release,grab,lift":"lost,grab,lift"),"handoff events "+reason);
                Expect(state.LastSide==3-giver && state.PreviousSide==giver && state.DroppedBy(giver,false)!=intact,
                    "handoff attribution "+reason);
                for(int i=1;i<=4;i++) Observe(tick+i,rest);
                Expect(state.Scored==intact && state.Drops==(intact?0:1),"handoff provenance "+reason);
            }
        }
    }
}
