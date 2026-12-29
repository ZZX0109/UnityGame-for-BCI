using System;
using System.IO;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.OpenXR;

namespace Neuralife.VirtualHand
{
    // Feed before XRHandsPoseProvider (-20), sample in LateUpdate after the
    // router and host have accepted or revoked each side independently.
    [DefaultExecutionOrder(-40)]
    public sealed class DailyTaskLab : MonoBehaviour
    {
        public enum Activity { PenCap, BottleCap, Pour, Slice, Tray }
        public Activity initialTask;
        public BareHandTrackingSource source;
        public BareHandDualArmRig arms;
        public Camera view;
        public Font font;
        [Tooltip("Blank for OpenXR. For offline playback select an unmodified paired JSONL hand recording.")]
        public string replayPath;
        public bool recordMetrics;

        internal DailyWorld World { get; private set; }
        internal DailyInteraction Interaction { get; private set; }
        internal VirtualHandHost Host { get; private set; }
        internal TaskResult Result { get; private set; }
        internal Activity Current { get; private set; }
        internal bool Offline => reader != null;
        internal string Error { get; private set; }
        internal bool Finished { get; private set; }
        readonly BareHandJointFrame left = new BareHandJointFrame(), right = new BareHandJointFrame();
        DailyInput input;
        IDailyTask task;
        DailyPanel panel;
        ElenaSkinContactSampler leftSkin, rightSkin;
        StreamReader reader;
        StreamWriter writer;
        Pose? head;
        DailyInteraction.Trace trace;
        bool traceEnabled;
        string traceTask;
        void Capture(string phase,string terminal=null)
        {
            if (trace==null || Interaction==null || World==null || !World.Executor) return;
            double now=Offline?Time.unscaledTimeAsDouble:Time.realtimeSinceStartupAsDouble;
            for(int i=0;i<2;i++)
            {
                var f=Offline?(i==0?left:right):(i==0?source.Left:source.Right);
                Interaction.ObserveTrace(trace,i,f,traceTask,phase,now,Offline?f.ReceivedFrame:source.DynamicSequence,
                    input.GetSourceEpoch(i==0?SeatedHandSide.Left:SeatedHandSide.Right),
                    input.IsRunning,Offline||(!paused && Application.isFocused && OpenXRUtility.IsSessionFocused),
                    Offline,terminal);
            }
            if (phase=="reset" || phase=="pause" || phase=="stop") trace.Write(now,World.Executor,phase);
            else trace.Poll(now,World.Executor);
        }

        int variant, steps;
        float originalDelta;
        double previousTime = double.NaN;
        bool paused, positioned;
        bool playbackStopped;

        void Start()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
            {
                initialTask = (Activity)Mathf.Clamp(intent.Call<int>("getIntExtra", "dailyTask", (int)initialTask),0,4);
                if (intent.Call<bool>("getBooleanExtra","dailyReplay",false))
                    replayPath = Path.Combine(Application.persistentDataPath,"hand-contact.jsonl");
                traceEnabled = intent.Call<bool>("getBooleanExtra","dailyGripTrace",false);
                recordMetrics = intent.Call<bool>("getBooleanExtra","dailyMetrics",recordMetrics);
            }
#endif
            if (!string.IsNullOrWhiteSpace(replayPath))
            {
                originalDelta = Time.captureDeltaTime;
                try { reader = File.OpenText(replayPath); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // Never silently substitute the live device for a missing replay.
                    Error = "回放文件异常";
                    reader = StreamReader.Null;
                    Finished = true;
                    Debug.LogWarning("[Daily] " + ex.Message);
                }
                source.enabled = false;
                var driver = view.GetComponent<UnityEngine.InputSystem.XR.TrackedPoseDriver>();
                if (driver) driver.enabled = false;
            }
            string traceDirectory=Application.persistentDataPath;
#if UNITY_EDITOR
            string root=Environment.GetEnvironmentVariable("NEURALIFE_PICO_GRIP_TRACE");
            if(Offline && !string.IsNullOrEmpty(root))
            {
                traceEnabled=true;
                traceDirectory=Directory.CreateDirectory(root).FullName;
            }
#endif
            if (traceEnabled || recordMetrics)
            {
                string target=Path.Combine(traceDirectory,
                    "grip-"+(Offline?"replay-":"live-")+DateTime.UtcNow.Ticks);
                trace=new DailyInteraction.Trace(target);
                Debug.Log("[DailyGrip] prefix="+target);
            }
            if (recordMetrics)
            {
                string path = Path.Combine(Application.persistentDataPath,
                    "daily-" + (Offline ? "replay-" : "live-") + DateTime.UtcNow.Ticks + ".jsonl");
                writer = new StreamWriter(path);
                Debug.Log("[Daily] " + path);
            }

