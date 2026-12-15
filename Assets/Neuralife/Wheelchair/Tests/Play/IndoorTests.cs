using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;
using System.Collections;
using System.Linq;

namespace Neuralife.Wheelchair.Tests
{
    public class IndoorTests
    {
        WheelchairIndoor room;
        Transform axle;
        [UnitySetUp]
        public IEnumerator Open()
        {
            yield return SceneManager.LoadSceneAsync("WheelchairIndoor");
            room = Object.FindObjectOfType<WheelchairIndoor>();
            axle = room.Axle;
            Physics.SyncTransforms();
        }

        float Move(float distance,float yaw=0)
            => room.Guard.Move(axle,distance,yaw,room.profile.sweepResolution);

        string ReadLog(string file)
        {
            using var stream = new System.IO.FileStream(room.TrialFolder+"/"+file,System.IO.FileMode.Open,
                System.IO.FileAccess.Read,System.IO.FileShare.ReadWrite);
            using var reader = new System.IO.StreamReader(stream);
            return reader.ReadToEnd();
        }

        void Samples(int count, float x=0, float y=0, bool confirm=false, bool park=false, bool valid=true)
        {
            room.enabled = false;
            var input = new DriveSample { Axis = new Vector2(x,y), Confirm = confirm, Park = park, Valid = valid };
            for (int i=0; i<count; i++)
                room.Advance(input,"Replay","BuildOutput/Wheelchair");
        }

        // Exercise the desktop Update -> FixedUpdate path with synthetic Input System
        // devices. Never place the axle at the destination or inject DriveSamples.
        delegate void MouseSteps(Vector2 push, bool held = true, Key key = Key.None, int count = 1);

        void WithMouse(System.Action<MouseSteps> run, bool simulate = false)
        {
            var fixture = new InputTestFixture();
            fixture.Setup();
            try
            {
                var mouse = InputSystem.AddDevice<Mouse>();
                var keyboard = InputSystem.AddDevice<Keyboard>();
                room.enabled = false;
                room.SendMessage("LateUpdate");
                var camera = Camera.main;
                var cap = axle.GetComponentsInChildren<Renderer>().Single(r => r.name == "Top");
                Vector2 center = camera.WorldToScreenPoint(cap.bounds.center);
                float radius = Mathf.Clamp(Screen.height*.105f,48,140);
                void Frames(Vector2 push, bool held, Key key, int count)
                {
                    for (int i=0; i<count; i++)
                    {
                        // One deterministic Input System update per simulated physics step.
                        InputSystem.Update();
                        InputState.Change(mouse, new MouseState {
                            position = center + push*radius
                        }.WithButton(MouseButton.Left,held));
                        InputState.Change(keyboard,key == Key.None ? default : new KeyboardState(key));
                        Assert.AreSame(mouse,Mouse.current);
                        Assert.AreEqual(held,mouse.leftButton.isPressed, "Synthetic mouse state was not delivered");
                        room.SendMessage("Update");
                        room.SendMessage("FixedUpdate");
                        if (simulate) Physics.Simulate(Time.fixedDeltaTime);
                        room.SendMessage("LateUpdate");
                    }
                }
                Frames(Vector2.zero,true,Key.None,1);
                Assert.IsTrue(room.Authorized,"Valid grab at the projected joystick cap");
                run(Frames);
                room.FlushTrial();
                Debug.Log("Synthetic mouse trial: "+room.TrialFolder);
            }
            finally { fixture.TearDown(); }
        }

