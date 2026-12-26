using System;
using System.IO;
using UnityEngine;
using UnityEngine.XR;

namespace GooseCove.Sorting
{
    // Add to an empty scene. All game objects are owned by this instance.
    [DisallowMultipleComponent]
    public sealed class GooseTable : MonoBehaviour
    {
        public GooseInput initialInput = GooseInput.Mouse;
        [Tooltip("When XR is active, start in the controller ray mode instead of mouse mode.")]
        public bool autoSelectRay = true;
        [Tooltip("Leave vacant in a standalone scene. Existing rigs must supply their own tracked camera.")]
        public Camera rigCamera;
        [Tooltip("Transform from XR tracking space to world. Defaults to the camera parent.")]
        public Transform trackingOrigin;
        [Header("Metres. Set before play.")]
        [Range(.060f, .096f)] public float toyScale = .084f;
        [Range(.09f, .119f)] public float cellSpacing = .101f;
        [Range(.36f, .7f)] public float reach = .46f;
        [Range(.20f, .51f)] public float belowEyes = .32f;
        [Range(.005f, .10f)] public float requiredLift = .025f;
        [Tooltip("0 makes a new seed. Other values allow identical retries.")]
        public int fixedSeed;
        [Tooltip("Anonymous local engineering events. Off by default.")]
        public bool recordEvents;

        internal readonly GooseSession Session = new GooseSession();
        public long Epoch => Session.Epoch;
        public int Groups => Session.Board.Groups;
        public int Held => Session.Held;
        public GooseInput Mode => Session.Input;
        public GoosePlace Place(int id) => Session.Board.Place(id);
        public event Action<GooseResult, int> Changed;
        internal GooseView View { get; private set; }
        internal Camera Eye { get; private set; }
        internal bool Ready => View != null && !paused && focused && isActiveAndEnabled;
        internal static double Now => Time.realtimeSinceStartupAsDouble;
        GooseArt art;
        GooseInputs controls;
        StreamWriter log;
        int[] cells;
        long sequence;
        double roundStart;
        int seed;
        float restY;
        bool paused, focused = true, ownCamera, headReady;
        string roundId;

        void Start()
        {
            art = new GooseArt();
            View = new GooseView(transform, art, toyScale, cellSpacing);
            Eye = rigCamera;
            ownCamera = !Eye;
            if (ownCamera)
            {
                var go = new GameObject("Goose Cove camera");
                go.transform.SetParent(transform, false);
                go.tag = "MainCamera";
                Eye = go.AddComponent<Camera>();
                Eye.nearClipPlane = .015f;
                Eye.farClipPlane = 50;
                Eye.clearFlags = CameraClearFlags.SolidColor;
                Eye.backgroundColor = GooseArt.Tone(0xdef5ef);
                Eye.fieldOfView = 52;
                go.transform.localPosition = new Vector3(0, .575f, -.60f);
                go.transform.LookAt(transform.position);
            }
            if (!trackingOrigin) trackingOrigin = Eye.transform.parent;
            controls = new GooseInputs(this);
            if (recordEvents) OpenLog();
            if (XRSettings.isDeviceActive) FollowHead();
            PositionTable();
            StartRound(autoSelectRay && initialInput == GooseInput.Mouse && XRSettings.isDeviceActive
                ? GooseInput.ControllerRay : initialInput);
        }

        void OnEnable() => Application.onBeforeRender += FollowHead;
        void OnDisable()
        {
            Application.onBeforeRender -= FollowHead;
            Suspend("disabled");
        }

        void OnApplicationPause(bool value)
        {
            paused = value;
            if (value) Suspend("paused");
        }

        void OnApplicationFocus(bool value)
        {
            focused = value;
            if (!value) Suspend("focus_lost");
        }

        void Suspend(string reason)
        {
            controls?.Unbind();
            if (View == null) return;
            Cancel(reason);
            Session.Invalidate();
            Event(reason);
        }

        void OnDestroy()
        {
            controls?.Unbind();
            log?.Dispose();
            if (View != null && View.Root) Destroy(View.Root.gameObject);
            if (ownCamera && Eye) Destroy(Eye.gameObject);
            art?.Dispose();
        }

        void Update()
        {
            if (!Ready) return;
            FollowHead();
            if (XRSettings.isDeviceActive && !headReady)
            {
                if (InputDevices.GetDeviceAtXRNode(XRNode.Head)
                    .TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked)
                {
                    headReady = true;
                    Recenter();
                }
            }
            int held = Held;
            if (Session.Expire(Now)) Return(held, "timeout");
            controls.Poll();
        }