            // Bind while the published skin is still at rest.
            arms.Apply(left,right);
            foreach (var driver in arms.GetComponentsInChildren<HandRigDriver>(true))
            {
                driver.enabled = true;
                driver.UsesTrackedJointSkin = true;
                var skin = driver.gameObject.AddComponent<ElenaSkinContactSampler>();
                skin.hand = driver.IsMirrored ? FingerContactHand.Left : FingerContactHand.Right;
                skin.handDriver = driver;
                if (!skin.TryResolve(out string reason)) throw new InvalidOperationException(reason);
                if (driver.IsMirrored) leftSkin = skin;
                else rightSkin = skin;
            }
            var pipeline = new GameObject("R19 hand input");
            pipeline.transform.SetParent(transform, false);
            var provider = pipeline.AddComponent<XRHandsPoseProvider>();
            var router = pipeline.AddComponent<HandInputRouter>();
            router.ConfigureTrackedReplay(provider,leftSkin.handDriver,rightSkin.handDriver);
            Host = pipeline.AddComponent<VirtualHandHost>();
            Host.UseColliderSurfaceContacts();
            input = new DailyInput(Offline ? left : source.Left, Offline ? right : source.Right, Offline);
            Host.AuthorizeDeterministicReplayContacts(Offline);
            Host.SetTrackedSource(input, trustedDevice: !Offline);
            // Defer the initial bench until the first head pose, even for small
            // origin corrections or large changes of yaw at session startup.
        }

        internal void Select(Activity activity)
        {
            if (World != null)
            {
                Capture("reset","TaskReset");
                Host.IsEnabled = false;
                Host.DrainGraspTransitions();
                Host.DrainFingerContactEvents();
                World.Executor.ReleaseAll();
                World.Root.gameObject.SetActive(false);
                Destroy(World.Root.gameObject);
                Host.IsEnabled = true;
            }
            if (!Finished) Error = null;
            Current = activity;
            traceTask=activity.ToString();
            task = activity switch
            {
                Activity.PenCap => new PenCapTask(variant++),
                Activity.BottleCap => new BottleCapTask(),
                Activity.Pour => new PourTask(),
                Activity.Slice => new SliceTask(),
                Activity.Tray => new TrayTask(),
                _ => throw new ArgumentOutOfRangeException(nameof(activity))
            };
            Transform table = new GameObject("Bench " + Current).transform;
            table.SetParent(transform, false);
            Vector3 forward = Vector3.ProjectOnPlane(view.transform.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < .5f) forward = Vector3.forward;
            table.SetPositionAndRotation(view.transform.position + .395f*forward - .355f*Vector3.up,
                Quaternion.LookRotation(forward));
            World = new DailyWorld(table);
            World.Table = World.Part(table,PrimitiveType.Cube,"Work surface",Vector3.down*.022f,
                new Vector3(.86f,.044f,.52f),new Color(.28f,.35f,.40f)).GetComponent<Collider>();
            task.Build(World);
            World.BindPhysics();
            Interaction = new DailyInteraction(Host,World,leftSkin,rightSkin);
            Result = task.Tick(World,0f);
            panel = new DailyPanel(table,view,font);
            panel.Show(Current,Result,World,Offline,Error);
        }

        void Update()
        {
            if (input == null) return;
            if (!Finished && World != null && Keyboard.current != null)
            {
                var keys = Keyboard.current;
                if (keys.rKey.wasPressedThisFrame) Select(Current);
                for(int i=0; i<5; ++i)
                    if (keys[(Key)((int)Key.Digit1 + i)].wasPressedThisFrame) Select((Activity)i);
            }
            if (Offline && !Finished)
            {
                try
                {
                    if (DailyInput.ReadPair(reader,left,right,out var pose))
                    {
                        head = pose;
                        // Pace offline simulation by the source interval, independent
                        // of GPU throughput. One pair per update, no skipped contacts.
                        if (!double.IsNaN(previousTime))
                            Time.captureDeltaTime = Mathf.Clamp((float)(left.UpdatedAt-previousTime),.001f,.15f);
                        previousTime = left.UpdatedAt;
                        view.transform.SetLocalPositionAndRotation(pose.position,pose.rotation);
                    }
                    else Finished = true;
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IOException)
                {
                    Error = "回放文件异常";
                    Finished = true;
                    Debug.LogError("[Daily] " + ex.Message);
                }
            }
            input.IsRunning = Offline ? !Finished : !paused && Application.isFocused &&
                source.HandSubsystemRunning && OpenXRUtility.IsSessionFocused;
            if (!positioned && (input.IsRunning || Finished || Application.isEditor))
            {
                positioned = true;
                Select(initialTask);
            }
            if (!Offline && input.IsRunning)
            {
                int choice = panel.Point(view.transform,Time.unscaledDeltaTime);
                if (choice >= 0 && choice != (int)Current) Select(choice == 5 ? Current : (Activity)choice);
            }
        }

