#if UNITY_EDITOR || UNITY_STANDALONE_WIN
using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif
using Neuralife.VirtualHand.UpperLimb;
using Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public sealed partial class FunctionalAssessment
    {
        internal bool PreviewAssessment(FunctionTask item,TestLane level,bool compare)
        {
            if(Running)return false;
            Open=true;
            task=(int)item; lane=(int)level; hand=slot=retry=0;
            LinearManualInput=compare;
            return true;
        }
    }

    // Desktop editor and the unified Windows launcher. A single scene owns all physics, cameras and input.
    [DefaultExecutionOrder(-8500)]
    public sealed class HandTaskShelf : MonoBehaviour
    {
        public const string Desk=HandTaskLighting.Desk;
        const string Palm=HandTaskLighting.Palm;
        const string Keys=HandTaskLighting.Keys;
        public const string Legs="Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/NeuralifeLowerLimbLab.unity";
        const string Arms=HandTaskLighting.Arms;
        static readonly string[] Sections={"桌面抓握","功能评估","生活任务","掌内回放","键盘与上肢","下肢"};
        static readonly string[] Tips={
            "默认手动  ·  两项演示需点「播放」  ·  翻骰与移笔用数字键控制手指",
            "选择后在右上角选手别并点开始  ·  导出前请留在当前任务",
            "11–15 默认手动  ·  需要演示时点击底部「预设轨迹」",
            "初始暂停  ·  可切换重力模式  ·  Step 单步，Run 播放，不计入手测",
            "桌面软件输入  ·  进入后按原面板选择视角和手指控制","LL01  ·  关节控制、足部 IK 与步态  ·  默认静止"};
        public sealed class Entry
        {
            public int group;
            public string code,title,path,action;
            public Entry(int g,string c,string name,string key,string scene=Desk){
                group=g;code=c;title=name;action=key;path=scene;
            }
        }
        public static readonly Entry[] Items={
            new Entry(0,"手动","自由抓握","Manual"),
            new Entry(0,"06","蓝球交接  左 → 右","BlueLeft"),
            new Entry(0,"06","蓝球交接  右 → 左","BlueRight"),
            new Entry(0,"交接","黄球   左 → 右","Yellow"),
            new Entry(0,"交接","黄球   右 → 左","YellowRight"),
            new Entry(0,"交接","长方体   左 → 右","Block"),
            new Entry(0,"交接","长方体   右 → 左","BlockRight"),
            new Entry(0,"交接","圆柱   左 → 右","Cylinder"),
            new Entry(0,"交接","圆柱   右 → 左","CylinderRight"),
            new Entry(0,"18","手动翻骰","Die"),
            new Entry(0,"18","掌内移笔","Pen"),
            new Entry(0,"演示","左手捏球","PinchDemo"),
            new Entry(0,"演示","左 → 右交接","PassDemo"),
            new Entry(1,"04","伸手触碰再返回","Reach"),
            new Entry(1,"05","圆柱取放 · 练习","Practice"),
            new Entry(1,"09","小圆柱 · 无辅助","Unaided"),
            new Entry(1,"09","原始线性屈指 · 对照","Linear"),
            new Entry(1,"10","方块越障","Blocks"),
            new Entry(1,"10","干扰物取杯","Cup"),
            new Entry(1,"评估","双手倒奶","AssessPour"),
            new Entry(1,"16","试次记录与导出","Journal"),
            new Entry(2,"11","双手倒奶","PourMilk"),
            new Entry(2,"12","切土豆","CutPotato"),
            new Entry(2,"13","拧瓶盖","UnscrewLid"),
            new Entry(2,"14","盖笔帽","CapPen"),
            new Entry(2,"15","端托盘","CarryTray"),
            new Entry(2,"手动","自由持杯","FreeCup"),
            new Entry(2,"练习","桌面倒奶","PourPractice"),
            new Entry(2,"练习","桌面切片","CutPractice"),
            new Entry(3,"17","掌内移球","SphereTranslation",Palm),
            new Entry(3,"17","球体外移","SphereTranslationOutward",Palm),
            new Entry(3,"17","球体旋转","SphereRotation",Palm),
            new Entry(3,"平移","圆柱平移","CylinderTranslation",Palm),
            new Entry(3,"45","圆柱 Y 轴旋转","CylinderRotationY",Palm),
            new Entry(3,"46","圆柱 X 轴穿模复现","CylinderRotationX",Palm),
            new Entry(3,"47","方块旋转","BoxRotation",Palm),
            new Entry(3,"48","交替换握","FingerTransferRegrasp",Palm),
            new Entry(3,"49","手指步进","FingerGaiting",Palm),
            new Entry(3,"50","抓型切换","GraspModeSwitch",Palm),
            new Entry(3,"51","滑落恢复","SlipDropRecovery",Palm),
            new Entry(3,"51","失追恢复","TrackingLossRecovery",Palm),
            new Entry(3,"对照","手腕代偿","WristDrivenNegativeControl",Palm),
            new Entry(3,"对照","预设轨迹","PresetTrajectoryNegativeControl",Palm),
            new Entry(4,"19","键盘","Keyboard",Keys),
            new Entry(4,"19","九宫格","NineKey",Keys),
            new Entry(4,"19","钢琴","Piano",Keys),
            new Entry(4,"19","自由练习","FreePractice",Keys),
            new Entry(4,"19","手指控制面板","Controls",Keys),
            new Entry(4,"20","左右上肢与转腕","Arms",Arms),
            new Entry(5,"LL01","双腿与足部控制","Legs",Legs)
        };
#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartShelf(){
            if(Application.isBatchMode || FindObjectOfType<HandTaskShelf>() || !Supported())return;
            new GameObject("Neuralife · 虚拟手任务").AddComponent<HandTaskShelf>();
        }