        void FollowHead()
        {
            if (!ownCamera || !Eye || !XRSettings.isDeviceActive) return;
            var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (head.TryGetFeatureValue(CommonUsages.centerEyePosition, out var pos) &&
                head.TryGetFeatureValue(CommonUsages.centerEyeRotation, out var rot))
                Eye.transform.SetPositionAndRotation(World(pos), World(rot));
            else if (head.TryGetFeatureValue(CommonUsages.devicePosition, out pos) &&
                     head.TryGetFeatureValue(CommonUsages.deviceRotation, out rot))
                Eye.transform.SetPositionAndRotation(World(pos), World(rot));
        }

        internal Vector3 World(Vector3 p) => trackingOrigin ? trackingOrigin.TransformPoint(p) : p;
        internal Quaternion World(Quaternion r) => trackingOrigin ? trackingOrigin.rotation * r : r;

        void PositionTable()
        {
            if (XRSettings.isDeviceActive || rigCamera)
            {
                Vector3 flat = Vector3.ProjectOnPlane(Eye.transform.forward, Vector3.up);
                if (flat.sqrMagnitude < .01f) flat = transform.forward;
                flat.Normalize();
                View.Root.SetPositionAndRotation(Eye.transform.position + flat * reach - Vector3.up * belowEyes,
                                                 Quaternion.LookRotation(flat, Vector3.up));
            }
            Physics.SyncTransforms();
        }

        public void Recenter()
        {
            if (!Ready) return;
            Cancel("recenter");
            Session.Invalidate();
            PositionTable();
            Event("center");
        }

        public void StartRound(GooseInput input)
        {
            if (View == null) return;
            Cancel("round_end");
            if (roundId != null) Event("round_end");
            Session.Reset(input, requiredLift);
            controls.ResetEdges();
            roundStart = Now;
            roundId = Guid.NewGuid().ToString("N");
            seed = fixedSeed == 0 ? Guid.NewGuid().GetHashCode() : fixedSeed;
            cells = GooseSession.Layout(seed);
            View.Refresh(Session, cells);
            Caption();
            Event("start");
            Changed?.Invoke(GooseResult.Reset, -1);
        }

        internal void Click(int target, GooseInput source)
        {
            if (!Ready || Held >= 0) return;
            if (target == GooseView.Undo)
            {
                int id = Session.Undo();
                if (id >= 0)
                {
                    View.Refresh(Session, cells);
                    Caption();
                    Event("undo", id);
                    Changed?.Invoke(GooseResult.Undone, id);
                }
            }
            else if (target == GooseView.Hint)
            {
                int id = Session.Hint();
                View.Highlight(id < 0 ? -1 : cells[id]);
                View.Caption(Session, Session.Board.Won ? "6 / 6   完成" :
                    id < 0 ? "请先按 UNDO" : "HINT   选择目标");
                Event("hint_request", id);
            }
            else if (target == GooseView.New) StartRound(Mode);
            else if (target == GooseView.Mode) StartRound(Mode == GooseInput.Mouse
                ? GooseInput.ControllerRay : Mode == GooseInput.ControllerRay
                ? GooseInput.PinchPractice : GooseInput.Mouse);
            else if (target == GooseView.Recenter) Recenter();
            else if (GooseRound.Valid(target) && source == Mode && !Session.IsCarry)
            {
                var outcome = Session.Tap(Epoch, ++sequence, target);
                if (outcome != GooseResult.Rejected) ShowResult(outcome, target, -1);
            }
        }

        void Caption()
        {
            View.Caption(Session, Session.Board.Won ? "6 / 6   完成   NEW" :
                Session.Board.Full ? "FULL   UNDO" :
                Mode == GooseInput.PinchPractice ? "捏取目标   抬起   移入后松手" :
                Mode == GooseInput.ExternalHold ? "等待抓取   External hold" :
                Mode == GooseInput.ControllerRay ? "手柄点选   Trigger" : "点选目标   Match 3");
        }

        void ShowResult(GooseResult result, int id, int hand)
        {
            View.Refresh(Session, cells);
            Caption();
            Event(result.ToString(), id, hand);
            Changed?.Invoke(result, id);
        }

        // External interaction systems can own grip physics and feed the *observed object*
        // anchor (bottom of feet, upright, world metres). No inferred gesture is a clinical measure.
        public Vector3 Anchor(int id) => View.Pieces[id].position;
        public int NearestBody(Vector3 point, float margin)
        {
            int selected = -1;
            float best = (View.BodyRadius + margin) * (View.BodyRadius + margin);
            for (int i = 0; i < GooseRound.Size; i++)
            {
                if (!Session.Board.CanTake(i)) continue;
                float distance = (View.Center(i) - point).sqrMagnitude;
                if (distance <= best) { selected = i; best = distance; }
            }
            return selected;
        }

        internal long NextPinch() => ++sequence;

