using Neuralife.XR;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XR;

namespace Neuralife.Wheelchair
{
    public sealed partial class WheelchairIndoor : MonoBehaviour
    {
        public WheelchairProfile profile = new WheelchairProfile();
        public float doorWidth = .9f;
        [Tooltip("Assumed shoulder reach for table tasks, in metres.")]
        [Range(.1f,2f)] public float tableReachMetres = .70f;
        public Transform Axle { get; private set; }
        public readonly ChairCollisionGuard Guard = new ChairCollisionGuard();
        readonly Transform[] jamb = new Transform[2];
        SeatedDriver driver;
        SeatedRider rider;
        void ShowRider(bool female,bool training=false)
        {
            if(rider!=null && rider.Female==female && rider.Training==training)return;
            rider?.Remove();
            rider=new SeatedRider(Axle,driver,female,training);
        }
        public OrbitRig Seating => driver.Rig;
        public enum ViewMode { Driver, Follow, Mechanism, Rider }
        public ViewMode Perspective { get; private set; }
        public void SetPerspective(ViewMode mode)
        {
            if (PicoXR.Requested || AtTable || driver.Holding) return;
            TopView=false;
            Perspective=mode;
        }
        bool mouseHand = true;
        public string InputEvidence { get; private set; } = "Idle";
        public string InputDevice { get; private set; } = "Unknown";
        bool Manual => mouseHand && !PicoXR.Requested && replayState == null;
        Vector2 gripCapPixels;
        float gripThrowPixels;
        float ThrowPixels => Mathf.Clamp(Screen.height*.105f,48,140);
        Vector3 Cap => view.WorldToScreenPoint(driver.Target);

        public LookSource observation;
        IndoorView feedback;
        PicoRig rig;
        TableChoice choice;
        Ray tablePointer;
        Transform cursor;
        public bool Choosing => choice.Active;
        public string ChoicePrompt => choice.Prompt;
        public int RequestedCup => choice.Requested;
        public int CandidateCup => choice.Active && !choice.ChoosingPad ? choice.Candidate : 0;
        public int CandidatePad => choice.Active && choice.ChoosingPad ? choice.Candidate : 0;
        bool blockTrigger;
        bool inhibitDrive;
        double? inputTime;
        // Test fixtures for pre-physics archives. This is not a scene setting.
        [System.NonSerialized] public bool legacyKinematicTable;
        public bool PhysicalTable => replay?.PhysicalTable ?? !legacyKinematicTable;
        public TableCup Cup { get; private set; }
        public string ObservedTarget => feedback.Target;
        public bool AtTable { get; private set; }

        void BeginChoice(bool multi=false,bool batch=false)
        {
            if (!Cup.CanChoose(batch)) return;
            choice.Begin(log,profile.tableHeight,PhysicalTable ? Cup.Options : null,multi,batch ? Cup : null);
            if (PhysicalTable && !Cup.Apply(new TableCommand { action="choice_start",multi=multi,batch=batch,
                requested=choice.Requested,attempt=choice.Attempt })) Interrupt();
        }

        // Selecting never sends a grip press. Both desktop and XR use these
        // boundaries; replay feeds the recorded decision, never a measured pose.
        void ResolveChoice(bool click=false,bool accept=false,string cancel=null)
        {
            if (!choice.Active) return;
            if (cancel != null) choice.End(cancel);
            else choice.Update(tablePointer,click,accept,observation);
            if (choice.Active || !PhysicalTable) return;
            bool padStage = choice.ChoosingPad;
            if (!Cup.Apply(new TableCommand { action=padStage ? "pad_end" : "choice_end",
                attempt=choice.Attempt,multi=Cup.Multi,batch=Cup.Batch,requested=choice.Requested,selected=choice.Selected,
                candidate=choice.Candidate,assist=choice.Assist,reason=choice.Reason }))
            {
                Debug.LogError("Invalid selection boundary");
                return;
            }
            if (Cup.Multi && !padStage && choice.Reason == "confirmed")
            {
                if (!Cup.Apply(new TableCommand { action="pad_start",multi=true,batch=Cup.Batch,attempt=choice.Attempt }))
                { Interrupt(); return; }
                choice.BeginPads(Cup.Pads);
            }
        }

        public void ToggleTable()
        {
            if (replayState == null) SwitchTable();
        }

        void SwitchTable()
        {
            if (cleaning || External || AtTable && (!station.HandsFree || station.Pending)) return;
            if (!AtTable && (!Task.Docked || drive.Authorized || confirm || (replayState == null && !valid)))
            {
                log?.Event("table_denied","not_docked");
                return;
            }
            log?.Table(new TableCommand { action = AtTable ? "exit" : "enter" });
            if (!AtTable)
            {
                EnterStation(new CupStation(this));
                station.Begin(Current);
            }
            else
            {
                ResolveChoice(cancel:"cancelled");
                CloseStation(null);
            }
            stick = Vector2.zero;
            confirm = park = false;
            log?.Event(AtTable ? "table_enter" : "table_exit");
        }

        public void HandInput(Vector2 offset, bool pressed, bool held)
        {
            if (!Manual || AtTable || interruptionPending || park || coasting) return;
            bool prior = driver.Holding;
            stick = driver.Manipulate(offset,pressed,held);
            // E50 release recentres first. Explicit park and interruption still stop immediately.
            if (prior && !driver.Holding)
            {
                if (profile.IsE50 && drive.Authorized) { coasting=true; log?.Event("stick_release"); }
                else park=true;
            }
            if (!prior && driver.Holding) confirm = true;
            if (confirm) stick = Vector2.zero;
            stamp = Time.realtimeSinceStartupAsDouble;
            valid = true;
        }
        readonly Color wall = new Color(.49f,.64f,.71f), frame = new Color(.12f,.2f,.27f);
        DifferentialDrive drive;
        Camera view;
        Vector2 stick;
        public bool TopView { get; set; }
        bool valid, confirm, slow, paused, unfocused;
        double stamp;
        float look, pitch = 28;
        bool park, interruptionPending;
        Vector2 angles;
        TrialRecorder log;
        public DockingTask Task { get; } = new DockingTask();
        public string TrialFolder => log?.Folder;
        public bool Authorized => drive.Authorized;
        public string DriveStatus => interruptionPending || (log != null && !Task.InputValid) ? "Input interrupted" :
            Task.Docked ? "DOCKED" : Task.Parked ? "Parked" : !drive.Authorized ? "Stopped" :
            drive.Speed == 0 && drive.Omega == 0 ? "Ready" : "Driving";

