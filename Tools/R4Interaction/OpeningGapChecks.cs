using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Only one of the two held objects misses fixed steps. The other hand
    // keeps moving. Always snapshot at the first resumed observation.
    static void OpeningGaps(string root,string revision,bool demo=false)
    {
        int number=0;
        foreach(int side in new[]{1,2})
        foreach(int missing in new[]{1,3})
        foreach(string capture in new[]{"off","on","nan"})
        foreach(string mode in new[]{"stop","retry","reopen","cancel","slip","normal","lost"})
        {
            if(demo && (side!=1 || missing!=3 || capture!="on")) continue;
            string name=demo?(++number).ToString("D2"):$"{mode}-{side}-{missing}-{capture}";
            var items=Item.Layout(2,17);
            var states=new[]{new Transfer(),new Transfer()};
            var trace=new Trace(revision,17,"双手同步","Off",.02,"fixture",2,0,items,states,motion:capture!="off");
            var edges=new List<string>();
            int resume=5+missing, end=mode=="stop"?resume:36;
            for(int step=1;step<=end;step++)
            {
                for(int i=0;i<2;i++)
                {
                    if(i==0 && step>4 && step<resume) continue;
                    var state=states[i];
                    int id=items[i].Id, hand=i==0?side:3-side;
                    bool lost=i==0 && mode=="lost" && step>=resume;
                    bool slip=i==0 && mode=="slip" && step>resume;
                    bool retry=i==0 && mode=="retry" && step>=resume;
                    bool held=step<17 && !lost && !slip && !(retry && step>resume);
                    bool wait=i==0 && (mode!="normal" && (step==3 || step==4) ||
                        mode=="cancel" && step==resume || mode=="reopen" && step==resume+1);
                    var obs=new Observation{FixedStep=step,Owner=held?hand:0,Fresh=true,Bound=held,
                        Raised=held,Inside=step>=14,Still=!held,Supported=!held,Depth=0,X=step*.02f,
                        IntendedRelease=wait || retry || lost || step>=15 && !slip};
                    edges.Clear();
                    state.Step(obs,items[i].SettleSteps,edges.Add);
                    foreach(var edge in edges)
                        trace.ObjectEvent(step,edge,state,hand,id,0,0,0,0,reference:id);
                    trace.Motion(step,state,id,0,capture=="nan" && i==0 && step==resume?float.NaN:obs.X,0,0);
                    if(i==0 && step==resume)
                        Expect(!state.CancelledOpening.HasValue && !state.Carried &&
                            state.OpeningSince==(held && obs.IntendedRelease?step:(int?)null) &&
                            (lost?state.LossReason=="sample_gap":state.Owner==hand && edges.Count==0),
                            "stale opening or carry survived "+name);
                }
                if(step==resume) trace.Snapshot(Path.Combine(root,name),step);
            }
            Expect(states[0].Scored==(mode=="reopen" || mode=="cancel" || mode=="normal") &&
                   states[1].Scored==(mode!="stop") && states[0].Drops==(mode=="slip" || mode=="lost"?1:0),
                   "gap changed release or settlement "+name);
            for(int i=0;i<2;i++) trace.ObjectSummary(end,items[i].Id,0,states[i]);
            trace.Finish(end,TrialStop.Manual);
            trace.Export(Path.Combine(root,name));
        }
    }
}
