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
