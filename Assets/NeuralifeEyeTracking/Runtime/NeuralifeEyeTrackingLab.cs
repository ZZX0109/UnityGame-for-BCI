using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.SceneManagement;
using static Neuralife.EyeTracking.EyeLabBoard;

namespace Neuralife.EyeTracking
{
    public enum EyeTask { NinePoints, Pursuit, Search, Selection }
    public enum PursuitPath { Horizontal, Vertical, Circle, FigureEight, VariableSpeed }

    [RequireComponent(typeof(GazeSensor))]
    public sealed partial class NeuralifeEyeTrackingLab : MonoBehaviour
    {
        public GazeSensor sensor;
        public GazeProcessing processing = new GazeProcessing();
        readonly GazeHeatmap heat = new GazeHeatmap();
        int distanceIndex=1;
        public EyeTask task;
        public PursuitPath path;
        public ConfirmMode method;
        [Range(.1f,3)] public float dwellSeconds = .8f;
        [Range(.5f,5)] public float secondsPerPoint = 2;
        [Range(3,90)] public float pursuitSeconds = 15;
        public bool Running { get; private set; }
        public string CurrentTarget => selection.Target;
        public string ExpectedTarget => Expected;
        public string LastFile { get; private set; }
        public string LastResult { get; private set; } = "";
        public int SelectionCount { get; private set; }
        public event Action<string, ConfirmMode, GazeSource> Selected;
        readonly GazeSelection selection = new GazeSelection();
        EyeLabBoard ui;
        GazeLog log;
        GazeMeasurement stats = new GazeMeasurement();
        GazeMeasurement nine;
        const double SettleSeconds=.35;
        static readonly int[] AllPoints={1,2,3,4,5,6,7,8,9};
        int[] planned=AllPoints;
        readonly List<int> missing=new List<int>(9);
        int pointOrdinal;
        bool CanRetry=>!Running && task==EyeTask.NinePoints && missing.Count>0 &&
            LastFile!=null && frame.Source==sensor.source;
        GazeProfile profile;
        Item profileButton;
        bool tuned;
        float defaultSpeed,defaultDispersion,defaultNoise;
        GazeFrame frame;
        double started, region, firstSeen, displayNext;
        int index, wrong, shapeSeed, correct;
        string previousHit, bciTarget, notice = "";
        bool centered, triggerDown, useFast;
        Pose panelAnchor;
        bool stereoLayout;
        float panelZoom=1;
        const float VrZoom=1.25f;
        readonly VrMenuHold menuHold=new VrMenuHold();
        VrEyeCheck check, best;
        internal VrEyeCheck Alignment => check;
        // The failed attempt owns retry samples only. Its coefficients never drive an interaction.
        internal VrEyeCheck ActiveMapping => check?.Failed==true && !check.RawTrial ? best : check;
        bool diagnostic;
        int mark;
        double nextDiagnostic;
        static readonly Vector2[] Marks={Vector2.zero,new Vector2(-240,0),new Vector2(240,0),
            new Vector2(0,112),new Vector2(0,-94)};
        void OpenDiagnostics()
        {
            if(Checking || Running || check==null || check.RawTrial || sensor.source!=GazeSource.OpenXREye) return;
            diagnostic=true;
            mark=0;
            ui.SetReference(Marks[mark]);
            RefreshStage();
        }
        void MoveReference()
        {
            mark=(mark+1)%Marks.Length;
            ui.SetReference(Marks[mark]);
            displayNext=0;
        }
        void Nudge(Vector2 step)
        {
            if(!diagnostic || check==null) return;
            check.Nudge(step);
            processing.Reset();
            displayNext=0;
        }
        internal EyeLabBoard Board => ui;
        internal void StartAlignment()
        {
            check=new VrEyeCheck();
            readyAt=double.NaN;
            Switch(task);
        }

        // A failed repeat stays visible and can be repaired without losing the last usable mapping.
        internal void AcceptCalibration()
        {
            if(!check.Measured || check.Failed) return;
            if(check.BetterThan(best)) best=check;
            bool kept=best!=check;
            check=best;
            processing.Reset();
            LayoutPanel();
            notice=(kept?T("沿用本次佩戴的较优校正","Kept better result"):
                check.TrainingOnly?T("训练可用，未通过严格验证","Training only"):
                check.Correcting?T("校正通过","Verified"):T("原始视线通过","Raw verified"))+
                $"    {check.RawMean:F2}° → {check.Mean:F2}°";
            Debug.Log("[EyeLab] use "+check.Metadata);
        }
        double readyAt=double.NaN;
        bool Checking => check!=null && check.Active;
        bool paused;
#if UNITY_ANDROID && !UNITY_EDITOR
        bool requestEye;
#endif
        string deviceStatus;
        double bciTime = double.NaN;
        float progress, pathSeed;
        string hoverId;
        bool Near=>task==EyeTask.Selection && method==ConfirmMode.NearPinch;
        bool LeftTurn=>correct%2==0;
        float reachM=.45f;
        double lastHandSample;
        const string GraspScene="Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        int layoutWidth, layoutHeight;
        static readonly Color[] Colors = { Hex(0xff907b), Hex(0x76bbff), Hex(0xffd372) };
        string T(string cn,string en) => ui.T(cn,en);
        string Expected => task == EyeTask.Pursuit ? "1" : (index+1).ToString();
        string TaskName => task == EyeTask.Pursuit ? task + "/" + path : task.ToString();

        void Awake()
        {
            sensor = GetComponent<GazeSensor>();
            if (!sensor.view) sensor.view = Camera.main;
#if UNITY_ANDROID && !UNITY_EDITOR
            sensor.source = GazeSource.OpenXREye;
            task=EyeTask.Selection;
            requestEye=true;
            check=new VrEyeCheck();
#endif
            ui = new EyeLabBoard(transform, sensor.view, i => Switch((EyeTask)i), Toggle, CycleSource,
                CycleMethod, CycleValue, RequestPermission, Calibration, CycleFilter);
            if (SceneUtility.GetBuildIndexByScenePath(GraspScene)>=0)
                ui.AddGraspButton(OpenGrasp);
            defaultSpeed=processing.detector.velocityDegS;
            defaultDispersion=processing.detector.dispersionDeg;
            defaultNoise=processing.filter.noiseDeg;
            profileButton=ui.AddProfile(ToggleProfile);
#if UNITY_ANDROID && !UNITY_EDITOR
            CaptureAnchor(true);
#else
            CaptureAnchor(false);
#endif
            Switch(task);
        }

        void Tune(bool enabled)
        {
            tuned=enabled;
            processing.detector.velocityDegS=enabled?profile.Speed:defaultSpeed;
            processing.detector.dispersionDeg=enabled?profile.Dispersion:defaultDispersion;
            processing.filter.noiseDeg=enabled?profile.Noise:defaultNoise;
            processing.Reset(); displayNext=0;
        }
        void ToggleProfile()
        {
            if(Running) return;
            if(CanRetry) { RetryMissing(); return; }
            if(profile==null || !profile.Ready || profile.Source!=sensor.source)
            { notice=T("先完成九点测试，每个区域都需要稳定样本","Complete all nine regions with stable samples"); return; }
            Tune(!tuned);
            notice=$"I-VT {processing.detector.velocityDegS:F1}°/s    I-DT {processing.detector.dispersionDeg:F2}°    Kalman σ {processing.filter.noiseDeg:F2}°";
        }

