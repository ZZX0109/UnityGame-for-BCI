using System;
using System.IO;
using UnityEngine;
using UnityEngine.XR;

namespace GooseCove.Sorting
{
    public enum GooseCancelReason { Aborted, TrackingLost, SupportLost }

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

        [Header("Course (metres, set before play)")]
        [Tooltip("Assessment requires Fixed, Left or Right and a controller ray or external hold. No assistance.")]
        public GoosePurpose purpose = GoosePurpose.Practice;
        public GoosePolicy policy = GoosePolicy.Classic;
        public GooseSide side = GooseSide.Either;
        [Range(1, 3)] public int firstLevel = 1;
        [Range(.05f, .50f)] public float lateralLimit = .34f;
        [Range(0, .45f)] public float nearLimit = .17f;
        [Range(.25f, .85f)] public float farLimit = .65f;
        [Range(.05f, .35f)] public float heightLimit = .17f;
        [Tooltip("ExternalHold uses W02 contacts in this standalone scene. Do not attach another hold writer.")]
        public bool useW02;
        [Tooltip("Practice only. After loss, move the target to a closer reachable row. Logged as assistance.")]
        public bool nearRetry;
        bool assisted;
        int lastHolder = -1;

        internal readonly GooseSession Session = new GooseSession();
        public long Epoch => Session.Epoch;
        public int Groups => Session.Board.Groups;
        public int Goal => Session.Board.Goal;
        public int Level => Session.Course?.Level ?? 0;
        public bool Blocked { get; private set; }
        public bool RoundEnded { get; private set; }
        public GoosePurpose Purpose => Session.Purpose;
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
        GooseW02 w02;
        bool trackingFault;
        string sourceName;
        float scaleAtStart, spacingAtStart, reachAtStart, heightAtStart;
        StreamWriter log;
        int[] cells;
        long sequence, transferTicket;
        int eventNumber;
        string buildGuid;
        double roundStart;
        int seed;
        float restY;
        bool paused, focused = true, ownCamera, headReady;
        string roundId;

        void Start()
        {
            scaleAtStart = toyScale;
            spacingAtStart = cellSpacing;
            reachAtStart = reach;
            heightAtStart = belowEyes;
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
            if (useW02) w02 = new GooseW02(this);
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
            w02?.Reset();
            trackingFault = true;
            if (View == null || RoundEnded) return;
            Cancel(reason);
            Session.Invalidate();
            Event(reason);
            if (!Session.Practice) Finish(reason);
        }

        void OnApplicationQuit() => Finish("quit");

        void OnGUI()
        {
            if (Mode != GooseInput.Mouse || !Application.CanStreamedLevelBeLoaded("Breakfast")) return;
            if (GUI.Button(new Rect(18, 18, 160, 46), "<  Breakfast"))
                UnityEngine.SceneManagement.SceneManager.LoadScene("Breakfast");
        }

        void OnDestroy()
        {
            Finish("destroyed");
            controls?.Unbind();
            w02?.Dispose();
            log?.Dispose();
            if (View != null && View.Root) Destroy(View.Root.gameObject);
            if (ownCamera && Eye) Destroy(Eye.gameObject);
            art?.Dispose();
        }

