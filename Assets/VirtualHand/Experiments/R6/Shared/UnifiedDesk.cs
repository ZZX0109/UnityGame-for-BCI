using System;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using Neuralife.Wheelchair;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
#endif

namespace Neuralife.Integration
{
    // Only in the dedicated desktop build. None of the original entry scenes install this component.
    public sealed class UnifiedDesk : MonoBehaviour
    {
        public const string Root="Assets/VirtualHand/Experiments/";
        public static readonly string[] Paths={
            Root+"PhysicalGrasp/PhysicalGraspLab.unity", Root+"UpperLimbCore/NeuralifeUpperLimbLab.unity",
            Root+"InHandManipulation/InHandManipulationLab.unity",Root+"DexterousInputLab/Scenes/DexterousInputLab.unity",
            Root+"PhysicalGrasp/LowerBody/NeuralifeLowerLimbLab.unity","Assets/NeuralifeEyeTracking/NeuralifeEyeTrackingLab.unity",
            ChairPath,Root+"RehabGlove/NeuralifeGloveLab.unity",
            ArmPath,Root+"InspireG2/HandSyncLab.unity",
            Root+"RehabGlove/NeuralifeHandAssessmentLab.unity",Root+"RehabGlove/NeuralifeRehabTrainingLab.unity",
            Root+"InspireG2/EEGStudio.unity"
        };
        public static readonly string[] Names={"桌面抓握","双臂与手指","掌内操作","键盘与钢琴","双腿与足部","眼动实验 • 桌面","Orbit 轮椅 · 桌面","手套评估","RH5 灵巧手","三手联动","手部评估","康复训练","EEG Studio · 离线"};
        public string revision,branch;
        public const string Classic="GooseClassic",Breakfast="Breakfast";
        public static void SetupGame(GameObject root,bool breakfast){
            if(breakfast)root.AddComponent<GooseCove.Breakfast.BreakfastTable>();
            else{
                var game=root.AddComponent<GooseCove.Sorting.GooseTable>();
                game.fixedSeed=74;game.autoSelectRay=false;game.recordEvents=true;
            }
        }
        void OpenNamed(string name){
            for(int i=1;i<SceneManager.sceneCountInBuildSettings;i++){
                if(Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(i))!=name)continue;
                Open(i);
                return;
            }
            notice="构建中缺少场景 "+name;
            Debug.LogError(notice);
        }
        public const string ChairPath="Assets/Neuralife/Wheelchair/WheelchairIndoor.unity";
        static int ChairIndex=>1+Array.IndexOf(Paths,ChairPath);
        bool chairE50;
        void OpenChair(bool e50){
            if(loading || ChairIndex<=0)return;
            WheelchairIndoor.ChooseNextDesktop(e50);
            Open(ChairIndex);
            if(!loading)WheelchairIndoor.CancelDesktopSelection();
        }
        public const string ArmPath=Root+"InspireG2/InspireG2Lab.unity";
        static int ArmIndex=>1+Array.IndexOf(Paths,ArmPath);
        static UnifiedDesk active;
        Vector2 scroll;
        Font font;
        bool loading;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        HandTaskShelf shelf;
#endif
        int current;
        public DualPanel Panel {get;private set;}
        public bool armRequested;
        public void OpenDual(int page){
            if(loading || current!=0 || page<0 || page>=DualPanel.Titles.Length)return;
            Panel?.Stop();
            Panel=null;
            if(page==4){
                armRequested=true;
                if(ArmIndex<=0){armRequested=false;notice="缺少七轴臂场景";return;}
                Open(ArmIndex);
                if(!loading)armRequested=false;
                return;
            }
            Panel=new DualPanel(page,revision);
        }
        public void ReturnHome(){
            Panel?.Stop();Panel=null;armRequested=false;
            if(current!=0)Open(0);
        }
        void OnApplicationFocus(bool focused){if(!focused)Panel?.Stop();}
        System.Collections.IEnumerator Arm(){
            yield return null;
            var lab=FindObjectOfType<Neuralife.G2.InspireLab>();
            if(!lab){Debug.LogError("缺少七轴臂场景");yield break;}
            lab.StartAdaptive(0,.044f,0,false,true,true);
        }
        System.Collections.IEnumerator CheckDual(string output){
            for(int n=0;n<DualPanel.Titles.Length;n++){
                OpenDual(n);
                float limit=Time.realtimeSinceStartup+45;
                while(loading&&Time.realtimeSinceStartup<limit)yield return null;
                yield return null;yield return null;
                if(n==4){
                    // Opening the G2 scene alone also shows a bare hand. Check
                    // that the requested EX05 constrained-arm mode has started.
                    var lab=FindObjectOfType<Neuralife.G2.InspireLab>();
                    if(current!=ArmIndex || !lab || !armRequested || Panel!=null || Camera.allCamerasCount==0 ||
                       lab.source!=Neuralife.G2.Feed.Manual || lab.setup==null ||
                       lab.setup.arena!=Neuralife.G2.Arena.Adaptive || !lab.setup.arm ||
                       !lab.setup.planSweep || lab.setup.armQ?.Length!=7 ||
                       !Array.TrueForAll(lab.setup.armQ,float.IsFinite))
                        Debug.LogError("[Dual] EX05 arm mode missing");
                    else {
                        Debug.Log("[Dual] EX05 manual, planned sweep, seven finite axes");
                        yield return CapturePlayer(output,"EX05-view");
                        CaptureCamera(Path.Combine(output,"EX05.png"));
                    }
                }else{
                    if(Panel==null || Panel.Page!=n || Panel.State.page!=n || armRequested){
                        Debug.LogError("[Dual] wrong page "+n);
                        ReturnHome();
                        yield break;
                    }
                    var id=Panel.State.session;
                    Panel.Seek(250);
                    // Inspect the live UI before Stop disposes the EX02 camera.
                    yield return CapturePlayer(output,"EX0"+(n+1));
                    if(n==1 && !FindObjectOfType<BWearPanel>())
                        Debug.LogError("[Dual] EX02 missing wearable preview");
                    Panel.Stop();Panel.Seek(450);
                    if(Panel.State.ms!=250||!Panel.State.stopped)Debug.LogError("stop");
                    Panel.Export(output);OpenDual(n);
                    if(Panel.Page!=n || Panel.State.session==id || Panel.State.stopped || Panel.State.ms!=0)
                        Debug.LogError("restart");
                }
                ReturnHome();
                while(loading&&Time.realtimeSinceStartup<limit)yield return null;
                if(Panel!=null||current!=0)Debug.LogError("return");
                Debug.Log("[Dual] checked "+n);
            }
        }
        string notice="";
        void Awake(){
            if(active && active!=this){Destroy(gameObject);return;}
            active=this;
            DontDestroyOnLoad(gameObject);
            font=MenuFont();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            shelf=gameObject.AddComponent<HandTaskShelf>();
            shelf.MenuFont=font;
#endif
            SceneManager.sceneLoaded+=Ready;
            Debug.Log("[Unified] Windows simulation "+revision);
        }
        int errors;
        static Font MenuFont()=>Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei"},18);
#if UNITY_EDITOR
        // A minimized Windows player can skip all IMGUI repaint events.
        Rect[] menuRects;
        public void InspectLayout(Rect[] rects){
            if(!font)font=MenuFont();
            menuRects=rects;
            try{OnGUI();}
            finally{menuRects=null;}
        }
#endif
        void CountError(string message,string trace,LogType type){
            if(type==LogType.Error||type==LogType.Assert||type==LogType.Exception)errors++;
        }
        System.Collections.IEnumerator Start(){
            string[] args=Environment.GetCommandLineArgs();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if(DemoCapture.Begin(this,shelf,args,font))yield break;
#endif
            // InspireLab consumes the existing -g2-arm option after its scene is loaded.
            if(Array.IndexOf(args,"-g2-arm")>=0){
                yield return null;
                Open(ArmIndex);
                yield break;
            }
            if(Array.IndexOf(args,"--e50")>=0 || Array.IndexOf(args,"--wheelchair-replay")>=0){
                yield return null;
                OpenChair(Array.IndexOf(args,"--e50")>=0);
                yield break;
            }
            int option=Array.IndexOf(args,"-neuralifeSmoke");
            if(option<0||option+1>=args.Length)yield break;
            string output=args[option+1];
            if(!Path.IsPathRooted(output)||Directory.Exists(output)){
                Debug.LogError("Use a new absolute screenshot directory");Application.Quit(2);yield break;
            }
            Application.logMessageReceived+=CountError;
            Application.runInBackground=true;
            Directory.CreateDirectory(output);
            int total=SceneManager.sceneCountInBuildSettings;
            for(int i=0;i<=total;i++){
                int requested=i%total;
                if(i>0)Open(requested);
                float limit=Time.realtimeSinceStartup+45;
                while(loading&&Time.realtimeSinceStartup<limit)yield return null;
                yield return new WaitForSecondsRealtime(1.2f);
                if(current!=requested||loading||Camera.allCamerasCount==0)
                    Debug.LogError("[Unified] scene not ready "+requested);
                // Record the actual composed player, including IMGUI and secondary
                // cameras. Keep the camera-only render as a separate diagnostic.
                if(Camera.allCamerasCount>0){
                    string stem=i.ToString("00");
                    yield return CapturePlayer(output,stem);
                    CaptureCamera(Path.Combine(output,stem+"-camera.png"));
                }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                if(requested==1 && current==1 && !loading)yield return CheckTasks(output);
#endif
                yield return new WaitForSecondsRealtime(.25f);
            }
            yield return CheckDual(output);
            foreach(bool e50 in new[]{true,false}){
                OpenChair(e50);
                float until=Time.realtimeSinceStartup+45;
                while(loading && Time.realtimeSinceStartup<until)yield return null;
                yield return new WaitForSecondsRealtime(.8f);
                var room=FindObjectOfType<WheelchairIndoor>();
                var stations=FindObjectsOfType<BreakfastStation>(true);
                if(!room || room.profile.IsE50!=e50 || room.Authorized || room.AtTable || room.Task.Docked ||
                   stations.Length!=(e50?1:0) || (e50 && (!stations[0].isActiveAndEnabled ||
                   stations[0].gameObject!=room.gameObject || stations[0].Pending || !stations[0].HandsFree)))
                    Debug.LogError("[Unified] chair startup "+e50);
                else{
                    Debug.Log("[Unified] confirmed "+(e50?"E50":"Orbit")+" locked");
                    CaptureCamera(Path.Combine(output,e50?"E50.png":"Orbit.png"));
                }
                ReturnHome();
                while(loading && Time.realtimeSinceStartup<until)yield return null;
            }
            foreach(string name in new[]{Classic,Breakfast,Breakfast,"PhysicalGraspLab"}){
                OpenNamed(name);
                float until=Time.realtimeSinceStartup+45;
                while(loading && Time.realtimeSinceStartup<until)yield return null;
                yield return new WaitForSecondsRealtime(.65f);
                bool classic=FindObjectOfType<GooseCove.Sorting.GooseTable>();
                var order=FindObjectOfType<GooseCove.Breakfast.BreakfastTable>();
                if(loading || SceneManager.GetActiveScene().name!=name || classic!=(name==Classic) ||
                   FindObjectsOfType<BreakfastStation>(true).Length!=0 ||
                   (order && order.Game!=null && (order.Game.Count!=0 || order.Game.Busy)) ||
                   (order!=null)!=(name==Breakfast) || (order && order.Game==null) || Camera.allCamerasCount==0)
                    Debug.LogError("[Unified] game handoff "+name);
                else Debug.Log("[Unified] reopened "+name+" cameras="+Camera.allCamerasCount);
            }
            ReturnHome();
            while(loading)yield return null;
            Application.logMessageReceived-=CountError;
            Debug.Log("[Unified] smoke scenes="+total+" errors="+errors);
            Application.Quit(errors==0?0:1);
        }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        // The task shelf is valid only after leaving the launcher. Use the
        // same scene loader and sceneLoaded gate as the desktop buttons.
        internal System.Collections.IEnumerator OpenCaptureDesk(){
            OpenNamed("PhysicalGraspLab");
            while(loading)yield return null;
            yield return null;
        }
        System.Collections.IEnumerator CheckTasks(string output){
            foreach(string id in new[]{"PourMilk","CutPotato","UnscrewLid","CapPen","CarryTray","Practice","Manual","Piano","Arms","Legs","SphereTranslation"}){
                shelf.Choose(id);
                float limit=Time.realtimeSinceStartup+30;
                while(shelf.Loading && Time.realtimeSinceStartup<limit)yield return null;
                yield return new WaitForSecondsRealtime(.5f);
                if(shelf.Loading||shelf.Error.Length!=0||shelf.Current!=id||Camera.allCamerasCount==0){
                    Debug.LogError("[Unified] task failed "+id+" "+shelf.Error);
                    yield break;
                }
                var player=FindObjectOfType<AdlPresetPlayer>();
                var lab=FindObjectOfType<PhysicalGraspLabDriver>();
                if(id=="PourMilk"||id=="CutPotato"||id=="UnscrewLid"||id=="CapPen"||id=="CarryTray"){
                    if(!player||player.Running||!lab||!lab.ManualContactReady||!lab.ManualMode)
                        Debug.LogError("[Unified] expected manual contact and idle preset "+id);
                }
                CaptureCamera(Path.Combine(output,id+".png"));
                if(id=="PourMilk" && player){
                    if(!player.Play()){
                        Debug.LogError("[Unified] pour did not start "+player.Message);
                        yield break;
                    }
                    limit=Time.realtimeSinceStartup+180;
                    while(!player.Completed && Time.realtimeSinceStartup<limit)yield return null;
                    if(!player.Completed||!player.Scored)
                        Debug.LogError("[Unified] pour failed "+player.Frame+" "+player.Message);
                    CaptureCamera(Path.Combine(output,"PourResult.png"));
                    player.ResetDesk(false);
                }
            }
        }
#endif
        // Only used during explicit Windows smoke runs. A valid PNG can be an
        // entirely flat clear colour, so check the rendered content too.
        static bool HasVisibleContent(Texture2D texture){
            if(!texture || texture.width<32 || texture.height<32)return false;
            var data=texture.GetPixels32();
            var first=data[0];
            int changed=0;
            for(int i=1;i<data.Length;i+=8){
                var pixel=data[i];
                if(Math.Abs(first.r-pixel.r)+Math.Abs(first.g-pixel.g)+Math.Abs(first.b-pixel.b)>32 &&
                   ++changed>=Math.Max(16,data.Length/1600))return true;
            }
            return false;
        }

