using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        static readonly string[] BreakfastOutcomes = { "completed", "focus", "expired" };

        static void CaptureBreakfast(Camera eye,Component table)
        {
            string[] args=System.Environment.GetCommandLineArgs();
            int i=System.Array.IndexOf(args,"-stationEvidence");
            if (i<0 || i+1>=args.Length) return;
            var previous=eye.targetTexture;
            var active=RenderTexture.active;
            var target=new RenderTexture(1440,810,24) { antiAliasing=4 };
            var image=new Texture2D(1440,810,TextureFormat.RGB24,false);
            try
            {
                eye.targetTexture=target;
                table.SendMessage("LateUpdate");
                Canvas.ForceUpdateCanvases();
                eye.Render();
                RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,1440,810),0,0);
                image.Apply();
                System.IO.File.WriteAllBytes(args[i+1],image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active=active;
                eye.targetTexture=previous;
                target.Release();
                Object.Destroy(image);
                Object.Destroy(target);
            }
        }

        // Exercise the optional D adapter without adding D to the chair test assembly references.
        [UnityTest]
        public IEnumerator BreakfastStationRoundTrip([ValueSource(nameof(BreakfastOutcomes))] string scenario)
        {
            yield return LoadE50();
            var adapter = System.Type.GetType("GooseCove.Station.BreakfastStation, Neuralife.GooseCove.Station", true);
            var enter = adapter.GetMethod("Enter", BindingFlags.Static | BindingFlags.Public);
            var pointer = adapter.GetMethod("SimulatePointer", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(enter);
            Assert.IsNotNull(pointer);
            IStationTask Enter() => (IStationTask)enter.Invoke(null, new object[] { room, true });
            var original = Physics.simulationMode;
            try
            {
                Physics.simulationMode = SimulationMode.Script;
                WithMouse(step =>
                {
                    Assert.IsNull(Enter(), "The moving or undocked vehicle cannot issue a breakfast ticket");
                    Assert.IsFalse(room.AtTable);
                    DriveToTable(step, out var parked, false);
                    step(Vector2.zero, false);
                    var rotation = axle.rotation;
                    var camera = Camera.main;
                    var cameraCount = Camera.allCamerasCount;
                    var marker=room.transform.Find("Cup reference").GetComponent<Renderer>();
                    var wasHidden=marker.forceRenderingOff;
                    var station = Enter();
                    Assert.IsNotNull(station);
                    Assert.IsTrue(marker.forceRenderingOff);
                    room.SendMessage("LateUpdate");
                    var ticket = room.Current;
                    Assert.IsTrue(ticket.fresh && ticket.docked && ticket.driveLocked && room.AtTable);
                    Assert.AreEqual("E50", ticket.vehicleId);
                    Assert.AreEqual("table", ticket.phase);
                    Assert.IsNull(room.Cup.Options, "C's own cup task must not start");
                    Assert.AreSame(camera, Camera.main);
                    Assert.AreEqual(cameraCount, Camera.allCamerasCount);
                    var table = (Component)adapter.GetProperty("Table").GetValue(station);
                    var game = table.GetType().GetProperty("Game").GetValue(table);
                    var rules = game.GetType();
                    Assert.AreEqual(5, rules.GetField("Level").GetValue(game));
                    Assert.AreEqual("Synthetic", rules.GetField("Input").GetValue(game).ToString());
                    object Value(string name) => rules.GetProperty(name).GetValue(game);
                    Vector2 Project(object point, int? height = null)
                    {
                        int Axis(string name) => (int)point.GetType().GetField(name).GetValue(point);
                        var mm = new Vector3(Axis("X"), height ?? Axis("Y"), Axis("Z"));
                        var pixel = camera.WorldToScreenPoint(table.transform.TransformPoint(mm * .001f));
                        Assert.IsTrue(pixel.z > 0 && camera.pixelRect.Contains(pixel), $"Offscreen {mm} at {pixel}");
                        return pixel;
                    }
                    var cup = Project(rules.GetField("Cup").GetValue(game), 80);
                    var target = Project(rules.GetMethod("Area").Invoke(game, new[] { Value("Target") }));
                    long now = (long)(Time.realtimeSinceStartupAsDouble * 1000);
                    void Send(Vector2 p, bool down = false, bool held = true, bool up = false)
                    {
                        now += 20;
                        pointer.Invoke(station, new object[] { now, p, down, held, up });
                    }
                    Send(cup, true);
                    Assert.AreEqual("Holding", Value("State").ToString(), $"Cup pixel {cup}, {Value("Reason")}");
                    for (int i = 0; i < 12; i++) Send(cup);
                    Assert.AreEqual(true, Value("Lifted"));
                    Assert.IsFalse(station.HandsFree);
                    // A drive request cannot override a held order.
                    room.Advance(new DriveSample { Axis = Vector2.one, Confirm = true, Valid = true },
                        "Desktop", "BuildOutput/Wheelchair");
                    Assert.IsTrue(room.AtTable && room.Current.driveLocked && !room.Authorized);
                    Assert.AreEqual(parked, axle.position);
                    Assert.AreEqual(rotation, axle.rotation);
                    if (scenario == "completed")
                    {
                        Send(target);
                        Assert.AreEqual(true, Value("Inside"), $"Target pixel {target}, {Value("Reason")}");
                        Send(target, false, false, true);
                        Assert.AreEqual("Settling", Value("State").ToString());
                        Assert.IsTrue(station.Pending);
                        Assert.AreEqual(0, Value("Count"));
                        step(Vector2.zero, false);
                        Assert.IsTrue(room.AtTable && !room.Authorized, "C must wait for settling");
                        for (int i = 0; i < 25; i++) Send(target, false, false);
                        var result = station.Result;
                        CaptureBreakfast(camera,table);
                        Assert.AreEqual("completed", result.status, result.reason);
                        Assert.AreEqual(ticket.session, result.session);
                        Assert.AreEqual(ticket.epoch, result.epoch);
                        Assert.AreEqual(1, result.attempt);
                        Assert.AreEqual(1, Value("Count"));
                        Assert.IsTrue(result.handsFree && !result.pending && station.HandsFree && !station.Pending);
                        step(Vector2.zero, false);
                    }
                    else
                    {
                        if (scenario == "focus")
                        {
                            room.SendMessage("OnApplicationFocus", false);
                            room.SendMessage("OnApplicationFocus", true);
                        }
                        else room.Advance(new DriveSample { Valid = true, Age = 10 }, "Desktop", "BuildOutput/Wheelchair");
                        Assert.AreEqual("Aborted", Value("State").ToString());
                        Assert.AreEqual(0, Value("Count"));
                        Assert.AreEqual(false, Value("Busy"));
                    }
                    Assert.IsFalse(room.AtTable || room.Authorized);
                    Assert.AreEqual(wasHidden,marker.forceRenderingOff);
                    Assert.IsTrue(!table || !table.gameObject.activeInHierarchy);
                    Assert.AreSame(camera, Camera.main);
                    Assert.AreEqual(cameraCount, Camera.allCamerasCount);
                    step(Vector2.up, false, count: 5);
                    Assert.IsFalse(room.Authorized);
                    Assert.AreEqual(parked, axle.position);
                    Assert.AreEqual(rotation, axle.rotation);
                    room.FlushTrial();
                    var rows = ReadLog("station-index.ndjson").Trim().Split('\n')
                        .Select(x => JsonUtility.FromJson<StationEvent>(x)).ToArray();
                    Assert.AreEqual(1, rows.Count(x => x.kind == "enter" && x.reason == "D"));
                    Assert.IsTrue(rows.Any(x => x.kind == "locked"));
                    Assert.IsTrue(rows.Where(x => x.kind == "locked").All(x => x.driveLocked && x.axle == parked));
                    Assert.AreEqual(1, rows.Count(x => x.kind == (scenario == "completed" ? "exit" : "cancel")));
                    Assert.IsFalse(rows.Any(x => x.kind == "reauthorized" || x.kind == "first_motion"));
                    Debug.Log($"BreakfastStation {scenario}: {Value("Count")} confirmed, camera unchanged, axle {parked:F5}, no reauthorization.");
                }, true);
            }
            finally { Physics.simulationMode = original; }
        }
    }
}
