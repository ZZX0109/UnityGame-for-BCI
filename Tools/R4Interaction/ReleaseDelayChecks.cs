using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    static void ReleaseDelays(string[] args)
    {
        Expect(!ExecutorWindow.Missing(300,240,310) && !ExecutorWindow.Missing(300,301,302),
            "discarded old records do not interrupt the current window");
        Expect(ExecutorWindow.Missing(300,302,310) && ExecutorWindow.Missing(300,1,5) &&
            ExecutorWindow.Missing(300,0,0),"new records lost or executor restarted");
        Expect(!ExecutorWindow.Missing(0,1,2),"new trial starts with a fresh cursor");
        foreach(int side in new[]{1,2})
        foreach(int delay in new[]{1,2,10})
        foreach(string mode in new[]{"late_motion","late_lift","clean","cancel","fault","rollover"})
        {
            var state=new Transfer();
            var edges=new List<string>();
            int tick=0;
            var log=new Trace(args.Length>1?args[1]:"test",17,mode,"Off",.02,"fixture",1);
            void Next(Observation input)
            {
                input.FixedStep=++tick;
                edges.Clear();
                state.Step(input,3,edges.Add);
                foreach(string edge in edges) log.ObjectEvent(tick,edge,state,side,101,0,0,0,0);
            }
            var hold=new Observation{Fresh=true,Bound=true,Owner=side,Raised=mode!="late_lift"};
            Next(hold);
            bool carried=mode!="late_motion" && mode!="late_lift";
            if(carried) hold.X=.05f;
            Next(hold);
            hold.IntendedRelease=hold.Raised=true;
            for(int i=0;i<delay;i++)
            {
                hold.X+=.06f;
                Next(hold);
                Expect(state.Carried==carried && state.Lifted==(mode!="late_lift") && edges.Count==0,
                    "motion after open request changed lift or transport: "+mode);
                Expect(state.Owner==side && !state.AwaitingRest && state.Drops==0,"a retained joint is not a release");
            }
            if(mode=="cancel")
            {
                hold.IntendedRelease=false;
                Next(hold);
            }
            var end=new Observation{Fresh=true,Inside=true,Still=true,Supported=true,IntendedRelease=true};
            if(mode=="fault") end.PhysicalDrop=HandDrop.InvalidPhysics;
            if(mode=="rollover") end.PhysicalDrop=HandDrop.RecordGap;
            bool lost=end.PhysicalDrop!=HandDrop.None;
            Next(end);
            Expect(state.DepartureRequest==(mode=="cancel"?tick:3) && state.OpeningSince==null,"request lifetime");
            Expect(edges.Count==1 && edges[0]==(lost?"lost":"release"),"single physical departure");
            end.PhysicalDrop=HandDrop.None;
            Next(end);
            Expect(!state.Scored,"the retained steps cannot settle");
            Next(end);
            Expect(state.Scored==(carried && !lost) && state.Drops==(lost?1:0),"delayed release outcome");
            log.ObjectSummary(tick,101,0,state);
            log.Finish(tick,TrialStop.Manual);
            if(args.Length>0) log.Export(Path.Combine(args[0],"delays"));
        }
    }
}