        public bool BeginHold(long epoch, long ticket, int id, int hand, bool fresh, bool confirmed)
        {
            if (!Ready || !GooseRound.Valid(id) ||
                !Session.Begin(epoch, ticket, id, hand, Now, fresh, confirmed, View.Inside(View.Center(id))))
                return false;
            restY = View.Bottom(id);
            View.Highlight(cells[id]);
            View.Caption(Session, "抬起目标   Lift");
            Event("held", id, hand);
            return true;
        }

        static bool ValidPoint(Vector3 p) => p.sqrMagnitude < float.MaxValue;

        public bool Observe(long epoch, long ticket, int id, int hand, Vector3 anchor, bool fresh, bool supported)
        {
            if (!Ready || !Session.Current(epoch, ticket, id)) return false;
            if (!ValidPoint(anchor) || !fresh || !supported)
            {
                Cancel(!fresh ? "tracking_lost" : !supported ? "support_lost" : "invalid_pose");
                return false;
            }
            Move(id, anchor);
            bool wasLifted = Session.Lifted, wasIn = Session.Entered;
            if (!Session.Sample(epoch, ticket, id, hand, Now, View.Bottom(id) - restY,
                                View.Inside(View.Center(id)), fresh, supported))
            {
                Return(id, "stale_or_owner_changed");
                return false;
            }
            if (!wasLifted && Session.Lifted) Event("lift", id, hand);
            if (wasIn != Session.Entered) Event(Session.Entered ? "tray_enter" : "tray_exit", id, hand);
            if (wasLifted != Session.Lifted || wasIn != Session.Entered)
            {
                View.GuideTray(Session.Entered);
                View.Caption(Session, Session.Entered ? "松手放入   Release" : "移到目标   Carry");
            }
            return true;
        }

        // First loss of ownership consumes the ticket even if the input is rejected.
        public GooseResult Release(long epoch, long ticket, int id, int hand, Vector3 anchor,
                                   bool fresh, bool explicitOpen)
        {
            if (!Ready || !Session.Current(epoch, ticket, id)) return GooseResult.Rejected;
            if (ValidPoint(anchor)) Move(id, anchor);
            else fresh = false;
            bool inside = View.Inside(View.Center(id));
            bool lifted = Session.Lifted;
            var result = Session.Release(epoch, ticket, id, hand, Now, inside, fresh, explicitOpen);
            if (result != GooseResult.Rejected) ShowResult(result, id, hand);
            else Return(id, !fresh ? "tracking_lost" : !explicitOpen ? "unconfirmed_release" :
                !lifted ? "not_lifted" : !inside ? "outside" : "unconfirmed_entry_or_stale");
            return result;
        }

        void Move(int id, Vector3 anchor)
        {
            View.Pieces[id].position = anchor;
            Physics.SyncTransforms();
        }

        internal void Cancel(string reason)
        {
            if (Held < 0) return;
            int id = Held;
            Session.Cancel();
            Return(id, reason);
        }

        void Return(int id, string reason)
        {
            Event(reason, id);
            View.Refresh(Session, cells);
            View.Caption(Session, "再试   Retry");
            Event("auto_return", id);
            Changed?.Invoke(GooseResult.Rejected, id);
        }

        [Serializable]
        public sealed class Entry
        {
            public string schema = "goose-cove/1";
            public string round, input, action;
            public int seed, id, hand, groups, slots, attempts, stores, interruptions, undos, hints;
            public long epoch;
            public double seconds;
            public float reach, spacing, scale, lift;
        }

        public event Action<Entry> Recorded;

        void OpenLog()
        {
            try
            {
                string path = Path.Combine(Application.persistentDataPath, "goose-" + Guid.NewGuid().ToString("N") + ".ndjson");
                log = new StreamWriter(path) { AutoFlush = true };
                Debug.Log("Goose Cove events " + path);
            }
            catch (Exception ex) { Debug.LogWarning("Goose Cove logging unavailable " + ex.Message); }
        }

        void Event(string action, int id = -1, int hand = -1)
        {
            if (log == null && Recorded == null) return;
            var entry = new Entry
            {
                round = roundId, seed = seed, input = Mode.ToString(), action = action,
                id = id, hand = hand, groups = Groups, slots = Session.Board.SlotCount,
                attempts = Session.Attempts, stores = Session.Stores, interruptions = Session.Interruptions,
                undos = Session.Undos, hints = Session.Hints, epoch = Epoch, seconds = Now - roundStart,
                reach = reach, spacing = cellSpacing, scale = toyScale, lift = Session.RequiredLift
            };
            Recorded?.Invoke(entry);
            if (log == null) return;
            try { log.WriteLine(JsonUtility.ToJson(entry)); }
            catch (IOException ex) { log = null; Debug.LogWarning("Goose Cove write failed " + ex.Message); }
        }
    }
}
