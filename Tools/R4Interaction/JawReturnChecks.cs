using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // A one-step claim coincides with opening. Keep the handle bound while
    // the tips go blind, then replace the binding just before they return.
    static void JawReturn(string[] args)
    {
        if(args.Length==0) return;
        int cases=0;
        foreach(bool fine in new[]{false,true})
        foreach(int first in new[]{1,2})
        foreach(bool swap in new[]{false,true})
        foreach(int next in new[]{310,311})
        foreach(int lead in new[]{6,7})
        foreach(int lag in new[]{1,2})
        foreach(int hz in new[]{50,100})
        foreach(string variant in new[]{"Fake","Visual","Off","Unsupported","Stop"})
        {
            bool stop=variant=="Stop";
            var mode=stop?FeedbackMode.Fake:Enum.Parse<FeedbackMode>(variant);
            int tool=fine?302:301, incoming=swap?3-first:first;
            int resume=8+hz*360/1000, both=resume+lag, close=both+2, end=close+3;
            var shape=fine?Form.Eraser:Form.Fruit;
            var items=new[]{new Item(tool,Form.Handle,0,0),new Item(310,shape,0,0,fine),new Item(311,shape,0,0,fine)};
            var states=new[]{new Transfer(),new Transfer(),new Transfer()};
            string layout=$"return_{tool}_{first}_{incoming}_{next}_{lead}_{lag}_{hz}_{variant}";
            var trace=new Trace(args[1],17,layout,mode.ToString(),1f/hz,"fixture",3,tool,items,states,true);
            var hints=mode==FeedbackMode.Off?null:new HintObserver(trace,mode,1f/hz);
            var spec=new ToolSpec(fine);
            var clamp=new Clamp();
            var input=new JawControl();
            var jaws=new JawFeedback();
            var slip=new JawSlip();
            var edges=new List<string>();
            var route=new PlateRoute();
            var pair=new Pair();
            int stoppedAt=-1;
            for(int t=1;t<=end;t++)
            {
                int side=t<resume-1?first:incoming;
                var grip=new HandleGrip(side,t<resume-1?41:42);
                if(t==2 || t==7 || t==resume || t==end)
                {
                    input.BeginGesture(side);
                    Expect(input.TrySet(side,t==7 || t==end?0:1),"new binding rejected a fresh gesture");
                    input.EndGesture();
                }
                clamp.ObserveInput(input,t,grip,true,false);
                int Tip(int zone) => t<8?310:t>=both || t>=resume && zone==lead?next:0;
                int old=clamp.Target;
                pair=new Pair{Grip=grip,Fresh=true,HasTipBatch=t<8 || t>=resume,
                    Left=Tip(6),Right=Tip(7),LeftDot=1,RightDot=1,Gap=spec.Min,Distance=spec.Span,
                    Penetration=.0001f,Pinching=input.Pinching};
                clamp.ObserveReservation(ref pair,310,t==7);
                float x=t<8?0:.06f, z=t==5 || t==6 || t==close+1 || t==close+2?.002f:0;
                slip.Measure(t,old,ref pair,x,0,z);
                void Tool(string kind,int actor,int obj,string why,bool ok=true) =>
                    trace.ToolEvent(t,kind,actor,obj,tool,ok,pair,clamp.Target,why);
                if(t==resume-1) Tool("tool_release",first,0,"release");
                if(t==1 || t==resume-1) Tool("tool_grab",side,0,"grip");
                if(t==1 || t==8 || t==resume || t==both)
                    Tool("tip_contact",side,pair.Left==pair.Right?pair.Left:0,"change");
                clamp.Tick(pair,spec);
                if(clamp.AwaitingOpen) input.Cancel();
                if(old==0 && clamp.Target!=0) Tool("clamp",side,clamp.Target,"opposed");
                if(old!=0 && clamp.Target==0) Tool(t==7?"lost":"unclamp",side,old,clamp.Reason,t!=7);
                Expect(clamp.Target==(t>=4 && t<7?310:t>=close && t<end?next:0) &&
                       clamp.Released==(t==end?next:0),"blind or unilateral contact acquired a target");
                if(t>=resume && t<=both) Expect(!pair.SlipFor(next).HasValue,"stale displacement after rebind");
                if(t==close+1) Expect(pair.SlipFor(next)==.002f,"wrong displacement reference");
                for(int i=0;i<3;i++)
                {
                    int id=items[i].Id, prior=states[i].Owner;
                    bool claim=id==310 && t==7;
                    int owner=i==0?side:clamp.Target==id?3:claim && items[i].AllowsHand?3-first:0;
                    edges.Clear();
                    states[i].Step(new Observation{FixedStep=t,Owner=owner,ToolSide=side,Fresh=true,
                        Bound=owner!=0 || claim,Depth=0,SettlementBlocked=true,
                        IntendedRelease=prior==3?clamp.Released==id:prior!=0 && prior!=owner},
                        items[i].SettleSteps,edges.Add);
                    foreach(string edge in edges)
                        trace.ObjectEvent(t,edge,states[i],side,id,tool,0,0,0,prior==3?route:null);
                    trace.Motion(t,states[i],id,tool,i==0?0:x,0,i==0?0:z);
                }
                if(hints==null) continue;
                jaws.Begin(t,grip,true);
                int before=hints.AcceptedCount;
                bool active=hints.BeginStep(t,true,true);
                Expect(active==(!stop || t<=close),"feedback restarted after stop");
                for(int hand=1;hand<=2;hand++)
                for(int i=1;i<=2;i++)
                for(int zone=6;zone<=7;zone++)
                {
                    int id=items[i].Id;
                    var patch=jaws.Sample(hand,id,tool,zone,states[i],Tip(zone),.0001f,pair.SlipFor(id));
                    var status=hints.Observe(t,patch);
                    if(t<8) continue;
                    int start=zone==lead?resume:both;
                    if(!active || t<start || id!=next || hand!=incoming)
                        Expect(status==PatchStatus.NoData,"contact leaked across blind target or grip");
                    else if(t==start) Expect(status==PatchStatus.Pending,"first sample confirmed a tip");
                    else if(t==start+1) Expect(status==PatchStatus.Touch,"second sample missed a tip");
                }
                if(t>=8)
                {
                    bool cue=t==resume+1 || t==close+1 || t==close+2;
                    Expect(hints.AcceptedCount-before==(active && cue && mode!=FeedbackMode.Visual?1:0),
                           "duplicate or missing cue after staggered return");
                }
                if(stop && t==close) { hints.Stop(FeedbackStop.User); stoppedAt=hints.AcceptedCount; }
            }
            if(stop) Expect(hints.AcceptedCount==stoppedAt,"post-stop request");
            hints?.Stop();
            trace.ToolEvent(end,"reset",incoming,0,tool,true,pair,0,"reset");
            for(int i=0;i<3;i++) trace.ObjectSummary(end,items[i].Id,tool,states[i]);
            trace.Finish(end,TrialStop.Manual);
            trace.Export(Path.Combine(args[0],"jaw-return"));
            cases++;
        }
        Console.WriteLine($"PASS {cases} staggered jaw returns with new bindings and long gaps");
    }
}
