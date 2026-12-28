using System;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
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
            "Assets/Neuralife/Wheelchair/WheelchairIndoor.unity",Root+"RehabGlove/NeuralifeGloveLab.unity",
            Root+"InspireG2/InspireG2Lab.unity",Root+"InspireG2/HandSyncLab.unity",
            Root+"RehabGlove/NeuralifeHandAssessmentLab.unity",Root+"RehabGlove/NeuralifeRehabTrainingLab.unity",
            Root+"InspireG2/EEGStudio.unity"
        };
        public static readonly string[] Names={"桌面抓握","双臂与手指","掌内操作","键盘与钢琴","双腿与足部","眼动实验 • 桌面","虚拟轮椅","手套评估","RH5 灵巧手","三手联动","手部评估","康复训练","EEG Studio · 离线"};
        public string revision;
        static UnifiedDesk active;
        Vector2 scroll;
        Font font;
        bool loading;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        HandTaskShelf shelf;
#endif
        int current;
        string notice="";
        void Awake(){
            if(active && active!=this){Destroy(gameObject);return;}
            active=this;
            DontDestroyOnLoad(gameObject);
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei"},18);
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            shelf=gameObject.AddComponent<HandTaskShelf>();
            shelf.MenuFont=font;
#endif
            SceneManager.sceneLoaded+=Ready;
            Debug.Log("[Unified] Windows simulation "+revision);
        }
        int errors;
        // Only sampled during an explicit smoke run. IMGUI isn't part of Camera.Render.
        Rect[] menuRects;
        void CountError(string message,string trace,LogType type){
            if(type==LogType.Error||type==LogType.Assert||type==LogType.Exception)errors++;
        }
        System.Collections.IEnumerator Start(){
            string[] args=Environment.GetCommandLineArgs();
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
                if(requested==0)menuRects=new Rect[total-1];
                if(i>0)Open(requested);
                float limit=Time.realtimeSinceStartup+45;
                while(loading&&Time.realtimeSinceStartup<limit)yield return null;
                yield return new WaitForSecondsRealtime(1.2f);
                if(current!=requested||loading||Camera.allCamerasCount==0)
                    Debug.LogError("[Unified] scene not ready "+requested);
                // A hidden Windows player can return an empty swap chain. Capture
                // camera content independently of the desktop and IMGUI.
                if(Camera.allCamerasCount>0)
                    CaptureCamera(Path.Combine(output,i.ToString("00")+".png"));
                if(requested==0){
                    for(int n=0;n<menuRects.Length;n++){
                        var r=menuRects[n];
                        if(r.width<=0 || r.height<=0)
                            Debug.LogError("[Unified] missing menu button "+(n+1));
                        for(int j=0;j<n;j++)
                            if(r.Overlaps(menuRects[j]))Debug.LogError("[Unified] overlapping menu buttons "+(j+1)+" and "+(n+1));
                        Debug.Log("[Unified] menu "+(n+1)+" "+r);
                    }
                    menuRects=null;
                }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                if(requested==1 && current==1 && !loading)yield return CheckTasks(output);
#endif
                yield return new WaitForSecondsRealtime(.25f);
            }
            Application.logMessageReceived-=CountError;
            Debug.Log("[Unified] smoke scenes="+total+" errors="+errors);
            Application.Quit(errors==0?0:1);
        }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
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
        void OnDestroy(){if(active==this)SceneManager.sceneLoaded-=Ready;}
        void Ready(Scene scene,LoadSceneMode mode){
            if(mode!=LoadSceneMode.Single)return;
            loading=false;
            current=scene.buildIndex;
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
            if(Input.GetKeyDown(KeyCode.F1))Open(0);
            else if(Input.GetKeyDown(KeyCode.F5))Open(current);
        }
        void OnGUI(){
            if(current!=0||loading)return;
            var old=GUI.skin.font;
            GUI.skin.font=font;
            float width=Mathf.Min(900,Screen.width-24);
            GUILayout.BeginArea(new Rect((Screen.width-width)/2,16,width,Screen.height-32),GUI.skin.box);
            scroll=GUILayout.BeginScrollView(scroll);
            GUILayout.Space(18);
            GUILayout.Label("   NEURALIFE     /     研究与康复训练     •     Windows 模拟",new GUIStyle(GUI.skin.label){fontSize=24});
            GUILayout.Label("     "+revision+"      F1 返回目录     F5 重开当前场景     切换前请先保存试次");
            GUILayout.Space(16);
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
                if(GUILayout.Button(names[i],GUILayout.Height(36),GUILayout.Width((Mathf.Min(900,Screen.width-24)-40)/3)))Open(start+i);
                if(menuRects!=null && Event.current.type==EventType.Repaint)
                    menuRects[start+i-1]=GUILayoutUtility.GetLastRect();
                if(i%3==2 || i==names.Length-1)GUILayout.EndHorizontal();
            }
            GUILayout.Space(12);
        }
    }
}