        Transform Box(string label, Vector3 pos, Vector3 size, Color color, bool chair = false)
        {
            var t = chair ? new GameObject(label).transform : GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            t.name = label;
            t.SetParent(chair ? Axle : transform, false);
            t.localPosition = pos;
            t.localScale = size;
            if (chair) Guard.Add(t);
            else t.GetComponent<Renderer>().material.color = color;
            return t;
        }

        public void SetDoor(float width)
        {
            Task.DoorWidth = width;
            doorWidth = width;
            log?.Event("door_width",width.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
            for (int i=0; i<2; i++)
            {
                float sign = i==0 ? -1 : 1;
                jamb[i].localScale = new Vector3(1-width/2, 2.1f,.12f);
                jamb[i].localPosition = new Vector3(sign*(.5f+width/4),1.05f,3);
            }
            Physics.SyncTransforms();
        }

        // Alternate door widths are selectable in the standalone headset without a keyboard.
        public bool CycleDoor(Vector2 axis)
        {
            if (replayState != null || AtTable || drive.Authorized || confirm || park ||
                Axle.position.z >= 2 || !(axis.magnitude <= profile.deadzone)) return false;
            SetDoor(doorWidth == .9f ? .8f : doorWidth == .8f ? .6f : doorWidth == .6f ? 1.1f : .9f);
            return true;
        }

        void Awake()
        {
            ChooseProfile();
            var p = profile;
            drive = new DifferentialDrive(p);
            Axle = new GameObject("Drive axle").transform;
            Axle.SetParent(transform, false);
            driver = new SeatedDriver(Axle,p);
            ShowRider(false,p.IsE50);
            if(p.IsE50) driver.Rig.GetComponent<E50Model>().FloorContact(p);
            Box("Floor", new Vector3(1,-.05f,2.5f),new Vector3(6,.1f,8),new Color(.55f,.57f,.57f));
            for (int i=0;i<2;i++)
            {
                int s = 2*i-1;
                Box("Hall "+s,new Vector3(s,1,1),new Vector3(.1f,2,4),wall);
                jamb[i] = Box("Jamb "+s,Vector3.zero,Vector3.one,new Color(.12f,.47f,.5f));
                Box("Leg near "+s,new Vector3(2.1f,.35f,4.5f+s*.62f),new Vector3(.06f,.7f,.06f),frame);
                Box("Leg far "+s,new Vector3(2.7f,.35f,4.5f+s*.62f),new Vector3(.06f,.7f,.06f),frame);
                if (p.IsE50) continue;
                Box("Armrest "+s,new Vector3(s*.28f,.69f,.13f),new Vector3(.08f,.06f,.5f),frame,true);
                Box("Caster "+s,new Vector3(s*.24f,.09f,.39f),new Vector3(.07f,.16f,.16f),frame,true);
                var center = new Vector3(s*p.track/2,p.radius+.002f,0);
                Box("Drive wheel "+s,center,new Vector3(p.width-p.track,2*p.radius,2*p.radius),frame,true);
                Box("Rear caster "+s,new Vector3(s*.192f,.09f,-.276f),new Vector3(.108f,.178f,.148f),frame,true);
            }
            SetDoor(doorWidth);
            Box("West",new Vector3(-1,1,4.5f),new Vector3(.1f,2,3),wall);
            Box("North",new Vector3(1,1,6),new Vector3(4,2,.1f),wall);
            Box("East",new Vector3(3,1,4.5f),new Vector3(.1f,2,3),wall);
            Box("South",new Vector3(2,1,3),new Vector3(2,2,.1f),wall);
            Box("Start",new Vector3(0,1,-1),new Vector3(2,2,.1f),wall);
            Box("Table",new Vector3(2.4f,p.tableHeight-.03f,4.5f),new Vector3(.8f,.06f,1.5f),new Color(.75f,.46f,.25f));
            // Static visual aids and kinematic props never join the vehicle sweep.
            var zone = Box("Dock",new Vector3(Task.Target.x,.002f,Task.Target.y),
                new Vector3(.5f,.004f,.58f),new Color(.13f,.51f,.49f));
            zone.GetComponent<Collider>().enabled = false;
            void Marker(string label,float z,float diameter,float height,Color color)
            {
                var marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                marker.name = label;
                marker.GetComponent<Collider>().enabled = false;
                marker.transform.SetParent(transform,false);
                marker.transform.localPosition = new Vector3(2.10f,p.tableHeight+height/2,z);
                marker.transform.localScale = new Vector3(diameter,height/2,diameter);
                marker.GetComponent<Renderer>().material.color = color;
            }
            Marker("Cup reference",4.40f,.07f,.09f,new Color(.93f,.55f,.17f));
            Marker("Placement pad",4.20f,.13f,.002f,new Color(.06f,.52f,.55f));
            if (!p.IsE50)
            {
                Box("Seat",new Vector3(0,p.seatHeight-.06f,.09f),new Vector3(.49f,.12f,.5f),frame,true);
                Box("Back",new Vector3(0,.79f,-.205f),new Vector3(.5f,.72f,.21f),frame,true);
                Box("Rear",new Vector3(0,.105f,-.27f),new Vector3(.45f,.09f,.16f),frame,true);
                Box("Footplate",new Vector3(0,.105f,.545f),new Vector3(.43f,.046f,.242f),frame,true);
                Box("Joystick",new Vector3(.27f,.737f,.298f),new Vector3(.116f,.176f,.196f),Color.yellow,true);
            }
            Task.BindGeometry(Axle,Guard,p,doorWidth);
            var sun = new GameObject("Key light").AddComponent<Light>();
            sun.transform.SetParent(transform,false);
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(55,-30,0);
            var fill = new GameObject("Cabin fill").AddComponent<Light>();
            fill.transform.SetParent(transform,false);
            fill.type = LightType.Directional;
            fill.transform.rotation = Quaternion.Euler(42,145,0);
            fill.intensity = .68f;
            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight=new Color(.46f,.49f,.54f);
            sun.intensity = .78f;
            view = new GameObject("Seated view").AddComponent<Camera>();
            view.tag = "MainCamera";
            view.fieldOfView = 88f;
            view.nearClipPlane = .035f;
            view.transform.SetParent(Axle,false);
            view.transform.localPosition = Vector3.up*p.EffectiveEyeHeight;
            choice = new TableChoice(transform);
            rig = PicoRig.Attach(view, Axle,p.EffectiveEyeHeight);
            Cup = new TableCup(this,driver);
            feedback = new IndoorView(view,rig,transform.Find("Cup reference"),transform.Find("Placement pad"),Task.Target);
            // Register the walls built after SetDoor before the first swept move.
            Physics.SyncTransforms();
        }

        [Tooltip("Desktop only. Folder containing session.json, drive.csv and events.csv. Leave empty for live input.")]
        public string replayFolder;
        TrialReplay replay;
        string replayState;
        string replayRoot,reviewFolder;
        bool shotDriving,shotTable,shotReturn;

        void Start()
        {
#if UNITY_STANDALONE && !UNITY_EDITOR
            if (!PicoXR.Requested)
            {
                string[] args = System.Environment.GetCommandLineArgs();
                int index = System.Array.IndexOf(args,"--wheelchair-replay");
                if (index >= 0 && index+1 < args.Length)
                {
                    replayFolder = args[index+1];
                    int capture=System.Array.IndexOf(args,"--wheelchair-review");
                    if(capture>=0 && capture+1<args.Length) {
                        reviewFolder=args[capture+1];
                        System.IO.Directory.CreateDirectory(reviewFolder);
                    }
                }
            }
#endif
            if (string.IsNullOrWhiteSpace(replayFolder)) return;
            try { BeginReplay(replayFolder, reviewFolder ?? Application.persistentDataPath); }
            catch (System.Exception e)
            {
                replayState = "Replay rejected";
                Debug.LogError($"Replay rejected: {e.Message}");
            }
        }

        public void BeginReplay(string folder, string outputRoot)
        {
            if (PicoXR.Requested || log != null || replayState != null)
                throw new System.InvalidOperationException("Replay requires a fresh desktop scene");
            replay = new TrialReplay(folder,profile,Task.Target,Time.fixedDeltaTime);
            // The former greybox had different collision envelopes and therefore different sweep subdivisions.
            if (replay.LegacyGeometry)
            {
                void Resize(string part, Vector3 center, Vector3 size)
                {
                    var t = Axle.Find(part);
                    t.localPosition = center;
                    t.localScale = size;
                }
                Resize("Back",new Vector3(0,.67f,-.18f),new Vector3(.5f,.54f,.08f));
                Resize("Footplate",new Vector3(0,.12f,profile.length-.46f),new Vector3(.49f,.05f,.22f));
                Resize("Joystick",new Vector3(.28f,.765f,.32f),new Vector3(.05f,.09f,.05f));
                Guard.RestoreGreybox();
            }
            replayRoot = outputRoot;
            SetDoor(replay.Width);
            replayState = "Replay";
        }

        void EndReplay(string status)
        {
            if (AtTable) Interrupt();
            driver.Steer(Vector2.zero);
            drive.Stop();
            replayState = status;
            FlushTrial();
        }

        public void StepReplay()
        {
            if (replayState != "Replay") return;
            if (!ReplayTable()) return;
            var input = replay.Next(SetDoor,Interrupt);
            if (AtTable && (input.Confirm || input.Axis.sqrMagnitude > 0))
            { EndReplay("Drive command during table task"); return; }
            ApplySample(input,"Replay",replayRoot);
            if (replay.Step == replay.Count && ReplayTable())
                EndReplay(!AtTable ? "Replay complete" : Cup.AwaitingSelection ?
                    "Replay ended during selection" : Cup.CanExit ?
                    "Replay ended at table" : "Replay ended during manipulation");
        }

        bool ReplayTable()
        {
            while (replay.TryTable(out var c))
            {
                if (c.action == "interrupt" && AtTable) { Interrupt(); continue; }
                if ((c.action == "pointer" || c.IsChoice) && AtTable && Cup.Apply(c)) continue;
                if ((c.action == "enter" && !AtTable) || (c.action == "exit" && AtTable))
                {
                    SwitchTable();
                    if (AtTable == (c.action == "enter")) continue;
                }
                EndReplay("Table replay rejected");
                return false;
            }
            return true;
        }

        void Interrupt()
        {
            coasting=false;
            if (AtTable)
            {
                bool cupTask=!External;
                if(cupTask)log?.Table(new TableCommand { action = "interrupt" });
                CloseStation("interrupted");
                if(cupTask)log?.Event("table_exit","interrupted");
            }
            inputTime = null;
            if (drive.Authorized) log?.Event("drive_disabled","interrupted");
            if (Manual) driver.Release();
            else driver.Steer(Vector2.zero);
            drive.Stop();
            // A brief focus loss and recovery can both occur before the next
            // physics tick. Ensure the task sees one invalid sample even then.
            interruptionPending = replayState == null && Task.InputValid;
            valid = confirm = park = false;
            stick = Vector2.zero;
        }
        void OnApplicationFocus(bool focus) { unfocused = !focus; log?.Trace(focus?"focus":"blur","Application"); if (!focus) Suspend(); }
        void OnApplicationPause(bool pause) { paused = pause; log?.Trace(pause?"pause":"resume","Application"); if (pause) Suspend(); }

        void Suspend()
        {
            if (replayState == "Replay") EndReplay("Replay cancelled");
            else if (replayState == null) Interrupt();
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        public sealed class RehearsalInput
        {
            public Vector2 position;
            public int frame=-1;
            public bool hold,press,escape,park;
        }
        RehearsalInput rehearsal;
        public Vector2 RehearsalCap=>Cap;
        public RehearsalInput BeginRehearsal()
        {
            if(rehearsal!=null || log!=null || !profile.IsE50 || PicoXR.Requested ||
               !string.IsNullOrWhiteSpace(replayFolder) ||
               System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"--e50-demo")<0)return null;
            return rehearsal=new RehearsalInput();
        }
#endif
        bool ReadGrip(Vector2 position,bool pressed,bool held,bool braking)
        {
            var cap=Cap;
            if (TopView || !(cap.z>0) || !view.pixelRect.Contains(cap) || !view.pixelRect.Contains(position))
            {
                Interrupt();
                return false;
            }
            if (braking)
            {
                driver.Release();
                stick=Vector2.zero;
                confirm=false;
            }
            else
            {
                // Freeze the basis and scale for this drag. Visibility still uses the live cap.
                if (!driver.Holding || !held)
                {
                    gripCapPixels=cap;
                    gripThrowPixels=ThrowPixels;
                }
                HandInput((position-gripCapPixels)/gripThrowPixels,pressed,held);
            }
            return true;
        }

        void Update()
        {
            if (switchingVehicle) return;
            if (paused || unfocused) { Suspend(); return; }
            if (interruptionPending) return;
            if (replayState != null)
            {
                var keys = Keyboard.current;
                if (keys != null)
                {
                    if (keys.tabKey.wasPressedThisFrame) TopView = !TopView;
                    if (keys.escapeKey.isPressed || keys.spaceKey.isPressed) Suspend();
                }
                return;
            }
            stamp = Time.realtimeSinceStartupAsDouble;
            if (PicoXR.Requested)
            {
                var buttons = PicoXR.Controls;
                if (!AtTable && buttons.Select.Pressed && !buttons.Auxiliary.Held && !drive.Authorized)
                {
                    observation = observation == LookSource.Off ? LookSource.HeadDirection :
                        observation == LookSource.HeadDirection ? LookSource.OpenXREye : LookSource.Off;
#if UNITY_ANDROID && !UNITY_EDITOR
                    if (observation == LookSource.OpenXREye && !Neuralife.GazeInput.OpenXRGaze.Authorized && !drive.Authorized)
                        UnityEngine.Android.Permission.RequestUserPermission(Neuralife.GazeInput.OpenXRGaze.Permission);
#endif
                }
                // Timestamp and stick must be from the very same Input System device.
                var stickDevice = profile.IsE50 && profile.xrStick=="right" ? XRController.rightHand : XRController.leftHand;
                var axis = stickDevice?.TryGetChildControl<Vector2Control>("thumbstick") ??
                    stickDevice?.TryGetChildControl<Vector2Control>("primary2DAxis");
                if (!PicoXR.HeadTracked || stickDevice == null || !stickDevice.added || !stickDevice.enabled ||
                    !stickDevice.isTracked.isPressed || axis == null ||
                    !FreshUpdate(InputState.currentTime, stickDevice.lastUpdateTime, profile.timeout, out double age))
                { Interrupt(); return; }
                stamp -= age;
                inputTime = stickDevice.lastUpdateTime;
                stick = axis.ReadValue();
                slow = buttons.Auxiliary.Held;
                if (!(stick.sqrMagnitude <= 2.01f)) { Interrupt(); return; }
                if(External)
                {
                    if(buttons.Pause.Pressed) { Interrupt();return; }
                    valid=true;return;
                }
                if (AtTable)
                {
                    if (!PollTable(buttons)) { Interrupt(); return; }
                    valid = true;
                    return;
                }
                bool neutral = stick.magnitude <= profile.deadzone;
                if (neutral && !inhibitDrive && !drive.Authorized && slow && !buttons.Undo.Held && !buttons.Reset.Held)
                {
                    if (buttons.Select.Pressed && !buttons.Pause.Held && SwitchVehicle()) return;
                    if (buttons.Pause.Pressed && TryGear(profile.gear%5+1)) return;
                }
                if (inhibitDrive)
                {
                    stick = Vector2.zero;
                    confirm = false;
                    if (neutral && !buttons.Undo.Held && !buttons.Reset.Held && !buttons.Select.Held)
                        inhibitDrive = false;
                    valid = true;
                    return;
                }
                if (Task.Docked && slow && buttons.Undo.Pressed)
                {
                    // A table request must never fall through to an A drive confirmation.
                    if (!neutral || buttons.Reset.Held || buttons.Pause.Held || buttons.Select.Held ||
                        !RightRay(out tablePointer)) { Interrupt(); return; }
                    valid = true;
                    SwitchTable();
                    return;
                }
                bool setup = slow && buttons.Reset.Pressed && !buttons.Pause.Held && CycleDoor(stick);
                park |= buttons.Pause.Pressed || (buttons.Reset.Pressed && !setup);
                confirm = !park && !buttons.Pause.Held && !buttons.Reset.Held && (confirm || buttons.Undo.Pressed);
            }
            else
            {
                var k = Keyboard.current;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                if (rehearsal!=null)
                {
                    if(rehearsal.frame!=Time.frameCount || rehearsal.escape || (k!=null && k.escapeKey.isPressed))
                    { Interrupt(); return; }
                    if(External){valid=true;return;}
                    if(!Manual || AtTable){Interrupt();return;}
                    if(Perspective!=ViewMode.Driver){stick=Vector2.zero;confirm=false;return;}
                    park|=rehearsal.park;
                    if(ReadGrip(rehearsal.position,rehearsal.press,rehearsal.hold,park))valid=true;
                    return;
                }
#endif
                if (k == null) { Interrupt(); return; }
                if (k.escapeKey.isPressed) { Interrupt(); return; }
                if(External) { valid=true;return; }
                if (k.f6Key.wasPressedThisFrame && SwitchVehicle()) return;
                if (k.leftBracketKey.wasPressedThisFrame) TryGear(profile.gear-1);
                if (k.rightBracketKey.wasPressedThisFrame) TryGear(profile.gear+1);
                look += (k.rightArrowKey.ReadValue()-k.leftArrowKey.ReadValue())*90*Time.deltaTime;
                pitch = Mathf.Clamp(pitch + (k.downArrowKey.ReadValue()-k.upArrowKey.ReadValue())*70*Time.deltaTime,0,80);
                if (k.homeKey.wasPressedThisFrame) { look = 0; pitch = 28; }
                if (!AtTable && !driver.Holding && !drive.Authorized)
                {
                    if(k.hKey.wasPressedThisFrame) ShowRider(!rider.Female,rider.Training);
                    if(k.jKey.wasPressedThisFrame) ShowRider(rider.Female,!rider.Training);
                }
                if (k.vKey.wasPressedThisFrame && !AtTable && !driver.Holding)
                    SetPerspective((ViewMode)(((int)Perspective+1)%4));
                if (k.gKey.wasPressedThisFrame) observation = (LookSource)(((int)observation+1)%4);
                if (AtTable)
                {
                    var pointer = Mouse.current;
                    if (pointer == null || !pointer.added || !pointer.enabled ||
                        !view.pixelRect.Contains(pointer.position.ReadValue())) { Interrupt(); return; }
                    tablePointer = view.ScreenPointToRay(pointer.position.ReadValue());
                    if (choice.Active)
                    {
                        if (k.cKey.wasPressedThisFrame) ResolveChoice(cancel:"cancelled");
                        else ResolveChoice(pointer.leftButton.wasPressedThisFrame,k.enterKey.wasPressedThisFrame);
                    }
                    else if (!pointer.leftButton.isPressed && (k.tKey.wasPressedThisFrame ||
                        PhysicalTable && (k.pKey.wasPressedThisFrame || k.nKey.wasPressedThisFrame)))
                    {
                        bool batch = PhysicalTable && k.nKey.wasPressedThisFrame;
                        BeginChoice(batch || PhysicalTable && k.pKey.wasPressedThisFrame,batch);
                    }
                    else
                    {
                        if (!Cup.Poll(view,pointer,k)) { Interrupt(); return; }
                        if (k.cKey.wasPressedThisFrame) ToggleTable();
                    }
                    valid = true;
                    return;
                }
                park |= k.spaceKey.wasPressedThisFrame;
                if (k.mKey.wasPressedThisFrame)
                {
                    Interrupt();
                    mouseHand = !mouseHand;
                    if (Manual) driver.Release(); else driver.Steer(Vector2.zero);
                    log?.Event("desktop_mode",Manual ? "hand" : "keys");
                    return;
                }
                if (k.tabKey.wasPressedThisFrame) TopView = !TopView;
                slow = k.leftShiftKey.isPressed;
                if (Manual && Perspective!=ViewMode.Driver && !TopView)
                {
                    stick=Vector2.zero;
                    confirm=false;
                    if (drive.Authorized) park=true;
                    return;
                }
                if (Manual)
                {
                    var mouse = Mouse.current;
                    if(mouse==null || !mouse.added || !mouse.enabled){Interrupt();return;}
                    if(!ReadGrip(mouse.position.ReadValue(),mouse.leftButton.wasPressedThisFrame,
                        mouse.leftButton.isPressed,park || k.spaceKey.isPressed))return;
                }
                else
                {
                    stick = new Vector2(k.dKey.ReadValue()-k.aKey.ReadValue(), k.wKey.ReadValue()-k.sKey.ReadValue());
                    confirm = !park && !k.spaceKey.isPressed && (confirm || k.enterKey.wasPressedThisFrame);
                }
                if (k.cKey.wasPressedThisFrame) ToggleTable();
                if (!drive.Authorized && Axle.position.z < 2)
                {
                    if (k.digit1Key.wasPressedThisFrame) SetDoor(1.1f);
                    if (k.digit2Key.wasPressedThisFrame) SetDoor(.9f);
                    if (k.digit3Key.wasPressedThisFrame) SetDoor(.8f);
                    if (k.digit4Key.wasPressedThisFrame) SetDoor(.6f);
                }
            }
            valid = true;
        }

        // Right pointer is a deliberate selector. Head and eye rays only feed observation.
        bool RightRay(out Ray ray)
        {
            ray = default;
            var device = XRController.rightHand;
            if (!rig || !PicoXR.RightTracked || device == null || !device.added || !device.enabled ||
                !device.isTracked.isPressed || !FreshUpdate(InputState.currentTime,device.lastUpdateTime,profile.timeout,out _) ||
                !Neuralife.GazeInput.OpenXRGaze.PoseValid(PicoXR.RightPosition,PicoXR.RightRotation)) return false;
            ray = Neuralife.GazeInput.OpenXRGaze.ToWorld(rig.TrackingSpace,PicoXR.RightPosition,PicoXR.RightRotation);
            return true;
        }

        void ResetPointer()
        {
            if (cursor) cursor.gameObject.SetActive(false);
            tablePointer = default;
            blockTrigger = false;
        }

        bool PollTable(PicoControls b)
        {
            if (!RightRay(out tablePointer)) return false;
            stick = Vector2.zero;
            confirm = park = false;
            if (!cursor)
            {
                var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                marker.name = "Table pointer";
                marker.GetComponent<Collider>().enabled = false;
                marker.GetComponent<Renderer>().material.color = Color.white;
                cursor = marker.transform;
                cursor.SetParent(transform,false);
                cursor.localScale = Vector3.one * .012f;
            }
            bool visible = Cup.Aim(tablePointer,out var point);
            if (choice.Active && !PhysicalTable)
            {
                visible = new Plane(Vector3.up,Vector3.up*(profile.tableHeight+.14f)).Raycast(tablePointer,out float d);
                point = tablePointer.GetPoint(d);
            }
            visible &= (point-tablePointer.origin).sqrMagnitude < 9;
            cursor.gameObject.SetActive(visible);
            if (visible) cursor.position = point;
            if (choice.Active)
            {
                if (b.Reset.Pressed) ResolveChoice(cancel:"cancelled");
                else ResolveChoice(b.Select.Pressed,b.Undo.Pressed);
                if (!choice.Active) blockTrigger = b.Select.Held;
                return true;
            }
            if (blockTrigger)
            {
                blockTrigger = b.Select.Held;
                return true;
            }
            if (!b.Select.Held)
            {
                if (Cup.CanExit && b.Reset.Pressed) { SwitchTable(); return true; }
                if (Cup.Batch && b.Reset.Pressed && b.Auxiliary.Held) return false; // explicit abort
                if (b.Undo.Pressed && !Cup.Holding)
                {
                    bool batch = PhysicalTable && (b.Pause.Held || Cup.Batch);
                    BeginChoice(batch || PhysicalTable && b.Auxiliary.Held,batch);
                    return true;
                }
            }
            return Cup.Apply(new TableCommand {
                action="pointer", origin=tablePointer.origin, direction=tablePointer.direction,
                controller=true, reach=tableReachMetres, pressed=b.Select.Pressed && b.Select.Held, held=b.Select.Held,
                up=b.Auxiliary.Pressed, down=b.Pause.Pressed, reset=!b.Select.Held && b.Auxiliary.Pressed ? 2 : 0
            });
        }

        public static bool FreshUpdate(double now,double updated,float timeout,out double age)
        {
            age = now - updated;
            return age >= 0 && age <= timeout;
        }

        void LateUpdate()
        {
            if (log == null && observation != LookSource.Off && replayState == null && !paused && !unfocused)
                BeginTrial(PicoXR.Requested ? "PICO" : "Desktop",Application.persistentDataPath);
            rider.Follow(!PicoXR.Requested && (TopView || Perspective!=ViewMode.Driver));
            feedback.Sample(observation,driver.Target,doorWidth,log,!paused && !unfocused,Cup.Guided ? Cup.Options : null,Cup.Multi ? Cup.Pads : null);
            if (choice.Active)
                choice.Sample(new Ray(view.transform.position,view.transform.forward),feedback.EyeRay,
                    feedback.EyeStamp,feedback.EyeAge,tablePointer,PicoXR.Requested,observation);
            if (PicoXR.Requested)
            {
                string hint = !AtTable ? null : choice.Active ? choice.Prompt + "\nA accept gaze   R trigger choose   B cancel" :
                    Cup.Batch ? $"{Cup.Status}  {Cup.SelectionHint}\n" +
                        (Cup.CanExit ? "B exit" : Cup.CanChoose(true) ? "A next cup" : "Trigger hold   Y up / X down") :
                    $"Cup {Cup.Status}   Trigger hold   Y up / X down\nX+A continuous   Y+A pair   A cups   B exit\n{Cup.SelectionHint ?? "Y reset (empty)"}";
                if (AtTable && Cup.Batch) hint = Cup.Progress+"\n"+hint+(!choice.Active && !Cup.CanExit ? "   Y+B abort" : "");
                if(External) hint="Table task  |  Drive locked";
                else if(AtTable && Cup.Status=="out_of_reach")
                    hint=Cup.Batch?"Out of reach   Y+B abort   Dock closer":"Out of reach   B exit   Dock closer";
                feedback.Display(DriveStatus,slow,Task,doorWidth,hint,VehicleHint);
                return;
            }
            // The Atlas collar crosses the desktop grip rays at 56–66 mm.
            // Keep table picking, Orbit, external cameras and XR on their own near planes.
            // Iris clears the original plane. Advancing it would cut through her shirt.
            float near=profile.IsE50 && !rider.Female && Perspective==ViewMode.Driver && !TopView && !AtTable ? .075f : .035f;
            if(view.nearClipPlane!=near)view.nearClipPlane=near;
            float fov=Perspective==ViewMode.Driver || TopView ? 88 : 61;
            if(view.fieldOfView!=fov) view.fieldOfView=fov;
            view.orthographic = TopView;
            view.orthographicSize = 4;
            if (TopView) view.transform.SetPositionAndRotation(new Vector3(.9f,8,2.5f), Quaternion.Euler(90,0,0));
            else if (Perspective!=ViewMode.Driver)
            {
                var target=new Vector3(0,.70f,.12f);
                var offset=Perspective==ViewMode.Follow ? new Vector3(.60f,.76f,-1.32f) : new Vector3(.73f,.52f,1.54f);
                var pos=target+Quaternion.Euler(pitch-28,look,0)*offset;
                var start=Axle.TransformPoint(target);
                var path=Axle.TransformVector(pos-target);
                if(Physics.SphereCast(start,.06f,path.normalized,out var wall,path.magnitude,1,QueryTriggerInteraction.Ignore))
                    pos=target+(pos-target).normalized*Mathf.Max(.1f,wall.distance-.025f);
                view.transform.localPosition=pos;
                view.transform.localRotation=Quaternion.LookRotation(target-pos);
            }
            else
            {
                view.transform.localPosition = Vector3.up*profile.EffectiveEyeHeight;
                view.transform.localRotation = Quaternion.Euler(pitch,look,0);
            }
            if(reviewFolder!=null && replay!=null)
            {
                if(!shotDriving && replay.Step>50) { Shot("driving"); shotDriving=true; }
                if(!shotTable && AtTable) { Shot("docked"); shotTable=true; }
                if(shotTable && !shotReturn && !AtTable) { Shot("return"); shotReturn=true; }
                if(replayState!="Replay") {
                    Debug.Log("[Wheelchair] "+replayState);
                    Application.Quit(replayState=="Replay complete"?0:2);
                }
            }
        }

        // Explicit offline review only. No input or physics is advanced by capture.
        void Shot(string phase)
        {
            var previous=RenderTexture.active;
            var original=view.targetTexture;
            var rt=RenderTexture.GetTemporary(Screen.width,Screen.height,24);
            var pixels=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            try
            {
                view.targetTexture=rt;
                view.Render();
                RenderTexture.active=rt;
                pixels.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                pixels.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(reviewFolder,phase+".png"),pixels.EncodeToPNG());
            }
            finally
            {
                Destroy(pixels);
                view.targetTexture=original;
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        void FixedUpdate()
        {
            if(switchingVehicle)return;
            if(coasting)
            {
                stick=Vector2.zero;
                if(park || !drive.Authorized || (drive.Speed==0 && drive.Omega==0))
                { coasting=false; park=true; }
            }
            if (replayState != null) { if (paused || unfocused) Suspend(); else StepReplay(); return; }
            var sample = new DriveSample { Axis = stick, Valid = valid, Confirm = confirm, Slow = slow,
                Park = park, Age = valid ? Time.realtimeSinceStartupAsDouble-stamp : 0 };
            confirm = park = interruptionPending = false;
            if (log == null && !sample.Confirm && !sample.Park) return;
            Advance(sample, PicoXR.Requested ? "PICO" : "Desktop", Application.persistentDataPath);
        }

        // Live controls and fixed-step replay both go through the same movement and task gates.
        public void Advance(DriveSample sample, string source, string root)
        {
            if (replayState != null) throw new System.InvalidOperationException("Replay owns this trial");
            if (AtTable)
            {
                if(profile.IsE50)sample.Valid &= Mathf.Abs(sample.Axis.x)<=1 && Mathf.Abs(sample.Axis.y)<=1;
                sample.Axis = Vector2.zero;
                sample.Confirm = false;
            }
            ApplySample(sample,source,root);
        }

        void BeginTrial(string source,string root)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if(rehearsal!=null && source=="Desktop")source="SyntheticMouse";
#endif
            log ??= new TrialRecorder(System.IO.Path.Combine(root,"Wheelchair"),source,profile,doorWidth,
                Time.fixedDeltaTime,Task.Target,replay?.TrialId,replay?.LegacyGeometry == true,PhysicalTable);
        }

        void ApplySample(DriveSample sample, string source, string root)
        {
            float dt = Time.fixedDeltaTime;
            BeginTrial(source,root);
            sample.Valid &= sample.Age >= 0 && sample.Age <= profile.timeout && sample.Axis.sqrMagnitude <= 2.01f;
            if(profile.IsE50)
            {
                sample.Valid &= Mathf.Abs(sample.Axis.x)<=1 && Mathf.Abs(sample.Axis.y)<=1;
                if(!sample.Valid) sample.Axis=Vector2.zero; // drive.csv needs finite values, motion.csv marks the axes missing.
                if(double.IsNaN(sample.Age)||double.IsInfinity(sample.Age))sample.Age=-1;
            }
            bool prior = drive.Authorized;
            bool pointer = source == "Desktop" && (Manual || AtTable);
            InputDevice = source == "Replay" ? "Replay" : pointer ? "Mouse" :
                source == "Desktop" ? "Keyboard" : source == "PICO" ? "XRController" : source;
            InputEvidence = !sample.Valid ? "Missing" : source == "Replay" ? "Replay" :
                AtTable ? "DriveLocked" : pointer ? (driver.Holding ? "AssistedHold" : "Pointer") : "DriveInput";
            if(profile.IsE50)log.InputMode=InputEvidence;
            drive.Tick(sample.Axis,sample.Valid && !sample.Park,sample.Age,sample.Confirm,sample.Slow,dt);
            if (prior != drive.Authorized)
                log.Event(drive.Authorized ? "drive_enabled" : "drive_disabled",
                    drive.Authorized && source == "Desktop" && Manual && driver.Holding ? "hand" : "");
            float v = drive.Speed, omega = drive.Omega;
            float fraction = Guard.Move(Axle,v*dt,-omega*dt,profile.sweepResolution);
            Vector2 delta = DifferentialDrive.Wheels(v,omega,profile.track)*(dt*fraction/profile.radius);
            angles += delta;
            driver.Roll(delta);
            if ((PicoXR.Requested || replay != null && PhysicalTable) && !AtTable && !drive.Authorized)
                driver.Release();
            else if (AtTable || (Manual && source == "Desktop"))
            {
                if (!drive.Authorized && driver.Holding) driver.Release();
            }
            else driver.Steer(drive.Authorized && sample.Axis.magnitude > profile.deadzone ? sample.Axis : Vector2.zero);
            if (fraction < 1) drive.Block();
            Task.Observe(Axle,sample,drive.Authorized,v*fraction,omega*fraction,Guard.Hit,dt,log);
            ObserveTrial(sample,prior,v*fraction,dt);
            lastStationSample=sample.Valid ? Time.realtimeSinceStartupAsDouble-sample.Age : double.NegativeInfinity;
            RecordDeparture(prior,v*fraction,omega*fraction);
            if (AtTable && !Task.Docked)
            {
                bool cupTask=!External;
                CloseStation("dock_lost");
                if(cupTask)log?.Event("table_exit","dock_lost");
            }
            if (AtTable) StationStep(dt);
            log.Record(sample,v,omega,fraction,Axle,angles,drive.Authorized,Task,dt,inputTime,InputDevice,InputEvidence);
        }

        void OnDisable()
        {
            if (AtTable) Interrupt();
        }

        void OnDestroy()
        {
            choice?.End("shutdown");
            WriteSummary();
            log?.Dispose();
        }
        public void FlushTrial() { log?.Flush(); WriteSummary(); }
        void DrawMechanism()
        {
            if (Event.current.type!=EventType.Repaint) return;
            var tint=GUI.color;
            void Line(Vector3 a,Vector3 b,float width)
            {
                a=view.WorldToScreenPoint(a); b=view.WorldToScreenPoint(b);
                if (a.z<=0 || b.z<=0) return;
                Vector2 start=new Vector2(a.x,Screen.height-a.y), delta=new Vector2(b.x-a.x,a.y-b.y);
                var old=GUI.matrix;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg,start);
                GUI.DrawTexture(new Rect(start.x,start.y,delta.magnitude,width),Texture2D.whiteTexture);
                GUI.matrix=old;
            }
            GUI.color=new Color(.3f,1,.92f,.45f);
            foreach(var t in Guard.Envelope)
            {
                Vector3 Corner(int i)=>t.TransformPoint(new Vector3((i&1)-.5f,((i>>1)&1)-.5f,((i>>2)&1)-.5f));
                for (int i=0;i<8;i++) for(int bit=1;bit<8;bit*=2)
                    if((bit&i)==0) Line(Corner(i),Corner(i|bit),1);
            }
            GUI.color=new Color(1,.58f,.13f);
            void Axis(Transform t,Vector3 v)=>Line(t.position-v,t.position+v,3);
            foreach(var t in Seating.drives) Axis(t,Axle.right*.115f);
            foreach(var t in Seating.hinges) Axis(t,Axle.right*.098f);
            foreach(var t in Seating.swivels) Axis(t,Axle.up*.13f);
            for(int i=0;i<Seating.rollers.Length;i++)
                Axis(Seating.rollers[i],Seating.rollers[i].right*.064f);
            Axis(Seating.handle,Axle.up*.12f);
            GUI.color=tint;
            GUI.Box(new Rect(12,165,420,28),$"Cyan: sweep boxes   Orange: axes   Track {profile.track:F2} m");
            Guard.DrawDiagnostics(Axle,view,Task);
        }