        static System.Collections.IEnumerator CapturePlayer(string output,string stem){
            for(int attempt=0;attempt<3;attempt++){
                yield return new WaitForEndOfFrame();
                var frame=ScreenCapture.CaptureScreenshotAsTexture();
                bool visible=false;
                try{
                    visible=HasVisibleContent(frame);
                    if(frame){
                        string file=stem+(visible?"":"-empty-"+attempt)+".png";
                        File.WriteAllBytes(Path.Combine(output,file),frame.EncodeToPNG());
                    }
                }finally{
                    if(frame)Destroy(frame);
                }
                if(visible){
                    Debug.Log("[Unified] composed "+stem+" scene="+SceneManager.GetActiveScene().name);
                    yield break;
                }
                yield return null;
            }
            Debug.LogError("[Unified] missing or blank player output "+stem+" scene="+SceneManager.GetActiveScene().name);
        }

        static void CaptureCamera(string path){
            var cam=Camera.main;
            if(!cam)cam=Camera.allCameras[0];
            var previous=RenderTexture.active;
            var target=cam.targetTexture;
            var rt=RenderTexture.GetTemporary(960,540,24);
            var pixels=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            try{
                cam.targetTexture=rt;
                cam.Render();
                RenderTexture.active=rt;
                pixels.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                pixels.Apply();
                File.WriteAllBytes(path,pixels.EncodeToPNG());
            }finally{
                cam.targetTexture=target;
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(rt);
                Destroy(pixels);
            }
        }
        void OnDestroy(){Panel?.Stop();if(active==this)SceneManager.sceneLoaded-=Ready;}
        void Ready(Scene scene,LoadSceneMode mode){
            if(mode!=LoadSceneMode.Single)return;
            loading=false;
            current=scene.buildIndex;
            if(current==ChairIndex){
                var room=FindObjectOfType<WheelchairIndoor>();
                chairE50=room && room.profile.IsE50;
                if(chairE50)BreakfastStation.Install(room.gameObject);
                Debug.Log("[Unified] vehicle "+(chairE50?"E50 preview":"Orbit"));
            }
            if(current==ArmIndex&&armRequested)StartCoroutine(Arm());
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            shelf.ResetNavigation();
#endif
            Debug.Log("[Unified] Loaded "+current+" "+scene.path);
        }
        void Open(int index){
            if(loading)return;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if(!shelf.CanLeave())return;
#endif
            if(!Application.CanStreamedLevelBeLoaded(index)){notice="构建中缺少场景 "+index;return;}
            loading=true;Time.timeScale=1;
            SceneManager.LoadSceneAsync(index);
        }
        void Update(){
            if(Input.GetKeyDown(KeyCode.F1))ReturnHome();
            else if(Input.GetKeyDown(KeyCode.F5)){
                if(Panel!=null)OpenDual(Panel.Page);else if(current==ChairIndex)OpenChair(chairE50);else Open(current);
            }else Panel?.Advance(Time.unscaledDeltaTime);
        }
        void OnGUI(){
            if(current==ArmIndex&&armRequested)GUI.Label(new Rect(12,Screen.height-30,Screen.width-24,26),revision+"  T / DEX / RH5 R / SIM / offline / F1 menu");
            if(current!=0||loading)return;
            var old=GUI.skin.font;
            GUI.skin.font=font;
            if(Panel!=null){Panel.Draw();GUI.skin.font=old;return;}
            float width=Mathf.Min(900,Screen.width-24);
            GUILayout.BeginArea(new Rect((Screen.width-width)/2,16,width,Screen.height-32),GUI.skin.box);
            scroll=GUILayout.BeginScrollView(scroll);
            GUILayout.Space(18);
            GUILayout.Label("   NEURALIFE     /     研究与康复训练     •     Windows 模拟",new GUIStyle(GUI.skin.label){fontSize=24});
            GUILayout.Label("     "+branch+"    "+revision+"      F1 返回目录     F5 重开当前场景     切换前请先保存试次");
            GUILayout.Space(16);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("E50 轮椅预览 · 未标定 · 驻车后 B/K/L 早餐",GUILayout.Height(34)))OpenChair(true);
            if(GUILayout.Button("鹅湾经典 · 鼠标",GUILayout.Height(34)))OpenNamed(Classic);
            if(GUILayout.Button("早餐订单 · 独立鼠标练习",GUILayout.Height(34)))OpenNamed(Breakfast);
            GUILayout.EndHorizontal();
            GUILayout.Label("外骨骼与遥操作    •    仅限本地模拟");
            for(int i=0;i<DualPanel.Titles.Length;i++){
                if(i%3==0)GUILayout.BeginHorizontal();
                if(GUILayout.Button("EX0"+(i+1)+"  "+DualPanel.Titles[i],GUILayout.Height(32),GUILayout.Width((width-40)/3)))OpenDual(i);
                if(i%3==2||i==DualPanel.Titles.Length-1)GUILayout.EndHorizontal();
            }
            GUILayout.Space(14);
            Grid("01    人体与虚拟设备",1,Names);
            Grid("02    R6 研究实验",1+Paths.Length,new[]{"A 肌电","B 工具","C 柔性物体","D 抓握与搬运","E 人体重建","F 外骨骼"});
            Grid("03    R5 康复任务",7+Paths.Length,new[]{"M01 坐姿踩踏与步态","M02 镜像与双侧协同","M03 躯干与伸手轨迹","M04 左右空间搜索","M05 隐藏手与位置再现","M06 虚拟轮椅路线记忆","M07 辅助交流板","M08 双杯选择与共享控制","M09 模拟卧室控制","M10 面部动作反馈","M11 虚拟末端迁移","M12 观察与运动想象"});
            GUILayout.Label(notice);
            GUILayout.Label("   桌面视角与模拟输入仅用于软件验证。PICO 光学追踪需另开头显应用。");
            GUILayout.EndScrollView();GUILayout.EndArea();
            GUI.skin.font=old;
        }
        void Grid(string title,int start,string[] names){
            GUILayout.Label(title);
            for(int i=0;i<names.Length;i++){
                if(i%3==0)GUILayout.BeginHorizontal();
                if(GUILayout.Button(names[i],GUILayout.Height(36),GUILayout.Width((Mathf.Min(900,Screen.width-24)-40)/3))){if(start+i==ChairIndex)OpenChair(false);else Open(start+i);}
#if UNITY_EDITOR
                if(menuRects!=null && Event.current.type==EventType.Repaint)
                    menuRects[start+i-1]=GUILayoutUtility.GetLastRect();
#endif
                if(i%3==2 || i==names.Length-1)GUILayout.EndHorizontal();
            }
            GUILayout.Space(12);
        }
    }
}
