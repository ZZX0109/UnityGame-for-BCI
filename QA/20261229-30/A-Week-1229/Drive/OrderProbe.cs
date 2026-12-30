// Offline only. Compiled against the shipped A3 managed assembly or exact D sources.
// No UnityEngine references, system input, device IO, or driving APIs.
using System;
using GooseCove.Breakfast;

sealed class OrderProbe
{
    readonly BreakfastOrder g;
    readonly BreakfastDock permit;
    readonly string scenario;
    long seq,ms,dockSeq;
    static int failures;
    static string label;
    static void Require(bool cond, string where)
    {
        if(!cond)throw new Exception(where);
    }
    OrderProbe(int level, Source source, string name)
    {
        scenario=name;
        permit=new BreakfastDock("s","s",7,false,level==2?"blocked_cup":level==3?"cup_toast":"cup");
        g=new BreakfastOrder(level,1,74,level==2?Layout.Blocked:level==3?Layout.Side:Layout.Clear,7,source,permit);
        Grant();
    }
    void Grant()
    {
        Require(permit.Receive(new DockFrame{version="1.0",source="C",kind="dock",vehicleId="E50",
            phase="docked",clock="station-fixed",session="s",runId="s",epoch=7,seq=++dockSeq,
            sourceUnit="s",sourceTime=ms*.001,receivedTime=ms*.001,fresh=true,docked=true,
            driveLocked=true},ms*.001),"grant");
    }
    bool Send(Motion m, Food food, Point pos, int age=0, bool stillSupported=false)
    {
        ms+=20;
        Grant();
        return g.Feed(new Sample{epoch=7,hand=1,at=ms-age,ticket=g.Ticket+(m==Motion.Begin?1:0),
            seq=++seq,item=food,motion=m,pos=pos,tracked=true,
            contact=m==Motion.Begin||m==Motion.Push,open=m==Motion.Release||m==Motion.Open,
            supported=m==Motion.Begin||m==Motion.Move||stillSupported},ms);
    }
    bool Begin()=>Send(Motion.Begin,g.Target,g.Home);
    void Prepare()
    {
        if(g.Level==2)
        {
            Require(!Begin() && g.Reason=="blocked" && !g.AwaitingClear,"blocked");
            for(int i=0;i<10;++i)Require(Send(Motion.Push,Food.Box,g.Box.Right(-62).Up(45)),"push");
            Require(!g.Blocked,"still blocked");
        }
        if(g.Level==3)Require(!Send(Motion.Begin,Food.Bread,g.Bread) && g.Reason=="wrong_item"
                && !g.AwaitingClear,"wrong item");
    }
    void Place()
    {
        int prior=g.Count;
        Require(Begin(),"begin");
        Food item=g.Target;
        Point pad=g.Area(item);
        for(int i=1;i<=11;i++)Require(Send(Motion.Move,item,g.Home.Up(Math.Clamp((20*i-80)*9/10,0,116))),"lift");
        Require(g.Lifted && g.Stable,"lift evidence");
        Require(Send(Motion.Move,item,pad.Up(116)) && g.Inside,"inside");
        Require(Send(Motion.Release,item,pad.Up(116)) && !g.AwaitingClear,"release");
        for(int i=1;i<=23 && g.Busy;i++)
            Require(Send(Motion.Rest,item,pad.Up(Math.Max(pad.Y,116-i*i*2))),"rest");
        Require(g.Count==prior+1 && !g.Busy && !g.AwaitingClear,"placement");
    }
    void End(string reason)
    {
        g.Abort(reason,ms+1);
        var r=permit.Result;
        Require(g.Terminal && !g.Busy && g.State==Step.Aborted && r.status=="aborted" &&
            r.reason==reason && !r.pending && r.handsFree && !g.AwaitingClear,"unclean abort");
        g.Abort("second",ms+2);
        Require(permit.Result==r && r.reason==reason && !g.Tick(ms+3),"duplicate terminal");
    }
    void MouseScenario()
    {
        Prepare();
        if(scenario=="complete" || scenario.StartsWith("half_"))
        {
            Place();
            if(g.Level==3)
            {
                Require(g.Count==1 && !g.Terminal && permit.Result==null && g.Target==Food.Bread,"half pending");
                if(scenario=="half_focus" || scenario=="half_escape")
                {
                    End(scenario=="half_focus"?"focus_lost":"interrupted");
                    Require(g.Count==1,"lost half");
                    return;
                }
                if(scenario=="half_permit_timeout")
                {
                    ms+=201;
                    Require(!g.Tick(ms) && permit.Revoked && g.Count==1,"permit revocation at half");
                    End("dock_lost");
                    return;
                }
                Require(!Send(Motion.Begin,Food.Cup,g.Cup) && g.Reason=="duplicate" && !g.AwaitingClear,"duplicate");
                Place();
            }
            Require(g.State==Step.Complete && permit.Result.status=="ended" && permit.Result.handsFree &&
                    !permit.Result.pending && g.Count==g.Goal,"complete");
            return;
        }
        Require(Begin() && !g.AwaitingClear,"hold");
        if(scenario=="hold_focus")End("focus_lost");
        else if(scenario=="hold_stale45")
        {
            ms+=60; Grant();
            Require(!Send(Motion.Move,g.Target,g.Home,45) && !g.Busy && g.Reason=="stale","sample age");
            End("stale");
        }
        else if(scenario=="hold_permit200")
        {
            // The initial press is at an exact whole-millisecond time. Use the
            // actual dock deadline to avoid adding a hidden tolerance.
            Require(!permit.Allowed(ms*.001+BreakfastDock.TimeoutSeconds) && permit.Revoked,"permit expiry");
            ms+=201;
            Require(!g.Tick(ms) && g.Reason=="dock_lost","lost permit");
            End("dock_lost");
        }
        else if(scenario=="hold_gap151")
        {
            ms+=150;
            Require(g.Tick(ms) && g.Busy,"gap 150");
            Require(!g.Tick(++ms) && !g.Busy && g.Reason=="timeout" && g.Count==0 &&
                !g.AwaitingClear && permit.Result==null,"gap 151");
            Require(Begin(),"fresh mouse retry");
            End("interrupted");
        }
        else throw new Exception("unknown scenario");
    }
    bool Fact(BreakfastFacts facts,string name,string id,bool support)
    {
        ms+=20;
        Grant();
        var f=new BreakfastFacts.Frame{runId="s",session="s",version="1.0",source="A",kind="grasp",
            frameId="table-m",phase=name,holdId=id,hand="right",epoch=7,sourceSeq=++seq,physicsStep=seq,
            objectId=(int)Food.Cup,tracked=true,supported=support,explicitOpen=name=="open",
            pose=new float[]{g.Cup.X*.001f,0,g.Cup.Z*.001f,0,0,0,1}};
        return facts.Read(f,ms,ms,true);
    }
    void ExternalScenario()
    {
        bool mapped=scenario.StartsWith("facts_");
        var facts=new BreakfastFacts(g,"s","s");
        bool Start(string id)=>mapped?Fact(facts,"start",id,true):Begin();
        bool Open(bool support)=>mapped?Fact(facts,"open","a",support):
            Send(Motion.Open,Food.Cup,g.Cup,0,support);
        Require(Start("a") && g.AwaitingClear,"external start");
        ms+=151;
        Require(!g.Tick(ms) && !g.Busy && g.AwaitingClear && g.Reason=="timeout","timeout");
        Require(!Open(true) && g.AwaitingClear,"supported open accepted");
        if(scenario.EndsWith("_pending"))
        {
            g.Abort("terminated",ms+1);
            Require(permit.Result.pending && !permit.Result.handsFree && g.Count==0,"pending");
            return;
        }
        if(scenario.EndsWith("_fresh"))
        {
            Require(Open(false) && !g.AwaitingClear && Start("b") && g.Busy,"clear then retry");
            return;
        }
        bool admitted=Start("b");
        Require(!admitted && !g.Busy && g.AwaitingClear && g.Ticket==1 &&
            (!mapped || facts.Holder=="a"),"regrasp_despite_pending_clear");
        Require(Open(false) && !g.AwaitingClear && Start("b") && g.Busy,"clear then same ID retry");
    }
    void Run()
    {
        string result="PASS",why="";
        try { if(g.Input==Source.External)ExternalScenario(); else MouseScenario(); }
        catch(Exception e){result="FAIL";why=e.Message.Replace(',',' ');failures++;}
        Console.WriteLine($"{label},{g.Input},{g.Level},{scenario},{result},{why},{g.Count},{g.State},{g.Ticket},{g.AwaitingClear},{permit.Result?.status},{permit.Result?.pending},{permit.Result?.handsFree}");
    }
    public static int Main(string[] args)
    {
        label=args[0];
        Console.WriteLine("target,source,level,scenario,check,reason,count,state,ticket,awaitingClear,terminal,pending,handsFree");
        foreach(var source in new[]{Source.Mouse,Source.Synthetic})
        {
            foreach(int level in new[]{5,2,3})
                foreach(string name in new[]{"complete","hold_focus","hold_stale45","hold_permit200","hold_gap151"})
                    new OrderProbe(level,source,name).Run();
            foreach(string name in new[]{"half_focus","half_escape","half_permit_timeout"})
                new OrderProbe(3,source,name).Run();
        }
        foreach(string scope in new[]{"direct","facts"})
            foreach(string name in new[]{"pending","fresh","regrasp"})
                new OrderProbe(5,Source.External,scope+"_"+name).Run();
        return failures>0?2:0;
    }
}