        void OnGUI()
        {
            if (PicoXR.Requested) return;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            bool prior=GUI.enabled;
            if(rehearsal!=null)GUI.enabled=false;
            VehiclePanel();
            GUI.enabled=prior;
#else
            VehiclePanel();
#endif
            if(Perspective==ViewMode.Rider && !TopView && !AtTable && replayState==null && !drive.Authorized)
            {
                var title=new GUIStyle(GUI.skin.label){fontSize=18,fontStyle=FontStyle.Bold};
                var small=new GUIStyle(GUI.skin.label){fontSize=14};
                GUI.Box(new Rect(20,20,300,112),"");
                GUI.Label(new Rect(36,31,275,28),profile.modelId+"    /    "+(rider.Female?"IRIS":"ATLAS"),title);
                GUI.Label(new Rect(36,63,274,26),"H   Switch rider       J   Switch style",small);
                GUI.Label(new Rect(36,90,274,26),"V   Driver view        Arrows   Orbit",small);
                return;
            }
            if (External)
            {
                GUI.Box(new Rect(12,12,420,42),"Table task  |  Drive locked  |  Esc abort");
                return;
            }
            string controls = Manual
                ? "Mouse · AssistedHold: aim at cap, hold left + drag\n"+(profile.IsE50?"Release: brake   Space: park   M keyboard   Tab view\n":"Release / Space park   M keyboard   Tab view   Arrows look\n")
                : "Enter enable at neutral   WASD drive   Shift creep\nSpace park   M hand   Tab view   Arrows look   Home center\n";
            if (AtTable) controls = choice.Active ?
                choice.Prompt + "\nEnter accept candidate   Click choose   C cancel   12 s\n" : Cup.Hint;
            else if (Task.Docked) controls = "C pick and place\n" + controls.Substring(controls.IndexOf('\n')+1);
            if (!AtTable && !TopView && replayState==null)
            {
                GUI.Box(new Rect(12,134,420,27),$"V  {Perspective}  /  H  rider  /  J  style  /  Arrows orbit");
                if (Perspective==ViewMode.Mechanism) DrawMechanism();
            }
            if (!AtTable && Manual && Perspective==ViewMode.Driver && !TopView && Cap.z > 0)
            {
                var point = Cap;
                var rect = new Rect(point.x-68,Screen.height-point.y-59,136,29);
                GUI.Box(rect,driver.Holding ? "GRIPPED / drag" : driver.Ready ? "HOLD LEFT" : "Aim at stick");
                if (!driver.Holding)
                {
                    float r = ThrowPixels*.28f;
                    GUI.Label(new Rect(point.x-r-6,Screen.height-point.y-11,12,22),"[");
                    GUI.Label(new Rect(point.x+r-3,Screen.height-point.y-11,12,22),"]");
                }
            }
            if (AtTable && Cup.Batch)
                GUI.Label(new Rect(15,155,810,26),Cup.Progress+"     "+(choice.Active ? "" : Cup.SelectionHint));
            else if (AtTable && !choice.Active)
                GUI.Label(new Rect(15,155,720,26),(Cup.CanExit && PhysicalTable ? "N continuous   P pair   T cups    " : "") +
                    (Cup.Guided ? Cup.SelectionHint : PhysicalTable ? "G twice from Off for mouse gaze" : choice.Prompt));
            GUI.Label(new Rect(15,AtTable || TopView || replayState!=null ? 132 : Perspective==ViewMode.Mechanism ? 197 : 165,550,26),(choice.Active && PhysicalTable ? "G  Candidate source    " : "G  Observe only    ") + feedback.Status);
            GUI.Box(new Rect(12,12,420,116),$"{replayState ?? "Desktop"} | {DriveStatus} | {drive.Speed:F2} m/s | Door {doorWidth:F2} m\n" +
                (replayState == null ? controls : $"Step {replay?.Step}/{replay?.Count}   Tab view   Esc cancel\nRestart scene to change source\n") +
                 (log == null ? "Clear the doorway, then turn right\n" : $"{(Task.Docked ? "DOCKED" : Task.PassedDoor ? "Turn right and park" : "Clear door")} | {Task.Distance:F2} m | {Task.HeadingError:F1} deg\n") +
                (Guard.Hit ?? (!AtTable && replayState == null ? "Park before door: 1 / 2 / 3 / 4 change width" : "")));
        }
    }
}
