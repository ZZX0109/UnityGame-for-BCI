using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Replay the same completed step with both object enumeration orders.
    // A host binding is an observation, independent of the old jaw gesture.
    static void JawExchanges(string root,string revision,bool demo=false)
    {
        int number=0;
        foreach(int first in new[]{1,2})
        foreach(bool fine in new[]{false,true})
        foreach(bool swap in new[]{true,false})
        foreach(bool reverse in new[]{false,true})
        foreach(string claim in new[]{"free","target","blind","neighbor","split","dual"})
        {
            if(demo && (reverse || first!=1)) continue;
            int tool=fine?302:301, incoming=swap?3-first:first;
            string name=demo?(++number).ToString("D2"):$"{tool}-{first}-{swap}-{reverse}-{claim}";
            var spec=new ToolSpec(fine);
            var shape=fine?Form.Eraser:Form.Fruit;
            var items=new[]{new Item(tool,Form.Handle,0,0),new Item(310,shape,0,0,fine),
                new Item(311,shape,0,0,fine)};
            var states=new[]{new Transfer(),new Transfer(),new Transfer()};
            var log=new Trace(revision,17,fine?"镊子交接":"餐夹交接","Fake",.02,"fixture",3,tool,items,states,motion:true);
            var hints=new HintObserver(log,FeedbackMode.Fake,.02);
            var jaws=new JawFeedback();
            var input=new JawControl();
            var clamp=new Clamp();
            var edges=new List<string>();
            var pair=new Pair();
            string folder=Path.Combine(root,name);
            for(int step=1;step<=12;step++)
            {
                int side=step<7?first:incoming;
                var grip=new HandleGrip(side,step<7?21:22);
                if(step==2 || step==10)
                {
                    input.BeginGesture(side);
                    Expect(input.TrySet(side,1),"new gesture refused "+name);
                }
                clamp.ObserveInput(input,step,grip,true,false);
                bool collision=step==7 || step==8;
                bool blind=collision && claim=="blind";
                bool split=collision && (claim=="split" || claim=="dual");
                bool Bound(int id) => collision && (id==310 && (claim=="target" || claim=="blind" || claim=="dual") ||
                    id==311 && (claim=="neighbor" || split));
                pair=new Pair{Grip=grip,Fresh=true,Pinching=input.Pinching,Gap=spec.Min,Distance=spec.Span,
                    HasTipBatch=!blind,Left=blind?0:310,Right=blind?0:split?311:310,
                    LeftDot=1,RightDot=1};
                int old=clamp.Target;
                for(int n=1;n<=2;n++)
                {
                    int id=items[reverse?3-n:n].Id;
                    clamp.ObserveReservation(ref pair,id,Bound(id));
                }
                void Tool(string kind,int actor,int obj,string why,bool ok=true) =>
                    log.ToolEvent(step,kind,actor,obj,tool,ok,pair,clamp.Target,why);
                if(step==7) Tool("tool_release",first,0,"release");
                if(step==1 || step==7) Tool("tool_grab",side,0,"grip");
                clamp.Tick(pair,spec);
                if(clamp.AwaitingOpen) input.Cancel();
                if(old==0 && clamp.Target!=0) Tool("clamp",side,310,"opposed");
                if(old!=0 && clamp.Target==0) Tool("lost",first,310,clamp.Reason,false);
                if(step==7)
                    Expect(old==310 && !pair.Pinching && clamp.Reason=="grip_changed" &&
                           pair.Reserved==(Bound(310) || split) && pair.TetherReserved==Bound(310) &&
                           pair.LeftReserved==Bound(pair.Left) && pair.RightReserved==Bound(pair.Right) &&
                           !input.TrySet(first,1) && !input.TrySet(side,1),"inherited grip "+name);
                Expect(clamp.Target==((step>=4 && step<7 || step==12)?310:0) && clamp.Released==0,
                       "stale clamp or false release "+name);
                var transitions=new GripTransitions();
                for(int k=0;k<3;k++)
                {
                    int i=reverse?2-k:k;
                    int id=items[i].Id, prior=states[i].Owner;
                    // A second occupied prop has no verified owner. The free
                    // hand can only take over one target at a time.
                    bool direct=Bound(id) && items[i].AllowsHand && !(claim=="dual" && id==311);
                    int owner=i==0?side:clamp.Target==id?3:direct?3-side:0;
                    var obs=new Observation{FixedStep=step,Owner=owner,Bound=owner!=0 || Bound(id),
                        Fresh=true,ToolSide=side,IntendedRelease=prior!=3 && prior!=0 && prior!=owner,
                        Depth=0,SettlementBlocked=true};
                    edges.Clear();
                    states[i].Step(obs,16,edges.Add);
                    foreach(var edge in edges) log.ObjectEvent(step,edge,states[i],side,id,tool,0,0,0);
                    // Schematic coordinates for the offline replay only.
                    log.Motion(step,states[i],id,tool,(step-6)*.002f,0,(i-1)*.03f);
                    transitions.Add(prior,states[i].Owner);
                }
                if(step==7)
                    Expect(states[1].Drops==1 && states[1].DroppedBy(first,true) &&
                           !states[1].DroppedBy(incoming,false) && !transitions.ShouldWithdraw(incoming,true) &&
                           transitions.ShouldWithdraw(first,true)==(swap && (fine || claim=="free")),
                           "wrong actor at exchange "+name);
                int before=hints.Fake.Received.Count;
                hints.BeginStep(step,true,true);
                jaws.Begin(step,grip,true);
                for(int hand=1;hand<=2;hand++)
                for(int zone=6;zone<=7;zone++)
                {
                    var patch=jaws.Sample(hand,310,tool,zone,states[1],zone==6?pair.Left:pair.Right,.0001f,0);
                    if(step==7) Expect(!patch.Valid && patch.Dropped==(hand==first),"stale feedback "+name);
                    hints.Observe(step,patch);
                }
                if(step==7) Expect(hints.Fake.Received.Count==before,"pulse at handoff "+name);
                if(step==7 || step==8 || step==12) log.Snapshot(folder,step);
            }
            Expect(!states[1].Scored && states[1].Drops==1 && states[1].LastSide==incoming,
                   "incorrect recovery "+name);
            hints.Stop();
            log.ToolEvent(12,"reset",incoming,0,tool,true,pair,0,"reset");
            for(int i=0;i<3;i++) log.ObjectSummary(12,items[i].Id,tool,states[i]);
            log.Finish(12,TrialStop.Manual);
            log.Export(folder);
        }
    }
}
