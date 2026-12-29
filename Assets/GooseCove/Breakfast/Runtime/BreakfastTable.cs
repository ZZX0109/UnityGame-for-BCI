using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using static UnityEngine.Mathf;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Neuralife.GooseCove.Breakfast.PlayMode")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Neuralife.GooseCove.Station")]

namespace GooseCove.Breakfast
{
    [DisallowMultipleComponent]
    public sealed partial class BreakfastTable : MonoBehaviour
    {
        [Range(0,5)] public int firstLevel = 2;
        [Range(0,1)] public int hand = 1;
        public int seed = 74;
        public bool recordEvents = true;
        public bool pictures = true, captions = true, sound = true;
        public BreakfastOrder Game { get; private set; }
        public event Action<BreakfastResult> Finished;
        public string LogPath { get; private set; }
        public string RunId { get; private set; }
        public int ErrorCount { get; private set; }
        public bool StationPaused => station!=null && paused;
        string retryOf;
        long ActiveMs(long now) => (paused?stopped:now)-start-pausedMs;
        internal bool Synthetic { get; set; }
        public static long Now => (long)(Time.realtimeSinceStartupAsDouble*1000);
        BreakfastView view;
        BreakfastFacts external;
        Func<long,DockFrame> station;
        Camera sharedCamera;
        string session;
        Transform props;
        long epoch, start, stopped, pausedMs, eventSeq, sampleSeq, pressedAt, lastFrame;
        bool paused, menu, pushing, docked, braced, swapped;
        int pushOrigin;
        float pushPointer, fallSpeed;
        Vector2 clicked;
        StreamWriter log;
        AudioSource speaker;
        AudioClip select, error, success;
        Layout layout;
        int level;
        static readonly string[] Titles = { "熟悉手势", "单杯订单", "推开蓝盒", "双件配单", "双手配合", "到店取餐" };

        // Call before Start on an identity-scale table anchor. A remains the only physics writer.
        public void BindExternal(Camera eye, string id, string mappedSession, long mappedEpoch)
        {
            if (view != null || !eye || string.IsNullOrWhiteSpace(id) ||
                string.IsNullOrWhiteSpace(mappedSession) || mappedEpoch < 1)
                throw new ArgumentException("Bind the camera and identity before scene start");
            sharedCamera=eye;
            RunId=id;
            session=mappedSession;
            epoch=mappedEpoch;
        }

        public bool ReceiveDock(DockFrame frame, long now)
        {
            if (!isActiveAndEnabled || external == null || Game.Dock == null || Game.Terminal) return false;
            bool ok = Game.Dock.Receive(frame,now*.001);
            Game.Tick(now);
            return ok;
        }

        // Separate from BindExternal: C provides the permit and camera, the pointer remains
        // a training proxy. External grasp frames and simulated permits stay disabled.
        internal void OpenStation(Camera eye,string id,string mappedSession,long mappedEpoch,
            Func<long,DockFrame> current,bool synthetic,int orderLevel,string retry=null)
        {
            BindExternal(eye,id,mappedSession,mappedEpoch);
            station=current ?? throw new ArgumentNullException(nameof(current));
            Synthetic=synthetic;
            retryOf=retry;
            firstLevel=orderLevel;
            Start();
            if (!CheckStation(Now)) throw new InvalidOperationException("Missing locked station");
        }

        bool CheckStation(long now)
        {
            if (Game.Terminal) return false;
            DockFrame frame=station(now);
            if (frame.session!=session || frame.epoch!=epoch || frame.runId!=RunId ||
                !frame.docked || !frame.fresh || !frame.driveLocked)
            {
                Game.Abort("dock_lost",now);
                return false;
            }
            Game.Dock.Receive(frame,now*.001);
            return Game.Tick(now);
        }

        public bool Read(BreakfastFacts.Frame frame, long sampledMs, long now, bool contact)
        {
            if (external == null || paused || !isActiveAndEnabled || Game.Terminal) return false;
            return external.Read(frame,sampledMs,now,contact);
        }

