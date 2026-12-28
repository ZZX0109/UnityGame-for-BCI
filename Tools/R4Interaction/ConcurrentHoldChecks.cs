using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Two independent virtual holds. Object traversal order must not change
    // cancellation, missing sample attribution or pre-cleanup state.
    static void ConcurrentHolds(string root,string revision,bool demo=false)
    {
        int number=0;
        foreach(int first in new[]{1,2})
        foreach(bool reverse in new[]{false,true})
        foreach(string mode in new[]{"cancel","missing","pending","held","interrupted","off","resume_loss","released_one"})
        {
            if(demo && (first!=1 || reverse)) continue;
            var items=Item.Layout(2,17);
            var states=new[]{new Transfer(),new Transfer()};
            var trace=new Trace(revision,17,"双手同步","Off",.02,"fixture",2,0,items,states,motion:mode!="off");
            var edges=new List<string>();
            int end=mode=="held" || mode=="pending" || mode=="interrupted"?6:34;
            string name=demo?(++number).ToString("D2"):$"{mode}-{first}-{(reverse?1:0)}";
            for(int step=1;step<=end;step++)
            {
                for(int k=0;k<2;k++)
                {
                    int i=reverse?1-k:k;
                    int id=items[i].Id, side=i==0?first:3-first;
                    var state=states[i];
                    bool slip=mode=="resume_loss" && i==0 && step>=7;
                    bool held=!slip && (step<15 || i==1 && mode=="released_one");
                    bool wait=i==0 && mode!="held" && (step>=4 && step<=6 || step>=9 && step<=10);
                    bool request=wait || step>=13 && !slip && !(i==1 && mode=="released_one");
                    var obs=new Observation{FixedStep=step,Owner=held?side:0,Fresh=true,Bound=held,
                        Raised=held,Inside=step>=12,Still=!held,Supported=!held,
                        IntendedRelease=request,X=(i==0?1:-1)*(step>=12?.16f:step*.01f),Depth=0};
                    edges.Clear();
                    state.Step(obs,items[i].SettleSteps,edges.Add);
                    foreach(var edge in edges)
                        trace.ObjectEvent(step,edge,state,side,id,0,0,0,0,reference:id);
                    bool missing=mode=="missing" && i==1 && step==5;
                    trace.Motion(step,state,id,0,missing?float.NaN:obs.X,0,0);
                    if(step==7 && i==0 && !slip)
                        Expect(state.Owner==side && state.Drops==0 && !state.OpeningSince.HasValue &&
                               !state.Carried && edges.Count==0,"cancel did not restore a fresh motion origin");
                }
                if(step==5) trace.Snapshot(Path.Combine(root,name),step);
            }
            for(int i=0;i<2;i++)
            {
                bool placed=end==34 && !(i==0 && mode=="resume_loss" || i==1 && mode=="released_one");
                Expect(states[i].Scored==placed && states[i].Drops==(mode=="resume_loss" && i==0?1:0),
                       "cancel, loss or unfinished hold changed settlement "+name);
                trace.ObjectSummary(end,items[i].Id,0,states[i]);
            }
            trace.Finish(end,mode=="interrupted"?TrialStop.FocusLost:TrialStop.Manual);
            trace.Export(Path.Combine(root,name));
        }
    }
}