        // Drive with the same synthetic mouse path as the original fixture, then
        // step Unity physics between inputs. No body poses or contacts are injected.
        [TestCase("placed")]
        [TestCase("dropped")]
        [TestCase("not_lifted")]
        [TestCase("interrupted")]
        public void PhysicalCarryAndRedrive(string outcome)
        {
            Assert.IsTrue(room.PhysicalTable);
            var original = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            try
            {
                WithMouse(step =>
                {
                    step(Vector2.up,count:405);
                    step(Vector2.zero,false);
                    step(Vector2.zero);
                    step(Vector2.right,count:129);
                    step(Vector2.up,count:152);
                    step(Vector2.zero,false,count:27);
                    Assert.IsTrue(room.Task.Docked);
                    var parked = axle.position;
                    var camera = Camera.main;
                    var cap = axle.GetComponentsInChildren<Renderer>().Single(r => r.name=="Top");
                    Vector2 center = camera.WorldToScreenPoint(cap.bounds.center);
                    Vector2 Point(Vector3 p) => ((Vector2)camera.WorldToScreenPoint(p) - center) /
                        Mathf.Clamp(Screen.height*.105f,48,140);
                    var cup = room.transform.Find("Cup reference");
                    var pad = room.transform.Find("Placement pad");
                    Vector2 pickup = Point(cup.position), place = Point(pad.position);
                    step(Vector2.zero,false,Key.C);
                    var task = cup.GetComponent<PhysicalCup>();
                    var body = cup.GetComponent<Rigidbody>();
                    Assert.IsTrue(room.AtTable && task && body && !body.isKinematic);
                    room.observation = LookSource.SimulatedMouse;
                    step(place,false,count:2);
                    Assert.AreEqual("Pad",room.ObservedTarget);
                    step(pickup,false,count:4);
                    Assert.AreEqual("Cup",room.ObservedTarget);
                    Assert.IsFalse(task.Bound);
                    step(pickup,count:2);
                    Assert.IsFalse(task.Bound,"A click alone cannot attach the cup");
                    step(pickup,count:50);
                    room.FlushTrial();
                    Debug.Log("Physical cup trial "+outcome+": "+room.TrialFolder);
                    Assert.IsTrue(task.Bound,room.Cup.Status+" "+ReadLog("events.csv"));
                    Assert.AreEqual(3,task.ContactMask & 3,"Thumb and index must really contact");
                    var joint = body.GetComponent<ConfigurableJoint>();
                    Assert.IsTrue(joint && joint.connectedBody && joint.connectedBody.isKinematic);
                    float before = body.position.y;
                    step(pickup,true,Key.C);
                    Assert.IsTrue(room.AtTable);
                    if (outcome == "not_lifted")
                    {
                        var originalPosition = body.position;
                        step(place,count:35);
                        step(place,false,count:5);
                        Assert.Less(Vector3.Distance(body.position,originalPosition),.003f);
                        Assert.IsFalse(task.Bound || room.Authorized);
                        Assert.AreEqual(outcome,task.Status);
                        room.FlushTrial();
                        StringAssert.DoesNotContain(",cup_placed,",ReadLog("events.csv"));
                        return;
                    }
                    step(pickup,true,Key.E);
                    step(pickup,count:30);
                    Assert.IsTrue(task.Bound,room.Cup.Status);
                    Assert.Greater(body.position.y-before,.03f);
                    Assert.AreEqual(parked,axle.position);
                    Assert.IsFalse(room.Authorized);
                    if (outcome=="interrupted")
                    {
                        room.SendMessage("OnApplicationFocus",false);
                        room.SendMessage("OnApplicationFocus",true);
                        step(pickup,false,count:2);
                        Assert.IsFalse(room.AtTable);
                        Assert.IsFalse(room.Authorized);
                    }
                    else
                    {
                        step(place,count:105);
                        Assert.IsTrue(task.Bound,room.Cup.Status);
                        Assert.Less(Mathf.Abs(body.position.z-pad.position.z),.008f);
                        if (outcome=="placed")
                        {
                            step(place,true,Key.Q);
                            step(place,count:25);
                        }
                        step(place,false,count:4);
                        if (outcome == "placed")
                        {
                            step(place,false,Key.C);
                            Assert.IsTrue(room.AtTable && !task.Bound && !room.Authorized);
                        }
                        step(place,false,count:24);
                    }
                    Assert.IsFalse(task.Bound);
                    Assert.IsTrue(!joint || !joint.connectedBody);
                    Assert.AreEqual(outcome,task.Status);
                    room.FlushTrial();
                    if (outcome!="placed")
                    {
                        StringAssert.DoesNotContain(",cup_placed,",ReadLog("events.csv"));
                        return;
                    }
                    Assert.IsTrue(room.Task.Docked);
                    Assert.AreEqual(parked,axle.position);
                    step(place,false,Key.C);
                    Assert.IsFalse(room.AtTable);
                    step(Vector2.up,false,count:3);
                    step(Vector2.zero,false,count:2);
                    Assert.AreEqual("Stick",room.ObservedTarget);
                    Assert.IsFalse(room.Authorized);
                    step(Vector2.zero);
                    Assert.IsTrue(room.Authorized);
                    step(Vector2.down,count:25);
                    Assert.Greater(Vector3.Distance(axle.position,parked),.04f);
                    room.FlushTrial();
                    StringAssert.Contains(",cup_settled,",ReadLog("events.csv"));
                    StringAssert.Contains(",cup_placed,",ReadLog("events.csv"));

                    // A capture missing its exit command cannot silently pass as a complete replay.
                    var folder = System.IO.Directory.CreateDirectory(
                        "BuildOutput/Wheelchair/InterruptedReplay/"+System.Guid.NewGuid().ToString("N")).FullName;
                    foreach (var name in new[]{"session.json","events.csv","drive.csv"})
                        System.IO.File.WriteAllText(folder+"/"+name,ReadLog(name));
                    var lines = ReadLog("table.ndjson").Replace("\r","").TrimEnd().Split('\n');
                    System.IO.File.WriteAllLines(folder+"/table.ndjson",lines.Take(lines.Length-1));
                    var error = Assert.Throws<System.IO.InvalidDataException>(() =>
                        new TrialReplay(folder,room.profile,room.Task.Target,Time.fixedDeltaTime));
                    StringAssert.Contains("Missing physical table boundary",error.Message);
                },true);
            }
            finally { Physics.simulationMode = original; }
        }

