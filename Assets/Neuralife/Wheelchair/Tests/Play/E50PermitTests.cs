using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        // A task double for the shared station contract, independent of A's
        // scene adapter, D's scoring and the C cup task.
        sealed class PermitObserver : IStationTask, IStationStep
        {
            internal readonly List<StationState> observations=new List<StationState>();
            internal StationState ticket;
            internal StationResult report;
            internal System.Action duringStep;
            internal int reads,resets,exits;
            internal float seconds;
            internal string cancelled;
            public bool Pending=>false;
            public bool HandsFree=>true;
            public StationResult Result { get { ++reads;return report; } }
            public void Begin(StationState state)
            {
                ticket=state;
                report=default;
                cancelled=null;
            }
            public void Complete()
            {
                report=new StationResult {session=ticket.session,epoch=ticket.epoch,task="synthetic",
                    layout="permit",attempt=1,status="completed",handsFree=true,hand="Right"};
            }
            public void ObserveStation(StationState state,float dt)
            {
                observations.Add(state);
                seconds+=dt;
                duringStep?.Invoke();
            }
            public void Pause(){}
            public void Cancel(string reason){cancelled=reason;}
            public void Exit(){++exits;}
            public void ResetTask(){++resets;duringStep=null;report=default;}
        }

        static readonly string[] PermitCases={"restart","disconnect","disconnect_in_step","focus_in_step","missing_input","timeout"};

        [UnityTest]
        public IEnumerator E50StationPermitPerFixedStep([ValueSource(nameof(PermitCases))]string scenario)
        {
            yield return LoadE50();
            var original=Physics.simulationMode;
            var root=new GameObject("Permit test");
            root.SetActive(false);
            var listener=new PermitObserver();
            IStationReader reader=room;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                WithMouse(step=>
                {
                    DriveToTable(step,out var pose,false);
                    step(Vector2.zero,false);
                    var rotation=axle.rotation;
                    string session=reader.Current.session;
                    Assert.IsTrue(room.TryEnterTask(listener,root,session,scenario=="timeout"?.01f:10f));
                    int initial=listener.ticket.epoch;
                    Assert.IsTrue(listener.ticket.fresh && listener.ticket.docked && listener.ticket.driveLocked);
                    Assert.IsFalse(room.TryEnterTask(listener,root,session));
                    room.SendMessage("LateUpdate");
                    room.SendMessage("LateUpdate");
                    Assert.AreEqual(0,listener.observations.Count,"Rendering must not renew a permit");
                    listener.Complete();
                    if(scenario=="restart")
                    {
                        var old=listener.report;
                        // A current safety observation is required before a result is consumed.
                        listener.report=default;
                        listener.duringStep=listener.Complete;
                        step(Vector2.zero,false);
                        Assert.IsFalse(room.AtTable || root.activeSelf || room.Authorized);
                        Assert.AreEqual(1,listener.reads);
                        Assert.AreEqual(1,listener.observations.Count);
                        step(Vector2.zero,false);
                        Assert.IsTrue(room.TryEnterTask(listener,root,session));
                        Assert.AreEqual(initial+1,listener.ticket.epoch);
                        listener.report=old;
                        step(Vector2.up,true);
                        Assert.IsTrue(room.AtTable && !room.Authorized,"Retired epoch");
                        listener.Complete();
                        listener.report.session="another trial";
                        step(Vector2.up,true);
                        Assert.IsTrue(room.AtTable && !room.Authorized,"Foreign session");
                        listener.Complete();
                        step(Vector2.zero,false);
                        Assert.AreEqual(4,listener.reads);
                        Assert.AreEqual(4,listener.observations.Count);
                        Assert.AreEqual(initial,listener.observations[0].epoch);
                        Assert.IsTrue(listener.observations.Skip(1).All(o=>o.epoch==initial+1));
                        Assert.AreEqual(2,listener.exits);
                        Assert.IsNull(listener.cancelled);
                    }
                    else
                    {
                        if(scenario=="disconnect")root.SetActive(false);
                        if(scenario=="disconnect_in_step")listener.duringStep=()=>root.SetActive(false);
                        if(scenario=="focus_in_step")listener.duringStep=()=>room.SendMessage("OnApplicationFocus",false);
                        if(scenario=="missing_input")
                            room.Advance(new DriveSample {Valid=false,Confirm=true},"Desktop","BuildOutput/Wheelchair");
                        else step(Vector2.zero,false);
                        if(scenario=="focus_in_step")room.SendMessage("OnApplicationFocus",true);
                        Assert.AreEqual(0,listener.reads,"Invalidation must outrank a queued completion");
                        Assert.AreEqual(scenario.EndsWith("_in_step")?1:0,listener.observations.Count);
                        Assert.AreEqual(scenario=="missing_input"?"dock_lost":scenario=="focus_in_step"?"interrupted":
                            scenario=="timeout"?"timeout":"invalid",listener.cancelled);
                        Assert.AreEqual(1,listener.exits);
                    }
                    Assert.IsTrue(listener.observations.All(o=>o.vehicleId=="E50" && o.session==session &&
                        o.fresh && o.driveLocked && o.docked && o.phase=="table"));
                    Assert.AreEqual(listener.observations.Count*Time.fixedDeltaTime,listener.seconds,.000001f);
                    Assert.AreEqual(listener.exits,listener.resets);
                    Assert.IsFalse(room.AtTable || room.Authorized || root.activeSelf || reader.Current.driveLocked);
                    step(Vector2.up,false,count:3);
                    Assert.IsFalse(room.Authorized);
                    Assert.AreEqual(pose,axle.position);
                    Assert.AreEqual(rotation,axle.rotation);
                    room.FlushTrial();
                    var log=ReadLog("station-index.ndjson");
                    var events=log.Trim().Split('\n').Select(x=>JsonUtility.FromJson<StationEvent>(x)).ToArray();
                    Assert.AreEqual(scenario=="restart"?2:0,events.Count(row=>row.kind=="exit"));
                    Assert.AreEqual(scenario=="restart"?0:1,events.Count(row=>row.kind=="cancel"));
                    if(!string.IsNullOrEmpty(evidence))
                    {
                        var dir=Directory.CreateDirectory(Path.Combine(evidence,"StationPermit"));
                        File.WriteAllText(Path.Combine(dir.FullName,scenario+".ndjson"),log);
                    }
                },true);
            }
            finally { Physics.simulationMode=original;Object.Destroy(root); }
        }
    }
}
