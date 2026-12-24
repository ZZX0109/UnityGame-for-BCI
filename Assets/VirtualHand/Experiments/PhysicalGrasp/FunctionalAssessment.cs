using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // The existing ADL menu owns the entry. Never write wrist positions, binding state or scores.
    public sealed partial class FunctionalAssessment : MonoBehaviour
    {
        static readonly string[] Names={"伸手触碰","方块转移","圆柱取放","取杯","双手倒奶"};
        static readonly string[] Lanes={"练习","无辅助","注视高亮"};
        static readonly string[] Directions={"左近","中近","右近","左远","中远","右远"};
        public AssessmentTrial Trial {get;private set;}
        public string Folder=>journal?.Folder;
        public Vector3 Home {get;private set;}
        public Vector3 Goal {get;private set;}
        public bool Open {get;private set;}
        bool linearManualInput;
        public bool LinearManualInput
        {
            get => linearManualInput;
            set { if (!Running) linearManualInput = value; }
        }
        PhysicalGraspLabDriver lab;
        BilateralTaskMenu menu;
        AssessmentJournal journal;
        readonly List<BilateralProp> props=new List<BilateralProp>();
        readonly List<GameObject> decorations=new List<GameObject>();
        int task,lane,hand,slot,retry,readyStep;
        float range=.15f;
        double began,lastStep;
        bool ownDesk,finalized;
        readonly bool[] practiced=new bool[2];
        string notice="";
        static double Now=>Time.realtimeSinceStartupAsDouble;
        static SeatedHandSide Side(int h)=>h==0?SeatedHandSide.Left:SeatedHandSide.Right;
        bool Running=>Trial!=null&&!Trial.Done;
        internal bool TimedTrial => Running;
        internal void ShowJournal() => Open=true;
        public bool StartAttempt(FunctionTask kind,TestLane mode,int side,int index=0,int repeat=0,float reach=.15f)
        {
            lab=GetComponent<PhysicalGraspLabDriver>();
            menu=GetComponent<BilateralTaskMenu>();
            if((TryGetComponent<AdlPresetPlayer>(out var playback)&&playback.Running)||
                (TryGetComponent<PhysicalGraspGaze>(out var monitor)&&monitor.Recording)||!menu||!menu.deskTable||!lab||lab.HoiPlayback||lab.EegOwnsRightFingers||Running||
                !Enum.IsDefined(typeof(FunctionTask),kind)||index<0||index>=AssessmentTrial.Slots(kind)||
                side<0||side>1||!(reach>=.08f&&reach<=.25f)) return false;
            if(kind==FunctionTask.Pour) side=0;
            if(!Enum.IsDefined(typeof(TestLane),mode)) return false;
            if(kind==FunctionTask.Blocks&&mode!=TestLane.Practice&&!practiced[side]) return false;
            if(lab.ManualMode) lab.UsePresetMode();
            if(!menu.SelectSource(0)) return false;
            nextCurl=0; cylinderOwned=false;
            Open=true; task=(int)kind; lane=(int)mode; hand=side; slot=index; retry=repeat; range=reach;
            if(journal==null) journal=new AssessmentJournal();
            began=lastStep=Now; finalized=false;restoreMonitor=false;
            Trial=journal.Start(kind,mode,hand,slot,retry,TrialSource.Simulation,began);
            var factory=new BilateralTaskSuite(menu.deskTable,Debug.Log);
            var desk=menu.deskTable.bounds;
            var origin=deskFront=new Vector3(desk.center.x,desk.max.y,desk.min.z);
            if(kind==FunctionTask.Touch)
            {
                var p=factory.MakeProp("触点",PrimitiveType.Sphere,Vector3.one*.046f,
                    origin+new Vector3(0,.18f,.38f),new Color(.13f,.88f,.76f));
                props.Add(p);
            }
            else if(kind==FunctionTask.Blocks || kind==FunctionTask.Cylinder) BuildTransport(factory);
            bool started;
            if(kind==FunctionTask.Cup || kind==FunctionTask.Pour)
            {
                started=menu.BeginAssessmentDesk(BilateralTaskId.PourMilk,kind==FunctionTask.Cup,false,suite=>
                {
                    props.Add(suite.Cup);
                    if(kind==FunctionTask.Pour) props.Add(suite.Jug);
                    else
                    {
                        if(hand==1)
                        {
                            suite.Cup.Initial+=Vector3.right*.28f;
                            suite.Cup.Root.transform.position=suite.Cup.Body.position=suite.Cup.Initial;
                        }
                        PlaceGoal();
                        // Reuse two task props as physical distractors, with their own IDs and contacts.
                        foreach(var extra in new[]{suite.CupOnTray,suite.Jug})
                        {
                            extra.Root.SetActive(true);
                            extra.Initial=deskFront+new Vector3(Sign*(extra==suite.CupOnTray?.069f:.218f),extra.Size.y/2,.286f);
                            extra.Root.transform.position=extra.Body.position=extra.Initial;
                            extra.Body.rotation=extra.InitialRotation;
                            props.Add(extra);
                        }
                    }
                    return props;
                });
            }
            else started=lab.StartManualMode(props.Select(x=>x.Profile).ToArray());
            if(!started)
            {
                Trial.End(Now,"SetupFailed",false); Cleanup(); Finish(); return false;
            }
            // Executor applies its body profile at registration. Only the fixed test target is stationary.
            if(kind==FunctionTask.Touch) props[0].Body.isKinematic=true;
            if(kind==FunctionTask.Cylinder)
            {
                lab.ManualArms.DeskCylinder=lab.ManualTargets[0];
                for (int i = 0; i < 2; i++)
                    lab.ManualSampler(Side(i)).GuardAssessmentCylinder(lab.executor);
                if(mode==TestLane.Unassisted && !LinearManualInput)
                {
                    lab.ManualArms.RelativeGripSide=Side(side);
                    Trial.Event(Now,"ManualFlexionProfile","relative3;cap=0.1;reset=open",601,"Simulation");
                }
                else if(mode==TestLane.Unassisted)
                    Trial.Event(Now,"ManualFlexionProfile","linear;gain=1",601,"Simulation");
            }
            if(kind!=FunctionTask.Touch)
                foreach(var p in props) lab.SetGripHint(p.Id,kind==FunctionTask.Blocks?ManualGraspDesk.Block36Hint:407);
            ownDesk=true; readyStep=lab.ManualStep;
            InitObservers();
            lab.ManualStopping+=OnStop;
            lab.ManualStepCompleted+=Sample;
            return true;
        }
        bool Tip(int side,out Vector3 pos)
        {
            pos=default;
            var sampler=lab.ManualSampler(Side(side));
            if(!sampler || !sampler.TryGetTipTransform(FingerContactFinger.Index,out var tip,out _)) return false;
            pos=tip.position;
            return true;
        }
        bool Tracked(int side)=>lab.contactDriver.TryGetLatestAuthorizedPalm((FingerContactHand)side,out _,out _,out _);
        bool Touching(int side)
        {
            if(!lab.contactDriver.TryGetManualGraspProximity((FingerContactHand)side,props[0].Id,out var c)) return false;
            var pad=c.Sample(1);
            return pad.Valid && pad.Surface.SignedDistanceM<=.001f && pad.Surface.SignedDistanceM>=-.002f;
        }
        void Sample(PhysicalGraspLabDriver driver)
        {
            if(!Running) return;
            double now=lastStep=Now;
            Trial.Step=lab.ManualStep;
            if(lab.HoiPlayback || lab.EegOwnsRightFingers){Trial.End(now,"SourceChanged",false);return;}
            bool left=Tracked(0),right=Tracked(1);
            if(journal.RecordMotion)
            {
                journal.Sample(now,Trial.Step,0,lab.ManualWrist(Side(0)),left);
                journal.Sample(now,Trial.Step,1,lab.ManualWrist(Side(1)),right);
            }
            if(!left||!right||!Tip(hand,out var tip))
            {
                Trial.Tick(now,false); return;
            }
            if(!Trial.Cued)
            {
                if(lab.ManualStep-readyStep<35) return;
                Home=tip;
                if(Trial.Task!=FunctionTask.Touch)
                {
                    string config=Trial.Task==FunctionTask.Blocks?"sideMm=36;count=6;dividerMm=55":
                        $"diameterMm={AssessmentTrial.DiameterMm(slot)};heightMm=100;massG=35;staticFriction=0.6;dynamicFriction=0.4";
                    if(Trial.Task==FunctionTask.Pour) config="targetMl=250;bandMl=50;spillLimitMl="+menu.ActiveSuite.SpillLimitL*1000;
                    if(Trial.Task==FunctionTask.Cup) config="diameterMm=75;distractors=2";
                    Trial.Cue(now,Trial.Task==FunctionTask.Pour?config:config+";goalM="+Goal.ToString("F4",System.Globalization.CultureInfo.InvariantCulture));
                    return;
                }
                Goal=Home+AssessmentTrial.Offset(slot,range);
                props[0].Root.transform.position=Goal;
                Trial.Cue(now,FormattableString.Invariant($"rangeM={range:F3};direction={slot%6};radiusM=0.023"));
                return;
            }
            float excursion=Vector3.Distance(tip,Home);
            if(Trial.Task==FunctionTask.Touch) Trial.Touch(now,excursion,Touching(hand),Touching(1-hand));
            else if(Trial.Tick(now,true))
            {
                Trial.Reach(now,excursion);
                if(Trial.Task==FunctionTask.Pour) ReadPour(now);
                else ReadTransport(now);
                if(Running && Trial.Task==FunctionTask.Cylinder) BeforeSolve();
            }
        }
        void Update()
        {
            if(Running)
            {
                double now=Now;
                if(!Trial.Cued && now-began>12) Trial.End(now,"SetupFailed",false);
                else if(Trial.Cued && now-lastStep>.5) Trial.Tick(now,false);
            }
            if(Trial!=null && Trial.Done && !finalized) Finish();
        }
        void Finish()
        {
            if(finalized) return;
            finalized=true; ClearHighlight();
            if(restoreMonitor && gaze) gaze.enabled=true;
            restoreMonitor=false;
            try {journal.Export();}
            catch(System.IO.IOException e){notice="导出失败 · "+e.Message;Debug.LogError(notice);return;}
            if(Trial.Task==FunctionTask.Blocks && Trial.Lane==TestLane.Practice &&
               !Trial.Interrupted && Trial.Result=="TimeUp") practiced[Trial.Hand]=true;
            notice=Trial.Result+" · 有效 "+Trial.ValidCount+(Trial.Interrupted?" · 已中断":"");
            if(Trial.MissedCylinderGapM is float gap)
                notice+=gap>0 ? $" · 未持有，最近间距 {1000*gap:F1} mm" : " · 表面已接触，未持有";
        }
        void Cleanup()
        {
            if(Trial.Task!=FunctionTask.Cup&&Trial.Task!=FunctionTask.Pour)
            foreach(var prop in props){if(prop.Root){prop.Root.SetActive(false);Destroy(prop.Root);}}
            foreach(var obj in decorations) if(obj){obj.SetActive(false);Destroy(obj);}
            props.Clear();decorations.Clear();
        }
        void OnStop()
        {
            if(Running) Trial.End(Now,"Stopped",false);
            if(Trial!=null) Finish();
            lab.ManualStepCompleted-=Sample;
            lab.ManualStopping-=OnStop;
            ownDesk=false; StopAllCoroutines(); Cleanup();
        }
        double nextCurl;
        const float CurlStopM=.00065f, CurlRangeM=.035f, MicroCurl=.005f;
        // The original Elena approach closes about 0.7–0.86 mm per micro step.
        // Leave room for the closest moving pad and keep the last step fine.
        public static float PracticeCurlStep(float distanceM,bool adaptive)
        {
            if(!(distanceM>CurlStopM && distanceM<CurlRangeM))return 0;
            int units=adaptive?Mathf.Clamp(Mathf.FloorToInt((distanceM-CurlStopM)/.0009f),1,4):1;
            return units*MicroCurl;
        }

        // Explicit operator input for the practice lane. Never moves the arm,
        // changes grip intent, writes a binding or supplies a score.
        public bool TryPracticeCurl()=>TryPracticeCurl(true);
        public bool TryPracticeCurl(bool adaptive)
        {
            if(!Running || !Trial.Cued || Trial.Lost || Trial.Task!=FunctionTask.Cylinder ||
                Trial.Lane!=TestLane.Practice || Now<nextCurl || !lab.ManualContactReady ||
                lab.HoiPlayback || lab.EegOwnsRightFingers || !lab.contactDriver.ManualIntent[hand] ||
                props.Count!=1 || Owner(props[0].Id)>=0 ||
                !lab.contactDriver.TryGetManualGraspProximity((FingerContactHand)hand,props[0].Id,out var gap))
                return false;
            var side=Side(hand);
            float[] q=new float[20];
            for(int j=0;j<20;j++)q[j]=lab.ManualArms.GetHandControlValue(side,j);
            int mask=0;
            float nearest=float.PositiveInfinity;
            // Move eligible pads together. Stop each finger independently. Never
            // borrow another digit's reading or drive spread/opposition.
            for(int d=0;d<4;d++){
                float dist=gap.DistanceM((FingerContactFinger)d);
                if(adaptive && !float.IsFinite(dist))return false;
                if(PracticeCurlStep(dist,false)==0)continue;
                int j=4*d;
                if(q[j]>=1 && q[j+1]>=1 && q[j+2]>=1)continue;
                nearest=Mathf.Min(nearest,dist);
                mask|=1<<d;
            }
            if(mask==0)return false;
            float step=PracticeCurlStep(nearest,adaptive);
            for(int d=0;d<4;d++)
                if((mask&(1<<d))!=0)
                    for(int i=4*d;i<4*d+3;i++)q[i]=Mathf.Min(1,q[i]+step);
            if(!lab.ManualArms.TrySetHandControls(side,q))return false;
            nextCurl=Now+.16;
            var mode=adaptive?"adaptive":"micro";
            Trial.Event(Now,"PracticeCurl",FormattableString.Invariant(
                $"mask={mask};mode={mode};delta={step:F3};nearestMm={nearest*1000:F3}"),props[0].Id,"Assisted");
            return true;
        }
        public void StopAttempt()
        {
            if(Running) Trial.End(Now,"Stopped",false);
            if(ownDesk && lab && lab.ManualMode) lab.UsePresetMode();
        }
        void OnDisable()
        {
            if(ownDesk && lab && lab.ManualMode) StopAttempt();
            if(ownDesk) OnStop();
            journal?.Dispose(); journal=null;
        }
        void OnApplicationPause(bool paused){if(paused && Running) Trial.End(Now,"Stopped",false);}
        internal bool Draw()
        {
            if(!Open)
            {
                if(GUILayout.Button("功能评估   /   06")) Open=true;
                return false;
            }
            GUILayout.Label("功能评估   ·   桌面模拟   /   研究原型   ·   不计入个人成绩");
            bool old=GUI.enabled;
            GUI.enabled=old&&!Running;
            int next=GUILayout.Toolbar(task,Names);
            int side=next==(int)FunctionTask.Pour?0:GUILayout.Toolbar(hand,new[]{"左手","右手"});
            int mode=GUILayout.Toolbar(lane,Lanes);
            if(next!=task||hand!=side||mode!=lane){StopAttempt();notice="";slot=retry=0;task=next;hand=side;lane=mode;Trial=null;}
            if ((FunctionTask)task==FunctionTask.Cylinder && (TestLane)lane==TestLane.Unassisted)
                LinearManualInput=GUILayout.Toggle(LinearManualInput,"原始线性 ×1（不选：相对屈指 ×3，上限 +0.10）");
            previewMouse=GUILayout.Toggle(previewMouse,"鼠标模拟视线 · 不记录为眼动");
            if(task==0)
            {
                GUILayout.BeginHorizontal();
                GUI.enabled=old&&!Running&&slot==0;
                GUILayout.Label($"舒适伸距 {range*100:F0} cm");
                range=GUILayout.HorizontalSlider(range,.08f,.25f,GUILayout.Width(235));
                GUILayout.EndHorizontal();
            }
            GUI.enabled=old;
            var kind=(FunctionTask)task;
            string cue=kind==FunctionTask.Touch?Directions[slot%6]+" · 食指触碰后返回":
                kind==FunctionTask.Blocks?"逐个越过白色隔板，松手放稳 · "+(lane==0?"练习 15 秒":"正式 60 秒"):
                kind==FunctionTask.Cup?"取浅蓝杯 · 避开干扰物，放入绿框":
                kind==FunctionTask.Pour?"左手持杯，右手持壶 · 倒入 200–300 mL 后回正":
                $"直径 {AssessmentTrial.DiameterMm(slot)} mm · 持稳后抬起，移入绿框，松开";
            GUILayout.Label($"{slot+1} / {AssessmentTrial.Slots(kind)}   {cue}");
            if(Running)
            {
                GUILayout.Label(!Trial.Cued?"准备 · 保持起始姿势":Trial.Lost?"失追 · 此次不计有效":
                    $"{Math.Max(0,Trial.Limit-(Now-Trial.CueTime)):F1} s   "+(Trial.Touched?"返回起点":"使用左侧面板移腕"));
                if(kind==FunctionTask.Pour) GUILayout.Label(menu.Status);
                if(kind==FunctionTask.Cylinder && Trial.Lane==TestLane.Unassisted)
                    GUILayout.Label(LinearManualInput?"原始线性屈指 ×1 · 对照":"手动屈指 · 首次定姿，追加弯曲 3 倍响应（最多额外 0.10），伸直复位");
                if(kind==FunctionTask.Cylinder && Trial.Cued && Trial.Lane==TestLane.Practice && !cylinderOwned){
                    if(props.Count==1 && lab.contactDriver.TryGetManualGraspProximity((FingerContactHand)hand,props[0].Id,out var pads)){
                        string Gap(int d){
                            float mm=1000*pads.DistanceM((FingerContactFinger)d);
                            return float.IsFinite(mm)?mm.ToString("F1"):"—";
                        }
                        GUILayout.Label($"未持有 · 间距 mm　拇 {Gap(0)}　食 {Gap(1)}　中 {Gap(2)}");
                    }
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("练习辅助 · 勾选抓握后按住，松开即停");
                    if(GUILayout.RepeatButton("自适应合指")) TryPracticeCurl();
                    if(GUILayout.RepeatButton("微合")) TryPracticeCurl(false);
                    GUILayout.EndHorizontal();
                }
                if(kind==FunctionTask.Cylinder && Trial.Cued && cylinderOwned){
                    string hint=cylinderGap<0?"底边抵桌，停止下压":cylinderTilt>20?"先扶正":"检查绿框位置";
                    GUILayout.Label($"持有中 · 底边离桌 {cylinderGap*1000:F1} mm · 倾角 {cylinderTilt:F1}° · {hint}");
                }
                GUILayout.Label(gazeStatus+"   ·   "+Trial.LastEvent);
                if(kind!=FunctionTask.Touch&&Trial.Cued)
                {
                    var intent=lab.contactDriver.ManualIntent;
                    GUILayout.BeginHorizontal();
                    intent[0]=GUILayout.Toggle(intent[0],"左手抓握");
                    intent[1]=GUILayout.Toggle(intent[1],"右手抓握");
                    GUILayout.Label("取消勾选主动松开 · 有效 "+Trial.ValidCount);
                    GUILayout.EndHorizontal();
                }
                if(GUILayout.Button("中断")) StopAttempt();
            }
            else
            {
                bool needPractice=kind==FunctionTask.Blocks&&lane!=0&&!practiced[hand];
                GUILayout.Label(needPractice?"请先完成本手 15 秒练习":notice);
                GUI.enabled=old&&!needPractice;
                GUILayout.BeginHorizontal();
                if(GUILayout.Button(Trial==null?"开始":"重试") && !StartAttempt(kind,(TestLane)lane,hand,slot,Trial==null?0:retry+1,range))
                    notice="启动失败 · 请检查输入源和桌面";
                if(Trial!=null && Trial.Done && slot+1<AssessmentTrial.Slots(kind) && GUILayout.Button("下一次"))
                    StartAttempt(kind,(TestLane)lane,hand,slot+1,0,range);
                GUI.enabled=old;
                if(journal!=null&&GUILayout.Button("导出报告")){journal.Export();notice=Folder;Debug.Log(Folder);}
                if(GUILayout.Button("返回日常任务")){StopAttempt();Open=false;Trial=null;slot=retry=0;}
                GUILayout.EndHorizontal();
            }
            return true;
        }
    }
}
