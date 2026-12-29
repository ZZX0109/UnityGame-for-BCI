using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        static readonly string[] BreakfastFaultStages = { "before", "holding", "half" };
        static readonly string[] BreakfastFaults = {
            "focus", "outside", "timeout", "revoked", "old_session", "old_epoch",
            "duplicate_down", "delayed_up", "stale_release"
        };

        // Keep the chair, camera and trip alive across orders. Each re-entry must obtain
        // a fresh ticket through C, even when the last order stopped after one confirmation.
        [UnityTest]
        public IEnumerator BreakfastFaultMatrix([ValueSource(nameof(BreakfastFaultStages))] string stage)
        {
            yield return LoadE50();
            var adapter=System.Type.GetType("GooseCove.Station.BreakfastStation, Neuralife.GooseCove.Station",true);
            var enter=adapter.GetMethod("EnterOrder",BindingFlags.Public|BindingFlags.Static);
            var timed=adapter.GetMethod("EnterTimedFixture",BindingFlags.NonPublic|BindingFlags.Static);
            var pointer=adapter.GetMethod("SimulatePointer",BindingFlags.NonPublic|BindingFlags.Instance);
            var delayed=adapter.GetMethod("SimulateDelayedPointer",BindingFlags.NonPublic|BindingFlags.Instance);
            Assert.IsNotNull(timed);
            Assert.IsNotNull(delayed);
            IStationTask Enter() => (IStationTask)enter.Invoke(null,new object[]{room,3,true});
            var mode=Physics.simulationMode;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                WithMouse(step=>{
                    room.enabled=true;
                    Assert.IsNull(Enter(),"L cannot start before parking");
                    Assert.IsFalse(room.AtTable);
                    DriveToTable(step,out var parked,false);
                    int epoch=room.Current.epoch;
                    IStationTask previous=null;
                    foreach(var fault in BreakfastFaults)
                    {
                        string scenario="matrix_"+stage+"_"+fault;
                        if(previous!=null)
                        {
                            // Focus can be lost and recovered between physics steps. C consumes
                            // that invalid step before accepting a fresh parking key edge.
                            step(Vector2.zero,false);
                            step(Vector2.zero,false,Key.Space,32);
                        }
                        step(Vector2.zero,false);
                        Assert.IsTrue(room.Task.Docked && !room.Authorized,scenario);
                        var task=fault=="timeout"
                            ? (IStationTask)timed.Invoke(null,new object[]{room,3,1.2f}) : Enter();
                        Assert.IsNotNull(task,scenario);
                        var grant=room.Current;
                        Assert.Greater(grant.epoch,epoch,scenario);
                        epoch=grant.epoch;
                        Assert.IsTrue(grant.fresh && grant.docked && grant.driveLocked,scenario);
                        room.SendMessage("LateUpdate");
                        var table=(Component)adapter.GetProperty("Table").GetValue(task);
                        var game=table.GetType().GetProperty("Game").GetValue(table);
                        object Value(string name) => game.GetType().GetProperty(name).GetValue(game);
                        string State() => Value("State").ToString();
                        Assert.AreEqual(2,Value("Goal"),scenario);
                        var props=table.transform.Find("Breakfast props");
                        Vector2 cup=Camera.main.WorldToScreenPoint(props.Find("Latte").position+Vector3.up*.08f);
                        Vector2 tray=Camera.main.WorldToScreenPoint(props.Find("Coffee slot").position);
                        long now=(long)(Time.realtimeSinceStartupAsDouble*1000);
                        void Tick()
                        {
                            step(Vector2.zero,false);
                            if(room.AtTable) table.SendMessage("LateUpdate");
                        }
                        void Queue(Vector2 at,bool down=false,bool held=true,bool up=false,int elapsed=20)
                        {
                            now+=elapsed;
                            pointer.Invoke(task,new object[]{now,at,down,held,up});
                        }
                        void Send(Vector2 at,bool down=false,bool held=true,bool up=false)
                        {
                            Assert.IsTrue(room.AtTable,scenario);
                            Queue(at,down,held,up);
                            Tick();
                        }

                        Send(cup,false,false);
                        if(previous!=null)
                        {
                            // A stale owner can deliver a late press even with a new timestamp.
                            pointer.Invoke(previous,new object[]{now+20,cup,true,true,false});
                            Tick();
                            Assert.AreEqual("aborted",previous.Result.status,scenario);
                        }
                        Assert.AreEqual(0,task.Result.attempt,scenario);
                        Assert.AreEqual(0,Value("Count"),scenario);
                        Assert.AreEqual("Waiting",State(),scenario);
                        if(stage!="before")
                        {
                            Send(cup,true);
                            for(int i=0;i<12;i++) Send(cup);
                            Send(tray);
                            Assert.AreEqual("Holding",State(),scenario);
                            Assert.AreEqual(true,Value("Lifted"),scenario);
                            Assert.AreEqual(true,Value("Inside"),scenario);
                            if(stage=="half")
                            {
                                Send(tray,false,false,true);
                                Assert.AreEqual("Settling",State(),scenario);
                                for(int i=0;i<32 && State()=="Settling";i++) Send(tray,false,false);
                                Assert.AreEqual("Waiting",State(),scenario);
                                Assert.AreEqual("Bread",Value("Target").ToString(),scenario);
                            }
                        }
                        int confirmed=stage=="half"?1:0;
                        int attempts=stage=="before"?0:1;
                        string expectedState=stage=="holding"?"Holding":"Waiting";
                        if(previous!=null)
                        {
                            // The previous release must not put a correctly aligned new cup in Settling.
                            pointer.Invoke(previous,new object[]{now+20,tray,false,false,true});
                            Tick();
                        }
                        Assert.AreEqual(expectedState,State(),scenario);
                        Assert.AreEqual(confirmed,Value("Count"),scenario);
                        Assert.AreEqual(attempts,task.Result.attempt,scenario);
                        Assert.IsTrue(room.AtTable && room.Current.driveLocked && task.Pending,scenario);

                        string reason;
                        switch(fault)
                        {
                            case "focus":
                                room.SendMessage("OnApplicationFocus",false);
                                room.SendMessage("OnApplicationFocus",true);
                                reason="interrupted";
                                break;
                            case "outside":
                                Send(new Vector2(-20,-20),false,false);
                                reason="tracking_lost";
                                break;
                            case "timeout":
                                // Refresh the pointer so only the C task deadline expires.
                                for(int i=0;i<70 && room.AtTable;i++) Send(tray,false,stage=="holding");
                                reason="timeout";
                                break;
                            case "revoked":
                                room.Advance(new DriveSample{Valid=false},"Desktop","BuildOutput/Wheelchair");
                                reason="dock_lost";
                                break;
                            case "old_session":
                            case "old_epoch":
                                var old=new StationState(grant.vehicleId,
                                    fault=="old_session"?"old-"+grant.session:grant.session,
                                    fault=="old_epoch"?grant.epoch-1:grant.epoch,
                                    grant.phase,true,true,true,grant.seatToTable);
                                ((IStationStep)task).ObserveStation(old,Time.fixedDeltaTime);
                                Tick();
                                reason="dock_lost";
                                break;
                            case "duplicate_down":
                                // In Holding the first press was already consumed in another step.
                                Queue(cup,true);
                                if(stage!="holding") Queue(cup,true);
                                Tick();
                                reason="ambiguous_edges";
                                break;
                            case "delayed_up":
                                pointer.Invoke(task,new object[]{now-1,tray,false,false,true});
                                Tick();
                                Assert.AreEqual(expectedState,State(),scenario);
                                // A 170 ms gap loses the grasp but is within the 200 ms dock lease.
                                Queue(tray,false,false,true,170);
                                Tick();
                                Assert.AreEqual("Waiting",State(),scenario);
                                if(stage=="holding") Assert.AreEqual("timeout",Value("Reason"),scenario);
                                Assert.AreEqual(confirmed,Value("Count"),scenario);
                                Assert.AreEqual(attempts,task.Result.attempt,scenario);
                                Assert.IsTrue(room.AtTable && room.Current.driveLocked && task.Pending,scenario);
                                step(Vector2.zero,false,Key.Escape);
                                reason="interrupted";
                                break;
                            case "stale_release":
                                now+=60;
                                delayed.Invoke(task,new object[]{now-50,now,tray,false,false,true});
                                Tick();
                                reason="stale";
                                break;
                            default: throw new System.ArgumentOutOfRangeException(nameof(fault));
                        }
                        Assert.IsFalse(room.AtTable || room.Authorized || task.Pending,scenario);
                        Assert.IsTrue(task.HandsFree,scenario);
                        Assert.AreEqual(parked,axle.position,scenario);
                        Assert.AreEqual("Aborted",State(),scenario);
                        Assert.AreEqual(confirmed,Value("Count"),scenario);
                        var result=task.Result;
                        Assert.AreEqual(grant.session,result.session,scenario);
                        Assert.AreEqual(grant.epoch,result.epoch,scenario);
                        Assert.AreEqual(attempts,result.attempt,scenario);
                        Assert.AreEqual("aborted",result.status,scenario);
                        Assert.AreEqual(reason,result.reason,scenario);
                        AssertBreakfastFaultLogs(grant,parked,table,scenario,confirmed,result);
                        SaveBreakfastEvidence(scenario,table,previous!=null);
                        previous=task;
                    }
                },true);
            }
            finally
            {
                Physics.simulationMode=mode;
                if(room) room.enabled=false;
            }
        }

        [System.Serializable]
        sealed class BreakfastFaultRecord
        {
            public string runId=null,session=null,action=null,status=null,reason=null;
            public long epoch=0;
            public int attempt=0;
        }

        void AssertBreakfastFaultLogs(StationState grant,Vector3 parked,Component table,
            string scenario,int confirmed,StationResult report)
        {
            room.FlushTrial();
            var rows=ReadLog("station-index.ndjson").Trim().Split('\n')
                .Select(x=>JsonUtility.FromJson<StationEvent>(x))
                .Where(x=>x.session==grant.session && x.epoch==grant.epoch).ToArray();
            Assert.AreEqual(1,rows.Count(x=>x.kind=="enter" && x.reason=="D"),scenario);
            Assert.AreEqual(1,rows.Count(x=>x.kind=="cancel"),scenario);
            Assert.IsFalse(rows.Any(x=>x.kind=="exit" || x.kind=="reauthorized" || x.kind=="first_motion"),scenario);
            var locked=rows.Where(x=>x.kind=="locked").ToArray();
            Assert.IsNotEmpty(locked,scenario);
            Assert.IsTrue(locked.All(x=>x.driveLocked && x.axle==parked),scenario);
            var path=(string)table.GetType().GetProperty("LogPath").GetValue(table);
            var id=(string)table.GetType().GetProperty("RunId").GetValue(table);
            var actions=File.ReadAllLines(path).Select(x=>JsonUtility.FromJson<BreakfastFaultRecord>(x)).ToArray();
            Assert.IsTrue(actions.All(x=>x.session==grant.session && x.epoch==grant.epoch && x.runId==id),scenario);
            Assert.AreEqual(report.attempt,actions.Count(x=>x.action=="contact"),scenario);
            Assert.AreEqual(confirmed,actions.Count(x=>x.action=="release"),scenario);
            Assert.AreEqual(confirmed,actions.Count(x=>x.action=="confirm"),scenario);
            Assert.AreEqual(1,actions.Count(x=>x.action=="aborted"),scenario);
            Assert.IsFalse(actions.Any(x=>x.action=="complete" || x.action=="reject"),scenario);
            Assert.AreEqual("aborted",actions.Last().action,scenario);
            var result=JsonUtility.FromJson<BreakfastFaultRecord>(File.ReadAllText(Path.ChangeExtension(path,"result.json")));
            Assert.AreEqual(id,result.runId,scenario);
            Assert.AreEqual(grant.session,result.session,scenario);
            Assert.AreEqual(grant.epoch,result.epoch,scenario);
            Assert.AreEqual(report.attempt,result.attempt,scenario);
            Assert.AreEqual(report.status,result.status,scenario);
            Assert.AreEqual(report.reason,result.reason,scenario);
        }
    }
}
