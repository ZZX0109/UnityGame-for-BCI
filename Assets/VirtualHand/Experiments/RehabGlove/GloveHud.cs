using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.RehabGlove
{
    [DefaultExecutionOrder(20)]
    public sealed partial class GloveHud : MonoBehaviour
    {
        public GloveRehabRuntime runtime;
        public bool showBars = true;
        GloveTrainingController training;
        GloveAssessmentController assessment;
        PracticeSource practice;
        ReadOnlyGlove sensor;
        string mounting;
        bool Measured => info.kind == InputKind.Sensor;
        IGloveDataSource Source => Measured ? (IGloveDataSource)sensor : practice;
        double sessionStart;
        // Inject only verified five-channel normalized feeds on the main thread after Start.
        // Stamps must already be synchronized to Unity unscaled seconds.
        public void UseReadOnly(ReadOnlyGlove source, string condition)
        {
            if (stage == null || State != Page.Ready || source == null || string.IsNullOrWhiteSpace(source.Name) ||
                string.IsNullOrWhiteSpace(condition)) throw new InvalidOperationException("Invalid source or active session");
            sensor = source; mounting = condition; info.kind = InputKind.Sensor;
            ResetPage();
        }
        PracticeLog log;
        Timeline replay;
        GlovePerformanceAnalyzer rawMetrics;
        ExerciseSession score;
        SessionInfo info = new SessionInfo { hand = SeatedHandSide.Right, source = "desktop" };
        Summary result;
        public enum Page { Ready, Live, Paused, Result, Playback }
        public Page State { get; private set; }
        public int Count => score?.Done ?? 0;
        public Phase Current => score?.Stage ?? Phase.Open;
        public bool ReplayDone => replay != null && replay.Ended;
        public string Folder { get; private set; }
        public string Root { get; private set; }
        string reviewPath;
        public bool Pressing, Second;
        bool lost, freeze, debug, blocked;
        double elapsed;
        int Side => info.hand == SeatedHandSide.Right ? 1 : 0;
        float[][] pose = { new float[5], new float[5] };
        string notice = "", error = "";
        public PracticeStage Stage => stage;
        PracticeStage stage;
        CalibrationWindow capture;
        FitProfile fit;
        bool closing;
        string Key => "G1_" + Uri.EscapeDataString(info.source) + "_" + info.hand + "_normalized_" + Uri.EscapeDataString(info.wear);
        string FitFile => Path.Combine(Root, Key + ".json");
        string Baseline => Path.Combine(Root, "baseline_" + info.hand + ".json");

        void Start()
        {
            var args = Environment.GetCommandLineArgs();
            int review = Array.IndexOf(args, "-gloveReview");
            if (review >= 0 && review + 1 < args.Length) reviewPath = args[review + 1];
            Root = Path.Combine(reviewPath ?? Application.persistentDataPath, "PracticeG1");
#if UNITY_EDITOR
            if(Application.isBatchMode)Root=Path.Combine("BuildOutput","EditorChecks");
#endif
            training = FindObjectOfType<GloveTrainingController>() ?? gameObject.AddComponent<GloveTrainingController>();
            assessment = FindObjectOfType<GloveAssessmentController>() ?? gameObject.AddComponent<GloveAssessmentController>();
            training.runtime = assessment.runtime = runtime;
            runtime.enabled = training.enabled = assessment.enabled = false;
            var intent = FindObjectOfType<GloveIntentAssist>();
            if (intent) intent.enabled = false;
            runtime.personalized = true;
            QualitySettings.vSyncCount = 0;
            stage = new PracticeStage(runtime);
            debug = gameObject.scene.name != "NeuralifeRehabTrainingLab";
            BuildUI();
            ResetPage();
            Application.targetFrameRate = 60;
            if (reviewPath != null)
                gameObject.AddComponent<PracticeReview>();
        }

        void ClearInput()
        {
            Pressing = Second = false;
            blocked = true;
            foreach (var a in practice.values) Array.Clear(a, 0, 5);
        }
        void ResetPage()
        {
            if (State == Page.Live || State == Page.Paused) Finish("reset");
            replay?.Dispose(); replay = null;
            if (returnInfo != null) { info = returnInfo; returnInfo = null; }
            State = Page.Ready; elapsed = 0; score = null; result = null; freeze = lost = false;
            capture = null; fit = null; notice = error = "";
            practice = new PracticeSource { info = info };
            if (Measured && sensor == null) info.kind = InputKind.Manual;
            info.source = Source.Name; info.wear = Measured ? mounting : "default";
            runtime.Bind(Source); ClearInput();
            info.primaryFit = info.secondaryFit = null;
            runtime.mirrorEnabled = info.kind == InputKind.Mirror;
            runtime.mirrorHealthyHand = info.hand;
            info.calibration = "factory";
            if ((Measured || info.kind == InputKind.Manual) && File.Exists(FitFile)) LoadFit();
            if (Measured && info.task == Exercise.Both)
            {
                var main = info.hand;
                info.hand = GloveMirror.Other(main);
                if (File.Exists(FitFile))
                {
                    try
                    {
                        var other = JsonUtility.FromJson<FitProfile>(File.ReadAllText(FitFile));
                        if (other != null && other.Valid(Key))
                        {
                            runtime.Fit[Side] = other;
                            info.calibration += "/" + other.version;
                        }
                    }
                    catch (Exception e) { Fail(e); }
                }
                info.hand = main;
            }
            foreach (var v in pose) Array.Clear(v, 0, 5);
            runtime.presentation = info.task;
            ShowPose();
            ResetTrace();
            stage.Setup(info);
            Refresh();
        }
        void Begin()
        {
            if (State != Page.Ready) return;
            if (Measured && (!sensor.IsConnected || runtime.Fit[Side] == null ||
                info.task == Exercise.Both && runtime.Fit[1 - Side] == null))
            { notice = "需要已连接且标定有效的采集侧"; return; }
            capture = null; notice = error = ""; debug = false;
            info.id = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            info.goal = info.task == Exercise.Finger ? 5 : 3;
            info.maxAge = (float)runtime.maxAge;
            info.smoothing = runtime.smoothingAlpha; info.maxRate = runtime.rateLimitPerSec;
            info.primaryFit = runtime.Fit[Side]; info.secondaryFit = runtime.Fit[1 - Side];
            if (Measured && info.task == Exercise.Both) info.calibration = info.primaryFit.version + "/" + info.secondaryFit.version;
            training.Begin(info); score = training.Session;
            assessment.assessedHand = info.hand;
            assessment.ResetSession(GloveProvenance.Estimated);
            rawMetrics = new GlovePerformanceAnalyzer(info.hand, Source.Provenance);
            try { log = new PracticeLog(Root, score); Folder = log.Folder; }
            catch (Exception e) { Fail(e); score = null; assessment.EndSession(); return; }
            var profile = (FitProfile[])runtime.Fit.Clone();
            runtime.Bind(Source); Array.Copy(profile, runtime.Fit, 2);
            sessionStart = Time.unscaledTimeAsDouble;
            elapsed = 0; practice.Connect(); ClearInput(); ResetTrace();
            State = Page.Live; Refresh();
        }

        void Fail(Exception e)
        {
            error = "文件操作失败，请检查目录或记录完整性";
            Debug.LogWarning("Practice: " + e.Message);
        }
        void Finish(string reason)
        {
            if (State != Page.Live && State != Page.Paused) return;
            State = Page.Result;
            assessment.EndSession(); ClearInput();
            var metrics = rawMetrics.Build();
            result = new Summary
            {
                seconds = elapsed,
                match = info.Match,
                end = reason,
                count = score.Done,
                rawSpan = metrics.FrameCount == 0 ? null : metrics.Rom,
                samples = metrics.FrameCount,
                pairs = metrics.ValidPairs,
                exclusion = metrics.Exclusion,
                independence = metrics.ValidPairs == 0 ? "unknown" : metrics.Individuation.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                interruptions = score.Interruptions
            };
            try { log?.Finish(result); }
            catch (Exception e) { Fail(e); }
            finally
            {
                try { log?.Dispose(); } catch (IOException e) { Fail(e); }
                log = null;
            }
            Refresh();
        }
        void OnDestroy()
        {
            if (chart) Destroy(chart);
            try { log?.Dispose(); replay?.Dispose(); } catch (IOException e) { Debug.LogWarning(e.Message); }
        }
        void Pause()
        {
            if (State == Page.Playback) { freeze = !freeze; return; }
            if (State == Page.Live)
            {
                State = Page.Paused; ClearInput(); score.Break("pause"); Array.Clear(runtime.Processed, 0, 2);
                Save("pause");
            }
            else if (State == Page.Paused) { State = Page.Live; ClearInput(); sessionStart = Time.unscaledTimeAsDouble; }
            Refresh();
        }
        void OnApplicationFocus(bool focus)
        {
            if (focus || practice == null) return;
            ClearInput();
            if (State == Page.Live) Pause();
            else if (State == Page.Ready) capture = null;
        }
        void ToggleLink()
        {
            if (State != Page.Live || Measured) return;
            lost = !lost; ClearInput();
            if (lost) { practice.Disconnect(); Array.Clear(runtime.Processed, 0, 2); score.Break("disconnect"); Save("disconnect"); }
            else practice.Connect();
        }
        void Save(string reason)
        {
            try { log.Write(elapsed, reason, runtime.Raw, runtime.Processed, pose[0], pose[1], false, runtime.Channels(0), runtime.Channels(1)); }
            catch (Exception e) { Fail(e); Finish("io"); }
        }
        void ShowPose()
        {
            for (int i = 0; i < 2; i++) runtime.Display(new GloveFrame
            {
                Hand = i == 1 ? SeatedHandSide.Right : SeatedHandSide.Left,
                Bend = pose[i],
                Provenance = GloveProvenance.Estimated
            });
        }
        void ReadKeys(float dt)
        {
            if (!Input.GetKey(KeyCode.Space) && !Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.X) &&
               !Input.GetKey(KeyCode.Alpha1) && !Input.GetKey(KeyCode.Alpha2) && !Input.GetKey(KeyCode.Alpha3) &&
               !Input.GetKey(KeyCode.Alpha4) && !Input.GetKey(KeyCode.Alpha5)) blocked = false;
            bool a = Pressing || !blocked && Input.GetKey(KeyCode.Space);
            bool b = Second || !blocked && Input.GetKey(KeyCode.LeftShift);
            for (int i = 0; i < 5; i++)
            {
                bool selected = info.task == Exercise.Finger ? i == Count : info.task != Exercise.Opposition || i < 2;
                float target = a && (capture != null || selected) ? (capture == null && info.task == Exercise.Cup ? .66f : 1) : 0;
                if (!blocked && Input.GetKey(KeyCode.Alpha1 + i)) target = 1;
                if (!blocked && info.task == Exercise.Cup && Input.GetKey(KeyCode.X)) target = 1;
                var main = practice.values[Side];
                main[i] = Mathf.MoveTowards(main[i], target, dt * 2.6f);
                var other = practice.values[1 - Side];
                other[i] = Mathf.MoveTowards(other[i], b ? 1 : 0, dt * 2.6f);
            }
        }
        void Update()
        {
            if (timing.activeSelf)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) timing.SetActive(false);
                return;
            }
            if (Input.GetKeyDown(KeyCode.F2)) debug = !debug;
            if (Input.GetKeyDown(KeyCode.V)) stage.View();
            if (State == Page.Playback)
            {
                if (!freeze && !replay.Ended)
                {
                    elapsed += Time.unscaledDeltaTime;
                    try
                    {
                        int prior = Count;
                        replay.Advance(elapsed);
                        if (replay.Left != null && replay.Right != null)
                        {
                            pose[0] = replay.Left; pose[1] = replay.Right;
                            if (replay.ChannelsL != null)
                            {
                                runtime.leftDriver.SetControls(replay.ChannelsL);
                                runtime.rightDriver.SetControls(replay.ChannelsR);
                            }
                            else ShowPose();
                        }
                        if (prior != Count && info.task == Exercise.Finger && Count < 5) stage.BakeGuide(Count);
                        if (replay.Ended) notice = "复算一致  ·  " + Count + " 次";
                    }
                    catch (Exception e) { Fail(e); freeze = true; }
                }
            }
            else if (State == Page.Live || State == Page.Ready && debug)
            {
                bool live = State == Page.Live;
                if (live) elapsed += Time.unscaledDeltaTime;
                double time = live && !Measured ? elapsed : Time.unscaledTimeAsDouble;
                if (!Measured && !lost) ReadKeys(Time.unscaledDeltaTime);
                runtime.Tick(time);
                for (int i = 0; i < 2; i++)
                    if (runtime.TryGetBends(i == 1 ? SeatedHandSide.Right : SeatedHandSide.Left, out var values))
                        pose[i] = values;
                if (Measured && live)
                    for (int i = 0; i < 2; i++)
                        if (runtime.Processed[i] != null && runtime.Processed[i].TimeS < sessionStart) runtime.Processed[i] = null;
                var frame = runtime.Processed[Side];
                ObserveRate(frame);
                if (live)
                {
                    var status = runtime.Status[Side];
                    if (info.task == Exercise.Both && (int)runtime.Status[1 - Side] > (int)status) status = runtime.Status[1 - Side];
                    string reason = lost ? "disconnect" : status == SampleStatus.Disconnected ? "device_lost" :
                        status == SampleStatus.Stale ? "stale" : status == SampleStatus.Invalid ? "invalid" : "";
                    if (frame != null)
                    {
                        assessment.TickAssessment(time);
                        rawMetrics.Observe(runtime.Raw[Side]);
                    }
                    int before = Count;
                    if (reason != "") score.Break(reason);
                    else reason = score.Ingest(frame, runtime.Processed[1 - Side]);
                    if (info.task == Exercise.Finger && Count != before && Count < 5) stage.BakeGuide(Count);
                    Save(reason);
                    if (Current == Phase.Complete) Finish("complete");
                }
                else if (capture != null && frame != null && capture.Add(runtime.Raw[Side], out var mean))
                    CompleteFit(mean);
            }
            stage.Draw(pose[Side]);
            Refresh();
        }

        void StartFit(bool close)
        {
            if (State != Page.Ready || !Measured && info.kind != InputKind.Manual) { notice = "请先回到准备页并选择手动模拟"; return; }
            if (close && fit?.open == null) { notice = "请先采集张开"; return; }
            capture = new CalibrationWindow(); closing = close;
            notice = close ? (Measured ? "请握合并保持稳定" : "按住空格握拳并保持稳定") : "请完全张开手指";
        }
        void CompleteFit(float[] v)
        {
            if (closing && Array.Exists(v, x => x < .55f) || !closing && Array.Exists(v, x => x > .35f))
            { notice = closing ? "握合幅度不足，请五指同时弯曲" : "请完全张开五指"; return; }
            capture = null;
            if (!closing) { fit = new FitProfile { key = Key, open = v }; notice = "张开已采集，请采集握合"; return; }
            fit.closed = v; fit.version = Guid.NewGuid().ToString("N").Substring(0, 10);
            if (!fit.Valid(Key)) { notice = "跨度不足，请重新标定"; return; }
            try { Directory.CreateDirectory(Root); File.WriteAllText(FitFile, JsonUtility.ToJson(fit, true)); LoadFit(); }
            catch (Exception e) { Fail(e); }
        }
        void LoadFit()
        {
            if (State != Page.Ready || !Measured && info.kind != InputKind.Manual) return;
            try
            {
                runtime.Fit[Side] = null; info.calibration = "factory"; fit = null;
                var stored = JsonUtility.FromJson<FitProfile>(File.ReadAllText(FitFile));
                if (stored == null || !stored.Valid(Key)) throw new InvalidDataException();
                fit = stored; runtime.Fit[Side] = fit;
                info.calibration = fit.version; notice = "已加载标定 " + fit.version;
            }
            catch (Exception) { notice = "标定失效，请重新采集"; }
        }
        void Compare(bool save)
        {
            if (result == null || result.samples < 2 || result.rawSpan == null) { notice = "有效观测不足，无法比较"; return; }
            try
            {
                if (save) { File.WriteAllText(Baseline, JsonUtility.ToJson(result, true)); notice = "已保存同侧基线"; return; }
                if (!File.Exists(Baseline)) { notice = "请先保存同侧基线"; return; }
                var prior = JsonUtility.FromJson<Summary>(File.ReadAllText(Baseline));
                if (prior.match != result.match || prior.rawSpan?.Length != 5) { notice = "来源、标定或任务不匹配"; return; }
                var csv = "finger,raw_before,raw_after,delta\n";
                float total = 0;
                for (int i = 0; i < 5; i++)
                {
                    float d = result.rawSpan[i] - prior.rawSpan[i]; total += d;
                    csv += FormattableString.Invariant($"{GloveFingers.Names[i]},{prior.rawSpan[i]:R},{result.rawSpan[i]:R},{d:R}\n");
                }
                File.WriteAllText(Path.Combine(Folder, "comparison.csv"), csv);
                notice = "平均原始幅度变化 " + (total / 5).ToString("+0.000;-0.000;0.000") + "  ·  已写入对比表";
            }
            catch (Exception e) { Fail(e); }
        }
        void Export()
        {
            try
            {
                string dest = Path.Combine(reviewPath ?? (useDesktop ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) :
                    Application.persistentDataPath), "Neuralife-Exports", Path.GetFileName(Folder));
                Directory.CreateDirectory(dest);
                foreach (string file in Directory.GetFiles(Folder))
                    File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), true);
                notice = reviewPath == null ? "已导出至 " + (useDesktop ? "桌面" : "本地数据目录") + " / Neuralife-Exports" : "已导出至验收目录 / Neuralife-Exports";
                error = "";
            }
            catch (Exception e) { Fail(e); }
        }
        bool useDesktop = true;
        SessionInfo returnInfo;
        int example;
        static readonly string[] exampleNames = { "success", "disconnect", "partial", "finger", "coordination", "cup", "pair" };
        void Example()
        {
            string dir = Application.isEditor ? "evidence/GLM-GLOVE-REHAB/FirstPass/Samples" :
                Path.Combine(Application.dataPath, "..", "Samples");
            Play(Path.Combine(dir, exampleNames[example++ % exampleNames.Length]));
        }
        void Play(string folder)
        {
            try
            {
                var next = new Timeline(folder);
                returnInfo ??= info;
                replay?.Dispose(); replay = next;
                State = Page.Playback; freeze = lost = false; ResetTrace(); notice = error = "";
                Folder = folder; elapsed = 0; info = next.Info; score = next.Session;
                runtime.Fit[Side] = info.primaryFit; runtime.Fit[1 - Side] = info.secondaryFit;
                runtime.presentation = info.task;
                stage.Setup(info);
            }
            catch (Exception e) { Fail(e); }
        }
        int history;
        void History()
        {
            try
            {
                if (!Directory.Exists(Root)) { notice = "暂无历史记录"; return; }
                var dirs = Directory.GetDirectories(Root);
                Array.Sort(dirs, StringComparer.Ordinal);
                if (dirs.Length == 0) { notice = "暂无历史记录"; return; }
                Play(dirs[dirs.Length - 1 - history++ % dirs.Length]);
            }
            catch (Exception e) { Fail(e); }
        }
    }
}
