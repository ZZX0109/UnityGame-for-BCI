using System;
using System.IO;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Submit before BilateralUpperLimbController (-20). The lab (+10) calls
    // ObserveHand after the route and contact step, even on multi-step frames.
    [DefaultExecutionOrder(-40), DisallowMultipleComponent]
    [RequireComponent(typeof(PhysicalGraspLabDriver))]
    public sealed class EegHandPlayback : MonoBehaviour
    {
        const SeatedHandSide Right = SeatedHandSide.Right;
        const string Example = "Replays/eeg/eeg_S002_predictions.jsonl";
        [SerializeField] string predictionPath = Example;
        [SerializeField] string run = "";
        [SerializeField, Range(0.5f, 2f)] float speed = 1;
        [SerializeField, Range(0, 1)] float openGrip, restGrip = 0.5f, closeGrip = 1;
        PhysicalGraspLabDriver lab;
        BilateralTaskMenu menu;
        BilateralUpperLimbController arms;
        VirtualHandHost host;
        HandRigDriver hand;
        EegTimeline clock;
        EegSessionTrace trace;
        EegDecision previous;
        readonly float[] target = new float[20];
        float[] initial, open, fist;
        readonly float[] manualTarget = new float[20];
        Vector3 grips;
        float rate;
        string loadedPath, loadedRun;
        bool waiting, changed, firstStep, resuming, restoredOnPause;
        long step, beforeRevision;
        double waitUntil;
        public bool HasControl => trace != null && !Paused;
        internal string InputSource => Recording.IsEcog ? "ECOG_OFFLINE_PREDICTION" :
            Recording.IsDigitCommand ? "EEG_DIGIT_COMMAND" : "EEG_OFFLINE_PREDICTION";
        public bool Paused { get; private set; }
        public bool Waiting => waiting;
        public string Status { get; private set; } = "选择预测文件并加载";
        public string LogDirectory { get; private set; }
        public EegRecording Recording { get; private set; }
        public double Position => clock?.Position ?? 0d;
        public EegDecision Current => HasControl || Paused ? clock.Current : null;
        public float Speed
        {
            get => speed;
            set
            {
                if (!(value >= 0.5f && value <= 2f)) throw new ArgumentOutOfRangeException(nameof(value));
                if (trace == null && !waiting) speed = value;
            }
        }

        void OnEnable()
        {
            lab = GetComponent<PhysicalGraspLabDriver>();
            menu = GetComponent<BilateralTaskMenu>();
            lab.EegInput = this;
        }

        void OnDisable()
        {
            Stop("已禁用");
            if (lab && lab.EegInput == this) lab.EegInput = null;
        }

        void OnApplicationFocus(bool focus) { if (!focus) Stop("失焦，已停止"); }
        void OnApplicationPause(bool pause) { if (pause) Stop("应用暂停，已停止"); }
        internal void DeskClosing() => Stop("桌面已关闭");

        public bool LoadFile(string path, string runId = null)
        {
            Stop("切换文件");
            LogDirectory = null;
            Recording = null;
            clock = null;
            predictionPath = path ?? "";
            run = (runId ?? "").Trim();
            try
            {
                if (string.IsNullOrWhiteSpace(path)) throw new IOException("请选择预测文件");
                var file = Path.IsPathRooted(path) ? path : Path.Combine(Application.streamingAssetsPath, path);
                Recording = EegDecisionReader.Load(file, run);
                loadedPath = predictionPath;
                loadedRun = run;
                clock = new EegTimeline(Recording);
                Status = $"已加载 {Recording.Count} 条预测";
                return true;
            }
            catch (Exception ex) { return Refuse(ex.Message); }
        }

        bool Refuse(string reason) { Status = reason; return false; }

        public bool Play()
        {
            if (!isActiveAndEnabled || !lab || !lab.isActiveAndEnabled || !lab.contactDriver || !lab.executor)
                return Refuse("请先启用抓握桌面和 EEG");
            if (Recording == null || predictionPath != loadedPath || run != loadedRun)
                return Refuse("请先加载当前预测文件");
            if (HasControl) return true;
            if (waiting) return true;
            if (lab.PresetBusy || (menu && menu.ActiveSuite != null) || lab.HasGrasp)
                return Refuse("请先结束预设、双手任务或持物操作");
            if (!(speed >= 0.5f && speed <= 2) || (Recording.Mode == "class" &&
                !(openGrip >= 0 && openGrip < restGrip && restGrip < closeGrip && closeGrip <= 1)))
                return Refuse("请检查倍率和张开、中立、握合的映射顺序");
            if (Paused)
            {
                if (!Ready) { Stop("右手连接已改变"); return false; }
                CaptureManualTarget();
                resuming = true;
                Paused = false;
                Status = "播放中";
                return true;
            }
            if (!lab.ManualMode && !lab.StartManualMode()) return Refuse("无法启动手动桌面");
            arms = lab.ManualArms;
            clock.Reset();
            waiting = true;
            waitUntil = Time.realtimeSinceStartupAsDouble + 15;
            rate = speed;
            grips = new Vector3(openGrip, restGrip, closeGrip);
            Status = "等待右手和桌面就绪";
            return true;
        }

        void CaptureManualTarget()
        {
            for (int i = 0; i < manualTarget.Length; i++)
                manualTarget[i] = arms.GetHandControlValue(Right, i);
        }

        bool RestoreManualTarget() => SameDesk && lab.executor && !lab.RightHandOccupied() &&
            arms.TrySetHandControls(Right, manualTarget);

        public void Pause()
        {
            if (waiting) { Stop("已取消等待"); return; }
            if (!HasControl) return;
            // Keep a single stream, step counter and clock. Manual edits during the
            // pause must survive Stop, and become the return pose on resume.
            try
            {
                restoredOnPause = RestoreManualTarget();
                Paused = true;
                Status = restoredOnPause ? "已暂停" : "已暂停，右手目标未恢复";
            }
            catch (Exception ex) { Stop("暂停中断 · " + ex.Message); }
        }

        public bool Restart()
        {
            StopPlayback();
            return Play();
        }

        public void StopPlayback() => Stop("已停止");

        bool SameDesk => lab && lab.ManualMode && lab.ManualArms == arms && arms &&
            lab.contactDriver && host && host == lab.contactDriver.ActiveGraspHost &&
            host == arms.handHost && hand && host.GetHand(Right) == hand;

        bool Ready => SameDesk && lab.ManualContactReady && lab.isActiveAndEnabled &&
            lab.contactDriver.isActiveAndEnabled && lab.executor && arms.isActiveAndEnabled &&
            arms.TryGetManualGraspGrant(out _) && host.isActiveAndEnabled && host.IsEnabled &&
            host.inputRouter && host.inputRouter.isActiveAndEnabled && hand.isActiveAndEnabled;

        void Stop(string reason, bool restore = true)
        {
            if (!waiting && !HasControl && !Paused) return;
            bool wasPaused = Paused;
            waiting = Paused = resuming = false;
            Status = reason;
            var closing = trace;
            trace = null;
            try
            {
                bool restored = wasPaused ? restoredOnPause : closing != null && restore && RestoreManualTarget();
                closing?.Finish(clock, reason, restored);
            }
            catch (Exception ex) { Status = reason + " · " + ex.Message; }
            finally
            {
                arms = null;
                hand = null;
                host = null;
                previous = null;
                try { closing?.Dispose(); } catch (IOException ex) { Status = ex.Message; }
            }
        }

        void Acquire()
        {
            host = lab.contactDriver.ActiveGraspHost;
            hand = host ? host.GetHand(Right) : null;
            if (!Ready)
            {
                if (Time.realtimeSinceStartupAsDouble >= waitUntil) Stop("右手输入授权超时");
                return;
            }
            CaptureManualTarget();
            initial = (float[])manualTarget.Clone();
            open = PoseLibrary.OpenPose(hand);
            fist = PoseLibrary.FistPose(hand);
            trace = new EegSessionTrace(loadedPath, Recording, hand, rate, grips, initial, open, fist);
            LogDirectory = trace.Folder;
            step = 0;
            firstStep = true;
            waiting = false;
            Status = "播放中";
        }

        void FixedUpdate()
        {
            if (!waiting && !HasControl) return;
            try
            {
                if (!lab || !lab.isActiveAndEnabled || !arms || !lab.contactDriver || !lab.executor ||
                    lab.ManualArms != arms || lab.EegInput != this)
                { Stop("桌面连接已改变", false); return; }
                if (predictionPath != loadedPath || run != loadedRun)
                { Stop("文件已改变，请重新加载"); Recording = null; clock = null; LogDirectory = null; return; }
                if (lab.PresetBusy || (menu && menu.ActiveSuite != null))
                { Stop("已切换任务"); return; }
                if (lab.HasGrasp) { Stop("持物干扰，已交回抓握控制"); return; }
                if (waiting) Acquire();
                if (!HasControl) return;
                if (!Ready) { Stop("右手授权或模型已改变"); return; }

                ++step;
                beforeRevision = arms.RightFrame.revision;
                // Unity stores 20 ms as a float slightly below 0.02. Recover its
                // configured precision so a cue on a step boundary fires on that step.
                double interval = Math.Round(Time.fixedDeltaTime, 9);
                clock.Advance(firstStep ? 0 : interval * rate, Skipped);
                if (clock.Finished) { Stop("播放结束"); return; }
                changed = firstStep || previous != Current;
                firstStep = false;
                if (!changed && !resuming) return;
                resuming = false;
                previous = Current;
                EegHandMapper.Map(Current, open, fist, initial, target, grips.x, grips.y, grips.z);
                bool accepted = arms.TrySetHandControls(Right, target);
                // Reapplying the same interval after manual input is a sample, not a second decision.
                if (changed || !accepted)
                    trace.Write(accepted ? "submit" : "rejected", Current, clock, step, target, accepted,
                        false, lab, hand, Paused, accepted ? "" : arms.LastAdmissionError);
                if (!accepted) Stop("右手拒绝目标 · " + arms.LastAdmissionError);
            }
            catch (Exception ex) { Stop("EEG 输入中断 · " + ex.Message); }
        }

        void Skipped(EegDecision decision) =>
            trace.Write("skipped", decision, clock, step, null, false, false, lab, hand, Paused, "expired");

        internal void ObserveHand()
        {
            if (!HasControl) return;
            try
            {
                if (!Ready) { Stop("右手连接失效"); return; }
                var frame = arms.RightFrame;
                bool freshContact = arms.TryGetManualGraspGrant(out var grant) &&
                    host.TryGetManualGraspObservation(Right, grant, out long epoch, out long revision, out _) &&
                    epoch == frame.epoch && revision == frame.revision;
                // The contact sampler also has a wall-clock freshness limit. An
                // expensive skin sweep can exceed it after the router has written
                // the current revision. Only the router can confirm that write.
                bool routed = arms.RightHandInputAccepted && frame.revision != beforeRevision &&
                    (freshContact || (host.inputRouter.TryGetAuthorizedInputSnapshot(Right, out var snapshot) &&
                        snapshot.Active && snapshot.Source == AuthorizedHandInputSource.Manual &&
                        snapshot.RoutedEpoch == frame.epoch && snapshot.RoutedRevision == frame.revision));
                bool held = lab.HasGrasp;
                string reason = held ? "grasp_interference" : !routed ? "no_fresh_route" :
                    !freshContact ? "contact_observation_unavailable" : "";
                trace.Write(!routed ? "rejected" : changed ? "applied" : "sample", Current,
                    clock, step, target, true, routed, lab, hand, Paused, reason);
                if (held) Stop("持物干扰，已交回抓握控制");
                else if (!routed) Stop("右手路由未更新 · " + arms.LastAdmissionError);
            }
            catch (Exception ex) { Stop("EEG 记录中断 · " + ex.Message); }
        }

        Rect panel = new Rect(390, 12, 354, 0);
        void OnGUI()
        {
            if (!lab || !lab.showOnGui || lab.externalExperimentControl) return;
            panel.x = Mathf.Clamp(panel.x, 0, Mathf.Max(0, Screen.width - panel.width));
            panel.y = Mathf.Clamp(panel.y, 0, Mathf.Max(0, Screen.height - 55));
            panel = GUILayout.Window(GetInstanceID(), panel, DrawPanel, Recording?.IsEcog == true
                ? "ECoG  ·  颅内信号工程测试" : Recording?.IsDigitCommand == true
                ? "头皮 EEG  ·  单指分类指令" : "EEG  ·  右手离线预测");
        }

        void DrawPanel(int id)
        {
            GUILayout.BeginHorizontal();
            string path = GUILayout.TextField(predictionPath ?? "", GUILayout.MinWidth(195));
#if UNITY_EDITOR
            if (GUILayout.Button("选择…"))
            {
                string chosen = UnityEditor.EditorUtility.OpenFilePanel("选择右手预测", Application.streamingAssetsPath, "jsonl");
                if (!string.IsNullOrEmpty(chosen)) path = chosen;
            }
#endif
            bool example = GUILayout.Button("S002");
            if (example) path = Example;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Run");
            string selection = GUILayout.TextField(example ? "R12" : path != predictionPath ? "" : run ?? "", GUILayout.Width(50));
            if (path != predictionPath || selection != run ||
                (Recording != null && (loadedRun != run || predictionPath != loadedPath)))
            {
                StopPlayback();
                predictionPath = path;
                run = selection;
                LogDirectory = null;
                Recording = null;
                clock = null;
                Status = "请加载当前文件，Run 留空选择首轮";
            }
            if (GUILayout.Button("加载")) LoadFile(predictionPath, run);
            bool gui = GUI.enabled;
            GUI.enabled = gui && trace == null && !waiting;
            foreach (float value in Rates)
                if (GUILayout.Toggle(speed == value, value + "×", GUI.skin.button)) speed = value;
            GUI.enabled = gui;
            GUILayout.EndHorizontal();

            string source = Recording == null ? "未加载" :
                $"{Recording.Dataset} · {Recording.Subject} · {Recording.Session} · {Recording.Run} · {Recording.Mode}";
            GUILayout.Label(source + $"    {Position:F2} s");
            GUILayout.Label(Current == null ? "NO_DATA" :
                Current.Action == "FINGERS" ? $"#{Current.Seq}  拇→小  {Current.Fingers[0]:F2}  " +
                    $"{Current.Fingers[1]:F2}  {Current.Fingers[2]:F2}  {Current.Fingers[3]:F2}  {Current.Fingers[4]:F2}" :
                Current.Action == "GRIP" ? $"#{Current.Seq}  {Current.TrialId}   开合度 {Current.Grip:F3}" :
                $"#{Current.Seq}  {Current.TrialId}   {Current.Action}   分数 {Current.Score:F3}");
            GUILayout.BeginHorizontal();
            GUI.enabled = gui && Recording != null && !waiting;
            if (GUILayout.Button(Paused ? "继续" : "播放")) Play();
            if (GUILayout.Button("暂停")) Pause();
            if (GUILayout.Button("重播")) Restart();
            GUI.enabled = gui;
            if (GUILayout.Button("停止")) StopPlayback();
            GUILayout.EndHorizontal();
            GUILayout.Label(Status, GUILayout.Width(335));
            if (Paused)
            {
                if (Current != null)
                    GUILayout.Label($"第 {Current.Line} 行 · 源时间 {Current.Time:F3} s · 有效 {Current.Duration:F2} s");
                GUILayout.Label("已交回手动控制，继续时重新申请授权。");
            }
#if UNITY_EDITOR
            if (!string.IsNullOrEmpty(LogDirectory) && GUILayout.Button("查看本次控制日志"))
                UnityEditor.EditorUtility.RevealInFinder(Path.Combine(LogDirectory, "control_trace.jsonl"));
#endif
            GUI.DragWindow();
        }

        static readonly float[] Rates = { 0.5f, 1f, 2f };
    }
}