        void FixedUpdate()
        {
            if (Ready && !Blocked && !RoundEnded && Mode == GooseInput.ExternalHold)
                w02?.Tick();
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
                View.Root.SetPositionAndRotation(Eye.transform.position + flat * reachAtStart - Vector3.up * heightAtStart,
                                                 Quaternion.LookRotation(flat, Vector3.up));
            }
            Physics.SyncTransforms();
        }

        public void Recenter()
        {
            if (!Ready) return;
            if (RoundEnded) { PositionTable(); return; }
            w02?.Reset();
            Cancel("recenter");
            Session.Invalidate();
            PositionTable();
            Event("center");
            if (!Session.Practice && Session.Attempts > 0) Finish("center");
        }

        // A terminal row makes a closed trial distinguishable from a truncated file.
        void Finish(string reason)
        {
            if (roundId == null || RoundEnded) return;
            Cancel("round_cancelled");
            RoundEnded = true;
            w02?.Reset();
            Event("round_end", endReason: reason);
            if (reason != "won" && View != null && View.Root)
                View.Caption(Session, reason == "tray_full" ? "FULL   NEW" : "STOP   NEW");
        }

        GooseCourse Course(int at) => new GooseCourse(policy, side, at, reachAtStart, spacingAtStart,
            requiredLift, lateralLimit, nearLimit, farLimit, heightLimit);

        public void StartRound(GooseInput input) => StartLevel(input, Course(firstLevel));

        public void NewRound()
        {
            if (!Ready || Session.Course == null) return;
            int next = Session.Practice ? Session.Course.Next(Session, trackingFault || Held >= 0) : 0;
            var course = Course(policy == GoosePolicy.Adaptive && next > 0 ? next : firstLevel);
            // Never expand an operator's limits to advance. Stay on the current reachable level.
            bool capped = next > Level && !course.Fits(scaleAtStart);
            StartLevel(Mode, capped ? Course(Level) : course);
            if (capped) Event("level_capped");
        }

        void StartLevel(GooseInput input, GooseCourse course)
        {
            if (View == null) return;
            w02?.Reset();
            Finish("reset");
            Session.Reset(input, course.Lift, course, purpose);
            RoundEnded = false;
            eventNumber = 0;
            transferTicket = 0;
            buildGuid = Guid.TryParse(Application.buildGUID, out Guid build) ? build.ToString("N") : "";
            assisted = Session.Practice && nearRetry && Session.IsCarry;
            lastHolder = -1;
            sourceName = input == GooseInput.ExternalHold && w02 != null ? "W02" : input.ToString();
            trackingFault = false;
            Blocked = !Session.Eligible || !course.Fits(scaleAtStart) || (input == GooseInput.Mouse && side != GooseSide.Either) ||
                (View.Root.lossyScale - Vector3.one).sqrMagnitude > .000001f ||
                (W02Bound && (!trackingOrigin || (trackingOrigin.lossyScale - Vector3.one).sqrMagnitude > .000001f));
            View.Arrange(course, Session.Practice);
            controls.ResetEdges();
            roundStart = Now;
            roundId = Guid.NewGuid().ToString("N");
            seed = fixedSeed == 0 ? Guid.NewGuid().GetHashCode() : fixedSeed;
            cells = GooseSession.Layout(seed, course.Count);
            View.Refresh(Session, cells, Blocked);
            Caption();
            Event("start");
            if (Blocked) Event("setup_blocked");
            Changed?.Invoke(GooseResult.Reset, -1);
        }

        internal void Click(int target, GooseInput source, int hand = -1)
        {
            if (!Ready || Held >= 0) return;
            if ((Blocked || RoundEnded) && target < GooseView.New) return;
            if (!Session.Practice && (target == GooseView.Hint || target == GooseView.Undo)) return;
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
                View.Caption(Session, Session.Board.Won ? "完成   NEW" :
                    id < 0 ? "请先按 UNDO" : "HINT   选择目标");
                Event("hint_request", id);
            }
            else if (target == GooseView.New) NewRound();
            else if (target == GooseView.Mode && !Session.Practice)
                StartRound(Mode == GooseInput.ControllerRay ? GooseInput.ExternalHold : GooseInput.ControllerRay);
            else if (target == GooseView.Mode) StartRound(Mode == GooseInput.Mouse
                ? GooseInput.ControllerRay : Mode == GooseInput.ControllerRay
                ? GooseInput.PinchPractice : Mode == GooseInput.PinchPractice && w02 != null
                ? GooseInput.ExternalHold : GooseInput.Mouse);
            else if (target == GooseView.Recenter) Recenter();
            else if (GooseRound.Valid(target) && source == Mode && !Session.IsCarry)
            {
                var outcome = Session.Tap(Epoch, ++sequence, target, hand);
                if (outcome != GooseResult.Rejected) ShowResult(outcome, target, hand);
            }
        }

        void Caption()
        {
            View.Caption(Session, !Session.Eligible ? "CHECK   Fixed / Side / Input" :
                Blocked ? (Mode == GooseInput.Mouse && side != GooseSide.Either
                ? "MODE   选择手柄" : "CHECK TABLE / REACH") :
                Session.Board.Won ? $"完成   {Session.Attempts} tries   NEW" :
                Session.Board.Full ? Session.Practice ? "FULL   UNDO" : "FULL   NEW" :
                !Session.Practice ? sourceName :
                Mode == GooseInput.PinchPractice ? "捏取目标   抬起   移入后松手" :
                Mode == GooseInput.ExternalHold ? "等待抓取   " + sourceName :
                Mode == GooseInput.ControllerRay ? "手柄点选   Trigger" : "点选目标   Match 3");
        }

        void ShowResult(GooseResult result, int id, int hand)
        {
            View.Refresh(Session, cells);
            Caption();
            if (result == GooseResult.Matched && Session.Practice) View.Caption(Session, "MATCH  +1   NEXT");
            Event(result.ToString(), id, hand);
            transferTicket = 0;
            if (result == GooseResult.Won) Finish("won");
            else if (Session.Board.Full && !Session.Practice) Finish("tray_full");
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

        bool W02Bound => w02 != null && Mode == GooseInput.ExternalHold;
        bool CustomHold => Mode == GooseInput.ExternalHold && !W02Bound;

        public bool BeginHold(long epoch, long ticket, int id, int hand, bool fresh, bool confirmed)
            => CustomHold && BeginTransfer(epoch, ticket, id, hand, fresh, confirmed);

        // Revoke only the matching external binding. Never synthesize an opening or move to a release pose.
        public bool CancelHold(long epoch, long ticket, int id, int hand,
                               GooseCancelReason reason = GooseCancelReason.Aborted)
        {
            if (!CustomHold || useW02 || !Session.Current(epoch, ticket, id) || Session.Hand != hand)
                return false;
            // Keep the goose-cove/2 failure vocabulary understood by round_trace.py.
            switch (reason)
            {
                case GooseCancelReason.Aborted: Cancel("stale_or_owner_changed"); break;
                case GooseCancelReason.TrackingLost: Cancel("tracking_lost"); break;
                case GooseCancelReason.SupportLost: Cancel("support_lost"); break;
                default: return false;
            }
            return true;
        }

        internal bool BeginTransfer(long epoch, long ticket, int id, int hand, bool fresh, bool confirmed)
        {
            if (!Ready || Blocked || RoundEnded || !Session.Board.CanTake(id) ||
                !Session.Begin(epoch, ticket, id, hand, Now, fresh, confirmed, View.Inside(View.Center(id))))
                return false;
            lastHolder = hand;
            transferTicket = ticket;
            restY = View.Bottom(id);
            if (Session.Practice)
            {
                View.Highlight(cells[id]);
                View.Caption(Session, "抬起目标   Lift");
            }
            Event("held", id, hand);
            return true;
        }

        static bool ValidPoint(Vector3 p) => p.sqrMagnitude < float.MaxValue;

        bool InBounds(int id, Vector3 anchor)
        {
            if (Level == 0) return true;
            Vector3 center = anchor + View.Center(id) - Anchor(id);
            Vector3 local = View.Root.InverseTransformPoint(center);
            return Session.Course.Inside(local.x, local.y, local.z);
        }

        public bool Observe(long epoch, long ticket, int id, int hand, Vector3 anchor, bool fresh, bool supported)
            => CustomHold && SampleTransfer(epoch, ticket, id, hand, anchor, fresh, supported);

        internal bool SampleTransfer(long epoch, long ticket, int id, int hand, Vector3 anchor, bool fresh, bool supported)
        {
            if (!Ready || !Session.Current(epoch, ticket, id)) return false;
            if (!ValidPoint(anchor) || !fresh || !supported)
            {
                Cancel(!fresh ? "tracking_lost" : !supported ? "support_lost" : "invalid_pose");
                return false;
            }
            if (!InBounds(id, anchor)) { Cancel("outside_limits"); return false; }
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
            if (Session.Practice && (wasLifted != Session.Lifted || wasIn != Session.Entered))
            {
                View.GuideTray(Session.Entered);
                View.Caption(Session, Session.Entered ? "松手放入   Release" : "移到目标   Carry");
            }
            return true;
        }

        // First loss of ownership consumes the ticket even if the input is rejected.
        public GooseResult Release(long epoch, long ticket, int id, int hand, Vector3 anchor,
                                   bool fresh, bool explicitOpen)
            => CustomHold ? EndTransfer(epoch, ticket, id, hand, anchor, fresh, explicitOpen) : GooseResult.Rejected;

        internal GooseResult EndTransfer(long epoch, long ticket, int id, int hand, Vector3 anchor,
                                         bool fresh, bool explicitOpen)
        {
            if (!Ready || !Session.Current(epoch, ticket, id)) return GooseResult.Rejected;
            if (hand != Session.Hand || !fresh || !ValidPoint(anchor))
            {
                Cancel(hand != Session.Hand ? "stale_or_owner_changed" : !fresh ? "tracking_lost" : "invalid_pose");
                return GooseResult.Rejected;
            }
            if (!InBounds(id, anchor))
            {
                Cancel("outside_limits");
                return GooseResult.Rejected;
            }
            Move(id, anchor);
            bool inside = View.Inside(View.Center(id));
            bool lifted = Session.Lifted;
            if (explicitOpen) Event("opening_observed", id, hand);
            var result = Session.Release(epoch, ticket, id, hand, Now, inside, fresh, explicitOpen);
            if (result != GooseResult.Rejected) ShowResult(result, id, hand);
            else Return(id, !explicitOpen ? "unconfirmed_release" :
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
            if (reason == "tracking_lost" || reason == "timeout" || reason == "tracking_changed" ||
                reason == "invalid_pose" || reason == "stale_or_owner_changed") trackingFault = true;
            Event(reason, id, lastHolder);
            bool retryable = reason == "support_lost" || reason == "tracking_lost" || reason == "timeout" ||
                reason == "outside" || reason == "not_lifted" || reason == "outside_limits" ||
                reason == "unconfirmed_release";
            int swapped = assisted && retryable ? Session.RetryNear(id, cells) : -1;
            View.Refresh(Session, cells);
            if (swapped >= 0)
            {
                View.Highlight(cells[id]);
                Event("near_retry", id, lastHolder, swapped);
            }
            View.Caption(Session, !Session.Practice ? sourceName : reason == "outside_limits" ? "RETURN   超出范围" :
                reason == "tracking_lost" ? "TRACKING   再试" :
                reason == "not_lifted" ? "LIFT   抬起目标" : "再试   Retry");
            Event("auto_return", id, lastHolder);
            transferTicket = 0;
            Changed?.Invoke(GooseResult.Rejected, id);
        }

        [Serializable]
        public sealed class Entry
        {
            public string schema = "goose-cove/2";
            public string round, input, action, policy, source, side;
            public string purpose, endReason, buildGuid;
            public int serial;
            public long ticket;
            public int observations;
            public float peakRise;
            public double largestGap;
            public int level, goal, swapId;
            public bool assistedRetry;
            public float near, far, ceiling, limitX, belowEyes;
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

        void Event(string action, int id = -1, int hand = -1, int swapped = -1, string endReason = "")
        {
            if ((RoundEnded && action != "round_end") || (log == null && Recorded == null)) return;
            var entry = new Entry
            {
                purpose = Purpose.ToString(), serial = ++eventNumber, ticket = transferTicket,
                endReason = endReason, buildGuid = buildGuid,
                observations = transferTicket > 0 ? Session.Observations : 0,
                peakRise = transferTicket > 0 ? Session.PeakRise : 0,
                largestGap = transferTicket > 0 ? Session.LargestGap : 0,
                round = roundId, seed = seed, input = Mode.ToString(), action = action,
                assistedRetry = assisted, swapId = swapped,
                id = id, hand = hand, groups = Groups, slots = Session.Board.SlotCount,
                attempts = Session.Attempts, stores = Session.Stores, interruptions = Session.Interruptions,
                undos = Session.Undos, hints = Session.Hints, epoch = Epoch, seconds = Now - roundStart,
                reach = reachAtStart, spacing = spacingAtStart, scale = scaleAtStart, lift = Session.RequiredLift,
                source = sourceName, level = Level, goal = Goal, policy = Session.Course.Policy.ToString(),
                side = Session.Course.Side.ToString(), near = Session.Course.Near, far = Session.Course.Far,
                limitX = Session.Course.LimitX, ceiling = Session.Course.Ceiling, belowEyes = heightAtStart
            };
            Recorded?.Invoke(entry);
            if (log == null) return;
            try { log.WriteLine(JsonUtility.ToJson(entry)); }
            catch (IOException ex) { log = null; Debug.LogWarning("Goose Cove write failed " + ex.Message); }
        }
    }
}
