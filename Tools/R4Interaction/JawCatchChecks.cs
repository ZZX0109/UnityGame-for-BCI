using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Keep the handle in one hand. The other hand claims the target for
    // one step, either while the jaws open or on the next observation.
    static void JawCatch(string[] args)
    {
        if(args.Length==0) return;
        int cases=0;
        foreach(bool fine in new[]{false,true})
        foreach(int side in new[]{1,2})
        foreach(bool reverse in new[]{false,true})
        foreach(int delay in new[]{0,1})
        foreach(int hz in new[]{50,100})
        foreach(int cycles in new[]{1,2,3})
        foreach(int offset in new[]{-1,0,1})
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        {
            int tool=fine?302:301, other=3-side, claim=7+delay;
            int period=hz*180/1000, again=5+cycles*period+offset, end=again+2;
            var spec=new ToolSpec(fine);
            var items=new[]{new Item(tool,Form.Handle,0,0),new Item(310,fine?Form.Eraser:Form.Fruit,0,0,fine)};
            var states=new[]{new Transfer(),new Transfer()};
            var target=states[1];
            var grip=new HandleGrip(side,18);
            var clamp=new Clamp();
            var control=new JawControl();
            var jaws=new JawFeedback();
            var motion=new JawSlip();
            var route=new PlateRoute();
            var edges=new List<string>();
            var pair=new Pair();
            string layout=$"catch_{tool}_{side}_{reverse}_{delay}_{hz}_{cycles}_{offset}";
            var log=new Trace(args[1],17,layout,mode.ToString(),1f/hz,"fixture",2,tool,items,states,true);
            var hints=mode==FeedbackMode.Off?null:new HintObserver(log,mode,1f/hz);
            for(int t=1;t<=end;t++)
            {
                bool bound=t==claim, direct=bound && items[1].AllowsHand;
                bool data=t<=7 || t>=again-3;
                if(t==2 || t==7 || t==again-3 || t==end)
                {
                    control.BeginGesture(side);
                    Expect(control.TrySet(side,t==7 || t==end?0:1),"lost handle after brief claim");
                }
                clamp.ObserveInput(control,t,grip,true,false);
                pair=new Pair{Grip=grip,Fresh=true,HasTipBatch=data,Left=data?310:0,Right=data?310:0,
                    LeftDot=1,RightDot=1,Gap=spec.Min,Distance=spec.Span,Pinching=control.Pinching};
                clamp.ObserveReservation(ref pair,310,bound);
                int old=clamp.Target;
                // The target moved 60 mm while unobserved. Only the new 2 mm
                // displacement after attachment can supply the next slip.
                float x=t<=7?0:.06f;
                float z=t==5 || t==6 || t==again || t==again+1?.002f:0;
                motion.Measure(t,old,ref pair,x,0,z);
                if(!data || t==again-3)
                    Expect(!pair.SlipFor(310).HasValue,"missing batch supplied a displacement");
                if(t==again) Expect(pair.SlipFor(310)==.002f,"slip inherited the old origin");
                void Tool(string kind,int id,string reason,bool ok=true) =>
                    log.ToolEvent(t,kind,side,id,tool,ok,pair,clamp.Target,reason);
                if(t==1) Tool("tool_grab",0,"grip");
                clamp.Tick(pair,spec);
                if(clamp.AwaitingOpen) control.Cancel();
                bool held=clamp.Target==310, opened=clamp.Released==310;
                if(old==0 && held) Tool("clamp",310,"opposed");
                if(old!=0 && !held) Tool(opened?"unclamp":"lost",310,clamp.Reason,opened);
                Expect(held==(t>=4 && t<7 || t>=again-1 && t<end) && opened==(t==7 && delay==1 || t==end),
                    "claim certified an unclamp or inherited a closed gesture");
                route.Observe(t,PlateZone.Outside,false,held,!held && !bound,opened,grip);
                for(int j=0;j<2;j++)
                {
                    int i=reverse?1-j:j;
                    int owner=i==0?side:held?3:direct?other:0, prior=states[i].Owner;
                    var o=new Observation{FixedStep=t,Fresh=true,Owner=owner,Bound=owner!=0 || bound,Depth=0,
                        ToolSide=side,SettlementBlocked=true,IntendedRelease=i==1 && (opened || prior==other)};
                    edges.Clear();
                    states[i].Step(o,items[i].SettleSteps,edges.Add);
                    foreach(var edge in edges)
                        log.ObjectEvent(t,edge,states[i],side,items[i].Id,tool,0,0,0,prior==3?route:null);
                    log.Motion(t,states[i],items[i].Id,tool,i==1?x:0,0,i==1?z:0);
                }
                Expect(target.DroppedBy(side,true)==(t==7 && delay==0) && target.Owner==(held?3:direct?other:0)
                    && !target.Scored && target.Drops==(delay==0 && t>=7?1:0),"changed departure or target");
                if(hints==null) continue;
                hints.BeginStep(t,true,true);
                jaws.Begin(t,grip,true);
                int before=hints.AcceptedCount;
                for(int n=0;n<2;n++)
                {
                    var patch=jaws.Sample(side,310,tool,reverse?7-n:6+n,target,pair.Left,.0001f,pair.SlipFor(310));
                    var status=hints.Observe(t,patch);
                    Expect(data || status==PatchStatus.NoData,"missing tip reported contact");
                    if(t==7) Expect(status==(delay==0?PatchStatus.Drop:PatchStatus.Released),"wrong jaw exit cue");
                }
                hints.Observe(t,new PatchSample{Side=other,Id=310,Zone=0,Tool=tool,Held=direct,Gap=direct?0f:.004f});
                if(!data) Expect(before==hints.AcceptedCount,"pulse without a contact");
                if(t==again)
                {
                    bool request=mode!=FeedbackMode.Visual && again-5>=period;
                    string expected=mode==FeedbackMode.Visual?"visual":!request?"cooldown":
                        mode==FeedbackMode.Fake?"simulated":"unsupported";
                    Expect(hints.Receipts[side-1]==expected && hints.LastHint[side-1]=="slip  #310" &&
                        hints.AcceptedCount-before==(request?1:0),"stale sliding state across missing batches");
                }
            }
            hints?.Stop();
            log.ToolEvent(end,"reset",side,0,tool,true,pair,0,"reset");
            for(int i=0;i<2;i++) log.ObjectSummary(end,items[i].Id,tool,states[i]);
            log.Finish(end,TrialStop.Manual);
            log.Export(Path.Combine(args[0],"jaw-catch"));
            cases++;
        }
        System.Console.WriteLine($"PASS {cases} jaw releases, brief claims and missing tip batches");
    }
}
