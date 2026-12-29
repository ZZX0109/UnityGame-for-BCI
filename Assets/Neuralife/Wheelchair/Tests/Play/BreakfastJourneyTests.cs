#if UNITY_EDITOR
using System.Collections;
using GooseCove.Breakfast;
using Neuralife.Integration;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        [UnityTest] public IEnumerator LinkedBreakfastNormal()=>LinkedBreakfast(false);
        [UnityTest] public IEnumerator LinkedBreakfastFocusLoss()=>LinkedBreakfast(true);

        [UnityTest] public IEnumerator LinkedBreakfastCup()=>StationOrder(5);
        [UnityTest] public IEnumerator LinkedBreakfastPush()=>StationOrder(2);
        [UnityTest] public IEnumerator LinkedBreakfastPair()=>StationOrder(3);
        [UnityTest] public IEnumerator LinkedBreakfastPairDisconnect()=>StationOrder(3,"disconnect");
        [UnityTest] public IEnumerator LinkedBreakfastStalePointer()=>StationOrder(5,"stale");
        [UnityTest] public IEnumerator LinkedBreakfastPointerExit()=>StationOrder(5,"tracking_lost");
        [UnityTest] public IEnumerator LinkedBreakfastRepeatedPress()=>StationOrder(5,"ambiguous_edges");

        IEnumerator StationOrder(int level,string fault=null)
        {
            yield return LoadE50();
            Assert.True(BreakfastStation.Install(room.gameObject));
            var adapter=room.GetComponent<BreakfastStation>();
            Assert.False(adapter.TryStart(level));
            var original=Physics.simulationMode;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                WithMouse(step=>{
                    DriveToTable(step,out var parked,false);
                    step(Vector2.zero,false);
                    room.enabled=true;
                    adapter.TestClockMs=BreakfastTable.Now+1;
                    Assert.False(adapter.TryStart(4));
                    Assert.True(adapter.TryStart(level));
                    Assert.False(adapter.TryStart(level));
                    var order=adapter.Order;
                    var game=order.Game;
                    Assert.AreEqual(level,game.Level);
                    Assert.AreEqual(Source.Synthetic,game.Input);
                    Assert.AreEqual(room.Current.session,order.RunId);
                    Assert.AreEqual(level==3?2:1,game.Goal);
                    Assert.AreEqual(level==5?Layout.Clear:level==3?Layout.Side:Layout.Blocked,game.Layout);
                    var eye=Camera.main;
                    adapter.TestClockMs=BreakfastTable.Now+1;
                    step(Vector2.zero,false);
                    Vector2 Project(Point p)
                    {
                        var pixel=eye.WorldToScreenPoint(order.transform.TransformPoint(
                            new Vector3(p.X,p.Y,p.Z)*.001f));
                        Assert.True(pixel.z>0 && eye.pixelRect.Contains(pixel),$"Offscreen {pixel}");
                        return pixel;
                    }
                    void Tick()
                    {
                        step(Vector2.zero,false);
                        if(room.AtTable)order.SendMessage("LateUpdate");
                        Assert.AreEqual(parked,axle.position);
                        Assert.False(room.Authorized);
                    }
                    void Send(Point p,bool down=false,bool held=true,bool up=false)
                    {
                        Assert.True(room.AtTable && room.Current.driveLocked,adapter.Result.reason);
                        adapter.TestClockMs+=20;
                        adapter.SamplePointer(Project(p),down,held,up);
                        Tick();
                    }
                    void Reject(Point p,string reason,int count)
                    {
                        Send(p,true);
                        Assert.AreEqual(reason,game.Reason);
                        Assert.AreEqual(count,game.Count);
                        Assert.AreEqual(Step.Waiting,game.State);
                        Send(p,false,false,true);
                    }
                    void Lift(Point p)
                    {
                        Send(p,true);
                        for(int i=0;i<16;i++)Send(p);
                        Assert.True(game.Stable && game.Lifted && !adapter.HandsFree,game.Reason);
                    }
                    void Place(Food item,int count)
                    {
                        var target=game.Area(item);
                        Send(target);
                        Assert.True(game.Inside,game.Reason);
                        Send(target,false,false,true);
                        Assert.AreEqual(Step.Settling,game.State,game.Reason);
                        Assert.AreEqual(count,game.Count);
                        Assert.True(adapter.Pending);
                        for(int i=0;i<32 && game.Count==count;i++)Send(target,false,false);
                        Assert.AreEqual(count+1,game.Count,game.Reason);
                    }
                    var cup=game.Cup.Up(85);
                    var bread=game.Bread.Up(22);
                    if(level==2)
                    {
                        Reject(cup,"blocked",0);
                        var box=game.Box.Up(45);
                        Send(box,true);
                        for(int i=1;i<=16;i++)Send(box.Right(i*12));
                        Send(box.Right(192),false,false,true);
                        Assert.False(game.Blocked);
                    }
                    if(level==3)Reject(bread,"wrong_item",0);
                    Lift(cup);
                    if(fault!=null && fault!="disconnect")
                    {
                        adapter.TestClockMs+=20;
                        if(fault=="tracking_lost")adapter.SamplePointer(new Vector2(-1,-1),false,true,false);
                        else if(fault=="stale")
                        {
                            adapter.SamplePointer(Project(cup),false,true,false);
                            adapter.TestClockMs+=BreakfastOrder.ContactAge;
                        }
                        else
                        {
                            adapter.SamplePointer(Project(cup),false,false,true);
                            adapter.SamplePointer(Project(cup),true,true,false);
                        }
                        Tick();
                        Assert.AreEqual(fault,adapter.Result.reason);
                        Assert.AreEqual(0,game.Count);
                    }
                    else
                    {
                        Place(Food.Cup,0);
                        if(level==3)
                        {
                            Assert.AreEqual(Food.Bread,game.Target);
                            Assert.IsNull(game.Dock.Result,"First slot cannot terminate the station");
                            Assert.True(room.AtTable && room.Current.driveLocked && adapter.Pending);
                            if(fault=="disconnect")
                            {
                                room.Advance(new DriveSample{Valid=false},"Desktop","BuildOutput/Wheelchair");
                                Assert.AreEqual(1,game.Count);
                            }
                            else
                            {
                                Reject(game.Area(Food.Cup).Up(92),"duplicate",1);
                                Lift(bread);
                                Place(Food.Bread,1);
                            }
                        }
                    }
                    Assert.False(room.AtTable || room.Authorized);
                    Assert.AreEqual(parked,axle.position);
                    Assert.NotNull(game.Dock.Result);
                    Assert.AreEqual(level==5?"cup":level==2?"blocked_cup":"cup_toast",game.Dock.Result.task);
                    Assert.AreEqual(fault==null?"ended":"aborted",game.Dock.Result.status);
                    Assert.AreEqual(fault==null?"completed":"aborted",adapter.Result.status);
                    Assert.AreEqual("Synthetic",game.Dock.Result.input);
                    Assert.AreEqual("C.station",game.Dock.Result.permit);
                    Assert.False(room.transform.Find("Cup reference").GetComponent<Renderer>().forceRenderingOff);
                    Assert.AreSame(eye,Camera.main);
                    Debug.Log($"[BreakfastStation] level={level} fault={fault} {adapter.Result.status} {room.TrialFolder} {order.LogPath}");
                },true);
            }
            finally{Physics.simulationMode=original;}
        }

        IEnumerator LinkedBreakfast(bool fault)
        {
            yield return LoadE50();
            Assert.True(BreakfastStation.Install(room.gameObject));
            var adapter=room.GetComponent<BreakfastStation>();
            Assert.False(adapter.TryStart());
            var original=Physics.simulationMode;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                WithMouse(step=>{
                    DriveToTable(step,out var parked,false);
                    step(Vector2.zero,false);
                    Assert.False(adapter.TryStart(),"Disabled component must not grant a task");
                    room.enabled=true;
                    adapter.TestClockMs=BreakfastTable.Now+1;
                    Assert.True(adapter.TryStart());
                    Assert.False(adapter.TryStart(),"Duplicate entry");
                    var order=adapter.Order;
                    var game=order.Game;
                    var reference=room.transform.Find("Cup reference").GetComponent<Renderer>();
                    Assert.True(reference.forceRenderingOff);
                    Assert.AreEqual(Source.Synthetic,game.Input);
                    Assert.AreEqual(room.Current.session,order.RunId);
                    Assert.True(game.Blocked && room.Current.driveLocked);
                    // The synthetic timeline starts after the view finishes loading.
                    adapter.TestClockMs=BreakfastTable.Now+1;
                    step(Vector2.zero,false);
                    Vector2 ScreenPoint(Point p)=>Camera.main.WorldToScreenPoint(order.transform.TransformPoint(
                        new Vector3(p.X,p.Y,p.Z)*.001f));
                    void Send(Point p,bool down=false,bool held=true,bool up=false,int count=1)
                    {
                        for(int k=0;k<count;k++){
                            adapter.TestClockMs+=20;
                            adapter.SamplePointer(ScreenPoint(p),down,held,up);
                            step(Vector2.zero,false);
                            if(order && order.isActiveAndEnabled)order.SendMessage("LateUpdate");
                            Assert.AreEqual(parked,axle.position);
                            Assert.False(room.Authorized);
                            if(!room.AtTable)break;
                        }
                    }
                    var box=game.Box.Up(45);
                    Send(box,true);
                    for(int i=1;i<=16;i++)Send(box.Right(i*12));
                    Send(box.Right(192),false,false,true);
                    Assert.False(game.Blocked,$"box={game.Box.X} state={game.State} reason={game.Reason} station={adapter.Result.reason}");
                    var cup=game.Cup.Up(44);
                    Send(cup,true);
                    Send(cup,count:16);
                    Assert.True(game.Lifted && game.Stable,$"state={game.State} reason={game.Reason} station={adapter.Result.reason}");
                    CapturePose(fault?"linked-interrupt":"linked-normal",Camera.main.transform.position,
                        Camera.main.transform.position+Camera.main.transform.forward,false,Camera.main.fieldOfView);
                    if(fault){
                        room.SendMessage("OnApplicationFocus",false);
                        room.SendMessage("OnApplicationFocus",true);
                        Assert.AreEqual(0,game.Count);
                        Assert.AreEqual(Step.Aborted,game.State);
                        Assert.AreEqual("aborted",adapter.Result.status);
                    }else{
                        var area=game.Area(Food.Cup);
                        Send(area,count:4);
                        Assert.True(game.Inside,game.Reason);
                        Send(area,false,false,true);
                        Assert.True(room.AtTable && !room.Authorized);
                        Send(area,false,false,false,30);
                        Assert.AreEqual(Step.Complete,game.State,game.Reason);
                        Assert.AreEqual(1,game.Count);
                        Assert.AreEqual("completed",adapter.Result.status);
                    }
                    Assert.False(reference.forceRenderingOff);
                    Assert.NotNull(game.Dock.Result);
                    Assert.AreEqual(fault?"aborted":"ended",game.Dock.Result.status);
                    Assert.AreEqual("Synthetic",game.Dock.Result.input);
                    Assert.AreEqual("C.station",game.Dock.Result.permit);
                    Assert.False(room.AtTable || room.Authorized);
                    Assert.AreEqual(parked,axle.position);
                    step(Vector2.up,false,count:5);
                    Assert.False(room.Authorized);
                    step(Vector2.zero);
                    Assert.True(room.Authorized);
                    step(Vector2.down,count:25);
                    Assert.Greater(Vector3.Dot(parked-axle.position,axle.forward),.04f);
                    room.FlushTrial();
                    Debug.Log("[BreakfastStation] "+adapter.Result.status+" "+room.TrialFolder+" "+order.LogPath);
                },true);
            }
            finally{Physics.simulationMode=original;}
        }
    }
}
#endif