#endif
        public Font MenuFont { get; set; }
        public void ResetNavigation(){
            if(Loading)return;
            Current=""; Error=""; until=0; expanded=false; scroll=Vector2.zero;
            string path=SceneManager.GetActiveScene().path;
            page=path==Legs?5:path==Keys||path==Arms?4:path==Palm?3:0;
        }
        static bool Available(string path){
#if UNITY_EDITOR
            return File.Exists(path);
#else
            return SceneUtility.GetBuildIndexByScenePath(path)>=0;
#endif
        }
        static bool Supported(){
            string p=SceneManager.GetActiveScene().path;
            return p==Desk||p==Palm||p==Keys||p==Arms||p==Legs;
        }
        bool loading, showing;
        public bool Loading{get=>loading;private set{loading=value;UpdateFocus();}}
        public string Current{get;private set;}="";
        public string Error{get;private set;}="";
        int page;
        bool expanded{get=>showing;set{showing=value;UpdateFocus();}}
        void UpdateFocus()=>KeyboardHandPoseProvider.TaskMenuOpen=loading||showing;
        void OnEnable()=>UpdateFocus();
        void OnDisable()=>KeyboardHandPoseProvider.TaskMenuOpen=false;
        string pending,notice;
        float until;
        Vector2 scroll;
        void Awake(){DontDestroyOnLoad(gameObject);ResetNavigation();}
        static T Get<T>() where T:Component => FindObjectOfType<T>();
        static T Need<T>() where T:Component {
            var component=Get<T>();
            if(!component)throw new InvalidOperationException("缺少 "+typeof(T).Name);
            return component;
        }
        string Guard(){
            var a=Get<FunctionalAssessment>();
            if(a && a.TimedTrial)return "请先结束或中断本次评估";
            var gaze=Get<PhysicalGraspGaze>();
            if(gaze && gaze.Recording)return "请先结束眼动录制";
            var player=Get<AdlPresetPlayer>();
            var rec=Get<HoiRecorder>();
            if(rec && rec.Busy && !(player && player.Running))return "请先结束当前录制或回放";
            var keyboard=Get<IntegratedDexterousInputLabDriver>();
            if(keyboard && keyboard.TrialStarted&&!keyboard.TrialEnded)return "请先结束键盘试次";
            var recorder=Get<UpperLimbTraceRecorder>();
            if(recorder && recorder.IsRecording&&!recorder.recordOnStart)return "请先结束上肢录制";
            return "";
        }
        void Fail(string reason){
            Error=reason;Loading=false;expanded=true;
            Debug.LogWarning("[HandShelf] "+reason);
        }
        public bool CanLeave(){
            if(Loading)return false;
            string reason=Guard();
            if(reason.Length==0)return true;
            Fail(reason);
            return false;
        }
        public void Choose(string id){
            if(!CanLeave())return;
            var item=Array.Find(Items,x=>x.action==id);
            if(item==null||!Supported()||!Available(item.path)){Fail("没有匹配的场景，已停止");return;}
            if(id=="Journal"){
                var a=Get<FunctionalAssessment>();
                if(a&&(a.Open||a.Folder!=null)){
                    a.ShowJournal();
                    Current=id;expanded=false;Error="";
                    notice=a.Folder==null?"请先完成一次评估":"请在当前面板点击「导出报告」";until=Time.unscaledTime+4;
                    return;
                }
            }
            Loading=true;Error="";expanded=false;pending=item.title;page=item.group;
            StartCoroutine(Open(item));
        }
        IEnumerator Open(Entry item){
            yield return null;
            AsyncOperation op;
            try{
                var player=Get<AdlPresetPlayer>();
                if(player&&player.Running)player.ResetDesk(false);
                var recorder=Get<UpperLimbTraceRecorder>();
                if(recorder&&recorder.IsRecording)recorder.StopRecording();
                Current="";
#if UNITY_EDITOR
                op=EditorSceneManager.LoadSceneAsyncInPlayMode(item.path,new LoadSceneParameters(LoadSceneMode.Single));
#else
                op=SceneManager.LoadSceneAsync(SceneUtility.GetBuildIndexByScenePath(item.path),LoadSceneMode.Single);
#endif
                if(op==null)throw new InvalidOperationException("场景加载失败");
            }catch(Exception ex){Fail(ex.Message);yield break;}
            yield return op;
            yield return null;
            try{
                if(SceneManager.GetActiveScene().path!=item.path||!Apply(item))throw new InvalidOperationException("场景或输入模式不匹配");
                Current=item.action;Loading=false;
                notice=item.title+(item.path==Palm?"  ·  已暂停":item.group==1?"  ·  请在评估面板选择手别":"");
                until=Time.unscaledTime+3;
                Debug.Log("[HandShelf] OK "+Current+" "+item.path);
            }catch(Exception ex){Fail(item.title+"  ·  "+ex.Message);}
        }
        // First entry from the desktop launcher, after Unity has initialized the scene.
        public bool EnterLoaded(string id){
            var item=Array.Find(Items,x=>x.action==id);
            if(Loading||item==null||Guard().Length!=0||SceneManager.GetActiveScene().path!=item.path||!Apply(item))return false;
            Current=id;page=item.group;
            return true;
        }
        bool Apply(Entry item){
            var id=item.action;
            if(item.path==Palm){
                var h=Need<InHandManipulationLabDriver>();
                var mode=(InHandManipulationScenario)Enum.Parse(typeof(InHandManipulationScenario),id);
                h.StopAutoDemo();
                h.SelectScenario((int)mode);
                h.StopAutoDemo();
                return h.SelectedScenario==mode&&!h.autoRun;
            }
            if(item.path==Keys){
                var k=Need<IntegratedDexterousInputLabDriver>();
                var mode=id=="Controls"?DexterousInputLabMode.Keyboard:(DexterousInputLabMode)Enum.Parse(typeof(DexterousInputLabMode),id);
                k.SetMode(mode);
                if(id=="Controls")k.softwarePoseSource.showPoseControls=true;
                return k.contactRouter.Mode==mode;
            }
            if(item.path==Legs){
                var lower=Need<global::Neuralife.LowerLimb.LowerLimbLab>();
#if UNITY_EDITOR
                var sv=UnityEditor.SceneView.lastActiveSceneView;
                if(sv)sv.LookAtDirect(new Vector3(0,.85f,0),Quaternion.Euler(12,151,0),1.12f);
#endif
                return lower.isActiveAndEnabled;
            }
#if UNITY_EDITOR
            if(item.path==Desk && Current=="" && UnityEditor.SceneView.lastActiveSceneView)
                UnityEditor.SceneView.lastActiveSceneView.LookAtDirect(new Vector3(0,.085f,.045f),Quaternion.Euler(38,-26,0),.54f);
#endif
            if(item.path==Arms)return Need<UpperLimbLabPanel>().controller!=null;
            var lab=Need<PhysicalGraspLabDriver>();
            if(item.group==2){
                var menu=Need<BilateralTaskMenu>();
                bool free=id=="FreeCup";
                bool practice=id=="PourPractice"||id=="CutPractice";
                var task=id=="CutPractice"?BilateralTaskId.CutPotato:free||practice?BilateralTaskId.PourMilk:(BilateralTaskId)Enum.Parse(typeof(BilateralTaskId),id);
                return menu.SelectSource(0)&&menu.BeginTask(task,free,practice)&&menu.ActiveSuite.Practice==practice&&menu.Selected==task&&menu.FreeCup==free&&lab.ManualMode&&menu.RightSource=="MANUAL";
            }
            if(item.group==1){
                if(!lab.ManualMode&&!lab.StartManualMode())return false;
                var menu=Need<BilateralTaskMenu>();
                var a=menu.GetComponent<FunctionalAssessment>()??menu.gameObject.AddComponent<FunctionalAssessment>();
                var task=id=="Blocks"?FunctionTask.Blocks:id=="Cup"?FunctionTask.Cup:id=="AssessPour"?FunctionTask.Pour:
                    id=="Journal"||id=="Reach"?FunctionTask.Touch:FunctionTask.Cylinder;
                return a.PreviewAssessment(task,id=="Unaided"||id=="Linear"?TestLane.Unassisted:TestLane.Practice,id=="Linear");
            }
            if(id=="Die"||id=="Pen")return Need<InHandOperatorRuntime>().StartAction(id=="Die"?
                InHandOperatorRuntime.TrainingAction.DiceFlip:InHandOperatorRuntime.TrainingAction.PenRegrip);
            if(id=="Manual")return lab.ManualMode||lab.StartManualMode();
            if(id=="PassDemo"||id=="PinchDemo"){
                var mode=id=="PinchDemo"?PhysicalGraspScenario.FinePinch:PhysicalGraspScenario.LeftToRightHandover;
                lab.UsePresetMode();lab.StopAutoDemo();lab.SelectScenario((int)mode);lab.StopAutoDemo();
                return !lab.ManualMode&&!lab.autoRun&&lab.SelectedScenario==mode;
            }
            int target=id.StartsWith("Blue")?0:id.StartsWith("Yellow")?1:id.StartsWith("Block")?2:id.StartsWith("Cylinder")?3:-1;
            return target>=0 && lab.StartTransferDesk(target,id.EndsWith("Right")?SeatedHandSide.Right:SeatedHandSide.Left);
        }

        GUIStyle heading,label,button,small,number;
        static Color Ink=new Color(.062f,.102f,.15f,.99f),Blue=new Color(.12f,.2f,.28f),Mint=new Color(.35f,.91f,.8f);
        static void Fill(Rect r,Color color){
            var prev=GUI.color; GUI.color=color;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=prev;
        }
        static bool Chip(Rect r,string title,bool active,GUIStyle style){
            bool hover=r.Contains(Event.current.mousePosition);
            Fill(r,active?new Color(.04f,.42f,.41f):hover?new Color(.18f,.31f,.4f):Blue);
            if(active)Fill(new Rect(r.x,r.yMax-2,r.width,2),Mint);
            return GUI.Button(r,title,style);
        }
        void OnGUI(){
            if(!Loading&&!Supported())return;
            int depth=GUI.depth;
            GUI.depth=-32000;
            try{DrawMenu();}finally{GUI.depth=depth;}
        }
        void DrawMenu(){
            if(label==null){
                label=new GUIStyle(GUI.skin.label){font=MenuFont?MenuFont:GUI.skin.label.font,fontSize=14,alignment=TextAnchor.MiddleLeft};
                label.normal.textColor=Color.white;
                button=new GUIStyle(label){alignment=TextAnchor.MiddleCenter,fontStyle=FontStyle.Bold};
                heading=new GUIStyle(label){fontSize=20,fontStyle=FontStyle.Bold};
                number=new GUIStyle(button){fontSize=13};
                number.normal.textColor=Mint;
                small=new GUIStyle(label){fontSize=13};
                small.normal.textColor=new Color(.76f,.84f,.9f);
            }
            float w=Screen.width,h=Screen.height;
            var ev=Event.current;
            if(expanded&&ev.type==EventType.KeyDown&&ev.keyCode==KeyCode.Escape){expanded=false;ev.Use();}
            if(!expanded){
                var desk=SceneManager.GetActiveScene().path==Desk;
                var top=new Rect(desk&&w>=1140?(w-340)*.5f:(w-168)*.5f,desk&&w>=1140?12:desk?Mathf.Min(282,h*.55f):h-49,168,36);
                if(Loading){Fill(top,Ink);GUI.Label(top,"切换中  ·  "+pending,button);}
                else if(Chip(top,"虚拟手   /   切换任务",true,button)){expanded=true;Error="";until=0;}
                if(!Loading&&until>Time.unscaledTime){
                    Rect msg=new Rect(top.center.x-164,top.y+(top.y>100?-36:40),328,32);
                    Fill(msg,Ink);GUI.Label(msg,notice,number);
                }
                return;
            }
            Fill(new Rect(0,0,w,h),new Color(.01f,.025f,.05f,.58f));
            float width=Mathf.Min(846,w-24),height=Mathf.Min(482,h-18);
            var panel=new Rect((w-width)*.5f,(h-height)*.5f,width,height);
            Fill(panel,Ink);
            GUI.BeginGroup(panel);
            GUI.Label(new Rect(20,11,width-140,37),"虚拟手   /   切换任务",heading);
            if(Chip(new Rect(width-104,14,84,31),"返回",false,button))expanded=false;
            float step=(width-34)/Sections.Length;
            for(int i=0;i<Sections.Length;i++){
                if(Chip(new Rect(20+i*step,60,step-6,38),Sections[i],page==i,button)){
                    page=i;scroll=Vector2.zero;Error="";
                }
            }
            GUI.Label(new Rect(19,104,width-38,30),Tips[page],small);
            int cols=width>=774?3:width>=510?2:1;
            float cell=(width-50)/cols;
            int count=0;
            foreach(var item in Items)if(item.group==page)count++;
            scroll=GUI.BeginScrollView(new Rect(19,142,width-35,height-198),scroll,new Rect(0,0,width-54,((count+cols-1)/cols)*56));
            int n=0;
            string choice=null;
            foreach(var item in Items){
                if(item.group!=page)continue;
                var rect=new Rect(n%cols*cell,n/cols*56,cell-9,48);
                if(Chip(rect,"",false,button))choice=item.action;
                GUI.Label(new Rect(rect.x+4,rect.y,46,48),item.code,number);
                GUI.Label(new Rect(rect.x+51,rect.y,rect.width-51,48),item.title,label);
                n++;
            }
            GUI.EndScrollView();
            GUI.Label(new Rect(19,height-48,width-38,38),Error.Length>0?Error:"切换会重置当前场景。请先导出需要保留的记录。",Error.Length>0?label:small);
            GUI.EndGroup();
            if(ev.isMouse||ev.isKey||ev.type==EventType.ScrollWheel)ev.Use();
            if(choice!=null)Choose(choice);
        }
    }
}
#endif

