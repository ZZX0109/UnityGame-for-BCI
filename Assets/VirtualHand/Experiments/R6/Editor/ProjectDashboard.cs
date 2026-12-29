using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Neuralife.Integration;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.G2;

namespace Neuralife.R6.Editor
{
    [InitializeOnLoad]
    public sealed class ProjectDashboard : EditorWindow
    {
        const string Pending = "Neuralife.Unified.Start";
        const string Restart = "Neuralife.Unified.Restart";
        static readonly string[] Vr = {
            "BareHandFreedom/BareHandFreedomLab", "BareHandFreedom/BareHandDualArmsLab",
            "BareHandFreedom/DailyTaskLab", "RehabGloveVR/NeuralifeGloveVRLab"
        };
        static readonly string[] Tips = {
            "选择任务。手动抓握用腕部和手指面板，生活任务可另选预设回放。",
            "复位中立后，逐侧调节肩、肘、腕和手指。",
            "选择操作，用 Step 单步观察接触。回放与手动成绩分开。",
            "选择 Keyboard 或 Piano，打开 Hand controls。",
            "选择人体外观，逐侧调节关节或足部目标。",
            "检查页面输入来源。头向演示不能作为眼动记录。",
            "Orbit 对照。E50 预览使用上方单独入口。",
            "使用模拟输入，进入训练前核对标定。",
            "选择手动或模拟点输入，不连接设备。",
            "使用内置仿真，历史 EEG 需独立验证授权数据包。",
            "先标定手指，再开始试次。", "选择任务，区分辅助状态与自主结果。",
            "先设置 STUDIO_PYTHON，再选择虚拟模型并开始。合成输入和历史回放分开记录。"
        };
        internal static void ValidateEntries()
        {
            var paths=UnifiedDesk.Paths;
            if(Tips.Length!=paths.Length || UnifiedDesk.Names.Length!=paths.Length ||
               paths.Distinct().Count()!=paths.Length || paths.Any(p=>!File.Exists(p)) ||
               Tips.Any(string.IsNullOrWhiteSpace) || UnifiedDesk.Names.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException("桌面入口名称、场景与操作提示必须逐项对应");
            Debug.Log("[Unified] verified dashboard entries="+paths.Length);
        }
        void OnFocus(){revision=UnifiedBuild.Branch()+"   "+UnifiedBuild.Revision();}
        static readonly string[] Pages = {"A EMG","B Door","C Sponge","D Key","E Reach","F Exo"};
        [SerializeField] int tab, scene, task, vr, feed, page, module;
        Vector2 scroll;
        string revision;
        static ProjectDashboard(){EditorApplication.playModeStateChanged += State;}
        [MenuItem("Neuralife/00. Project Dashboard",false,0)]
        static void ShowDesk(){GetWindow<ProjectDashboard>("Neuralife");}
        void OnEnable(){OnFocus();}
        static void State(PlayModeStateChange state)
        {
            if(state==PlayModeStateChange.EnteredEditMode){
                SessionState.EraseString(Pending);
                if(SessionState.GetBool(Restart,false)){
                    SessionState.EraseBool(Restart);
                    EditorApplication.delayCall+=()=>GetWindow<ProjectDashboard>().RunCurrent();
                }
            }
            if(state!=PlayModeStateChange.EnteredPlayMode)return;
            var action=SessionState.GetString(Pending,"");
            SessionState.EraseString(Pending);
            if(action.Length==0)return;
            EditorApplication.delayCall+=()=>{
                if(!EditorApplication.isPlaying)return;
                if(action=="E50"){
                    var root=UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
                    foreach(var go in root)if(BreakfastStation.Install(go))return;
                    Debug.LogError("E50 未加载");
                    return;
                }
                if(action.StartsWith("Dual/")){
                    int id=int.Parse(action.Substring(5));
                    if(id==4){
                        var arm=FindObjectOfType<InspireLab>();
                        if(arm)arm.StartAdaptive(0,.044f,0,false,true,true);
                        else Debug.LogError("缺少七轴臂场景");
                    }else{
                        var desk=new GameObject("Offline").AddComponent<UnifiedDesk>();
                        desk.branch=UnifiedBuild.Branch();desk.revision=UnifiedBuild.Revision();desk.OpenDual(id);
                    }
                    return;
                }
                if(action.StartsWith("RH5/")){
                    var lab=FindObjectOfType<InspireLab>();
                    if(lab)lab.Switch(action=="RH5/0"?Feed.Manual:Feed.Points);
                    else Debug.LogError("缺少 InspireLab 组件");
                    return;
                }
                var shelf=FindObjectOfType<HandTaskShelf>();
                if(!shelf||!shelf.EnterLoaded(action))Debug.LogError("任务未启动，请检查场景和试次状态 "+action);
            };
        }
        string SelectedPath => tab==1 ? UnifiedDesk.Root+Vr[vr]+".unity" : UnifiedDesk.Paths[scene];
        void RunCurrent(){
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            if(tab==0){
                if(scene==0)SessionState.SetString(Pending,HandTaskShelf.Items.Where(i=>i.path==HandTaskShelf.Desk).ElementAt(task).action);
                if(SelectedPath==UnifiedDesk.ArmPath)SessionState.SetString(Pending,"RH5/"+feed);
            }
            EditorApplication.isPlaying=true;
        }
        static void Menu(string name){
            if(!EditorApplication.ExecuteMenuItem("Neuralife/"+name))Debug.LogError("缺少菜单 "+name);
        }
        void OnGUI(){
            scroll=EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Label("NEURALIFE     /     Unified   2026.12.28",EditorStyles.boldLabel);
            EditorGUILayout.SelectableLabel(revision,GUILayout.Height(20));
            var playing=EditorApplication.isPlayingOrWillChangePlaymode;
            EditorGUILayout.HelpBox((playing?"运行或切换中   ":"编辑中   ")+UnityEngine.SceneManagement.SceneManager.GetActiveScene().name+
                "    •    "+EditorUserBuildSettings.activeBuildTarget+"    •    未经人工验收",MessageType.Info);
            using(new EditorGUI.DisabledScope(playing)){
                tab=GUILayout.Toolbar(tab,new[]{"桌面模拟","VR 场景","研究与康复","外骨骼与遥操作"});
                GUILayout.Space(8);
                if(tab==3){
                    EditorGUILayout.HelpBox("仅限软件模拟 · F5 重开面板 · 退出前请导出。七轴臂使用原场景。",MessageType.Info);
                    for(int i=0;i<DualPanel.Titles.Length;i++){
                        if(!GUILayout.Button("EX0"+(i+1)+"  "+DualPanel.Titles[i],GUILayout.Height(30)))continue;
                        if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())break;
                        if(i==4)EditorSceneManager.OpenScene(UnifiedDesk.ArmPath);
                        else {
                            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                            new GameObject("Camera").AddComponent<Camera>();
                        }
                        SessionState.SetString(Pending,"Dual/"+i);
                        EditorApplication.isPlaying=true;break;
                    }
                }else if(tab==2){
                    page=EditorGUILayout.Popup("R6 模块",page,Pages);
                    if(GUILayout.Button("打开 R6 模块与联合任务"))Menu("R6/"+Pages[page]);
                    module=EditorGUILayout.IntSlider("R5 任务",module+1,1,12)-1;
                    if(GUILayout.Button("打开康复 M"+(module+1).ToString("00")))Menu("R5/M"+(module+1).ToString("00"));
                    if(GUILayout.Button("R4 物体、工具与触觉模拟"))Menu("R4/Open Interaction Lab");
                    EditorGUILayout.HelpBox("打开后按 Play。EEG / EMG 离线诊断与共享控制检查见 Research Hub。",MessageType.None);
                }else{
                    if(tab==0){
                        using(new EditorGUILayout.HorizontalScope()){
                            foreach(bool breakfast in new[]{false,true}){
                                if(!GUILayout.Button(breakfast?"早餐订单 · 独立鼠标练习":"鹅湾经典 · 鼠标",GUILayout.Height(30)))continue;
                                if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())break;
                                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                                var root=new GameObject(breakfast?UnifiedDesk.Breakfast:UnifiedDesk.Classic);
                                UnifiedDesk.SetupGame(root,breakfast);
                                EditorApplication.isPlaying=true;
                                break;
                            }
                        }
                        if(GUILayout.Button("E50 轮椅预览 · 未标定 · 驻车后 B/K/L 早餐",GUILayout.Height(30)) &&
                            EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()){
                            EditorSceneManager.OpenScene(UnifiedDesk.ChairPath);
                            SessionState.SetBool("Neuralife.E50Once",true);
                            SessionState.SetString(Pending,"E50");
                            EditorApplication.isPlaying=true;
                        }
                        scene=EditorGUILayout.Popup("虚拟模块",scene,UnifiedDesk.Names);
                        if(scene==0)task=EditorGUILayout.Popup("桌面任务",task,HandTaskShelf.Items.Where(i=>i.path==HandTaskShelf.Desk).Select(i=>i.code+"   "+i.title).ToArray());
                        if(SelectedPath==UnifiedDesk.ArmPath)feed=EditorGUILayout.Popup("输入源",feed,new[]{"手动","模拟点"});
                        EditorGUILayout.HelpBox(Tips[scene],MessageType.None);
                    }else{
                        vr=EditorGUILayout.Popup("PICO",vr,new[]{"裸手","双臂","五项生活任务","手套 VR"});
                        EditorGUILayout.HelpBox("仅打开工程场景。需要 Android 模块、PICO OpenXR 和头显才能验收追踪。此处不安装或连接设备。",MessageType.Warning);
                    }
                    if(!File.Exists(SelectedPath))EditorGUILayout.HelpBox("缺少 "+SelectedPath,MessageType.Error);
                    else if(GUILayout.Button(tab==0?"打开并运行":"打开 VR 场景",GUILayout.Height(32))&&EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()){
                        EditorSceneManager.OpenScene(SelectedPath);
                        if(tab==0)RunCurrent();
                    }
                }
            }
            using(new EditorGUI.DisabledScope(!EditorApplication.isPlaying)){
                if(GUILayout.Button("停止并返回导航"))EditorApplication.isPlaying=false;
                using(new EditorGUI.DisabledScope(tab!=0||UnityEngine.SceneManagement.SceneManager.GetActiveScene().path!=SelectedPath)){
                    if(GUILayout.Button("重新开始当前桌面试次")){
                        SessionState.SetBool(Restart,true);EditorApplication.isPlaying=false;
                    }
                }
            }
            if(GUILayout.Button("Research Hub   /   离线诊断与验收"))ResearchHubWindow.ShowHub();
            if(GUILayout.Button("导出本地编辑器日志（含本机路径，请勿上传）")){
                var path=EditorUtility.SaveFilePanel("选择新的日志文件","","Neuralife-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"),"log");
                if(path.Length>0){
                    using(var input=new FileStream(Application.consoleLogPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
                    using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write))input.CopyTo(output);
                }
            }
            EditorGUILayout.EndScrollView();
        }
    }
}
