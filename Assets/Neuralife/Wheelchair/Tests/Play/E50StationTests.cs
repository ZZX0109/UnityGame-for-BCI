using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
#if UNITY_EDITOR
        [UnityTest] public IEnumerator E50PreviewMenuTicketIsOneShot()
        {
            Assert.AreEqual("Orbit",room.profile.modelId);
            UnityEditor.SessionState.SetBool("Neuralife.E50Once",true);
            try
            {
                yield return SceneManager.LoadSceneAsync("WheelchairIndoor");
                var selected=Object.FindObjectOfType<WheelchairIndoor>();
                Assert.AreEqual("E50",selected.profile.modelId);
                Assert.AreEqual("e50-preview-1",selected.profile.revision);
                Assert.AreEqual("placeholder",selected.profile.source);
                Assert.IsTrue(selected.Seating.Omni);
                Assert.IsFalse(UnityEditor.SessionState.GetBool("Neuralife.E50Once",false));
                yield return SceneManager.LoadSceneAsync("WheelchairIndoor");
                Assert.AreEqual("Orbit",Object.FindObjectOfType<WheelchairIndoor>().profile.modelId);
            }
            finally { UnityEditor.SessionState.EraseBool("Neuralife.E50Once"); }
        }
#endif
        sealed class SyntheticDesk : IStationTask
        {
            internal StationResult report;
            internal string trace="";
            public bool HandsFree {get;set;}
            public bool Pending {get;set;}
            public StationResult Result => report;
            public void Begin(StationState ticket)
            {
                trace="begin";
                Pending=true;
                HandsFree=false;
                report=new StationResult {task="synthetic",layout="single",seed=31,attempt=1,epoch=ticket.epoch,
                    session=ticket.session,status="completed",handsFree=true,hand="Right",objectId="box",holdId="D:5"};
            }
            public void Pause() { trace+="/pause"; }
            public void Cancel(string reason) { trace+="/"+reason; HandsFree=true; Pending=false; }
            public void Exit() { trace+="/exit"; }
            public void ResetTask() { trace+="/reset"; }
        }

        static readonly string[] DeskOutcomes={"completed","failed","focus","timeout","expired"};
        [UnityTest] public IEnumerator E50StationRoundTrip([ValueSource(nameof(DeskOutcomes))]string scenario)
        {
            yield return LoadE50();
            var original=Physics.simulationMode;
            var root=new GameObject("Synthetic D");
            root.SetActive(false);
            var module=new SyntheticDesk();
            IStationReader b=room;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                WithMouse(step=>
                {
                    Assert.IsFalse(room.TryEnterTask(module,root,b.Current.session));
                    DriveToTable(step,out var stopped,false);
                    step(Vector2.zero,false);
                    var rotation=axle.rotation;
                    var session=b.Current.session;
                    var camera=Camera.main;
                    Assert.IsFalse(room.TryEnterTask(module,root,"old"));
                    Assert.IsTrue(room.TryEnterTask(module,root,session,scenario=="timeout"?.01f:10f));
                    Assert.IsTrue(b.Current.fresh && b.Current.driveLocked && b.Current.docked);
                    Assert.AreEqual("E50",b.Current.vehicleId);
                    Assert.AreEqual("table",b.Current.phase);
                    Assert.IsNull(room.Cup.Options,"No fake cup fixture");
                    var table=room.transform.Find("Table").position;
                    table.y=room.profile.tableHeight;
                    Assert.Less(Vector3.Distance(room.Seating.seat.position-table,b.Current.seatToTable.MultiplyPoint3x4(Vector3.zero)),.0001f);
                    room.ToggleTable();
                    Assert.IsTrue(root.activeSelf && room.AtTable);
                    var motion=new DriveSample {Axis=Vector2.one,Valid=true,Confirm=true};
                    if(scenario=="completed")
                    {
                        room.Advance(motion,"Desktop","BuildOutput/Wheelchair");
                        Assert.IsTrue(room.AtTable && !room.Authorized);
                        module.HandsFree=true;
                        step(Vector2.up,true,Key.W);
                        Assert.IsTrue(room.AtTable);
                        module.Pending=false;
                        module.report.epoch--;
                        step(Vector2.up,true);
                        Assert.IsTrue(room.AtTable);
                        module.report.epoch++;
                        module.report.session="old";
                        step(Vector2.up,true);
                        Assert.IsTrue(room.AtTable);
                        module.report.session=session;
                        module.report.pending=true;
                        step(Vector2.up,true);
                        Assert.IsTrue(room.AtTable);
                        module.report.pending=false;
                        step(Vector2.zero,false);
                        Assert.AreEqual("begin/exit/reset",module.trace);
                    }
                    else
                    {
                        if(scenario=="focus")
                        {
                            room.SendMessage("OnApplicationFocus",false);
                            room.SendMessage("OnApplicationFocus",true);
                        }
                        else
                        {
                            if(scenario=="expired")motion.Age=10;
                            if(scenario=="failed")module.report.status="failed";
                            if(scenario=="timeout") { module.HandsFree=true; module.Pending=false; }
                            room.Advance(motion,"Desktop","BuildOutput/Wheelchair");
                        }
                        StringAssert.Contains("pause/"+(scenario=="focus"?"interrupted":scenario=="expired"?"dock_lost":scenario)+"/exit/reset",module.trace);
                    }
                    Assert.IsFalse(root.activeSelf || room.AtTable || room.Authorized || module.Pending || !module.HandsFree);
                    Assert.AreSame(camera,Camera.main);
                    Assert.AreEqual(rotation,axle.rotation);
                    Assert.AreEqual(stopped,axle.position);
                    step(Vector2.up,false,count:5);
                    Assert.IsFalse(room.Authorized);
                    Assert.AreEqual(stopped,axle.position);
                    step(Vector2.zero);
                    Assert.IsTrue(room.Authorized);
                    step(Vector2.down,count:25);
                    Assert.Greater(Vector3.Dot(stopped-axle.position,axle.forward),.04f);
                    room.FlushTrial();
                    var rows=ReadLog("station-index.ndjson").Trim().Split('\n').Select(x=>JsonUtility.FromJson<StationEvent>(x)).ToArray();
                    Assert.AreEqual(1,rows.Count(x=>x.kind=="reauthorized"));
                    Assert.AreEqual(1,rows.Count(x=>x.kind=="first_motion"));
                    Assert.AreEqual(scenario=="completed"?1:0,rows.Count(x=>x.kind=="exit"));
                    Assert.IsTrue(rows.Where(x=>x.kind=="locked").All(x=>x.driveLocked && x.axle==stopped));
                    if(!string.IsNullOrEmpty(evidence))
                    {
                        var path=Path.Combine(evidence,"Station",scenario);
                        Directory.CreateDirectory(path);
                        foreach(var file in Directory.GetFiles(room.TrialFolder))
                            File.WriteAllText(Path.Combine(path,Path.GetFileName(file)),ReadLog(Path.GetFileName(file)));
                    }
                },true);
            }
            finally { Physics.simulationMode=original;Object.Destroy(root); }
        }
    }
}
