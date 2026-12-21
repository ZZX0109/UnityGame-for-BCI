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
        static readonly string[] Names={"伸手触碰","方块转移","圆柱取放"};
        static readonly string[] Lanes={"练习","无辅助"};
        static readonly string[] Directions={"左近","中近","右近","左远","中远","右远"};
        public AssessmentTrial Trial {get;private set;}
        public string Folder=>journal?.Folder;
        public Vector3 Home {get;private set;}
        public Vector3 Goal {get;private set;}
        public bool Open {get;private set;}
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
        public bool StartAttempt(FunctionTask kind,TestLane mode,int side,int index=0,int repeat=0,float reach=.15f)
        {
            lab=GetComponent<PhysicalGraspLabDriver>();
            menu=GetComponent<BilateralTaskMenu>();
            if(!menu||!menu.deskTable||!lab||lab.HoiPlayback||lab.EegOwnsRightFingers||Running||
                !Enum.IsDefined(typeof(FunctionTask),kind)||index<0||index>=AssessmentTrial.Slots(kind)||
                side<0||side>1||!(reach>=.08f&&reach<=.25f)) return false;
            if(!Enum.IsDefined(typeof(TestLane),mode)) return false;
            if(kind==FunctionTask.Blocks&&mode!=TestLane.Practice&&!practiced[side]) return false;
            if(lab.ManualMode) lab.UsePresetMode();
            if(!menu.SelectSource(0)) return false;
            Open=true; task=(int)kind; lane=(int)mode; hand=side; slot=index; retry=repeat; range=reach;
            if(journal==null) journal=new AssessmentJournal();
            began=lastStep=Now; finalized=false;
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
            else BuildTransport(factory);
            bool started=props.Count>0 && lab.StartManualMode(props.Select(x=>x.Profile).ToArray());
            if(!started)
            {
                Trial.End(Now,"SetupFailed",false); Cleanup(); Finish(); return false;
            }
            // Executor applies its body profile at registration. Only the fixed test target is stationary.
            if(kind==FunctionTask.Touch) props[0].Body.isKinematic=true;
            ownDesk=true; readyStep=lab.ManualStep;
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
            if(!Tracked(0)||!Tracked(1)||!Tip(hand,out var tip))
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
                        $"diameterMm={AssessmentTrial.DiameterMm(slot)};heightMm=110;massG=35;staticFriction=0.6;dynamicFriction=0.4";
                    Trial.Cue(now,config+";goalM="+Goal.ToString("F4",System.Globalization.CultureInfo.InvariantCulture));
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
                ReadTransport(now);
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
            finalized=true; journal.Flush();
            if(Trial.Task==FunctionTask.Blocks && Trial.Lane==TestLane.Practice &&
               !Trial.Interrupted && Trial.Result=="TimeUp") practiced[Trial.Hand]=true;
            notice=Trial.Result+" · 有效 "+Trial.ValidCount+(Trial.Interrupted?" · 已中断":"");
        }
        void Cleanup()
        {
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
            ownDesk=false; Cleanup();
        }
        public void StopAttempt()
        {
            if(ownDesk && lab && lab.ManualMode) lab.UsePresetMode();
        }
        void OnDisable()
        {
            if(ownDesk) OnStop();
            journal?.Dispose(); journal=null;
        }
        void OnApplicationPause(bool paused){if(paused && Running) Trial.End(Now,"Stopped",false);}
        internal bool Draw(BilateralTaskMenu owner)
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
            int side=GUILayout.Toolbar(hand,new[]{"左手","右手"});
            int mode=GUILayout.Toolbar(lane,Lanes);
            if(next!=task||hand!=side||mode!=lane){StopAttempt();notice="";slot=retry=0;task=next;hand=side;lane=mode;Trial=null;}
            if(task==0)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"舒适伸距 {range*100:F0} cm");
                range=GUILayout.HorizontalSlider(range,.08f,.25f,GUILayout.Width(235));
                GUILayout.EndHorizontal();
            }
            GUI.enabled=old;
            var kind=(FunctionTask)task;
            string cue=kind==FunctionTask.Touch?Directions[slot%6]+" · 食指触碰后返回":
                kind==FunctionTask.Blocks?"逐个越过白色隔板，松手放稳 · "+(lane==0?"练习 15 秒":"正式 60 秒"):
                $"直径 {AssessmentTrial.DiameterMm(slot)} mm · 持稳后抬起，移入绿框，松开";
            GUILayout.Label($"{slot+1} / {AssessmentTrial.Slots(kind)}   {cue}");
            if(Running)
            {
                GUILayout.Label(!Trial.Cued?"准备 · 保持起始姿势":Trial.Lost?"失追 · 此次不计有效":
                    $"{Math.Max(0,Trial.Limit-(Now-Trial.CueTime)):F1} s   "+(Trial.Touched?"返回起点":"使用左侧面板移腕"));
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
                if(GUILayout.Button("返回日常任务")){StopAttempt();Open=false;Trial=null;slot=retry=0;}
                GUILayout.EndHorizontal();
            }
            return true;
        }
    }
}
