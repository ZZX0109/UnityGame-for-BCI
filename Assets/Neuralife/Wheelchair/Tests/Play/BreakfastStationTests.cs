using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        static readonly string[] BreakfastOutcomes = {
            "completed", "focus", "expired", "blocked", "pair", "pair_disconnect", "expired_settling",
            "stale", "tracking_lost", "ambiguous_edges"
        };

        // Test the actual keyboard and mouse bindings through Unity's temporary devices.
        // No live input enters this synchronous fixture. The original C key remains separate.
        static readonly Key[] MenuKeys = {Key.B,Key.K,Key.L};

        [UnityTest]
        public IEnumerator BreakfastTenReentriesRejectLateSamples()
        {
            yield return LoadE50();
            var type=System.Type.GetType("GooseCove.Station.BreakfastStation, Neuralife.GooseCove.Station",true);
            var enter=type.GetMethod("EnterOrder");
            var send=type.GetMethod("SimulatePointer",BindingFlags.Instance|BindingFlags.NonPublic);
            var tableField=type.GetProperty("Table");
            var mode=Physics.simulationMode;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                WithMouse(step=>{
                    room.enabled=true;
                    DriveToTable(step,out var stopped,false);
                    var eye=Camera.main;
                    var cameraCount=Camera.allCamerasCount;
                    var marker=room.transform.Find("Cup reference").GetComponent<Renderer>();
                    bool hidden=marker.forceRenderingOff;
                    int generation=room.Current.epoch;
                    IStationTask previous=null;
                    var runs=new System.Collections.Generic.HashSet<string>();
                    for(int i=0;i<10;i++)
                    {
                        if(i!=0) step(Vector2.zero,false,Key.Space,32);
                        step(Vector2.zero,false);
                        Assert.IsTrue(room.Task.Docked && !room.Authorized,"redock "+i);
                        int level=i%3==0?5:i%3==1?2:3;
                        var task=(IStationTask)enter.Invoke(null,new object[]{room,level,true});
                        Assert.IsNotNull(task,"entry "+i);
                        var table=(Component)tableField.GetValue(task);
                        var id=(string)table.GetType().GetProperty("RunId").GetValue(table);
                        Assert.IsTrue(runs.Add(id));
                        Assert.Greater(room.Current.epoch,generation);
                        generation=room.Current.epoch;
                        room.SendMessage("LateUpdate");
                        Vector2 p=eye.WorldToScreenPoint(table.transform.Find("Breakfast props/Latte").position+Vector3.up*.08f);
                        long now=(long)(Time.realtimeSinceStartupAsDouble*1000)+20;
                        if(previous!=null)
                        {
                            send.Invoke(previous,new object[]{now,p,true,true,false});
                            step(Vector2.zero,false);
                            Assert.AreEqual("aborted",previous.Result.status);
                            Assert.AreEqual(0,task.Result.attempt);
                        }
                        send.Invoke(task,new object[]{now+20,p,true,true,false});
                        step(Vector2.zero,false);
                        Assert.IsTrue(room.Current.driveLocked && room.AtTable);
                        if(level!=2) Assert.IsFalse(task.HandsFree);
                        step(Vector2.zero,false,Key.Escape);
                        Assert.IsFalse(room.AtTable || room.Authorized || task.Pending);
                        Assert.IsTrue(task.HandsFree);
                        Assert.AreEqual("aborted",task.Result.status);
                        Assert.IsFalse(table && table.gameObject.activeInHierarchy);
                        Assert.AreSame(eye,Camera.main);
                        Assert.AreEqual(cameraCount,Camera.allCamerasCount);
                        Assert.AreEqual(hidden,marker.forceRenderingOff);
                        Assert.AreEqual(stopped,axle.position);
                        SaveBreakfastEvidence("reentry_"+i,table,i>0);
                        previous=task;
                    }
                    room.FlushTrial();
                    var events=ReadLog("station-index.ndjson").Trim().Split('\n')
                        .Select(x=>JsonUtility.FromJson<StationEvent>(x)).ToArray();
                    Assert.AreEqual(10,events.Count(x=>x.kind=="enter"));
                    Assert.AreEqual(10,events.Count(x=>x.kind=="cancel"));
                    Assert.IsFalse(events.Any(x=>x.kind=="exit" || x.kind=="reauthorized" || x.kind=="first_motion"));
                },true);
            }
            finally
            {
                Physics.simulationMode=mode;
                if(room) room.enabled=false;
            }
        }

        [UnityTest]
        public IEnumerator BreakfastEntryKeys([ValueSource(nameof(MenuKeys))] Key key) => RunBreakfastKeys(key,false);

        [UnityTest]
        public IEnumerator BreakfastHalfOrderRetryAndResume() => RunBreakfastKeys(Key.L,true);

        [UnityTest]
        public IEnumerator BreakfastPausedOrderCannotOutlivePermit() => RunBreakfastKeys(Key.L,true,true);

        IEnumerator RunBreakfastKeys(Key key,bool retry,bool revokePaused=false)
        {
            yield return LoadE50();
            var type=System.Type.GetType("GooseCove.Station.BreakfastStationEntry, Neuralife.GooseCove.Station",true);
            var entry=new GameObject("Synthetic station keys").AddComponent(type);
            const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
            type.GetField("room",flags).SetValue(entry,room);
            var poll=type.GetMethod("Poll",flags);
            var active=type.GetField("task",flags);
            var mode=Physics.simulationMode;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                WithMouse(step=>{
                    room.enabled=true;
                    DriveToTable(step,out var parked,false);
                    step(Vector2.zero,false);
                    long now=(long)(Time.realtimeSinceStartupAsDouble*1000);
                    void Frame(Vector2 at,bool held=false,Key code=Key.None)
                    {
                        InputSystem.Update();
                        InputState.Change(Mouse.current,new MouseState{position=at}.WithButton(MouseButton.Left,held));
                        InputState.Change(Keyboard.current,code==Key.None?default:new KeyboardState(code));
                        room.SendMessage("Update");
                        now+=20;
                        poll.Invoke(entry,new object[]{now});
                        room.SendMessage("FixedUpdate");
                        Physics.Simulate(Time.fixedDeltaTime);
                        room.SendMessage("LateUpdate");
                    }
                    Vector2 middle=Camera.main.pixelRect.center;
                    Frame(middle,true,key);
                    Assert.IsNull(active.GetValue(entry),"No order while already holding the mouse");
                    Frame(middle);
                    Frame(middle,false,key);
                    var task=(IStationTask)active.GetValue(entry);
                    Assert.IsNotNull(task,key.ToString());
                    Assert.IsTrue(room.AtTable && room.Current.driveLocked && !room.Authorized);
                    Assert.AreEqual(key==Key.B?"Clear":key==Key.K?"Blocked":"Side",task.Result.layout);
                    var table=(Component)task.GetType().GetProperty("Table").GetValue(task);
                    var game=table.GetType().GetProperty("Game").GetValue(table);
                    Assert.AreEqual("Synthetic",game.GetType().GetField("Input").GetValue(game).ToString());
                    if (retry)
                    {
                        int Count() => (int)game.GetType().GetProperty("Count").GetValue(game);
                        bool Paused() => (bool)table.GetType().GetProperty("StationPaused").GetValue(table);
                        string Id() => (string)table.GetType().GetProperty("RunId").GetValue(table);
                        Vector2 At(string name,float y=0) => Camera.main.WorldToScreenPoint(
                            table.transform.Find("Breakfast props/"+name).position+Vector3.up*y);
                        void Deliver(bool toast)
                        {
                            Vector2 from=toast?At("Butter toast",.022f):At("Latte",.08f);
                            Vector2 to=At(toast?"Toast slot":"Coffee slot");
                            for (int j=0;j<14;j++) Frame(from,true);
                            Assert.IsFalse(task.HandsFree);
                            Frame(to,true);
                            Frame(to);
                            for (int j=0;j<30 && !task.HandsFree;j++) Frame(to);
                            Assert.AreEqual(toast?2:1,Count(),task.Result.reason);
                            if (room.AtTable) table.SendMessage("LateUpdate");
                        }
                        Deliver(false);
                        Assert.IsTrue(room.AtTable && room.Current.driveLocked && task.Pending);
                        var old=task;
                        string first=Id();
                        int epoch=room.Current.epoch;
                        Frame(middle,false,Key.Escape);
                        Assert.AreEqual("aborted",old.Result.status);
                        Assert.AreEqual(1,Count());
                        SaveBreakfastEvidence(revokePaused?"pause_setup":"half_cancel",table);
                        Frame(middle);
                        Frame(middle,false,Key.L);
                        Assert.IsNull(active.GetValue(entry),"No retry before a fresh parking grant");
                        step(Vector2.zero,false,Key.Space,10);
                        Assert.IsTrue(room.Task.Parked && !room.Task.Docked);
                        Frame(middle,false,Key.L);
                        Assert.IsNull(active.GetValue(entry),"Parking in progress is not a grant");
                        step(Vector2.zero,false,Key.None,22);
                        Assert.IsTrue(room.Task.Docked && !room.Authorized);
                        now=(long)(Time.realtimeSinceStartupAsDouble*1000);
                        Frame(middle);
                        Frame(middle,false,Key.L);
                        task=(IStationTask)active.GetValue(entry);
                        Assert.IsNotNull(task);
                        Assert.Greater(room.Current.epoch,epoch);
                        table=(Component)task.GetType().GetProperty("Table").GetValue(task);
                        game=table.GetType().GetProperty("Game").GetValue(table);
                        Assert.AreNotEqual(first,Id());
                        Assert.AreEqual(0,Count());
                        Assert.AreEqual(0,task.Result.attempt);
                        old.GetType().GetMethod("SimulatePointer",flags).Invoke(old,
                            new object[]{now+20,At("Coffee slot"),false,false,true});
                        Frame(middle);
                        Assert.AreEqual(0,Count());
                        Assert.IsTrue(task.HandsFree && task.Pending);
                        Deliver(false);
                        Frame(middle,false,Key.P);
                        Assert.IsTrue(Paused());
                        if (revokePaused)
                        {
                            room.Advance(new DriveSample { Valid=false },"Desktop","BuildOutput/Wheelchair");
                            Assert.AreEqual("aborted",task.Result.status);
                            Assert.AreEqual("dock_lost",task.Result.reason);
                            Assert.IsFalse(room.AtTable || room.Authorized || task.Pending);
                            Frame(middle,false,Key.P);
                            Assert.IsFalse(room.AtTable);
                            Assert.AreEqual(1,Count());
                            SaveBreakfastEvidence("paused_revoked",table,true);
                            return;
                        }
                        CaptureBreakfast(Camera.main,table,"paused");
                        for(int j=0;j<20;j++) Frame(At("Butter toast",.022f),true);
                        Assert.AreEqual(1,task.Result.attempt);
                        Assert.AreEqual(1,Count());
                        Assert.IsTrue(room.Current.driveLocked && !room.Authorized && task.Pending);
                        Frame(middle);
                        Frame(middle,false,Key.P);
                        Assert.IsFalse(Paused());
                        Assert.AreEqual(1,Count());
                        Deliver(true);
                        Assert.AreEqual("completed",task.Result.status);
                        Assert.AreEqual(2,task.Result.attempt);
                        var summary=task.GetType().GetProperty("Summary",flags).GetValue(task);
                        object ResultField(string name) => summary.GetType().GetField(name).GetValue(summary);
                        Assert.AreEqual(first,ResultField("retryOf"));
                        Assert.AreEqual(0,ResultField("errorCount"));
                        Assert.AreEqual(440L,(long)ResultField("durationMs")-(long)ResultField("activeMs"));
                    }
                    else if(key==Key.B)
                    {
                        var cup=table.transform.Find("Breakfast props/Latte");
                        var tray=table.transform.Find("Breakfast props/Coffee slot");
                        Vector2 src=Camera.main.WorldToScreenPoint(cup.position+Vector3.up*.08f);
                        Vector2 dest=Camera.main.WorldToScreenPoint(tray.position);
                        for(int i=0;i<14;i++) Frame(src,true);
                        Assert.IsFalse(task.HandsFree);
                        Frame(dest,true);
                        Frame(dest);
                        for(int i=0;i<26 && room.AtTable;i++) Frame(dest);
                        Assert.AreEqual("completed",task.Result.status,task.Result.reason);
                    }
                    else
                    {
                        if (key==Key.K) Frame(middle,false,Key.Escape);
                        else Frame(new Vector2(-20,-20));
                        Assert.AreEqual("aborted",task.Result.status);
                        Assert.AreEqual(0,task.Result.attempt);
                    }
                    Assert.IsFalse(room.AtTable || room.Authorized);
                    SaveBreakfastEvidence(retry?"half_retry":"keys_"+key,table,retry);
                    Assert.AreEqual(parked,axle.position);
                },true);
            }
            finally
            {
                Physics.simulationMode=mode;
                if(room) room.enabled=false;
                if(entry) Object.Destroy(entry.gameObject);
            }
        }

        [System.Serializable]
        sealed class BreakfastCase
        {
            public string runId,scenario;
            public bool lateRejected;
        }

        void SaveBreakfastEvidence(string scenario,Component table,bool lateRejected=false)
        {
            var args=System.Environment.GetCommandLineArgs();
            int i=System.Array.IndexOf(args,"-stationEvidence");
            if (i<0 || i+1>=args.Length) return;
            room.FlushTrial();
            string path=Path.GetFullPath(args[i+1]);
            string dir=Path.Combine(Path.GetDirectoryName(path),Path.GetFileNameWithoutExtension(path)+"-evidence",room.Current.session);
            string file=(string)table.GetType().GetProperty("LogPath").GetValue(table);
            Assert.That(File.ReadLines(file).First(),Does.Contain("\"source\":\"Synthetic\""));
            Directory.CreateDirectory(dir);
            foreach (string source in new[]{file,Path.ChangeExtension(file,"result.json")})
                File.Copy(source,Path.Combine(dir,Path.GetFileName(source)));
            File.WriteAllText(Path.Combine(dir,"station-index.ndjson"),ReadLog("station-index.ndjson"));
            var row=new BreakfastCase {
                runId=(string)table.GetType().GetProperty("RunId").GetValue(table),
                scenario=scenario,lateRejected=lateRejected
            };
            File.AppendAllText(Path.Combine(dir,"scenario.jsonl"),JsonUtility.ToJson(row)+"\n");
        }

        static void CaptureBreakfast(Camera eye,Component table,string suffix="")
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
                var path=Path.GetFullPath(args[i+1]);
                if (suffix.Length>0)
                    path=Path.Combine(Path.GetDirectoryName(path),Path.GetFileNameWithoutExtension(path)+"-"+suffix+".png");
                File.WriteAllBytes(path,image.EncodeToPNG());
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
            var enterOrder = adapter.GetMethod("EnterOrder", BindingFlags.Static | BindingFlags.Public);
            var pointer = adapter.GetMethod("SimulatePointer", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(enter);
            Assert.IsNotNull(enterOrder);
            Assert.IsNotNull(pointer);
            bool pair=scenario=="pair" || scenario=="pair_disconnect";
            int level=pair ? 3 : scenario=="blocked" ? 2 : 5;
            bool completed=scenario=="completed" || scenario=="blocked" || scenario=="pair";
            IStationTask Enter() => level==5
                ? (IStationTask)enter.Invoke(null, new object[] { room, true })
                : (IStationTask)enterOrder.Invoke(null, new object[] { room, level, true });
            var original = Physics.simulationMode;
            try
            {
                Physics.simulationMode = SimulationMode.Script;
                WithMouse(step =>
                {
                    // BeginMouse disables automatic updates. The station needs an active
                    // host. This entire callback is synchronous, so only step() advances it.
                    room.enabled=true;
                    Assert.IsNull(Enter(), "The moving or undocked vehicle cannot issue a breakfast ticket");
                    Assert.IsFalse(room.AtTable);
                    DriveToTable(step, out var parked, false);
                    step(Vector2.zero, false);
                    var rotation = axle.rotation;
                    var camera = Camera.main;
                    Assert.AreEqual(.075f,camera.nearClipPlane,.0001f,"Atlas driving camera");
                    var cameraCount = Camera.allCamerasCount;
                    var marker=room.transform.Find("Cup reference").GetComponent<Renderer>();
                    var wasHidden=marker.forceRenderingOff;
                    var pad=room.transform.Find("Placement pad").GetComponent<Renderer>();
                    var padWasHidden=pad.forceRenderingOff;
                    var station = Enter();
                    Assert.IsNotNull(station);
                    Assert.IsTrue(marker.forceRenderingOff && pad.forceRenderingOff);
                    room.SendMessage("LateUpdate");
                    Assert.AreEqual(.035f,camera.nearClipPlane,.0001f,"Table picking camera");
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
                    Assert.AreEqual(level, rules.GetField("Level").GetValue(game));
                    Assert.AreEqual("Synthetic", rules.GetField("Input").GetValue(game).ToString());
                    object Value(string name) => rules.GetProperty(name).GetValue(game);
                    Assert.AreEqual(pair?2:1,Value("Goal"));
                    var restSince=rules.GetField("restSince", BindingFlags.NonPublic | BindingFlags.Instance);
                    var settleMs=(int)rules.GetField("SettleMs").GetRawConstantValue();
                    Vector2 Project(object point, int? height = null,int dx=0)
                    {
                        int Axis(string name) => (int)point.GetType().GetField(name).GetValue(point);
                        var mm = new Vector3(Axis("X")+dx, height ?? Axis("Y"), Axis("Z"));
                        var pixel = camera.WorldToScreenPoint(table.transform.TransformPoint(mm * .001f));
                        Assert.IsTrue(pixel.z > 0 && camera.pixelRect.Contains(pixel), $"Offscreen {mm} at {pixel}");
                        return pixel;
                    }
                    var cup = Project(rules.GetField("Cup").GetValue(game), 85);
                    var bread = Project(rules.GetField("Bread").GetValue(game), 22);
                    object Area() => rules.GetMethod("Area").Invoke(game, new[] { Value("Target") });
                    var cupArea=Area();
                    long now = (long)(Time.realtimeSinceStartupAsDouble * 1000);
                    void Queue(Vector2 p,bool down=false,bool held=true,bool up=false)
                    {
                        now += 20;
                        pointer.Invoke(station, new object[] { now, p, down, held, up });
                    }
                    void Send(Vector2 p, bool down = false, bool held = true, bool up = false)
                    {
                        Assert.IsTrue(room.AtTable,"No input is permitted after the station closes");
                        Queue(p,down,held,up);
                        step(Vector2.zero,false);
                        if (room.AtTable) table.SendMessage("LateUpdate");
                    }
                    void Reject(Vector2 p, string reason, int count)
                    {
                        Send(p,true);
                        Assert.AreEqual(reason,Value("Reason"),$"Unexpected selection at {p}");
                        Assert.AreEqual("Waiting",Value("State").ToString());
                        Assert.AreEqual(count,Value("Count"));
                        Send(p,false,false,true);
                    }
                    void Lift(Vector2 p)
                    {
                        Send(p,true);
                        Assert.AreEqual("Holding",Value("State").ToString(),$"Pick at {p}, {Value("Reason")}");
                        for(int i=0;i<12;i++) Send(p);
                        Assert.AreEqual(true,Value("Lifted"));
                        Assert.IsFalse(station.HandsFree);
                    }
                    void Place(object area,int count,bool expire=false)
                    {
                        var target=Project(area);
                        Send(target);
                        Assert.AreEqual(true,Value("Inside"),$"Target pixel {target}, {Value("Reason")}");
                        Send(target,false,false,true);
                        Assert.AreEqual("Settling",Value("State").ToString());
                        Assert.IsTrue(station.Pending);
                        Assert.AreEqual(count,Value("Count"));
                        // Advance exactly to the last fixed step before confirmation.
                        for(int i=0;i<32;i++)
                        {
                            long since=(long)restSince.GetValue(game);
                            if(since>=0 && now+20-since>=settleMs) break;
                            Send(target,false,false);
                            Assert.IsTrue(room.AtTable && !room.Authorized, "C must wait for settling");
                        }
                        long firstRest=(long)restSince.GetValue(game);
                        Assert.IsTrue(firstRest>=0 && now-firstRest<settleMs && now+20-firstRest>=settleMs);
                        Assert.AreEqual(count,Value("Count"));
                        if(scenario=="completed") CaptureBreakfast(camera,table);
                        if(expire)
                        {
                            Queue(target,false,false);
                            Assert.AreEqual(count,Value("Count"),"A queued sample cannot independently score");
                            room.Advance(new DriveSample { Valid=true,Age=10 },"Desktop","BuildOutput/Wheelchair");
                            return;
                        }
                        Send(target,false,false);
                        Assert.AreEqual(count+1,Value("Count"));
                    }
                    if (scenario=="completed")
                    {
                        Queue(cup,true);
                        Send(cup,false,false,true);
                        Assert.AreEqual("early",Value("Reason"));
                        Assert.AreEqual("Waiting",Value("State").ToString());
                        Lift(cup);
                        var toastPad=Project(cupArea,12,156);
                        Send(toastPad);
                        Send(toastPad,false,false,true);
                        Assert.AreEqual("wrong_area",Value("Reason"));
                        Assert.AreEqual(0,Value("Count"));
                        Assert.IsTrue(station.HandsFree && room.Current.driveLocked);
                    }
                    if(level==2)
                    {
                        Assert.AreEqual(true,Value("Blocked"));
                        CaptureBreakfast(camera,table,"blocked");
                        Reject(cup,"blocked",0);
                        var initial=Project(Value("Box"),45);
                        var shortPush=Project(Value("Box"),45,14);
                        Send(initial,true);
                        Send(shortPush);
                        Send(shortPush,false,false,true);
                        Assert.AreNotEqual(initial,Project(Value("Box"),45));
                        Assert.AreEqual(true,Value("Blocked"));
                        Reject(cup,"blocked",0);
                        var start=Project(Value("Box"),45);
                        var end=Project(Value("Box"),45,200);
                        Send(start,true);
                        for(int i=1;i<=16;i++) Send(Vector2.Lerp(start,end,i/16f));
                        Send(end,false,false,true);
                        Assert.AreEqual(false,Value("Blocked"));
                        Assert.AreEqual(0,Value("Count"));
                    }
                    if(pair) Reject(bread,"wrong_item",0);
                    Lift(cup);
                    // A drive request cannot override a held order.
                    room.Advance(new DriveSample { Axis = Vector2.one, Confirm = true, Valid = true },
                        "Desktop", "BuildOutput/Wheelchair");
                    Assert.IsTrue(room.AtTable && room.Current.driveLocked && !room.Authorized);
                    Assert.AreEqual(parked, axle.position);
                    Assert.AreEqual(rotation, axle.rotation);
                    if(scenario=="focus")
                    {
                        room.SendMessage("OnApplicationFocus", false);
                        room.SendMessage("OnApplicationFocus", true);
                    }
                    else if(scenario=="expired")
                        room.Advance(new DriveSample {Valid=true,Age=10},"Desktop","BuildOutput/Wheelchair");
                    else if(scenario=="stale" || scenario=="tracking_lost" || scenario=="ambiguous_edges")
                    {
                        if(scenario=="stale")
                        {
                            var delayed=adapter.GetMethod("SimulateDelayedPointer",BindingFlags.Instance|BindingFlags.NonPublic);
                            delayed.Invoke(station,new object[]{now+20,now+65,cup,false,true,false});
                        }
                        else if (scenario=="tracking_lost") Queue(new Vector2(-1,-1));
                        else
                        {
                            Queue(cup,false,false,true);
                            Queue(cup,true);
                        }
                        step(Vector2.zero,false);
                        Assert.AreEqual(scenario,station.Result.reason);
                    }
                    else Place(cupArea,0,scenario=="expired_settling");
                    if(pair)
                    {
                        Assert.IsTrue(room.AtTable && room.Current.driveLocked && !room.Authorized);
                        Assert.AreEqual("Bread",Value("Target").ToString());
                        Assert.AreEqual("Waiting",Value("State").ToString());
                        Assert.AreEqual("active",station.Result.status);
                        Assert.IsTrue(station.Pending && station.Result.pending);
                        if(scenario=="pair_disconnect")
                            room.Advance(new DriveSample {Valid=false},"Desktop","BuildOutput/Wheelchair");
                        else
                        {
                            CaptureBreakfast(camera,table,"pair");
                            Reject(Project(cupArea,92),"duplicate",1);
                            Lift(bread);
                            Place(Area(),1);
                        }
                    }
                    var result=station.Result;
                    if(completed)
                    {
                        Assert.AreEqual("completed", result.status, result.reason);
                        Assert.AreEqual(ticket.session, result.session);
                        Assert.AreEqual(ticket.epoch, result.epoch);
                        Assert.AreEqual(pair?"602":"601",result.objectId);
                        Assert.AreEqual(pair?4:3, result.attempt);
                        Assert.AreEqual(2,table.GetType().GetProperty("ErrorCount").GetValue(table));
                        Assert.AreEqual(pair?2:1, Value("Count"));
                        Assert.AreEqual("Complete",Value("State").ToString());
                        Assert.IsTrue(result.handsFree && !result.pending && station.HandsFree && !station.Pending);
                    }
                    else
                    {
                        Assert.AreEqual("aborted",result.status);
                        Assert.AreEqual("Aborted", Value("State").ToString());
                        Assert.AreEqual(pair?1:0, Value("Count"));
                        Assert.AreEqual(false, Value("Busy"));
                    }
                    Assert.IsFalse(room.AtTable || room.Authorized);
                    Assert.AreEqual(wasHidden,marker.forceRenderingOff);
                    Assert.AreEqual(padWasHidden,pad.forceRenderingOff);
                    room.SendMessage("LateUpdate");
                    Assert.AreEqual(.075f,camera.nearClipPlane,.0001f,"Atlas camera restored");
                    Assert.AreSame(camera, Camera.main);
                    Assert.AreEqual(cameraCount, Camera.allCamerasCount);
                    step(Vector2.up, false, count: 5);
                    Assert.IsFalse(room.Authorized);
                    Assert.AreEqual(parked, axle.position);
                    Assert.AreEqual(rotation, axle.rotation);
                    bool redrive=scenario=="pair";
                    if(redrive)
                    {
                        step(Vector2.zero);
                        Assert.IsTrue(room.Authorized);
                        step(Vector2.down,count:25);
                        Assert.Greater(Vector3.Dot(parked-axle.position,axle.forward),.04f);
                    }
                    room.FlushTrial();
                    var rows = ReadLog("station-index.ndjson").Trim().Split('\n')
                        .Select(x => JsonUtility.FromJson<StationEvent>(x)).ToArray();
                    Assert.AreEqual(1, rows.Count(x => x.kind == "enter" && x.reason == "D"));
                    Assert.IsTrue(rows.Any(x => x.kind == "locked"));
                    Assert.IsTrue(rows.Where(x => x.kind == "locked").All(x => x.driveLocked && x.axle == parked));
                    Assert.AreEqual(completed?1:0,rows.Count(x=>x.kind=="exit"));
                    Assert.AreEqual(completed?0:1,rows.Count(x=>x.kind=="cancel"));
                    Assert.AreEqual(redrive?1:0,rows.Count(x=>x.kind=="reauthorized"));
                    Assert.AreEqual(redrive?1:0,rows.Count(x=>x.kind=="first_motion"));
                    if(redrive)
                    {
                        var exit=rows.Single(x=>x.kind=="exit");
                        var regrip=rows.Single(x=>x.kind=="reauthorized");
                        var motion=rows.Single(x=>x.kind=="first_motion");
                        Assert.IsTrue(exit.sequence<regrip.sequence && regrip.sequence<motion.sequence);
                    }
                    SaveBreakfastEvidence(scenario,table);
                    Debug.Log($"BreakfastStation {scenario}: {Value("Count")} confirmed, camera unchanged, axle {parked:F5}, regrip and reverse={redrive}.");
                }, true);
            }
            finally
            {
                Physics.simulationMode = original;
                if(room) room.enabled=false;
            }
        }
    }
}
