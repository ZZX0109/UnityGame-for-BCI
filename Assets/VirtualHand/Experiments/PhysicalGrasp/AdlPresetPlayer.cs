using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Feeds the existing HOI reader. No transform writes, ownership changes or scoring shortcuts.
    [DefaultExecutionOrder(80)]
    public sealed class AdlPresetPlayer : MonoBehaviour
    {
        static readonly string[] Titles={"倒奶","切片","拧盖","盖笔帽","端托盘"};
        static readonly int[] Counts={942,1770,13000,706,1017};
        // Last stationary sample of PourMilk (source step 605), before returning upright.
        const int PourPlateau=545;
        int extraPourSteps;
        int SourceFrame=>Frame-extraPourSteps;
        static readonly int[] Settle={60,60,50,50,50};
        public bool Running {get;private set;}
        public bool Paused {get;private set;}
        public int Frame {get;private set;}
        bool Guided=>task!=BilateralTaskId.PourMilk;
        AdlGuidedMotion motion;
        Coroutine routine;
        public int Total=>Guided?(Completed?Frame:Mathf.Max(Frame+1,Counts[(int)task])):Counts[(int)task]+extraPourSteps;
        public string Message {get;private set;}="";
        public bool Completed {get;private set;}
        public bool Scored {get;private set;}
        BilateralTaskMenu menu;
        PhysicalGraspLabDriver lab;
        HoiRecorder rec;
        BilateralTaskId task;
        MemoryStream trajectory;
        bool started,one;
        float speed=1,oldTime,oldMax;
        int pending;
        bool Active=>menu && menu.ActiveSuite!=null && !menu.FreeCup && !menu.ActiveSuite.Practice && lab && lab.ManualMode && !lab.AssessmentOpen;
        void Awake(){menu=GetComponent<BilateralTaskMenu>();lab=GetComponent<PhysicalGraspLabDriver>();}
        public bool Play(){
            if(Running || !Active)return false;
            if(lab.EegOwnsRightFingers){Message="请先停止 EEG 右手回放";return false;}
            if(TryGetComponent<PhysicalGraspGaze>(out var gaze)&&gaze.Recording){Message="请先停止眼动录制";return false;}
            rec=GetComponent<HoiRecorder>();
            if(!rec){Message="正在准备输入，请稍后重试";return false;}
            if(rec.Busy){Message="请先结束其他录制或回放";return false;}
            if(menu.HasAnyBinding){Message="请先松开手中的物体，再播放轨迹";return false;}
            task=menu.Selected;
            if(!Guided){
            var root=Path.GetFullPath(Path.Combine(Application.dataPath,"..","Trajectories"));
            // Decode the bundled preset before admitting input. A Windows player
            // need not have a writable cache and never needs a temporary recording.
            try{
                using(var raw=File.OpenRead(Path.Combine(root,task+".ndjson.gz")))
                using(var zip=new GZipStream(raw,CompressionMode.Decompress))
                {
                    trajectory=new MemoryStream();
                    zip.CopyTo(trajectory);
                    trajectory.Position=0;
                }
            }catch(Exception e){Message="轨迹不可用 "+e.Message;Clean();return false;}
            }
            // SelectSource already restarts the active task. Preserve the manual desk camera and diagnostics filter.
            string source=menu.RightSource;
            bool ready=source=="MANUAL"?menu.BeginTask(task,false,false):menu.SelectSource(0);
            if(!ready || !Active || menu.Selected!=task || menu.RightSource!="MANUAL"){
                Clean();Message="未能切回当前任务的桌面输入";return false;
            }
            Debug.Log("[ADL Start] "+task+" "+source+" -> "+menu.RightSource+" desk="+lab.showOnGui);
            oldTime=Time.timeScale;
            oldMax=Time.maximumDeltaTime;
            // Limit catch-up between draws without skipping input or physics.
            // Unity applies timeScale to this interval (one tick at 1x, two at 2x).
            Time.maximumDeltaTime=Mathf.Min(oldMax,Time.fixedDeltaTime);
            Running=true;started=one=Paused=Completed=Scored=false;
            Frame=extraPourSteps=pending=0;Message="准备中";Time.timeScale=speed;
            lab.ManualStepCompleted+=OnStep;
            lab.ManualStopping+=Cancel;
            if(Guided){
                motion=new AdlGuidedMotion(menu);
                routine=StartCoroutine(Follow());
            }
            return true;
        }
        System.Collections.IEnumerator Follow(){
            var tick=new WaitForFixedUpdate();
            while(Running&&!started&&!Completed)yield return tick;
            if(!Running||Completed)yield break;
            motion.Begin();
            while(Running&&!Completed){
                try{
                    if(!motion.Advance()){
                        EndTrajectory();
                        yield break;
                    }
                }catch(Exception e){Finish("轨迹中止 · "+e.Message);yield break;}
                yield return tick;
            }
        }
        void OnStep(PhysicalGraspLabDriver driver){
            if(!Running || Completed)return;
            if(!started){
                if(driver.ManualStep<Settle[(int)task])return;
                started=true;Message="";
                if(Guided)return;
                rec.ReplayPreset(trajectory);
                trajectory=null; // Reader takes ownership, including refusal.
                if(!rec.Replaying)Finish("输入被拒绝");
                return;
            }
            if(!Guided&&!rec.Replaying){Finish("回放中断 "+rec.ReplayEndReason);return;}
            Frame++;
            if(Guided)return;
            if(rec.HoldReplayInput)extraPourSteps++;
            var s=menu.ActiveSuite;
            // Leave room for continued flow during the recorded return arc.
            // Only the reader waits; contact, gravity and volume keep advancing.
            rec.HoldReplayInput=SourceFrame==PourPlateau && extraPourSteps*Time.fixedDeltaTime<4f &&
                s.BothSupported && s.PourQuality && s.StreamToCupM.HasValue && s.FlowLPerSecond>0 &&
                s.MilkInCupL+s.FlowLPerSecond*.24f<BilateralTaskSuite.CupCapacityL*BilateralTaskSuite.TargetFillFraction;
            if(Frame>=Total)EndTrajectory();
        }
        void EndTrajectory(){
            Scored=menu.HasScored;
            if(task==BilateralTaskId.CapPen || task==BilateralTaskId.PourMilk || task==BilateralTaskId.CutPotato)
                Scored &= !menu.HasAnyBinding;
            var suite=menu.ActiveSuite;
            if(task==BilateralTaskId.CarryTray)Scored &= menu.TwoSupports && suite.StableSteps>=10;
            if(task==BilateralTaskId.PourMilk)Scored &= Resting(suite.Cup) && Resting(suite.Jug) && suite.PourQuality;
            if(task==BilateralTaskId.CapPen)Scored &= suite.CapLatched;
            Finish(Scored?"轨迹结束 · 仿真达标":"轨迹结束 · 仿真未达标");
        }
        static bool Resting(BilateralProp item)=>Vector3.Angle(item.Rotation*Vector3.up,Vector3.up)<3 &&
            Mathf.Abs(item.Position.y-item.Initial.y)<.004f && item.Body.velocity.sqrMagnitude<.0004f &&
            item.Body.angularVelocity.sqrMagnitude<.04f;
        void FixedUpdate(){
            // One physics tick, even while waiting for the arm grant or settling.
            if(one)SetPause(true);
            if(Running&&!Completed&&!started&&++pending>400)Finish("手部输入未就绪");
        }
        void Finish(string reason){
            Message=reason;Completed=true;SetPause(true);
            Debug.Log("[ADL PRESET] "+task+" "+Frame+"/"+Total+" "+reason+" "+menu.Status);
        }
        public void SetPause(bool pause){
            if(!Running||(!pause&&Completed))return;
            one=false;Paused=pause;Time.timeScale=pause?0:speed;
        }
        public void CycleSpeed(){
            if(!Running)return;
            speed=speed==1?2:speed==2?.5f:1;
            if(!Paused)Time.timeScale=speed;
        }
        public void Step(){if(Running && Paused&&!Completed){one=true;Paused=false;Time.timeScale=.1f;}}
        void Clean(){trajectory?.Dispose();trajectory=null;}
        void Cancel(){
            if(!Running)return;
            Running=false;Paused=one=false;
            if(routine!=null)StopCoroutine(routine);
            routine=null;motion=null;Time.timeScale=oldTime;Time.maximumDeltaTime=oldMax;
            if(lab){lab.ManualStepCompleted-=OnStep;lab.ManualStopping-=Cancel;}
            if(rec)rec.End();
            Clean();
        }
        public void ResetDesk(bool replay){
            if(!Running)return;
            Cancel();Message="";
            if(!menu.BeginTask(task,false,false)){Message="复位失败";return;}
            if(replay)Play();
        }
        void OnDisable(){Cancel();}
        void OnApplicationFocus(bool focus){if(!focus&&Running&&!Application.isBatchMode)SetPause(true);}
        string Phase(){
            if(motion!=null)return motion.Phase;
            return SourceFrame<121?"双手从外侧接近":SourceFrame<185?"环握杯壁":SourceFrame<360?"左手稳杯，右手抬杯":
                   SourceFrame<PourPlateau?"向左倾倒":rec.HoldReplayInput?"稳住杯壶 · 持续入杯":SourceFrame<695?"右杯回正":SourceFrame<889?"双杯放回":"松手退开";
        }
        void OnGUI(){
            if(!Active)return;
            GUI.depth=-100;
            if(!Running){
                if(!lab.showOnGui)return;
                if(Event.current.type==EventType.Layout && menu.Selected!=task){task=menu.Selected;Message="";}
                float x=Mathf.Max(4,Screen.width*.5f-168);
                GUILayout.BeginArea(new Rect(x,Screen.height-85,336,82),GUI.skin.box);
                if(GUILayout.Button("预设轨迹  ·  "+Titles[(int)menu.Selected]+"    （从头演示）",GUILayout.Height(29))){
                    if(Play())GUIUtility.ExitGUI();
                    Debug.Log("[ADL Refused] "+Message);
                }
                if(Message!="")GUI.contentColor=new Color(1,.72f,.27f);
                GUILayout.Label(Message!=""?Message:menu.RightSource=="MANUAL"?"  仅软件演示 · 将重置任务 · 不计入手测":"  点击后切回手动输入并从头播放");
                GUILayout.EndArea();return;
            }
            float w=Mathf.Min(548,Screen.width-16);
            GUI.ModalWindow(0x6274,new Rect((Screen.width-w)*.5f,Screen.height-100,w,92),DrawPlayback,"",GUI.skin.box);
        }
        void DrawPlayback(int id){
            float w=Mathf.Min(548,Screen.width-16);
            string title=Titles[(int)task]+"   ·   "+(Message!=""?Message:Phase())+"    "+Frame+(Guided&&!Completed?" / 约 ":" / ")+Total+"    ·    演示不计入手测";
            GUI.Label(new Rect(10,4,w-20,23),title);
            var c=GUI.color;GUI.color=new Color(.22f,.85f,.72f);
            GUI.DrawTexture(new Rect(10,29,(w-20)*Mathf.Clamp01((float)Frame/Mathf.Max(1,Total)),4),Texture2D.whiteTexture);
            GUI.color=c;
            float width=(w-16)/5;
            Rect At(int i)=>new Rect(8+width*i,42,width-3,33);
            GUI.enabled=!Completed;
            if(GUI.Button(At(0),Paused?"继续":"暂停"))SetPause(!Paused);
            GUI.enabled=Paused&&!Completed;
            if(GUI.Button(At(1),"单步"))Step();
            GUI.enabled=true;
            if(GUI.Button(At(2),"目标 "+speed.ToString("0.##")+"×")){
                CycleSpeed();
            }
            if(GUI.Button(At(3),"从头重播")){ResetDesk(true);GUIUtility.ExitGUI();}
            if(GUI.Button(At(4),"返回手动")){ResetDesk(false);GUIUtility.ExitGUI();}
        }
    }
}