        void OpenGrasp()
        {
            if (Running) Finish("scene_change");
            SceneManager.LoadScene(GraspScene);
        }

        // A head-driven menu press is not a request to change the user's forward direction.
        // Capture only on entry, on headset resume, or on explicit recenter.
        internal void CaptureAnchor(bool stereo)
        {
            var head=sensor.view.transform;
            panelAnchor=new Pose(head.position,Quaternion.Euler(0,head.eulerAngles.y,0));
            stereoLayout=stereo;
            if(stereo) ui.EnableFocus(Options,OpenDiagnostics,MoveReference,Nudge);
        }

        // Reserve a small border in both eyes, including asymmetric frusta and eye separation.
        internal static float LimitZoom(Matrix4x4 projection,float halfIpd,float distance)
        {
            if (projection.m00<=0 || projection.m11<=0) return VrZoom;
            float width=(1-Mathf.Abs(projection.m02))/projection.m00;
            float height=(1-Mathf.Abs(projection.m12))/projection.m11;
            return Mathf.Min(VrZoom,Mathf.Min((width*.96f-halfIpd/distance)/.65f,height*.96f/.375f));
        }

        internal void LayoutPanel()
        {
            var camera=sensor.view;
            float distance = distanceIndex==0?1.2f:distanceIndex==1?1.8f:2.4f;
            if(Near && !Checking) distance=reachM;
            panelZoom=stereoLayout ? VrZoom : 1;
            if(stereoLayout && camera.stereoEnabled)
            {
                float halfIpd=camera.stereoSeparation*.5f;
                float left=LimitZoom(camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left),halfIpd,distance);
                float right=LimitZoom(camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right),halfIpd,distance);
                panelZoom=Mathf.Clamp(Mathf.Min(left,right),1,VrZoom);
            }
            ui.Root.localScale=Vector3.one*(.0015f*panelZoom*distance/1.8f);
            if(!stereoLayout)
            {
                float height = Mathf.Max(.9f,1.56f / Mathf.Max(.2f,camera.aspect));
                distance *= .78f * height / Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad / 2) / 1.8f;
            }
            ui.Root.SetPositionAndRotation(panelAnchor.position+panelAnchor.forward*distance,panelAnchor.rotation);
            layoutWidth=Screen.width; layoutHeight=Screen.height;
        }

        public void Switch(EyeTask next)
        {
            if (Running) Finish("interrupted");
            diagnostic=false;
            task=next; index=0; wrong=correct=SelectionCount=0;
            missing.Clear();
            LayoutPanel();
            progress=0; stats=new GazeMeasurement(); LastResult=""; notice="";
            selection.Reset(); processing.Reset(); bciTarget=null;
            if(stereoLayout) ui.MarkTask((int)task);
            else for (int i=0;i<4;i++)
            {
                bool selected = (int)task==i;
                ui.Tabs[i].Tint(selected ? Sea : White);
                ui.Tabs[i].Label.color = selected ? White : Ink;
            }
            PrepareTargets(); displayNext=0;
        }

        void CycleFilter()
        {
            if(Running) Finish("filter_changed");
            processing.filter.mode=(Smoothing)(((int)processing.filter.mode+1)%Enum.GetValues(typeof(Smoothing)).Length);
            Switch(task);
        }
        void CycleSource()
        {
            if (Running) Finish("source_changed");
            if (Checking && check.Failed)
            {
                sensor.source=GazeSource.OpenXREye;
                if(best!=null)
                {
                    check=best;
                    Switch(task);
                    notice=T("已恢复本次佩戴的校正","Restored session calibration");
                    Debug.Log("[EyeLab] use "+best.Metadata);
                    return;
                }
                check.TryRaw();
                Switch(task);
                Debug.Log("[EyeLab] unverified raw eye preview after "+check.Failure);
                return;
            }
            sensor.source=(GazeSource)(((int)sensor.source+1) % (Application.platform == RuntimePlatform.Android ? 2 : 3));
            check=XRSettings.isDeviceActive && sensor.source==GazeSource.OpenXREye ? best??new VrEyeCheck() : null;
            Switch(task);
        }
        void CycleMethod()
        {
            if (Running) Finish("setting_changed");
            if (task==EyeTask.Pursuit) path=(PursuitPath)(((int)path+1)%5);
            else if (task==EyeTask.Selection) method=(ConfirmMode)(((int)method+1)%4);
            else if (task==EyeTask.NinePoints) secondsPerPoint=secondsPerPoint>=3?1:secondsPerPoint+1;
            else shapeSeed=(shapeSeed+1)%9;
            Switch(task);
        }
        void CycleValue()
        {
            if (Running) Finish("setting_changed");
            if(Near) reachM=reachM<.4f?.45f:reachM<.5f?.55f:.35f;
            else if (task==EyeTask.Selection || task==EyeTask.Search)
                dwellSeconds=dwellSeconds<.7f?.8f:dwellSeconds<.9f?1:.5f;
            else if (task==EyeTask.Pursuit) useFast=!useFast;
            else distanceIndex=(distanceIndex+1)%3;
            Switch(task);
        }
        void Calibration()
        {
            if(Running) Finish("calibration");
            if(!stereoLayout && !Checking)
            {
                notice=T("请戴上支持眼动的头显进行校准","Use an eye-tracked headset to calibrate");
                return;
            }
            sensor.source=GazeSource.OpenXREye;
            if((ui.Stage==Phase.Retry || ui.Stage==Phase.Choose) && check?.CanRepeat==true)
            {
                check=check.Repeat();
                readyAt=double.NaN;
                Switch(task);
                return;
            }
            StartAlignment();
        }
        void RequestPermission() { if (Running) Finish("permission"); sensor.RequestAccess(); notice=sensor.Message; }

        void PrepareTargets()
        {
            if(stereoLayout)
            {
                if(Checking || Running) options=false;
                RefreshStage();
                if(ui.Stage!=Phase.Playing && !Checking) return;
            }
            else
            {
                ui.AlignmentLayout(Checking);
                profileButton.Show(!Checking);
            }
            if(Checking)
            {
                if(check.Index==0) readyAt=double.NaN;
                foreach(var target in ui.Targets) target.Show(false);
                if(check.Failed)
                {
                    // Two reference marks for checking the raw signal. No dwell or data collection.
                    for(int i=0;i<2;i++)
                    {
                        var mark=ui.Targets[i];
                        mark.Show(true);
                        mark.Move((stereoLayout?0:-34)+(i==0?-236:236),0);
                        ui.Shape(mark,0,74);
                        mark.Tint(Hex(0x375566));
                        mark.Label.color=White;
                        mark.Label.text="+";
                    }
                    return;
                }
                var dot=ui.Targets[0];
                dot.Show(ui.Stage!=Phase.Waiting);
                dot.Move(check.Point.x,check.Point.y);
                ui.Shape(dot,0,46);
                dot.Tint(Gold);
                dot.Label.color=Ink;
                dot.Label.text="+";
                return;
            }
            for(int i=0;i<9;i++)
            {
                var item=ui.Targets[i];
                item.Show(task!=EyeTask.Pursuit || i==0);
                item.Move((stereoLayout?0:-34)+(i%3-1)*298, -12+(1-i/3)*180);
                int style=0;
                Color tint=Pale;
                float size=76;
                string label="";
                switch(task)
                {
                    case EyeTask.NinePoints:
                        tint=i==index?Gold:Hex(0x375566);
                        size=i==index?51:19;
                        if(i==index) label="+";
                        break;
                    case EyeTask.Pursuit:
                        tint=Gold; size=53; item.Move(stereoLayout?0:-34,-12); break;
                    case EyeTask.Search:
                        int n=(i*5+shapeSeed)%9;
                        tint=Colors[n/3]; style=n%3; size=style==2?57:72;
                        break;
                    case EyeTask.Selection:
                        label=(i+1).ToString();
                        tint= i==index ? Gold : stereoLayout ? Hex(0x27495c) : Pale;
                        break;
                }
                ui.Shape(item,style,size);
                item.Tint(tint);
                item.Label.color=stereoLayout && task==EyeTask.Selection && i!=index?White:Ink;
                item.Label.text=label;
            }
        }

        string SearchName()
        {
            int n=(index*5+shapeSeed)%9;
            string color=n<3?T("珊瑚红","coral"):n<6?T("蓝色","blue"):T("黄色","yellow");
            return color+(n%3==0?T("圆形"," circle"):n%3==1?T("方块"," square"):T("菱形"," diamond"));
        }

        public void Toggle()
        {
            if(Running) { Finish("stopped"); return; }
            Begin(false);
        }

        public void RetryMissing()
        {
            if(CanRetry) Begin(true);
        }

        void Begin(bool retry)
        {
            if(Checking || diagnostic) return;
            if (frame.Source!=sensor.source)
            {
                Tune(false); profile=null; missing.Clear();
                frame=sensor.Sample();
            }
            if (!frame.Valid && sensor.source==GazeSource.OpenXREye)
            { notice=T("请先授权并等到眼动追踪有效","Enable eye access and wait for a tracked pose"); return; }
            started=region=GazeSensor.Now; firstSeen=double.NaN;
            index=wrong=correct=SelectionCount=0; previousHit=bciTarget=null; progress=0;
            string plan="";
            if(task==EyeTask.NinePoints)
            {
                // Retests are separate trials. Never carry over profile samples or fill the old file.
                Tune(false); profile=new GazeProfile();
                planned=retry?missing.ToArray():AllPoints;
                pointOrdinal=0; index=planned[0]-1;
                missing.Clear(); missing.AddRange(planned);
                plan=$";planned_ids={string.Join("|",planned)};retry_of={(retry?Path.GetFileName(LastFile):"")}"+
                    $";settle_s={GazeLog.Number(SettleSeconds)};point_s={GazeLog.Number(secondsPerPoint)}";
            }
            if (task==EyeTask.Search) { shapeSeed=UnityEngine.Random.Range(0,9); index=UnityEngine.Random.Range(0,9); }
            if (task==EyeTask.Pursuit) pathSeed=UnityEngine.Random.Range(0,10000);
            stats=new GazeMeasurement(); nine=new GazeMeasurement(); selection.Reset(); processing.Reset(); heat.Clear();
            LastResult=""; notice=""; log=new GazeLog("EyeLab"); LastFile=log.FilePath;
            Running=true; displayNext=0; PrepareTargets();
            Debug.Log($"[EyeLab] trial {TaskName} source={frame.Source} valid={frame.Valid}"+check?.Metadata);
            log.Write(frame,TaskName,"begin",expected: Expected,
                result:$"mode={(task==EyeTask.Selection?method:ConfirmMode.Dwell)};dwell_s={GazeLog.Number(dwellSeconds)};layout={shapeSeed};fast={useFast};path_seed={pathSeed};board_m={GazeLog.Number(Vector3.Distance(sensor.view.transform.position,ui.Root.position))};panel_zoom={GazeLog.Number(panelZoom)};filter={processing.filter.mode};ivt_deg_s={GazeLog.Number(processing.detector.velocityDegS)};idt_deg={GazeLog.Number(processing.detector.dispersionDeg)};min_s={GazeLog.Number(processing.detector.minSeconds)};lock_s={GazeLog.Number(processing.lockSeconds)}"+
                    plan+sensor.TrialMetadata()+(check?.Metadata??";app_calibration=none"));
            if(tuned) log.Write(frame,TaskName,"profile",result:profile.Description);
        }

        // Main-thread API. A confirmation is single-use and bound to the current fixation.
        public bool SubmitBciConfirmation(string targetId, double monotonicSeconds)
        {
            double age=GazeSensor.Now-monotonicSeconds;
            if (!Running || method!=ConfirmMode.BCI || task!=EyeTask.Selection || !frame.Valid ||
                string.IsNullOrEmpty(targetId) || targetId!=selection.Target || !(age>=0 && age<=.15) ||
                monotonicSeconds<selection.Entered || monotonicSeconds<=bciTime) return false;
            bciTarget=targetId; bciTime=monotonicSeconds;
            return true;
        }

        static bool Trigger(XRNode side)
        {
            var controller=InputDevices.GetDeviceAtXRNode(side);
            return (controller.TryGetFeatureValue(CommonUsages.triggerButton,out bool down) && down) ||
                (controller.TryGetFeatureValue(CommonUsages.trigger,out float amount) && amount>.75f);
        }

        internal bool HandleVrMenu(Item head, Item eyes, bool click, double now, bool pinchOnly=false)
        {
            // Looking away from a trial must never select a menu by accident.
            Item item=head?.Press!=null ? head : null;
            if (Checking && item!=ui.Permission && item!=ui.Calibration && item!=ui.Source && !(check.Failed && item==ui.More)) item=null;
            if (Checking && item==ui.Source && check.Index>0 && !check.Failed && frame.Valid) item=null;
            if (Running && !click && item!=ui.Start) item=null;
            if (!Running && !Checking && check?.RawTrial!=true && item==null && eyes!=null &&
                (eyes==ui.Start || Array.IndexOf(ui.Tabs,eyes)>=0)) item=eyes;
            if(stereoLayout && item!=null && !item.Image.gameObject.activeSelf) item=null;
            // Calibration and trim require a fresh controller press; dwell and hand noise cannot write them.
            if(stereoLayout && item!=null && (!click || pinchOnly) &&
                (item==ui.Calibration || ui.Stage==Phase.Retry && item==ui.More ||
                 ui.Stage==Phase.Diagnostics && item!=ui.More || item==profileButton && CanRetry)) item=null;
            bool fire=menuHold.Step(item,item==head,now,click && item==head);
            ui.MenuProgress(item,menuHold.Progress);
            if (!fire) return false;
            Debug.Log("[EyeLab] menu "+item.Label.text+" via "+(click && item==head?"press":item==head?"head dwell":"eye dwell"));
            item.Press();
            return true;
        }

        void Update()
        {
            var next=sensor.Sample();
            if (Running && next.Source!=frame.Source) Finish("source_changed");
            if(profile!=null && next.Source!=frame.Source) { Tune(false); profile=null; missing.Clear(); }
            frame=next;
            if(frame.Valid) noSignalSince=double.NaN;
            else if(double.IsNaN(noSignalSince)) noSignalSince=frame.Time;
            bool vr=XRSettings.isDeviceActive;
            if (frame.Status!=deviceStatus)
            {
                deviceStatus=frame.Status;
                Debug.Log($"[EyeLab] {deviceStatus} XR={vr} extension={sensor.EyeExtension} device={sensor.HasEyeDevice} head={frame.HeadTracked} eyePermission={sensor.CanReadEye}");
            }
            if (paused || (!Application.isFocused && !Application.isEditor)) return;
            if (vr && sensor.HasHead && !centered)
            {
                CaptureAnchor(true);
                LayoutPanel();
                centered=true;
                Debug.Log($"[EyeLab] VR panel zoom={panelZoom:F2} yaw={panelAnchor.rotation.eulerAngles.y:F1}");
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (requestEye && vr && centered)
            {
                requestEye=false;
                if (!sensor.CanReadEye) UnityEngine.Android.Permission.RequestUserPermission(GazeSensor.EyePermission);
            }
#endif
            if (!vr && (layoutWidth!=Screen.width || layoutHeight!=Screen.height)) LayoutPanel();
            if(StudyUpdate()) return;
            if(Input.GetKeyDown(KeyCode.R))
            {
                if(Running) Finish("recenter");
                CaptureAnchor(vr);
                LayoutPanel();
            }
            if(Input.GetKeyDown(KeyCode.Space)) Toggle();
            bool pinch=sensor.ReadPinch();
            bool trigger=Trigger(XRNode.LeftHand) || Trigger(XRNode.RightHand);
            bool triggerPress=trigger && !triggerDown;
            bool click=vr?triggerPress || pinch:Input.GetMouseButtonDown(0);
            triggerDown=trigger;
            var pointer=vr?new Ray(frame.Head.position,frame.Head.rotation*Vector3.forward):
                sensor.view.ScreenPointToRay(Input.mousePosition);
            if (Running && task==EyeTask.Pursuit) MoveBall((float)(frame.Time-started));
            RefreshStage();
            Physics.SyncTransforms();
            var menu=vr && !frame.HeadTracked ? null : ui.Hit(pointer);
            processing.Process(frame,ActiveMapping);
            var hover=frame.Valid?ui.Hit(processing.Interaction):null;
            hoverId=hover?.Id;
            var point=frame.Valid?ui.Intersection(processing.Interaction):null;
            processing.RawTarget=frame.Valid?ui.Hit(frame.Ray)?.Id:null;
            processing.RawPoint=frame.Valid?ui.Intersection(frame.Ray):null;
            processing.Resolve(frame,hoverId);
            // A displaced cursor is a distracting second target during collection.
            bool headOnly=stereoLayout && frame.Source==GazeSource.HeadDirection;
            bool showHead=vr && frame.HeadTracked && ui.Stage!=Phase.Sampling &&
                (!Running || menu==ui.Start || headOnly);
            bool showGaze=diagnostic || !stereoLayout || Running && task!=EyeTask.NinePoints;
            if(stereoLayout && Running && check?.RawTrial==true)
            {
                ui.RawEye(showGaze?processing.RawPoint:null);
                ui.Cursor(null,showHead?ui.Intersection(pointer):null,menu??hover);
            }
            else if(stereoLayout && (diagnostic || ui.Stage==Phase.Retry))
                DrawComparison(frame,point,processing.RawPoint,showHead?ui.Intersection(pointer):null,menu);
            else ui.Cursor(Checking?(check.Failed?point:null):showGaze && !headOnly?point:null,
                showHead?ui.Intersection(pointer):null,
                menu?.Press!=null ? menu : Checking || !showGaze ? null : hover);
            ui.Finger(!Checking && Near && (!stereoLayout || Running)?(LeftTurn?sensor.LeftPoint:sensor.RightPoint):null);
            if (vr)
            {
                if (HandleVrMenu(menu,hover,click,frame.Time,pinch && !triggerPress)) return;
            }
            else if (click && menu?.Press!=null) { menu.Press(); return; }
            if (Checking)
            {
                if(!frame.Valid || menu?.Press!=null || ui.Stage==Phase.Waiting)
                {
                    check.Interrupt();
                    if(check.Index==0) readyAt=double.NaN;
                }
                else if(double.IsNaN(readyAt)) readyAt=frame.Time+2;
                else if (frame.Time>=readyAt && check.Observe(frame,ui.Targets[0].Transform.position))
                {
                    Debug.Log("[EyeLab] sample "+check.PointDetails);
                    Debug.Log("[EyeLab] calibration "+check.Index+"/17 failed="+check.Failed+" reason="+check.Failure+
                        (check.Measured ? $" raw={check.RawMean:F2} candidate={check.CandidateMean:F2} candidateMax={check.CandidateWorst:F2} applied={check.Mean:F2} max={check.Worst:F2} rawVertical={check.Vertical:F2} correctedVertical={check.CorrectedVertical:F2} strict={check.Strict} training={check.TrainingOnly} retryId={check.RetryIndex+1}" : check.FitDetails));
                    if (!Checking) AcceptCalibration();
                    PrepareTargets();
                    displayNext=0;
                }
            }
            if (Running) Tick(hover?.Id,point,pinch);
            if (frame.Time>=displayNext) { Display(); displayNext=frame.Time+.1; }
        }

        internal void DrawComparison(GazeFrame sample,Vector3? adjusted,Vector3? raw,Vector3? head,Item menu)
        {
            bool live=sample.Valid && sample.HeadTracked && sample.Source==GazeSource.OpenXREye;
            ui.RawEye(live && (diagnostic || best==null)?raw:null);
            if(diagnostic && head.HasValue &&
                (head.Value-ui.Reference).sqrMagnitude<Mathf.Pow(30*ui.Root.lossyScale.x,2)) head=null;
            ui.Cursor(live && ActiveMapping!=null?adjusted:null,head,menu);
        }

        void MoveBall(float elapsed)
        {
            float t = elapsed * (useFast?1.65f:1f);
            // Seeded, smooth changes of pace. The seed and each realized target position are logged.
            float f=path==PursuitPath.VariableSpeed?t+1.35f*(Mathf.PerlinNoise(pathSeed,.72f*t)-.5f):t;
            float x=path==PursuitPath.Vertical?0:315*Mathf.Sin(f);
            float y=path==PursuitPath.Horizontal?0:161*(path==PursuitPath.Circle?Mathf.Cos(f):
                Mathf.Sin(f*(path==PursuitPath.FigureEight?2:1)));
            if(path==PursuitPath.Circle) x=161*Mathf.Sin(f);
            if(path==PursuitPath.VariableSpeed) y=160*Mathf.Sin(.77f*t+Mathf.PerlinNoise(pathSeed+2,.68f*t));
            ui.Targets[0].Move(stereoLayout?x:x-34,y-12);
        }

        void Tick(string hit,Vector3? point,bool pinch)
        {
            double now=frame.Time, dt=now-region;
            if (dt<0) return;
            Vector3 stimulus=ui.Targets[task==EyeTask.Pursuit?0:index].Transform.position;
            bool search=task==EyeTask.Search, select=task==EyeTask.Selection;
            bool simulated=frame.Source==GazeSource.SimulatedMouse && Input.GetMouseButtonDown(0);
            string side=null,handSource=null;
            if(select && (Near || method==ConfirmMode.Pinch))
            {
                bool mock=frame.Source==GazeSource.SimulatedMouse;
                bool l=mock?simulated:sensor.LeftPinched, r=mock?Input.GetMouseButtonDown(1):sensor.RightPinched;
                side=l==r?null:l?"Left":"Right"; handSource=mock?"MOUSE_PROXY":"XR_HANDS";
                pinch=l!=r;
                if(!mock && now-lastHandSample>=.016)
                {
                    if(sensor.LeftPoint.HasValue) log.Write(frame,TaskName,"pinch_point",point:sensor.LeftPoint,hand:"Left",handSource:handSource);
                    if(sensor.RightPoint.HasValue) log.Write(frame,TaskName,"pinch_point",point:sensor.RightPoint,hand:"Right",handSource:handSource);
                    lastHandSample=now;
                }
                if(Near && (l||r))
                {
                    var mid=mock?processing.RawPoint:l?sensor.LeftPoint:sensor.RightPoint;
                    var reason=NearPinchGate.Check(Expected,processing.LockedTarget,processing.RawTarget,stimulus,LeftTurn,l,r,mid);
                    log.Write(frame,TaskName,"near_attempt",hit,mid,selection.Seconds,Expected,stimulus,
                        offset:mid.HasValue?Vector3.Distance(mid.Value,stimulus):double.NaN,
                        hand:side,handSource:handSource,result:reason);
                    pinch=reason=="aligned";
                    if(!pinch) { wrong++; notice=T("未确认  ","Rejected  ")+reason; }
                }
            }
            bool confirm=method==ConfirmMode.Pinch || Near?pinch:
                method==ConfirmMode.BCI && bciTarget!=null && hit==bciTarget && now-bciTime<=.15;
            bciTarget=null;
            bool fired=(search||select) && selection.Step(frame,hit,search?ConfirmMode.Dwell:method,dwellSeconds,confirm);
            double angle=double.NaN,offset=double.NaN;
            if(task!=EyeTask.NinePoints || dt>=SettleSeconds)
                stats.Observe(frame,stimulus,ui.Root,task==EyeTask.Pursuit,out angle,out offset);
            if(task==EyeTask.NinePoints && dt>=SettleSeconds)
            {
                if(stats.Valid==1 && !double.IsNaN(angle)) missing.Remove(index+1);
                nine.Observe(frame,stimulus,ui.Root,false,out _,out _);
                profile.Observe(frame,index,angle);
            }
            heat.Push(now,processing.RawPoint);
            log.Write(frame,TaskName,"sample",hit,point,selection.Seconds,Expected,stimulus,angle,offset,processing:processing);
            if (search || select)
            {
                if(frame.Valid && hit!=previousHit)
                {
                    if(hit!=null)
                    {
                        if(hit==Expected && double.IsNaN(firstSeen)) firstSeen=now-region;
                        if(hit!=Expected && search) wrong++;
                        log.Write(frame,TaskName,"enter",hit,point,expected:Expected,result:"elapsed_s="+GazeLog.Number(now-region));
                    }
                    previousHit=hit;
                }
                progress=(float)(selection.Seconds/dwellSeconds);
                if (!fired) return;
                SelectionCount++;
                if(hit==Expected) correct++; else if(select) wrong++;
                var used=search?ConfirmMode.Dwell:method;
                log.Write(frame,TaskName,"select",hit,point,selection.Seconds,Expected,stimulus,hand:side,handSource:handSource,
                    result:$"via={(used==ConfirmMode.Pinch && simulated?"SimulatedClick":used.ToString())};correct={hit==Expected};first_seen_s={GazeLog.Number(firstSeen)};elapsed_s={GazeLog.Number(now-region)}");
                Selected?.Invoke(hit,used,frame.Source);
                if (hit!=Expected) { notice=T("请再试一次","Try the highlighted target"); return; }
                if(search || correct>=9) { Finish("complete"); return; }
                index=(index+5)%9; region=now; firstSeen=double.NaN; previousHit=null;
                PrepareTargets(); notice=T("已确认目标 ","Confirmed ")+hit;
                return;
            }
            if(task==EyeTask.Pursuit)
            {
                progress=(float)(dt/pursuitSeconds);
                if(dt>=pursuitSeconds) Finish("complete");
                return;
            }
            progress=(float)((pointOrdinal+dt/secondsPerPoint)/planned.Length);
            if(dt<secondsPerPoint) return;
            log.Write(frame,TaskName,"region",expected:Expected,stimulus:stimulus,result:stats.Report(false)+";"+profile.RegionDescription(index));
            if(pointOrdinal+1==planned.Length) { Finish("complete"); return; }
            index=planned[++pointOrdinal]-1; region=now; stats=new GazeMeasurement(); PrepareTargets();
        }

        void Finish(string reason)
        {
            if(!Running) return;
            Running=false;
            string metrics=task==EyeTask.Search || task==EyeTask.Selection?
                $"first_seen_s={GazeLog.Number(firstSeen)};wrong={wrong};correct={correct};confirmed={SelectionCount}" :
                task==EyeTask.NinePoints?nine.Report(false):stats.Report(true);
            string coverage=$"{planned.Length-missing.Count}/{planned.Length}";
            if(task==EyeTask.NinePoints)
                metrics+=$";coverage={coverage};missing_ids={string.Join("|",missing)};mean_weight=frame";
            LastResult=reason+";"+metrics;
            if(task==EyeTask.NinePoints && reason=="complete" && planned==AllPoints)
            {
                bool ready=profile.Freeze();
                log.Write(frame,TaskName,ready?"profile_ready":"profile_rejected",result:profile.Description);
            }
            heat.Export(log,frame,TaskName);
            log.Write(frame,TaskName,"end",result:LastResult+";duration_s="+GazeLog.Number(frame.Time-started));
            log.Dispose(); notice=log.Error??T("记录已保存至 EyeLab 文件夹","CSV saved in EyeLab folder");
            if(log.Error==null && task==EyeTask.NinePoints)
            {
                stats=nine;
                notice=reason=="complete"?T("已保存  ","Saved  "):T("已中止并保存  ","Interrupted, saved  ");
                notice+=T("覆盖 ","Coverage ")+coverage;
                if(missing.Count>0)
                    notice+=T("    缺测 ","    Missing ")+string.Join(", ",missing);
                else
                    notice+=T("    逐帧均误差 ","    Frame mean ")+nine.MeanAngle.ToString("0.00")+"°";
                if(profile.Rejection!=null && missing.Count==0)
                    notice+=T("    样本质量不足，保留默认阈值","    Insufficient quality, using defaults");
                if(missing.Count==0 && !double.IsNaN(nine.EyeInHeadMotion))
                    notice+=T("    头动 ","    Head ")+nine.HeadMotion.ToString("0.0")+"°"+
                        T("    眼相对头 ","    Eye in head ")+nine.EyeInHeadMotion.ToString("0.0")+"°";
            }
            if(reason=="complete") progress=1;
            log=null; displayNext=0; selection.Reset(); RefreshStage();
        }

        bool options, permissionLayout;
        double noSignalSince=double.NaN;
        void Options()
        {
            if(diagnostic) { diagnostic=false; RefreshStage(); return; }
            if(ui.Stage==Phase.Retry) { StartAlignment(); return; }
            options=ui.Stage==Phase.Choose;
            LastResult="";
            notice="";
            RefreshStage();
        }

        void RefreshStage()
        {
            if(!stereoLayout) return;
            bool missing=!sensor.CanReadEye;
            bool waiting=missing || !frame.Valid && (ui.Stage!=Phase.Sampling || frame.Time-noSignalSince>.7);
            Phase next=Checking ? check.Failed?Phase.Retry:waiting?Phase.Waiting:Phase.Sampling :
                Running?Phase.Playing:diagnostic?Phase.Diagnostics:options?Phase.Settings:LastResult.Length>0?Phase.Result:Phase.Choose;
            if(next!=ui.Stage || next==Phase.Waiting && permissionLayout!=missing)
            {
                permissionLayout=missing;
                ui.Layout(next,profileButton,missing,check?.CanRepeat==true,
                    next==Phase.Retry?best!=null:check!=null && !check.RawTrial && sensor.source==GazeSource.OpenXREye);
                if(next==Phase.Choose) ui.MarkTask((int)task);
                displayNext=0;
            }
        }

        internal void DisplayDiagnostics(GazeFrame sample,Ray interaction)
        {
            ui.Title.text=T("青点  原始视线     白圈  当前视线     十字  目标","Aqua: raw     White: adjusted     Cross: target");
            var trim=check.Trim;
            ui.State.text=T("水平  ","Horizontal  ")+$"{trim.x:+0.00;-0.00;0.00}°     "+
                T("垂直  ","Vertical  ")+$"{trim.y:+0.00;-0.00;0.00}°     "+T("每次 0.25°","0.25° per press");
            ui.Hint.text=T("黄点对准按钮按扳机    右、上为正    本次佩戴有效","Aim yellow dot and press trigger. Right/up positive. Session only.");
            if(!sample.Valid || !sample.HeadTracked || sample.Source!=GazeSource.OpenXREye)
            {
                ui.Notice.text=T("等待真实眼动信号","Waiting for eye tracking");
                return;
            }
            var inverse=Quaternion.Inverse(sample.Head.rotation);
            var goal=VrEyeCheck.Angles(inverse*(ui.Reference-sample.Ray.origin));
            var before=VrEyeCheck.Angles(inverse*sample.Ray.direction)-goal;
            var after=VrEyeCheck.Angles(inverse*interaction.direction)-goal;
            string Pair(Vector2 a)=>$"{a.x:+0.0;-0.0;0.0}° / {a.y:+0.0;-0.0;0.0}°";
            ui.Notice.text=T("相对十字（水平 / 垂直）   原始 ","X / Y vs cross    Raw ")+Pair(before)+
                T("     当前 ","     Now ")+Pair(after);
            if(sample.Time>=nextDiagnostic)
            {
                nextDiagnostic=sample.Time+1;
                Debug.Log($"[EyeLab] live OpenXR mark={mark} rawXY={before:F2} adjustedXY={after:F2} trim={trim:F2}");
            }
        }

        void DisplayFocus(bool raw,bool headOnly)
        {
            bool training=check?.TrainingOnly==true || check?.Trimmed==true;
            if(training && frame.Valid) ui.State.text=T("眼动 · 仅训练","GAZE · TRAINING ONLY");
            ui.State.color=raw || headOnly || training || !frame.Valid ? Gold : Hex(0x69ddcc);
            if((ui.Stage==Phase.Retry || ui.Stage==Phase.Choose) && check?.CanRepeat==true)
                ui.Calibration.Label.text=check.RetryIndex<0?T("五点复验","Verify 5 points"):
                    (check.RetryIndex<12?T("补采校准点 ","Retry fit "):T("补采验证点 ","Retry test "))+(check.RetryIndex%12+1);
            ui.Notice.text="";
            string menu=T("黄点对准按钮停留 1.2 秒，或按扳机","Hold the yellow dot for 1.2 s or press trigger");
            string start=raw?T("开始原始眼动","Start raw gaze"):headOnly?T("开始头向预览","Start head only"):T("开始记录","Start");
            ui.Source.Label.text=headOnly?T("切回眼动","Use eye tracking"):T("头向预览","Head only");
            switch(ui.Stage)
            {
                case Phase.Waiting:
                    ui.Title.text=sensor.CanReadEye?T("等待眼动信号","Waiting for eyes"):T("需要眼动权限","Eye access needed");
                    ui.Hint.text=sensor.CanReadEye?T("重新校准请按扳机","Press trigger to restart"):menu;
                    ui.Notice.text=sensor.CanReadEye?T("信号恢复后自动继续","Resumes automatically"):"";
                    break;
                case Phase.Sampling:
                    ui.Title.text=(check.SinglePoint?T("单点补采   ","Retake   "):check.Rechecking?T("复验   ","Recheck   "):check.Validating?T("验证   ","Verify   "):T("校准   ","Calibrate   "))+
                        (check.Validating?(check.Index-11)+" / 5":(check.Index+1)+" / 12");
                    ui.Hint.text=!frame.Valid && frame.Time-noSignalSince>.4?T("等待眼动信号","Waiting for eyes"):
                        check.Unstable?T("请保持头部稳定，注视十字中心","Hold still and look at the cross"):
                        T("只用眼睛跟随十字","Follow the cross with your eyes");
                    ui.Progress.rectTransform.sizeDelta=new Vector2(360*check.Progress,4);
                    break;
                case Phase.Retry:
                    ui.Title.text=best!=null?T("本次未通过，已沿用上次校正","Previous result remains active"):T("校准未通过","Please recalibrate");
                    ui.Notice.text=check.Measured?
                        T("未采用的结果   平均 ","Rejected result   Mean ")+check.CandidateMean.ToString("F2")+"°     "+
                        T("最大 ","Max ")+check.CandidateWorst.ToString("F2")+"°":
                        check.Failure=="coverage"?T("视线移动范围不足","Insufficient eye movement"):
                        check.Failure=="transform"?T("所需校正幅度过大","Correction outside limits"):
                        T("采样点偏差过大   ","Large error at point   ")+check.Failure.Substring(9);
                    ui.Source.Label.text=best!=null?T("继续训练","Continue"):T("试用原始眼动","Try raw gaze");
                    ui.Hint.text=best!=null?T("白圈沿用上次校正，重采请对准按钮按扳机","White ring uses prior result. Press trigger to retry."):
                        T("青点为原始视线，重采请对准按钮按扳机","Aqua is raw gaze. Press trigger to retry.");
                    break;
                case Phase.Choose:
                    ui.Title.text=T("选择训练","Choose a task");
                    ui.Start.Label.text=start;
                    ui.Hint.text=check?.CanRepeat==true?T("黄点停留可选择任务，补采和复验仅按扳机触发","Dwell to select. Retakes require the trigger."):menu;
                    ui.Notice.text=check?.Trimmed==true?T("手动微调已生效 · 仅训练，未重新验证","Manual trim active. Training only."):
                        notice.Length>0?notice:raw?T("眼动未校准，青点仅显示原始视线","Uncalibrated. Aqua indicates raw gaze."):
                        training?T("仅训练   平均 ","Training   Mean ")+check.Mean.ToString("F2")+"°   "+T("最大 ","Max ")+check.Worst.ToString("F2")+"°":
                        ui.Method.Label.text;
                    break;
                case Phase.Diagnostics:
                    DisplayDiagnostics(frame,processing.Interaction);
                    break;
                case Phase.Settings:
                    ui.Title.text=T("任务设置","Task settings");
                    ui.Hint.text=T("黄点停留选择，重新校准请按扳机","Dwell to select. Recalibration requires trigger.");
                    ui.Notice.text=notice.Length>0?notice:check?.Correcting==true?
                        T("微调前验证 · 垂直偏差（下偏为负）   ","Before trim · vertical error (negative = down)   ")+
                        $"{check.Vertical:F2}° → {check.CorrectedVertical:F2}°":"";
                    break;
                case Phase.Playing:
                    if(headOnly) ui.Hint.text=task==EyeTask.NinePoints || task==EyeTask.Pursuit?
                        T("转头对准亮点，当前只记录头部朝向","Follow the dot with your head. Head only."):
                        method==ConfirmMode.Dwell || task==EyeTask.Search?T("转头对准目标后保持不动","Aim with your head and hold"):ui.Hint.text;
                    if(!frame.Valid) ui.Hint.text=T("追踪中断，请保持头部稳定","Tracking lost");
                    ui.Notice.text=log?.Error??"";
                    if(notice.Length>0 && frame.Valid && (task==EyeTask.Selection || task==EyeTask.Search)) ui.Hint.text=notice;
                    break;
                case Phase.Result:
                    ui.Title.text=LastResult.StartsWith("complete")?T("训练完成","Complete"):T("训练结束","Session ended");
                    ui.Start.Label.text=T("再来一次","Repeat");
                    ui.Hint.text=notice;
                    ui.Notice.text=task==EyeTask.Search || task==EyeTask.Selection?
                        T("正确  ","Correct  ")+correct+T("     错误  ","     Errors  ")+wrong:
                        stats.Valid>0?T("平均角误差  ","Mean error  ")+stats.MeanAngle.ToString("F2")+"°":T("无有效样本","No valid samples");
                    break;
            }
        }

        void Display()
        {
            var s=frame.Source;
            profileButton.Label.text=CanRetry?T("补测缺失点","Retry missing"):tuned?T("个体阈值 ✓","Personalized"):
                profile!=null && profile.Ready?T("应用个体阈值","Use profile"):T("默认阈值","Defaults");
            bool headOnly=s==GazeSource.HeadDirection;
            bool raw=s==GazeSource.OpenXREye && check?.RawTrial==true;
            ui.State.text=!frame.Valid?T("暂无信号","NO SIGNAL"):
                headOnly?T("仅头部朝向","HEAD ONLY"):raw?T("眼动未校准","RAW EYE"):
                s==GazeSource.OpenXREye?T("眼动有效","EYE LIVE"):T("鼠标模拟","MOUSE");
            ui.State.color=frame.Valid && !headOnly && !raw?Sea:Hex(0xbc5524);
            ui.Filter.Label.text=T("滤波  ","Filter  ")+processing.filter.mode;
            ui.Device.text = s==GazeSource.OpenXREye ?
                $"OpenXR  {(sensor.EyeExtension?"ON":"OFF")}\n{frame.Status}" :
                s==GazeSource.SimulatedMouse ? T(frame.Valid?"鼠标模拟":"请移入鼠标",frame.Status) : T(sensor.HasHead?"头部朝向":"相机朝向",frame.Status);
            ui.Source.Label.text=s==GazeSource.OpenXREye?T("真实眼动","OpenXR eye"):
                s==GazeSource.HeadDirection?T("头部朝向","Head direction"):T("鼠标模拟","Mouse simulation");
            ui.Start.Label.text=Running?T("结束并保存","Stop & save"):T("开始记录","Start");
            ui.Method.Label.text=task==EyeTask.NinePoints?T("每点 ","Per point ")+secondsPerPoint+" s":
                task==EyeTask.Pursuit?path.ToString():task==EyeTask.Search?T("更换布局","Change layout"):
                Near?T("近场双手交替","Near pinch"):method==ConfirmMode.Dwell?T("注视停留","Dwell"):method==ConfirmMode.Pinch?T("注视 + 捏合","Gaze + pinch"):"Gaze + BCI";
            ui.Value.Label.text=task==EyeTask.NinePoints?T("面板距离  ","Distance  ")+Vector3.Distance(sensor.view.transform.position,ui.Root.position).ToString("0.00")+" m":
                Near?T("面板距离 ","Distance ")+Vector3.Distance(sensor.view.transform.position,ui.Root.position).ToString("0.00")+" m":
                task==EyeTask.Pursuit?(useFast?T("快速","Fast"):T("标准速度","Normal")):
                T("停留 ","Dwell ")+Mathf.RoundToInt(dwellSeconds*1000)+" ms";
            ui.Title.text=task==EyeTask.NinePoints && Running && planned.Length<9?
                T("补测目标 ","Retest point ")+Expected+$"    {pointOrdinal+1} / {planned.Length}":
                task==EyeTask.NinePoints?T("注视亮点","Look at the light")+$"    {index+1} / 9":
                task==EyeTask.Pursuit?T("跟随移动光点","Follow the moving dot"):
                task==EyeTask.Search?T("寻找","Find ")+SearchName():T("选择高亮数字  ","Select number  ")+Expected;
            ui.Hint.text=task==EyeTask.NinePoints?T("测量原始视线。头部保持稳定，只移动眼睛。","Raw accuracy. Keep your head still and move only your eyes."):
                task==EyeTask.Pursuit?T("保持头部稳定，连续跟随目标。","Keep your head steady and follow the dot."):
                task==EyeTask.Search || method==ConfirmMode.Dwell?T("持续注视目标以确认","Hold gaze on the target to confirm"):
                Near?T("先注视锁定，再用","Lock first, then use ")+(s==GazeSource.SimulatedMouse?
                    (LeftTurn?T("鼠标左键","left click"):T("鼠标右键","right click")):
                    (LeftTurn?T("左手靠近亮点捏合","left pinch at dot"):T("右手靠近亮点捏合","right pinch at dot"))):
                method==ConfirmMode.BCI?T("等待外部 BCI 确认信号","Waiting for external BCI confirmation"):
                s==GazeSource.SimulatedMouse?T("鼠标单击模拟捏合","Click to simulate pinch"):T("张开拇指与食指，再捏合确认","Open thumb and index, then pinch");
            if(stereoLayout) { DisplayFocus(raw,headOnly); return; }
            string N(double d,string suffix) => double.IsNaN(d)?"—":d.ToString("0.0")+suffix;
            string lines=T("当前注视   ","Looking at   ")+(hoverId??"—")+"\n"+T("有效率   ","Valid   ")+(stats.Total==0?"—":N(stats.ValidFraction*100,"%"));
            if(task==EyeTask.Selection || task==EyeTask.Search)
                lines+="\n"+T("停留   ","Dwell   ")+N(selection.Seconds*1000," ms")+"\n"+T("错误   ","Errors   ")+wrong+"\n"+T("正确   ","Correct   ")+correct;
            else
                lines+="\n"+T("角误差   ","Error   ")+N(stats.MeanAngle,"°")+"\n"+T("偏移   ","Offset   ")+N(stats.MeanOffset*1000," mm")+"\n"+T("离散度   ","Spread   ")+N(stats.Spread,"°");
            var d=processing.detector;
            ui.Values.text=lines+"\n"+T("角速度   ","Speed   ")+N(d.WorldSpeed,"°/s")+"\n"+
                $"I-VT {(d.Ivt?"●":"–")}   I-DT {(d.Idt?"●":"–")}   "+(processing.LockedTarget!=null?T("锁定","Lock"):"")+
                "\n"+T("逐帧 RMS   ","Frame RMS   ")+N(stats.RmsStep,"°");
            ui.Progress.rectTransform.sizeDelta=new Vector2(880*Mathf.Clamp01(progress),8);
            ui.Notice.text=log?.Error??(notice.Length>0?notice:Running?T("正在本地记录","Recording locally"):T("预览中，点击开始后记录","Preview • press Start to record"));
            ui.Help.text=XRSettings.isDeviceActive?T("黄点对准按钮停留 1.2 秒，或按扳机","Aim yellow dot for 1.2 s or press trigger"):T("空格 开始 / 保存     R 面板回正","Space  Start / stop     R  Recenter");
            if (Checking)
            {
                ui.Title.text=check.Failed ? T("眼动校准未通过","Calibration failed") :
                    check.Validating ? T("独立验证  ","Verify  ")+(check.Index-11)+" / 5" :
                    T("视线校准  ","Calibrate  ")+(check.Index+1)+" / 12";
                ui.Hint.text=!sensor.CanReadEye ? T("请允许眼动权限，可用黄点选择左侧权限按钮","Allow eye access. Use the yellow dot.") :
                    !frame.Valid ? T("等待真实眼动信号，请戴稳头显并确认眼动已开启","Waiting for eyes. Check headset fit and eye tracking.") :
                    frame.Time<readyAt ? T("请看第一个十字，准备倒计时  ","Look at the first cross. Starting in  ")+Mathf.CeilToInt((float)(readyAt-frame.Time)) :
                    check.Unstable ? T("视线不稳定，请看亮点中心并保持头部稳定","Keep head still and look at the center of the dot") :
                    T("头部保持稳定，用眼睛看十字，亮点会自动移动","Keep head still. Follow each cross with your eyes.");
                ui.Progress.rectTransform.sizeDelta=new Vector2(880*check.Progress,8);
                ui.Notice.text=check.Failed ? (check.Measured ? T("验证误差过大，本次校正未启用","Validation failed. No correction applied.") :
                    T("采样无法拟合，请戴稳头显并用眼睛跟随亮点","Poor fit. Adjust headset and track dots with your eyes.")) :
                    T("应用内校准，无需点击。黄点只用于操作菜单。","No click needed. Yellow dot controls menus.");
                ui.Values.text=check.Measured ? T("原始平均误差","Raw mean")+$"  {check.RawMean:F2}°\n"+
                    T("最大误差","Max error")+$"  {check.Worst:F2}°" :
                    T("仅对本次佩戴生效\n不会更改系统设置\n\n请注视橙色十字\n无需追赶黄色指针",
                    "Session only\nNo system changes\n\nFollow the cross,\nnot the pointer");
                if(check.Failed)
                {
                    ui.Summary.text=check.Measured ? T("原始平均误差 ","Raw mean ")+check.RawMean.ToString("F2")+"°" : "";
                    ui.Values.text=T("黄点选择重新校准，\n或试用原始眼动。\n\n原始眼动可能有偏差。\n\n白圈跟随眼睛，\n黄点用于菜单。",
                        "Retry to calibrate.\n\nRaw eye may be offset.\n\nWhite ring = gaze\nYellow dot = menu");
                    ui.Hint.text=frame.Valid?T("头部保持不动，左右看两个十字，观察白圈是否移动","Keep still. Look between crosses and check the white ring."):
                        T("当前无眼动信号，白圈会在恢复后出现","No gaze signal. The ring returns when tracking resumes.");
                    if(check.Failure=="coverage") ui.Notice.text=T("眼睛相对头部移动范围不足，请保持头部稳定再试","Keep head still. Move your eyes between dots.");
                    else if(check.Failure.StartsWith("residual_")) ui.Notice.text=T("采样偏差过大，请重新校准。检查点位 ","Large error at point ")+check.Failure.Substring(9);
                }
                ui.Source.Label.text=check.Failed?T("试用原始眼动","Try raw eye"):
                    check.Index>0 && frame.Valid?T("正在采集眼动","Collecting eyes"):T("切换到头向预览","Head preview");
                if(!check.Failed) ui.Summary.text=T("失追时暂停采集","Pauses on tracking loss");
                ui.Help.text=T("黄点停留 1.2 秒或按扳机","Yellow dot 1.2 s or trigger");
                return;
            }
            if (XRSettings.isDeviceActive && !Running && notice.Length==0)
                ui.Notice.text=T("注视任务或开始按钮 1.2 秒。其他设置请用黄点","Look at task or Start for 1.2 s. Use yellow dot for settings.");
            if(raw || headOnly && stereoLayout)
            {
                ui.Source.Label.text=raw?T("切换到头向预览","Head preview"):T("切回眼动校准","Calibrate eyes");
                if(!Running) ui.Start.Label.text=raw?T("开始原始眼动","Start raw eye"):T("开始头向预览","Start head only");
                if(log?.Error==null && notice.Length==0)
                    ui.Notice.text=raw?T("原始眼动未校准。白圈跟随眼睛，黄点操作菜单。","Unverified gaze. White ring = eyes, yellow dot = menu."):
                        T("仅用头部方向。选择左侧「切回眼动校准」恢复眼动。","Head only. Choose Calibrate eyes to return to gaze.");
            }
            ui.Summary.text=sensor.HandsTracked?T("手部追踪有效","Hands tracked"):T("未检测到手部","Hands unavailable");
        }

        void OnApplicationFocus(bool focus)
        {
            if(!focus)
            {
                StopStudy("focus_lost");
                check?.Interrupt();
                menuHold.Clear();
                triggerDown=true;
            }
        }

        void OnApplicationPause(bool value)
        {
            paused=value;
            if(value)
            {
                Finish("paused");
                OnApplicationFocus(false);
            }
            else
            {
                centered=false;
#if UNITY_ANDROID && !UNITY_EDITOR
                // Placement can change across headset removal; do not mix two fits.
                best=null;
                if(sensor && sensor.source==GazeSource.OpenXREye && check!=null &&
                   (check.Index>0 || check.Retakes>0))
                    StartAlignment();
#endif
            }
        }
        void OnDisable() { StopStudy("disabled"); Finish("disabled"); }
        void OnDestroy() { ui?.Dispose(); }
    }
}