        [TestCase(.9f)]
        [TestCase(.8f)]
        [TestCase(1.1f)]
        public void MouseDrivesThroughDoorThenDocksOnce(float width)
        {
            room.legacyKinematicTable = true;
            room.SetDoor(width);
            WithMouse(step =>
            {
                void Glance(Vector3 where,string expected)
                {
                    room.observation = LookSource.HeadDirection;
                    Camera.main.transform.LookAt(where);
                    room.SendMessage("LateUpdate");
                    Assert.AreEqual(expected,room.ObservedTarget);
                }
                if (width == .9f) Glance(new Vector3(0,1,3),"Door");
                step(Vector2.up,count:405);
                step(Vector2.zero,held:false);
                Assert.IsTrue(room.Task.PassedDoor);
                Assert.AreEqual("Parked",room.DriveStatus);
                Assert.IsTrue(room.Task.Parked);
                Assert.IsFalse(room.Task.Docked);
                step(Vector2.zero);
                step(Vector2.right,count:129);
                if (width == .9f) Glance(new Vector3(room.Task.Target.x,0,room.Task.Target.y),"Dock");
                step(Vector2.up,count:152);
                Assert.LessOrEqual(room.Task.Distance,.10f);
                Assert.LessOrEqual(Mathf.Abs(room.Task.HeadingError),10f);
                step(Vector2.zero,held:false,count:24);
                Assert.IsTrue(room.Task.Parked);
                Assert.IsFalse(room.Authorized);
                Assert.IsFalse(room.Task.Docked);
                step(Vector2.zero,held:false);
                Assert.IsTrue(room.Task.Docked);
                Assert.AreEqual("DOCKED",room.DriveStatus);
                step(Vector2.zero,held:false,count:3);
                room.FlushTrial();
                var events = ReadLog("events.csv");
                Assert.AreEqual(1,System.Text.RegularExpressions.Regex.Matches(events,",docked,").Count);
                StringAssert.Contains(",door_cleared,",events);
                Assert.Less(events.IndexOf(",door_cleared,"), events.IndexOf(",park,"));
                StringAssert.DoesNotContain(",blocked_start,",events);
                if (width != .9f) return;

                // Same session, camera and mouse from spawn to table. No placement of the vehicle by the test.
                var parked = axle.position;
                var cup = room.transform.Find("Cup reference");
                var pad = room.transform.Find("Placement pad");
                var camera = Camera.main;
                var cap = axle.GetComponentsInChildren<Renderer>().Single(r => r.name == "Top");
                Vector2 center = camera.WorldToScreenPoint(cap.bounds.center);
                Vector2 Offset(Transform target) =>
                    ((Vector2)camera.WorldToScreenPoint(target.position)-center)/Mathf.Clamp(Screen.height*.105f,48,140);
                step(Vector2.zero,false,Key.C);
                Assert.IsTrue(room.AtTable);
                room.observation = LookSource.SimulatedMouse;
                step(Offset(cup),false);
                Assert.AreEqual("Cup",room.ObservedTarget);
                step(Offset(cup));
                step(Offset(cup),true,Key.E);
                step(Offset(pad));
                step(Offset(pad),true,Key.Q);
                step(Offset(pad),false);
                Assert.AreEqual("placed",room.Cup.Status);
                Assert.AreEqual(parked,axle.position);
                step(Offset(pad),false,Key.C);
                Assert.IsFalse(room.Authorized);
                step(Vector2.zero);
                Assert.IsTrue(room.Authorized);
                room.FlushTrial();
                var timeline = ReadLog("timeline.csv");
                StringAssert.Contains(",look,SimulatedMouse,True,Cup,",timeline);
                StringAssert.Contains(",cup_placed,Elena_R,,Cup,placed;mode=kinematic",timeline);
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GripIgnoresViewYawAtConstantPointer(bool forward)
        {
            WithMouse(step =>
            {
                var camera = Camera.main;
                var cap = axle.GetComponentsInChildren<Renderer>().Single(r => r.name == "Top");
                var push = forward ? Vector2.up : Vector2.zero;
                foreach (int sign in new[] { -1, 1 })
                {
                    step(push,true,sign < 0 ? Key.LeftArrow : Key.RightArrow);
                    // Bound the rendered yaw independently of the test runner's frame duration.
                    camera.transform.localRotation = Quaternion.Euler(28,sign*6,0);
                    Assert.IsTrue(camera.pixelRect.Contains(camera.WorldToScreenPoint(cap.bounds.center)));
                    step(push,true,Key.Home);
                    Assert.IsTrue(room.Authorized);
                    Assert.AreEqual(0f,Mathf.DeltaAngle(0,axle.eulerAngles.y),.0001f);
                }
                Assert.AreEqual(forward,axle.position.z > 0);
                if (!forward) Assert.AreEqual(Vector3.zero,axle.position);
                room.FlushTrial();
                foreach (var line in ReadLog("drive.csv").TrimEnd().Split('\n').Skip(1))
                {
                    var fields = line.Split(',');
                    Assert.AreEqual(0,float.Parse(fields[8],System.Globalization.CultureInfo.InvariantCulture),.0001f);
                    if (!forward) Assert.AreEqual(0,float.Parse(fields[7],System.Globalization.CultureInfo.InvariantCulture),.0001f);
                }
            });
        }

        [Test]
        public void MouseNarrowDoorBlocksThenReverses()
        {
            room.SetDoor(.6f);
            WithMouse(step =>
            {
                step(Vector2.up,count:380);
                var blockedZ = axle.position.z;
                Assert.Less(blockedZ,3);
                Assert.IsNotNull(room.Guard.Hit);
                step(Vector2.down,count:40);
                Assert.Less(axle.position.z,blockedZ);
                step(Vector2.zero,held:false,count:25);
                Assert.IsTrue(room.Task.Parked);
                Assert.IsFalse(room.Task.Docked);
                Assert.IsFalse(room.Task.PassedDoor);
            });
        }

        [Test]
        public void MouseInterruptionOverridesParkingAndRequiresFreshGrip()
        {
            WithMouse(step =>
            {
                step(Vector2.up,count:8);
                var stopped = axle.position;
                step(Vector2.down*100,false,Key.Space,1);
                Assert.IsFalse(room.Authorized);
                Assert.IsFalse(room.Task.Parked,"Out-of-window release and Space must interrupt, not park");
                Assert.AreEqual("Input interrupted",room.DriveStatus);
                step(Vector2.up,count:3);
                step(Vector2.zero);
                Assert.IsFalse(room.Authorized,"Returning to center still held cannot authorize");
                Assert.AreEqual("Stopped",room.DriveStatus);
                step(Vector2.zero,held:false);
                step(Vector2.zero);
                Assert.IsTrue(room.Authorized);
                step(Vector2.up,true,Key.Space,3);
                Assert.IsTrue(room.Task.Parked);
                Assert.IsFalse(room.Authorized);
                Assert.AreEqual(stopped,axle.position);
                room.FlushTrial();
                var events = ReadLog("events.csv");
                StringAssert.Contains(",input_lost,",events);
                Assert.AreEqual(1,System.Text.RegularExpressions.Regex.Matches(events,",park,").Count);
                Assert.AreEqual(1,ReadLog("drive.csv").TrimEnd().Split('\n').Skip(1)
                    .Count(row => row.Split(',')[17] == "True"),"Space is one park pulse");
                room.SendMessage("OnApplicationFocus",false);
                room.SendMessage("OnApplicationFocus",true);
                step(Vector2.zero,held:false);
                Assert.IsFalse(room.Task.Parked,"A short interruption must cancel even a latched park");
                Assert.AreEqual("Input interrupted",room.DriveStatus);
            });
        }

        [Test]
        public void ReplayDoorTurnAndPark()
        {
            Samples(1,confirm:true);
            Samples(405,y:1);
            Samples(1,park:true);
            Assert.IsTrue(room.Task.PassedDoor);
            Assert.IsFalse(room.Task.Docked);
            Samples(1,confirm:true);
            Samples(129,x:1);
            Samples(152,y:1);
            Samples(1,park:true);
            Samples(23);
            Assert.IsFalse(room.Task.Docked);
            Samples(1);
            Assert.IsTrue(room.Task.Docked);
            room.FlushTrial();
            var events = ReadLog("events.csv");
            StringAssert.Contains(",door_cleared,",events);
            StringAssert.Contains(",docked,",events);
            Assert.AreEqual(715,ReadLog("drive.csv").TrimEnd().Split('\n').Length);
            Samples(1,valid:false);
            Assert.IsFalse(room.Task.Docked);
            Samples(1,y:1,confirm:true);
            Assert.IsFalse(room.Authorized);
        }

        [Test]
        public void ReplayOneContinuousBlockAndReverse()
        {
            room.SetDoor(.6f);
            Samples(1,confirm:true);
            Samples(380,y:1);
            var z = axle.position.z;
            Assert.Less(z,3);
            Samples(40,y:-1);
            Assert.Less(axle.position.z,z);
            room.FlushTrial();
            var events = ReadLog("events.csv");
            Assert.AreEqual(1,System.Text.RegularExpressions.Regex.Matches(events,",blocked_start,").Count);
            Assert.AreEqual(1,System.Text.RegularExpressions.Regex.Matches(events,",blocked_end,").Count);
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator TableInputsReplayMissAndPlacement()
        {
            // Approach from spawn using only the recorded drive commands. Stop after docking.
            room.enabled = false;
            room.legacyKinematicTable = true;
            const string approach = "Evidence/Wheelchair/Indoor3/40202fff363b42ef9bd1b7cf5938e282";
            var commands = new TrialReplay(approach,room.profile,room.Task.Target,Time.fixedDeltaTime);
            while (!room.Task.Docked && commands.Step < commands.Count)
                room.Advance(commands.Next(room.SetDoor,()=>Assert.Fail("Unexpected interruption")),
                             "Desktop","BuildOutput/Wheelchair");
            Assert.IsTrue(room.Task.Docked);
            room.SendMessage("LateUpdate");
            var devices = new InputTestFixture();
            devices.Setup();
            try
            {
                var mouse = InputSystem.AddDevice<Mouse>();
                var keys = InputSystem.AddDevice<Keyboard>();
                void Point(Vector3 target, bool hold=false, Key key=Key.None)
                {
                    InputSystem.Update();
                    Vector2 position = Camera.main.WorldToScreenPoint(target);
                    InputState.Change(mouse,new MouseState { position=position }.WithButton(MouseButton.Left,hold));
                    InputState.Change(keys,key==Key.None ? default : new KeyboardState(key));
                    room.SendMessage("Update");
                    room.SendMessage("FixedUpdate");
                    room.SendMessage("LateUpdate");
                    Assert.IsFalse(room.Authorized);
                }
                var start = room.transform.Find("Cup reference").position;
                var pad = room.transform.Find("Placement pad").position;
                Point(start);
                Point(start,false,Key.C);
                Assert.IsTrue(room.AtTable);
                Point(start+Vector3.forward*.06f,true);
                Assert.AreEqual("missed",room.Cup.Status);
                Point(start);
                Point(start,true);
                Point(start,true,Key.E);
                Point(pad,true);
                Point(pad,true,Key.Q);
                Point(pad);
                Assert.AreEqual("placed",room.Cup.Status);
                Point(pad,false,Key.C);
            }
            finally { devices.TearDown(); }

            room.FlushTrial();
            string source = room.TrialFolder;
            var expected = ReadLog("events.csv").TrimEnd().Split('\n').Skip(1)
                .Select(row=>row.TrimEnd().Substring(32)).ToArray();
            StringAssert.Contains("slot=center;hand=Right;input=mouse",ReadLog("events.csv"));
            var final = room.transform.Find("Cup reference").position;
            Debug.Log("Table replay source: "+source);
            int count = ReadLog("drive.csv").TrimEnd().Split('\n').Length-1;
            yield return Open();
            room.enabled = false;
            room.BeginReplay(source,"BuildOutput/Wheelchair");
            for (int i=0; i<count; i++) room.StepReplay();
            Assert.IsFalse(room.AtTable);
            Assert.IsFalse(room.Authorized);
            Assert.AreEqual("placed",room.Cup.Status);
            Assert.Less(Vector3.Distance(final,room.transform.Find("Cup reference").position),.00001f);
            var actual = ReadLog("events.csv").TrimEnd().Split('\n').Skip(1)
                .Select(row=>row.TrimEnd().Substring(32)).ToArray();
            CollectionAssert.AreEqual(expected,actual);
        }

        [TestCase("95dccf72f41945d4b32753e5faf39f1c",716)]
        [TestCase("14b8184b2b334eedb38edf1524b1310b",421)]
        public void ArchivedCommandsReproduceRoute(string id,int count)
        {
            room.enabled = false;
            string folder = "Evidence/Wheelchair/Docking/"+id;
            room.observation = LookSource.HeadDirection;
            room.BeginReplay(folder,"BuildOutput/Wheelchair");
            Assert.Throws<System.InvalidOperationException>(() => Samples(1,confirm:true));
            for (int step=0;step<count+1;step++)
            {
                room.StepReplay();
                if (step==30) room.observation = LookSource.OpenXREye; // no device
                if (step==60) room.observation = LookSource.Off;
                room.SendMessage("LateUpdate");
            }
            Assert.IsFalse(room.Authorized);
            StringAssert.Contains(id,ReadLog("session.json"));
            foreach (var name in new[]{"drive.csv","events.csv"})
            {
                var expected = System.IO.File.ReadAllLines(folder+"/"+name);
                var actual = ReadLog(name).TrimEnd().Split('\n');
                Assert.AreEqual(expected.Length,actual.Length);
                for (int i=1;i<actual.Length;i++)
                {
                    var row = actual[i].TrimEnd();
                    Assert.AreNotEqual(id,row.Split(',')[0]);
                    Assert.AreEqual(expected[i].Substring(32),row.Substring(32),name+" row "+i);
                }
            }
        }
        // Re-simulate the six-wheel chair from input, without injecting recorded poses.
        // Table and cup events are observations, not driving commands to replay.
        [TestCase("40202fff363b42ef9bd1b7cf5938e282",726)]
        [TestCase("997ebe74ca8d4e37ac45a6ddc96b97cc",446)]
        public void Indoor3CommandsReproduceDriveAndEvents(string id, int count)
        {
            room.enabled = false;
            string folder = "Evidence/Wheelchair/Indoor3/" + id;
            room.BeginReplay(folder,"BuildOutput/Wheelchair");
            for (int i=0; i<count; i++) room.StepReplay();
            var original = System.IO.File.ReadAllLines(folder+"/drive.csv");
            var replay = ReadLog("drive.csv").TrimEnd().Split('\n');
            Assert.AreEqual(count+1,original.Length);
            Assert.AreEqual(original.Length,replay.Length);
            for (int i=1; i<original.Length; i++)
            {
                var expected = original[i].Split(',');
                var actual = replay[i].TrimEnd().Split(',');
                Assert.AreNotEqual(id,actual[0]);
                Assert.AreEqual("Replay",actual[2]);
                // Compare every timestamp, input, pose, wheel angle, authorization and dock error.
                expected[0] = actual[0];
                expected[2] = "Replay";
                CollectionAssert.AreEqual(expected,actual,"drive.csv row "+i);
            }

            string DriveEvent(string line)
            {
                var row = line.TrimEnd().Split(',');
                return row[1]+","+string.Join(",",row.Skip(3));
            }
            var driving = System.IO.File.ReadLines(folder+"/events.csv").Skip(1)
                .Where(line => !line.Split(',')[3].StartsWith("cup_") && !line.Split(',')[3].StartsWith("table_"));
            CollectionAssert.AreEqual(driving.Select(DriveEvent).ToArray(),
                ReadLog("events.csv").TrimEnd().Split('\n').Skip(1).Select(DriveEvent).ToArray());
        }
#endif

        [UnityTest]
        public IEnumerator DesktopViews()
        {
            Assert.AreEqual(1, Camera.allCamerasCount);
            foreach (bool overhead in new[]{false,true})
            {
                room.TopView = overhead;
                yield return null;
                var camera = Camera.main;
                Assert.AreEqual(overhead,camera.orthographic);
#if UNITY_EDITOR
                if (!System.IO.Directory.Exists("BuildOutput/Wheelchair")) continue;
                var rt = RenderTexture.GetTemporary(960,540,24);
                var previous = RenderTexture.active;
                var pixels = new Texture2D(960,540,TextureFormat.RGB24,false);
                try
                {
                    camera.targetTexture = rt;
                    camera.Render();
                    RenderTexture.active = rt;
                    pixels.ReadPixels(new Rect(0,0,960,540),0,0);
                    System.IO.File.WriteAllBytes("BuildOutput/Wheelchair/"+(overhead?"top":"seat")+".png",pixels.EncodeToPNG());
                }
                finally
                {
                    camera.targetTexture = null;
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(rt);
                    Object.Destroy(pixels);
                }
#endif
            }
        }

        [Test]
        public void LookingAndLosingGazeCannotSteerOrConfirm()
        {
            var camera = Camera.main;
            room.enabled = false;
            room.observation = LookSource.HeadDirection;
            camera.transform.LookAt(new Vector3(0,1,3));
            room.SendMessage("LateUpdate");
            Assert.AreEqual("Door",room.ObservedTarget);
            room.observation = LookSource.OpenXREye;
            room.SendMessage("LateUpdate");
            Assert.IsNull(room.ObservedTarget,"Missing OpenXR eyes must not become head direction");
            Assert.IsFalse(room.Authorized || room.Task.Parked);
            Assert.AreEqual(Vector3.zero,axle.position);
        }

        [Test]
        public void HeadsetDoorSelectionOnlyAtRestBeforeEntry()
        {
            room.enabled = false;
            Assert.IsFalse(room.CycleDoor(Vector2.up));
            foreach (var width in new[]{.8f,.6f,1.1f,.9f})
            {
                Assert.IsTrue(room.CycleDoor(Vector2.zero));
                Assert.AreEqual(width,room.doorWidth);
            }
            Samples(1,confirm:true);
            Assert.IsFalse(room.CycleDoor(Vector2.zero));
            Samples(305,y:1);
            Samples(1,park:true);
            Assert.IsFalse(room.CycleDoor(Vector2.zero));
        }

        [Test]
        public void IdleOverlapIsDetectedWithoutMotion()
        {
            axle.position = new Vector3(.35f,0,3);
            var before = axle.position;
            Assert.AreEqual(0,Move(0));
            Assert.IsNotNull(room.Guard.Hit);
            Assert.AreEqual(before,axle.position);
        }

        [Test]
        public void DoorClearance()
        {
            Assert.AreEqual(1,Move(4));
            axle.position = Vector3.right*.15f;
            Assert.Less(Move(4),1);
            StringAssert.EndsWith("Jamb 1",room.Guard.Hit);
            Assert.AreEqual(1,Move(-.2f));
            room.SetDoor(.6f);
            axle.position = Vector3.zero;
            Assert.Less(Move(4),1);
            axle.position = Vector3.forward*4;
            Assert.Less(Move(-4),1);
        }

        [Test]
        public void DiagonalApproachClipsJambAndCanBackOut()
        {
            axle.SetPositionAndRotation(new Vector3(0,0,1.6f),Quaternion.Euler(0,12,0));
            Assert.AreEqual(1,Move(0));
            Assert.Less(Move(2.4f),1);
            StringAssert.EndsWith("Jamb 1",room.Guard.Hit);
            Assert.AreEqual(1,Move(-.2f));
        }

        [Test]
        public void ThinLegStopsStraightFootplateSweep()
        {
            var leg = room.transform.Find("Leg near 1");
            leg.localScale = new Vector3(.005f,.7f,.005f);
            leg.position = new Vector3(0,.35f,1.15f);
            Physics.SyncTransforms();
            Assert.AreEqual(1,Move(0));
            Assert.Less(Move(2),1);
            Assert.AreEqual("Footplate/Leg near 1",room.Guard.Hit);
            Assert.AreEqual(1,Move(-.1f));
        }

        [Test]
        public void FootplateSweepsBetweenClearEndpoints()
        {
            var leg = room.transform.Find("Leg near 1");
            leg.position = new Vector3(.49f,.35f,.49f);
            Physics.SyncTransforms();
            Assert.Less(Move(0,Mathf.PI/2),1);
            Assert.AreEqual("Footplate/Leg near 1",room.Guard.Hit);
            Assert.AreEqual(1,Move(0,-.1f));
        }

        [Test]
        public void LookingSidewaysDoesNotSteer()
        {
            var head = Camera.main.transform;
            head.localRotation = Quaternion.Euler(0,90,0);
            head.localPosition += Vector3.right*.2f;
            Assert.AreEqual(Vector3.zero,axle.position);
            Assert.AreEqual(1,Move(1));
            Assert.Less(Vector3.Distance(Vector3.forward,axle.position),.0001f);
        }
    }
}
