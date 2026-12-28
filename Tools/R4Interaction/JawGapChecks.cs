using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    static void JawGaps(string root,string revision,bool demo=false)
    {
        int cases=0;
        foreach(bool fine in new[]{false,true})
        foreach(int initial in new[]{1,2})
        foreach(bool swap in new[]{false,true})
        foreach(int missing in new[]{1,3})
        foreach(bool occupied in new[]{false,true})
        foreach(var mode in new[]{FeedbackMode.Fake,FeedbackMode.Visual})
        {
            if(demo && (initial!=1 || missing!=3 || mode!=FeedbackMode.Fake)) continue;
            string folder=Path.Combine(root,(++cases).ToString("D2"));
            int tool=fine?302:301, tick=0;
            var spec=new ToolSpec(fine);
            var items=new[]{new Item(tool,Form.Handle,0,0),new Item(310,fine?Form.Eraser:Form.Fruit,0,0,fine)};
            var states=new[]{new Transfer(),new Transfer()};
            var trace=new Trace(revision,17,fine?"镊子连续夹取":"餐夹连续夹取",mode.ToString(),.02,"fixture",2,tool,items,states,motion:true);
            var observer=new HintObserver(trace,mode,.02);
            var jaws=new JawFeedback();
            var clamp=new Clamp();
            var input=new JawControl();
            var grip=new HandleGrip(initial,21);
            var edges=new List<string>();
            var pair=new Pair();
            void Set(float value)
            {
                input.BeginGesture(grip.Side);
                Expect(input.TrySet(grip.Side,value),"unavailable jaw control");
                input.EndGesture();
            }
            for(int i=1;i<=23;i++)
            {
                bool gap=i==7 || i==15;
                bool blind=i==9 || i==17;
                tick+=1+(gap?missing:0);
                if(i==2 || blind) Set(1);
                if(gap || i==6 || i==10 || i==14 || i==18 || i==22)
                {
                    Set(0); Set(1); Set(.90f); Set(1);
                }
                if(i==23) Set(0);
                var previous=grip;
                if(swap && gap) grip=new HandleGrip(3-grip.Side,grip.Joint+1);
                bool fresh=clamp.ObserveInput(input,tick,grip,true,false);
                int old=clamp.Target, tip=blind?0:310;
                bool bound=occupied && (gap || blind);
                pair=new Pair{Grip=grip,Fresh=fresh,Pinching=input.Pinching,HasTipBatch=!blind,
                    Gap=spec.Min,Distance=spec.Span,Left=tip,Right=tip,LeftDot=1,RightDot=1};
                clamp.ObserveReservation(ref pair,310,bound);
                void Tool(string kind,int side,int obj,string why,bool valid=true) =>
                    trace.ToolEvent(tick,kind,side,obj,tool,valid,pair,clamp.Target,why);
                if(swap && gap) Tool("tool_release",previous.Side,0,"release");
                if(i==1 || swap && gap) Tool("tool_grab",grip.Side,0,"grip");
                clamp.Tick(pair,spec);
                if(clamp.AwaitingOpen) input.Cancel();
                if(old==0 && clamp.Target==310) Tool("clamp",grip.Side,310,"opposed");
                if(old==310 && clamp.Target==0)
                    Tool(gap?"lost":"unclamp",previous.Side,310,clamp.Reason,!gap);
                Expect((clamp.Target==310)==(i>=4 && i<=6 || i>=12 && i<=14 || i>=20 && i<=22) &&
                       (clamp.Released==310)==(i==23),"incorrect jaw recovery or release");
                for(int k=0;k<2;k++)
                {
                    int owner=k==0?grip.Side:clamp.Target==310?3:0;
                    int id=items[k].Id;
                    edges.Clear();
                    states[k].Step(new Observation{FixedStep=tick,Owner=owner,Bound=owner!=0 || k==1 && bound,
                        Fresh=k==0 || fresh,ToolSide=grip.Side,Depth=0,SettlementBlocked=true,
                        IntendedRelease=k==1 && i==23},16,edges.Add);
                    foreach(var edge in edges)
                        trace.ObjectEvent(tick,edge,states[k],grip.Side,id,tool,0,0,0,k==1?new PlateRoute():null);
                    trace.Motion(tick,states[k],id,tool,0,0,0);
                }
                int before=observer.Fake.Received.Count;
                observer.BeginStep(tick,true,true);
                jaws.Begin(tick,grip,fresh);
                for(int side=1;side<=2;side++)
                for(int zone=6;zone<=7;zone++)
                {
                    var patch=jaws.Sample(side,310,tool,zone,states[1],tip,.0001f,0);
                    var status=observer.Observe(tick,patch);
                    if(gap) Expect(!patch.Valid && (status==PatchStatus.Drop)==(side==previous.Side),
                                   "gap drop lost or reassigned");
                }
                if(gap)
                {
                    Expect(observer.Fake.Received.Count==before && observer.Receipts[previous.Side-1]=="no_data",
                           "inherited receipt at gap");
                    trace.Snapshot(folder,tick);
                }
            }
            Expect(states[1].Drops==2 && !states[1].Scored,"double drop or false placement");
            observer.Stop();
            trace.ToolEvent(tick,"reset",grip.Side,0,tool,true,pair,0,"reset");
            for(int k=0;k<2;k++) trace.ObjectSummary(tick,items[k].Id,tool,states[k]);
            trace.Finish(tick,TrialStop.Manual);
            trace.Export(folder);
        }
        Console.WriteLine($"PASS {cases} repeated jaw gaps after rapid reopenings");
    }
}