        public bool RequestEnd()
        {
            if (Game == null || Game.Busy || Game.AwaitingClear) return false;
            Game.Abort("exit",Now);
            return true;
        }

        public void Interrupt(string reason) => Game?.Abort(reason,Now);

        void Start()
        {
            if (view!=null) return;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            bool preview = Array.IndexOf(Environment.GetCommandLineArgs(),"-goosePreview")>=0;
            if (preview) { Synthetic=true; recordEvents=false; }
#endif
            props = new GameObject("Breakfast props").transform;
            props.SetParent(transform,false);
            view = new BreakfastView(props,sharedCamera);
            if (!sharedCamera)
            {
                speaker = props.gameObject.AddComponent<AudioSource>();
                speaker.playOnAwake = false;
                select = Effect(640, .065f);
                success = Effect(1040,.20f);
                error = Effect(225,.095f);
            }
            level=firstLevel;
            layout = level==2 ? Layout.Blocked : level==3 ? Layout.Side : Layout.Clear;
            Restart();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (preview) StartCoroutine(FirstFrame());
#endif
        }

        RenderTexture previewTarget;

        IEnumerator FirstFrame()
        {
            while (!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            yield return new WaitForSecondsRealtime(.75f);
            // Windows may skip presenting the swap chain for hidden diagnostic players.
            // Render the scene and camera-space UI into an explicit colour target.
            previewTarget = new RenderTexture(Screen.width,Screen.height,24) { antiAliasing=4 };
            view.Eye.targetTexture=previewTarget;
            Canvas.ForceUpdateCanvases();
            view.Eye.Render();
            yield return null;
            yield return new WaitForEndOfFrame();
            var old=RenderTexture.active;
            RenderTexture.active=previewTarget;
            var shot=new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
            shot.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);
            shot.Apply();
            RenderTexture.active=old;
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Application.dataPath),"Breakfast.png"),shot.EncodeToPNG());
            view.Eye.targetTexture=null;
            previewTarget.Release();
            Destroy(previewTarget);
            Destroy(shot);
            Application.Quit();
        }

        static AudioClip Effect(float frequency,float seconds)
        {
            var data=new float[(int)(22050*seconds)];
            for (int i=0;i<data.Length;i++)
            {
                float t=i/22050f;
                data[i]=.15f*Sin(2*PI*frequency*t*(1.03f-.16f*t))*Min(1,t*600)*Exp(-5*t/seconds);
            }
            var clip=AudioClip.Create("Table tap",data.Length,1,22050,false);
            clip.SetData(data,0);
            return clip;
        }

        void Restart()
        {
            long now=Now;
            if (Game!=null)
            {
                Game.Abort("restart",now);
                Game.Changed-=OnEvent;
                CloseLog();
            }
            if (!sharedCamera)
            {
                RunId=Guid.NewGuid().ToString("N");
                session="standalone";
                epoch++;
            }
            seed=Max(1,seed);
            var dock=level==5 || station!=null ? new BreakfastDock(RunId,session,epoch,!sharedCamera,
                level==3?"cup_toast":level==2?"blocked_cup":"cup") : null;
            bool fromOwner=sharedCamera && station==null;
            Game=new BreakfastOrder(level,hand,seed,layout,epoch,
                fromOwner ? Source.External : Synthetic ? Source.Synthetic : Source.Mouse,dock);
            if (fromOwner) external=new BreakfastFacts(Game,RunId,session);
            Game.Changed+=OnEvent;
            paused=menu=pushing=docked=braced=false;
            ErrorCount=0;
            start=lastFrame=now;
            stopped=eventSeq=sampleSeq=pausedMs=feedbackUntil=0;
            if (recordEvents) OpenLog();
            Log("start",Game.Target,now);
            view.Draw(Game,pictures);
        }

        void Stage(int n)
        {
            swapped=Game.Level==4 && Game.State==Step.Complete && n==4;
            if (swapped) hand=1-hand;
            level=(n+6)%6;
            layout=level==2?Layout.Blocked:level==3?Layout.Side:Layout.Clear;
            Restart();
        }

        void Pause(bool value,string reason)
        {
            if (Game==null || Game.Terminal) return;
            long now=Math.Max(lastFrame,Now);
            if (value && station!=null) { Game.Abort(reason,now); return; }
            if (value==paused) return;
            if (value)
            {
                if (docked || external != null)
                {
                    Game.Abort(reason,now);
                    return;
                }
                stopped=now;
                pushing=false;
                if (Game.Busy) Game.Cancel(reason,now);
            }
            else { pausedMs+=now-stopped; lastFrame=now; }
            paused=value;
            menu=false;
            Log(value?"pause":"resume",Game.Target,now,reason);
        }

        void OnApplicationFocus(bool focus)
        {
            if (!focus && !Application.isBatchMode) Pause(true,"focus_lost");
        }
        void OnApplicationPause(bool suspend) { if (suspend) Pause(true,"paused"); }

        void OnDisable()
        {
            if (Game==null) return;
            Game.Abort("disabled",Math.Max(lastFrame,Now));
            CloseLog();
            if (props) props.gameObject.SetActive(false);
        }

        void OnEnable()
        {
            if (props && external==null && station==null)
            {
                props.gameObject.SetActive(true);
                Restart();
            }
        }

        void OnDestroy()
        {
            if (Game!=null) Game.Changed-=OnEvent;
            CloseLog();
            view?.Dispose();
            if (font) Destroy(font);
            if (rounded) Destroy(rounded);
            if (mask) Destroy(mask);
            if (select) Destroy(select);
            if (success) Destroy(success);
            if (error) Destroy(error);
            if (props) Destroy(props.gameObject);
        }

        void OnEvent(string action,Food item,long now)
        {
            if (action=="cancel" || action=="reject") ErrorCount++;
            Log(action,item,now,Game.Reason);
            if (action=="release") fallSpeed=0;
            if (action=="cancel" || action=="reject") feedbackUntil=now+2400;
            if (action=="contact" || action=="push") feedbackUntil=0;
            if (speaker && sound)
            {
                if (action=="contact" || action=="cleared") speaker.PlayOneShot(select);
                if (action=="confirm") speaker.PlayOneShot(success);
                if (action=="reject" || action=="cancel") speaker.PlayOneShot(error);
            }
            if (action=="complete" || action=="aborted")
            {
                CloseLog();
                if (Game.Dock?.Result != null)
                {
                    var result=Game.Dock.Result;
                    result.durationMs=now-start;
                    result.activeMs=ActiveMs(now);
                    result.confirmed=Game.Count;
                    result.goal=Game.Goal;
                    result.level=Game.Level;
                    result.input=Game.Input.ToString();
                    result.errorCount=ErrorCount;
                    result.retryOf=retryOf;
                    if (external!=null) result.holdId=external.Holder;
                    if (LogPath!=null) TryWriteResult(result);
                    Finished?.Invoke(result);
                }
            }
        }

        void Update()
        {
            if (!sharedCamera && (external!=null || station!=null))
            {
                if (!Game.Terminal) Game.Abort("camera_lost",Now);
                return;
            }
            if (external!=null) { if (!paused) Game.Tick(Now); return; }
            // The E50 host consumes the buffered pointer only after its fixed-step permit check.
            if (station!=null) return;
            view.Fit();
            if (Synthetic) return;
            if (Input.GetKeyDown(KeyCode.R)) { Restart(); return; }
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Space))
            {
                Pause(!paused,"paused");
                return;
            }
            if (paused) return;
            if (Input.GetKeyDown(KeyCode.N) && !Game.Busy) { Stage(level+1); return; }
            if (Input.GetKeyDown(KeyCode.Return) && Game.State==Step.Complete) { Next(); return; }
            if (Input.GetKeyDown(KeyCode.H) && !Game.Terminal)
            {
                Log("hint",Game.Target,Now);
                pictures=captions=true;
                feedbackUntil=0;
            }
            if (level==5 && Input.GetKeyDown(KeyCode.D)) docked=!docked;
            long now=Now;
            if (Game.Dock!=null && !Game.Terminal) Game.Dock.Simulate(docked,now*.001);
            if (Game.Tick(now))
            {
                bool brace=Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                Pointer(now,Input.mousePosition,Input.GetMouseButtonDown(0),Input.GetMouseButton(0),
                    Input.GetMouseButtonUp(0),brace);
            }
        }

        void LateUpdate()
        {
            if (view==null || !view.Eye) return;
            view.Draw(Game,pictures);
            Paint();
        }

        Point Project(Vector2 mouse, int y)
        {
            if (y<116 || Vector2.Distance(mouse,clicked)<=5) return Game.Home.Up(y);
            var point=view.Pointer(mouse,level==0?0:.012f)*1000;
            return new Point(RoundToInt(point.x),y,RoundToInt(point.z));
        }

        // Replay uses the same projection as a live pointer, with a separate source tag.
        internal void Pointer(long now,Vector2 mouse,bool down,bool held,bool up,bool brace,bool toggle=false)
        {
            if (Game.Terminal || external!=null || now<=lastFrame) return;
            if (station!=null && !CheckStation(now)) return;
            // Only the empty gap between confirmed items can be paused. C's lease keeps running.
            if (station!=null && toggle && level==3 && Game.Count==1 && !Game.Busy &&
                !Game.AwaitingClear && !pushing && !down && !held && !up)
            {
                if (paused) pausedMs+=now-stopped;
                else stopped=now;
                paused=!paused;
                lastFrame=now;
                feedbackUntil=0;
                Log(paused?"pause":"resume",Game.Target,now,"manual");
                return;
            }
            if (paused) return;
            int elapsed=(int)Min(now-lastFrame,150);
            lastFrame=now;
            braced=brace;
            if (Game.State==Step.Settling)
            {
                Point p=Game.Position;
                float y=p.Y;
                for(int n=elapsed;n>0;n-=10)
                {
                    float dt=Min(10,n)*.001f;
                    fallSpeed+=9810*dt;
                    y=Max(Game.Area(Game.Target).Y,y-fallSpeed*dt);
                }
                Send(Motion.Rest,Game.Target,p.Up(RoundToInt(y)),now);
                return;
            }
            if (Game.State==Step.Holding)
            {
                if (up)
                {
                    // An open never backfills the previous missing in-zone observation.
                    Send(Motion.Release,Game.Target,Project(mouse,Game.Position.Y),now);
                    return;
                }
                if (!held) { Game.Cancel("tracking_lost",now); return; }
                int y=Clamp((int)(now-pressedAt-BreakfastOrder.StableMs)*9/10,0,116);
                Send(Motion.Move,Game.Target,Project(mouse,y),now);
                return;
            }
            if (down && (station!=null || !OverHud(mouse)))
            {
                var choice=view.Pick(mouse);
                clicked=mouse;
                if (choice==Food.Box)
                {
                    if (!held || up) return;
                    pushing=true;
                    pushPointer=view.Pointer(mouse,.045f).x;
                    pushOrigin=Game.Box.X;
                    return;
                }
                if (choice!=Food.None)
                {
                    pressedAt=now;
                    Send(Motion.Begin,choice,Game.Home,now,up || !held);
                    return;
                }
            }
            if (pushing)
            {
                int x=RoundToInt((view.Pointer(mouse,.045f).x-pushPointer)*1000)+pushOrigin;
                int dx=Clamp(x-Game.Box.X,0,Min(16,elapsed+2));
                if (dx>0 && Game.Box.X<Game.Cup.X+BreakfastOrder.PushTravel)
                    Send(Motion.Push,Food.Box,Game.Box.Right(dx-78).Up(45),now);
                if (!held || up) pushing=false;
                return;
            }
            if (level==0 && !Game.Ready && !held && view.Pick(mouse)==Food.Cup)
                Send(Motion.Open,Food.Cup,Game.Cup,now);
        }

        void Send(Motion motion,Food item,Point position,long now,bool quickTap=false)
        {
            Game.Feed(new Sample {
                hand=Game.Hand, epoch=epoch, ticket=Game.Ticket+(motion==Motion.Begin?1:0),
                at=now, seq=++sampleSeq, motion=motion, item=item, pos=position, tracked=true,
                supported=motion==Motion.Begin || motion==Motion.Move, braced=braced,
                open=quickTap || motion==Motion.Open || motion==Motion.Release,
                contact=motion==Motion.Push || motion==Motion.Begin
            },now);
        }

        [Serializable]
        sealed class Entry
        {
            public string version="breakfast/1", runId, source, platform, build, layout, action, reason, session;
            public string clock="monotonic-ms", assistance="none", permission;
            public string retryOf;
            public int errorCount;
            public int seed, level, hand, slot, objectId, attempt, x,y,z, boxMm, goal;
            public long epoch, ticket, seq, ms, activeMs;
            public Vector3 camera, table, cup, bread, box, tray, jam;
            public Quaternion rotation, tableRotation;
        }

        void OpenLog()
        {
            LogPath=null;
            try
            {
                var directory=Path.Combine(Application.persistentDataPath,"GooseBreakfast");
                Directory.CreateDirectory(directory);
                string path=Path.Combine(directory,"order-"+Guid.NewGuid().ToString("N")+".jsonl");
                log=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read));
                log.AutoFlush=true;
                LogPath=path;
                Debug.Log("Goose breakfast · "+path);
            }
            catch(Exception e) { Debug.LogWarning(e.Message); }
        }

        void Log(string action,Food item,long now,string reason=null)
        {
            if (log==null) return;
            var p=item==Food.Box?Game.Box:item==Food.Jam?Game.Jam:item==Food.Bread &&
                Game.Target!=Food.Bread?Game.Bread:item==Food.Cup && Game.Target!=Food.Cup?
                Game.Area(Food.Cup):Game.Position;
            var e=new Entry {
                runId=RunId, session=session, epoch=epoch, source=Game.Input.ToString(), platform=Application.platform.ToString(),
                build=Application.buildGUID, seq=++eventSeq, ms=now-start, activeMs=ActiveMs(now),
                retryOf=retryOf, errorCount=ErrorCount,
                seed=Game.Seed, level=Game.Level, layout=Game.Layout.ToString(), hand=Game.Hand, goal=Game.Goal,
                slot=Game.Count, objectId=(int)item, attempt=Game.Attempts, action=action, reason=reason??"",
                x=p.X, y=p.Y, z=p.Z, ticket=Game.Ticket, boxMm=Game.Box.X-Game.StartBox.X,
                camera=view.Eye ? view.Eye.transform.position : Vector3.zero,
                rotation=view.Eye ? view.Eye.transform.rotation : Quaternion.identity,
                table=transform.position, tableRotation=transform.rotation,
                cup=BreakfastView.V(Game.Cup), bread=BreakfastView.V(Game.Bread),
                box=BreakfastView.V(Game.StartBox), tray=BreakfastView.V(Game.Tray), jam=BreakfastView.V(Game.Jam),
                assistance=external==null?"mouse_lift":"none",
                permission=Game.Dock==null?"standalone":Game.Dock.Simulated?"simulated":"linked"
            };
            try { log.WriteLine(JsonUtility.ToJson(e)); }
            catch(Exception ex) { Debug.LogWarning(ex.Message); CloseLog(); }
        }

        void TryWriteResult(BreakfastResult result)
        {
            try { File.WriteAllText(Path.ChangeExtension(LogPath,"result.json"),JsonUtility.ToJson(result)); }
            catch(Exception ex) { Debug.LogWarning(ex.Message); }
        }

        void CloseLog()
        {
            try { log?.Dispose(); }
            catch(Exception e) { Debug.LogWarning(e.Message); }
            log=null;
        }
    }
}
