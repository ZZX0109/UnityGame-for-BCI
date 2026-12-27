using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Two simultaneous swaps across gaps follow one uninterrupted exchange.
    // Only cup 101 misses observations. Cup 102 always has a valid handoff.
    static void RepeatedExchanges(string root,string revision,bool demo=false)
    {
        int number=0;
        foreach(int first in new[]{1,2})
        foreach(bool reverse in new[]{false,true})
        foreach(bool capture in new[]{true,false})
        foreach(bool pending in new[]{false,true})
        foreach(string mode in new[]{"stop","early","carry"})
        {
            if(demo && (first!=1 || reverse || !capture)) continue;
            string name=demo?(++number).ToString("D2"):$"{first}-{reverse}-{capture}-{pending}-{mode}";
            string folder=Path.Combine(root,name);
            var items=Item.Layout(2,17);
            var states=new[]{new Transfer(),new Transfer()};
            var log=new Trace(revision,17,"双杯换手","Off",.02,"fixture",2,0,items,states,motion:capture);
            var edges=new List<string>();
            int end=mode=="stop"?17:45;
            for(int step=1;step<=end;step++)
            {
                for(int j=0;j<2;j++)
                {
                    int i=reverse?1-j:j;
                    if(i==0 && (step==3 || step==8 || step==9 || step==12 || step>=14 && step<=16))
                        continue;
                    int id=items[i].Id;
                    var state=states[i];
                    int hand=step<5 || step>=10 && step<17?first:3-first;
                    if(i==1) hand=3-hand;
                    bool early=i==0 && mode=="early";
                    bool held=step<(early?18:25);
                    bool opening=i==0 && pending && (step==2 || step==4 || step==5 || step==7 ||
                                 step==10 || step==11 || step==13 || step==17);
                    var sample=new Observation{FixedStep=step,Owner=held?hand:0,Fresh=true,Bound=held,
                        Raised=held,Inside=step>=(early?18:23),Still=!held,Supported=!held,Depth=0,
                        X=step*.02f*(i==0?1:-1),IntendedRelease=opening || step>=(early?18:23)};
                    edges.Clear();
                    state.Step(sample,items[i].SettleSteps,edges.Add);
                    foreach(var edge in edges)
                        log.ObjectEvent(step,edge,state,hand,id,0,0,0,0,reference:id);
                    log.Motion(step,state,id,0,sample.X,0,0);
                    if(step==5 || step==10 || step==17)
                    {
                        bool interrupted=i==0 && step!=5;
                        Expect(state.Owner==hand && state.PreviousSide==3-hand &&
                               state.LossReason==(interrupted?"sample_gap":null) && !state.OpeningSince.HasValue &&
                               !state.CancelledOpening.HasValue && (!interrupted || !state.Carried) &&
                               state.DroppedBy(3-hand,false)==interrupted && !state.DroppedBy(hand,false) &&
                               edges.Count==3 && edges[0]==(interrupted?"lost":"release") &&
                               edges[1]=="grab" && edges[2]=="lift","exchange attribution "+name);
                    }
                }
                if(step==5 || step==10 || step==13 || step==17) log.Snapshot(folder,step);
            }
            Expect(states[0].Drops==2 && states[1].Drops==0 && states[0].Scored==(mode=="carry") &&
                   states[1].Scored==(mode!="stop"),"unverified carry across gap "+name);
            for(int i=0;i<2;i++) log.ObjectSummary(end,items[i].Id,0,states[i]);
            log.Finish(end,TrialStop.Manual);
            log.Export(folder);
        }
    }
}
