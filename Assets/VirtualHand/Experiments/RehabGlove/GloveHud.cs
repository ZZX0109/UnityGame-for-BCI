using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.RehabGlove
{
    [DefaultExecutionOrder(20)]
    public sealed partial class GloveHud : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void SelectTrainingScene()
        {
            if(Application.platform!=RuntimePlatform.WindowsPlayer) return;
            var args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"-nlScene");
            if(i<0 || ++i>=args.Length) return;
            var name=args[i];
            if(name=="NeuralifeGloveLab" || name=="NeuralifeHandAssessmentLab")
                SceneManager.LoadScene(name);
        }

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
        PracticeReview review;
        internal int SavedRows=>log?.Count??0;
        internal bool Audited=>verified;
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
        bool thumbPress;
        float speed=1;
        bool lost, freeze, debug, blocked;
        double elapsed;
        int Side => info.hand == SeatedHandSide.Right ? 1 : 0;
        float[][] pose = { new float[5], new float[5] };
        string notice = "", error = "";
        public PracticeStage Stage => stage;
        PracticeStage stage;
        CalibrationWindow capture;
        FitProfile fit;
        bool closing, calibrationInvalid;
        int fitEpoch, epoch;
        void CancelFit(){ capture=null; fit=null; }
        string ProfileSuffix=>info.subject=="DEMO01"?"":"_"+info.subject;
        bool ValidFit(int index)
        {
            var prof=runtime.Fit[index];
            var key="G1_"+Uri.EscapeDataString(info.source)+"_"+(index==1?"Right":"Left")+"_normalized_"+Uri.EscapeDataString(info.wear)+ProfileSuffix;
            return prof==null ? !Measured : prof.Valid(key);
        }
        string Key => "G1_" + Uri.EscapeDataString(info.source) + "_" + info.hand + "_normalized_" + Uri.EscapeDataString(info.wear)+ProfileSuffix;
        string FitFile => Path.Combine(Root, Key + ".json");
        string Library => Path.Combine(Root,Measured?"ReadOnly":"Demo",info.subject);
        string baselineFolder;
        int selection;
        bool verified;
        public string Message=>error.Length>0?error:notice;
        public Summary LastResult=>result;
        public ExerciseSession Scoring=>score;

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
            BuildUI(); BuildImports();
            ResetPage();
            try{ int recovered=SessionFiles.Recover(Root);if(recovered>0)notice=$"发现 {recovered} 份未完成会话，仅保留已落盘部分"; }
            catch(Exception e){Fail(e);}
            Application.targetFrameRate = 60;
            if (reviewPath != null)
                this.review=gameObject.AddComponent<PracticeReview>();
        }

        void ToggleDiagnostics()
        {
            debug=!debug;
            if(!debug)CancelFit();
        }
        void ClearInput()
        {
            if(hold)hold.GetComponent<PressPad>().Cancel();
            if(other)other.GetComponent<PressPad>().Cancel();
            if(thumbOnly)thumbOnly.GetComponent<PressPad>().Cancel();
            Pressing = Second = thumbPress = false;
            blocked = true;
            foreach (var a in practice.values) Array.Clear(a, 0, 5);
        }
        void ResetPage()
        {
            if (State == Page.Live || State == Page.Paused) Finish("reset");
            replay?.Dispose(); replay = null;
            if (returnInfo != null) { info = returnInfo; returnInfo = null; }
            State = Page.Ready; elapsed = 0; score = null; result = null; freeze = lost = false;
            calibrationInvalid=false; CancelFit(); notice = error = "";
            practice = new PracticeSource { info = info };
            if (Measured && sensor == null) info.kind = InputKind.Manual;
            info.source = Source.Name; info.version=SessionFiles.Schema; info.wear = Measured ? mounting : "default";
            runtime.Bind(Source); ClearInput();
            info.primaryFit = info.secondaryFit = null;
            runtime.mirrorEnabled = info.kind == InputKind.Mirror;
            runtime.mirrorHealthyHand = info.hand;
            info.calibration = "factory";
            if ((Measured || info.kind == InputKind.Manual) && File.Exists(FitFile)) LoadFit();
            if ((Measured || info.kind==InputKind.Manual) && info.task == Exercise.Both)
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
                        else calibrationInvalid=true;
                    }
                    catch (Exception e) { calibrationInvalid=true; Fail(e); }
                }
                info.hand = main;
            }
            foreach (var v in pose) Array.Clear(v, 0, 5);
            if(info.task!=Exercise.Ball&&info.task!=Exercise.Opposition||info.kind==InputKind.Mirror)info.contact=false;
            runtime.presentation = info.task;
            ShowPose();
            ResetTrace();
            stage.Setup(info);
            Refresh();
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
                if(thumbPress&&i==0)target=1;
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
            if(comparisons && comparisons.activeSelf)
            {
                if(Input.GetKeyDown(KeyCode.Escape))comparisons.SetActive(false);
                return;
            }
            if(offline.activeSelf){InspectFile();return;}
            if (timing.activeSelf)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) timing.SetActive(false);
                return;
            }
            if (Input.GetKeyDown(KeyCode.F2)) ToggleDiagnostics();
            if (Input.GetKeyDown(KeyCode.V)) stage.View();
            if (State == Page.Playback)
            {
                if (!freeze && !replay.Ended)
                {
                    elapsed += Time.unscaledDeltaTime*speed;
                    try
                    {
                        int prior = Count;
                        replay.Advance(elapsed);
                        if (replay.Left != null && replay.Right != null)
                        {
                            pose[0] = replay.Left; pose[1] = replay.Right;
                            if (replay.ChannelsL != null)
                            {
                                Array.Copy(replay.ChannelsL,runtime.Channels(0),20);
                                Array.Copy(replay.ChannelsR,runtime.Channels(1),20);
                                runtime.leftDriver.SetControls(replay.ChannelsL);
                                runtime.rightDriver.SetControls(replay.ChannelsR);
                            }
                            else ShowPose();
                        }
                        if (prior != Count && info.task == Exercise.Finger && Count < 5) stage.BakeGuide(Count);
                        if (replay.Ended) notice = replay.Grade + "  ·  " + Count + " 次";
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
                if(Measured&&live&&epoch!=sensor.Epoch)
                {
                    epoch=sensor.Epoch;runtime.ClearObservations();score.Break("epoch");Save("epoch");
                }
                int batch=Measured?Math.Max(1,sensor.Pending):1;
                while(batch-->0&&(State==Page.Live || State==Page.Ready))Consume(time,live);
            }
            stage.Draw(pose[Side],score,State==Page.Playback);
            Refresh();
        }

        public GloveView Model { get; private set; }
        void ChangeModel()
        {
            for(int i=0;i<2;i++) if(!stage.wear[i]){
                notice=(i==0?"左":"右")+"手模型缺失，保留裸手";return;
            }
            Model=(GloveView)(((int)Model+1)%3);
            Set(modelButton, Model==GloveView.Bare?"模型 · 裸手":Model==GloveView.Worn?"模型 · 示意手套":"示意手套 · 诊断");
            nextDraw=0;
        }
        int Validity(int i)
        {
            if (info.kind==InputKind.Mirror) i=Side;
            if (State==Page.Playback) return replay?.DisplayValidity[i]??0;
            if (lost || State==Page.Paused || State==Page.Result || runtime.Status[i]!=SampleStatus.Fresh) return 0;
            return runtime.Processed[i]?.ValidMask??0;
        }
        int Support(int i)=>i==Side&&info.contact&&Validity(i)!=0&&(State==Page.Live||State==Page.Playback)
            ?score?.Support.Mask??-1:-1;
        void LateUpdate()
        {
            if(stage==null)return;
            for(int i=0;i<2;i++) if(stage.wear[i])
                stage.wear[i].Show(Model,pose[i],Validity(i),Support(i),!Measured,info.kind==InputKind.Mirror&&i!=Side);
        }

        void StartFit(bool close)
        {
            if (State != Page.Ready || !Measured && info.kind != InputKind.Manual) { notice = "请先回到准备页并选择手动模拟"; return; }
            if(Measured&&!sensor.IsConnected){notice="请先连接只读采集源";return;}
            if(close && fit==null)fit=CalibrationStore.Copy(runtime.Fit[Side]);
            if(!close || fit?.closed!=null)fitEpoch=sensor?.Epoch??0;
            if (close && fit?.open == null) { notice = "请先采集张开"; return; }
            capture = new CalibrationWindow(); closing = close;
            notice = close ? (Measured ? "请握合并保持稳定" : "按住空格握拳并保持稳定") : "请完全张开手指";
        }
        void CompleteFit(float[] v)
        {
            if(Measured && (sensor.Epoch!=fitEpoch || !sensor.IsConnected)){ CancelFit(); notice="连接已变化，重新标定";return; }
            if (closing && Array.Exists(v, x => x < .55f) || !closing && Array.Exists(v, x => x > .35f))
            { notice = closing ? "握合幅度不足，请五指同时弯曲" : "请完全张开五指"; return; }
            capture = null;
            if (!closing) { fit = new FitProfile { key = Key, open = v }; notice = "张开已采集，请采集握合"; return; }
            fit=CalibrationStore.Copy(fit);fit.closed = (float[])v.Clone(); fit.version = Guid.NewGuid().ToString("N").Substring(0, 10);
            if (!fit.Valid(Key)) { CancelFit();notice = "跨度不足，请重新标定"; return; }
            try
            {
                var saved=CalibrationStore.Commit(FitFile,Key,fit);
                runtime.Fit[Side]=saved; info.calibration=saved.version;
                calibrationInvalid=false;notice="标定已保存 "+saved.version;
            }
            catch (Exception e) { Fail(e); }
            finally { CancelFit(); }
        }
        void LoadFit()
        {
            if (State != Page.Ready || !Measured && info.kind != InputKind.Manual) return;
            try
            {
                CancelFit();
                var stored = JsonUtility.FromJson<FitProfile>(File.ReadAllText(FitFile));
                if (stored == null || !stored.Valid(Key)) throw new InvalidDataException();
                fitEpoch=sensor?.Epoch??0; runtime.Fit[Side] = stored; calibrationInvalid=false;
                info.calibration = stored.version; notice = "已加载标定 " + stored.version;
            }
            catch (Exception) { calibrationInvalid=true; notice = "标定失效，请重新采集"; }
        }
    }
}