        void LateUpdate()
        {
            if (World == null) return;
            if (Finished)
            {
                if (!playbackStopped)
                {
                    Capture("stop","ReplayEnd");
                    playbackStopped = true;
                    Time.captureDeltaTime = originalDelta;
                    World.Executor.ReleaseAll();
                    foreach (var body in World.Root.GetComponentsInChildren<Rigidbody>())
                        body.isKinematic = true;
                    writer?.Flush();
                    panel.Show(Current,Result,World,true,Error ?? "回放完成");
                }
                return;
            }
            if (Error == null)
            {
                try
                {
                    Interaction.Sample(arms,head);
                    Capture("sample");
                    if (Interaction.Fault != null) Fail(Interaction.Fault);
                }
                catch (InvalidOperationException e) { Fail(e.Message); }
            }
            if (Error!=null) Capture("after-failure");
            panel.Show(Current,Result,World,Offline,Error);
        }

        void FixedUpdate()
        {
            if (World == null || Error != null || Finished || !input.IsRunning) return;
            World.Executor.PhysicsStep(Time.fixedDeltaTime);
            Capture("physics");
            if (Interaction.LostBinding()) { Fail("Constraint lost"); return; }
            Result = task.Tick(World,Time.fixedDeltaTime);
            steps++;
            if (writer == null) return;
            var row = new Evidence
            {
                source = Offline ? "REPLAY" : "LIVE", task = Current.ToString(), step = steps,
                time = Time.fixedTimeAsDouble, result = Result,
                left = HandState(0), right = HandState(1), first = BodyState(1), second = BodyState(2),
                auxiliary = ExtraBodies()
            };
            writer.WriteLine(JsonUtility.ToJson(row));
            if (steps % 25 == 0) writer.Flush();
        }

        [Serializable] sealed class Evidence
        {
            public string source, task;
            public string physics = "UNITY_SIMULATION";
            public int step;
            public double time;
            public TaskResult result;
            public HandRow left, right;
            public BodyRow first, second;
            public BodyRow[] auxiliary;
        }
        [Serializable] struct HandRow
        {
            public bool tracked;
            public long revision;
            public double sampleTime;
            public string motion;
            public float[] gripGapM;
            public int confirmedMask, thumbObject;
        }
        [Serializable] struct BodyRow
        {
            public Pose pose;
            public int id;
            public Vector3 velocity, angularVelocity;
            public string owner, mode;
            public float slipM;
            public bool released;
        }
        HandRow HandState(int index) => new HandRow
        {
            tracked = World.Tracking[index], revision = Interaction.Revision(index),
            sampleTime = Interaction.Timestamp(index), confirmedMask = Interaction.Mask(index),
            thumbObject = Interaction.Target(index), motion = Interaction.Motion(index),
            gripGapM = Interaction.Gaps(index)
        };
        BodyRow[] ExtraBodies()
        {
            var rows = new BodyRow[World.Bodies.Count-2];
            int i = 0;
            foreach (var item in World.Bodies)
                if (item.Key > 2) rows[i++] = BodyState(item.Key);
            return rows;
        }
        BodyRow BodyState(int id)
        {
            var rb = World.Bodies[id];
            bool held = World.Executor.TryGetBinding(id,out var b);
            return new BodyRow { id = id, pose = new Pose(rb.position,rb.rotation),
                velocity = rb.velocity, angularVelocity = rb.angularVelocity,
                owner = held ? b.OwnerHand.ToString() : "Free", mode = b.Mode.ToString(),
                slipM = b.SlipM, released = id<=2 && World.Released(id) };
        }

        void Fail(string reason)
        {
            Capture("before-clear",reason);
            World.Executor.ReleaseAll();
            Error = "接触中断，请重置";
            Debug.LogWarning("[Daily] " + reason);
            writer?.Flush();
        }

        void OnApplicationPause(bool value)
        {
            paused = value;
            if (value) { Capture("pause","SessionPaused"); writer?.Flush(); }
        }

        void OnDestroy()
        {
            Capture("stop","SessionEnd");
            if (World != null && World.Executor) World.Executor.ReleaseAll();
            if (leftSkin && leftSkin.handDriver) leftSkin.handDriver.UsesTrackedJointSkin = false;
            if (rightSkin && rightSkin.handDriver) rightSkin.handDriver.UsesTrackedJointSkin = false;
            writer?.Dispose();
            if (Offline) Time.captureDeltaTime = originalDelta;
            reader?.Dispose();
        }
    }
}
