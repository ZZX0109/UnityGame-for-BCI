using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Linq;
using System.IO;
using System.Text;
using UnityEngine;
using Neuralife.VirtualHand.UpperLimb;
using Process=System.Diagnostics.Process;

namespace Neuralife.G2
{
    [DefaultExecutionOrder(-150)]
    public sealed partial class EEGStudio:MonoBehaviour
    {
        [Serializable] class Init { public bool history; public int epoch; public string file,record,recalc,build,session; }
        [Serializable] class Knobs { public float amp=9,hz=10,noise=.35f,line; public int ch=12; public bool flat; }
        public Camera cam;
        public BilateralUpperLimbController body;
        GameObject stand;
        BenchView view;
        StudioMotion motion;
        AppliedIntent feedback;
        SignalRow row;
        string state="未开始",result="—",error="",session,folder="",file="",review;
        int route=1,side=1,axis,epoch,locks,requested,detail=-1;
        bool history,record,waiting,ready,logNext,testing;
        double clock,deadline;
        float yaw,pitch,zoom;
        Knobs knobs=new Knobs();
        Process proc;
        ConcurrentQueue<string> queue;
        StreamWriter log;
        string[] names;
        Font font;
        Material bodyColor,clothingColor;
        static double Now=>StudioMotion.Now;
        static string LocalPath(string variable,string fallback)
        {
            string path=Environment.GetEnvironmentVariable(variable);
            if(string.IsNullOrEmpty(path))path=fallback;
            if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\")||path.StartsWith("//")
                ||new DriveInfo(Path.GetPathRoot(path)).DriveType==DriveType.Network)
                throw new InvalidOperationException(variable+" 仅允许本地绝对路径");
            return Path.GetFullPath(path);
        }
        public static System.Diagnostics.ProcessStartInfo Decoder()
        {
            if(Application.platform!=RuntimePlatform.WindowsEditor&&Application.platform!=RuntimePlatform.WindowsPlayer)
                throw new PlatformNotSupportedException("离线工作站仅支持 Windows");
            var project=Path.GetDirectoryName(Application.dataPath);
            var root=LocalPath("STUDIO_SIGNAL",Application.isEditor?Path.Combine(project,"Tools","EEGStudio","runtime"):Path.Combine(project,"Signal"));
            var exe=LocalPath("STUDIO_PYTHON",Path.Combine(root,"python.exe"));
            if(!string.Equals(Path.GetFileName(exe),"python.exe",StringComparison.OrdinalIgnoreCase)
                ||!File.Exists(exe)||!File.Exists(Path.Combine(root,"worker.py")))
                throw new FileNotFoundException("缺少本地解码器，请检查 STUDIO_SIGNAL 和 STUDIO_PYTHON");
            return new System.Diagnostics.ProcessStartInfo(exe,"-E -s -B -X utf8 -u worker.py"){
                WorkingDirectory=root, RedirectStandardOutput=true, RedirectStandardInput=true,
                StandardOutputEncoding=Encoding.UTF8, UseShellExecute=false, CreateNoWindow=true
            };
        }
        string recordings=>Path.Combine(Application.persistentDataPath,"Sessions");
        void Start()
        {
            started=true;
            priorFps=Application.targetFrameRate;priorBackground=Application.runInBackground;
            Application.targetFrameRate=60;Application.runInBackground=true;
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei","Arial"},18);
            cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=C("101d2d");cam.nearClipPlane=.005f;cam.farClipPlane=24;
            try{
                foreach(var name in new[]{"G2Model","ArmModel"})if(!Resources.Load<TextAsset>(name))throw new Exception("缺失模型："+name);
                var visibility=FindObjectOfType<Neuralife.VirtualHand.Body.FirstPersonVisibility>();
                if(visibility){visibility.SetFirstPerson(false);visibility.enabled=false;}
                foreach(var helper in FindObjectsOfType<MeshRenderer>())if(helper.gameObject.scene==gameObject.scene)helper.enabled=false;
                foreach(var mesh in FindObjectsOfType<SkinnedMeshRenderer>()){
                    if(mesh.gameObject.scene!=gameObject.scene)continue;
                    if(mesh.name=="Body"||mesh.name=="Head"||mesh.name=="Torso garment"||mesh.name=="Clothing"){
                        mesh.enabled=true;mesh.forceRenderingOff=false;mesh.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.On;
                        if(mesh.name!="Head"){
                            if(!bodyColor)bodyColor=new Material(Shader.Find("Standard")){color=C("649aba")};
                            if(!clothingColor)clothingColor=new Material(Shader.Find("Standard")){color=C("27527b")};
                            var mat=mesh.name=="Body"?bodyColor:clothingColor;
                            mesh.sharedMaterials=Enumerable.Repeat(mat,Math.Max(1,mesh.sharedMaterials.Length)).ToArray();
                        }
                    }
                }
                stand=new GameObject("DEX stage");stand.transform.position=Vector3.right*6;
                view=new BenchView(stand.transform,cam,Mechanism.Load());
                ResetView();NewSession();motion.Dispose();
                if(Directory.Exists(recordings))folder=Directory.GetDirectories(recordings).Where(x=>File.Exists(Path.Combine(x,"manifest.json"))).OrderByDescending(x=>x).FirstOrDefault()??"";
                var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"--studio-review");
                if(i>=0&&i+1<args.Length){review=args[i+1];Directory.CreateDirectory(review);testing=true;StartCoroutine(Review());}
            }catch(Exception ex){error=ex.Message;Debug.LogException(ex);}
        }
        void NewSession()
        {
            motion?.Dispose();epoch++;session="S"+Guid.NewGuid().ToString("N").Substring(0,16);
            motion=new StudioMotion(route,axis,side,body,session,epoch,motion);motion.setup.armLocks=locks;
            stand.SetActive(route!=0);row=null;result="—";detail=-1;
        }
        void Select(int n,int a,int s)
        {
            Stop("未开始");route=n;axis=a;side=s;locks=0;NewSession();motion.Dispose();ResetView();
        }
        void ResetView(){yaw=route==0?146:route==1?24:-32;pitch=route==1?8:16;zoom=route==0?.49f:route==1?.158f:.445f;}
        void Stop(string why)
        {
            motion?.Dispose();state=why;ready=waiting=logNext=false;result="—";row=null;
            if(proc!=null){try{if(!proc.HasExited){proc.StandardInput.Close();if(!proc.WaitForExit(130))proc.Kill();}}catch{}proc.Dispose();proc=null;}
            log?.Dispose();log=null;
        }
        void Begin(bool calc=false)
        {
            Stop(calc?"重算中":"正在准备");NewSession();
            try{
                if(calc&&folder=="")throw new Exception("暂无录制");
                if(!calc&&history&&(!Path.IsPathFullyQualified(file)||file.StartsWith(@"\\")||new DriveInfo(Path.GetPathRoot(file)).DriveType==DriveType.Network||!File.Exists(file)))throw new Exception("请填写已授权的本地 GDF 路径");
                var decoder=Decoder();
                var root=decoder.WorkingDirectory;
                if(!calc&&history&&(!File.Exists(Path.Combine(root,"s02.npz"))||!File.Exists(Path.Combine(root,"s02.json"))))throw new Exception("缺失 S02 冻结模型");
                string dst="";
                if(record&&!calc){dst=folder=Path.Combine(testing?review:recordings,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+session);Directory.CreateDirectory(dst);log=new StreamWriter(Path.Combine(dst,"applied.ndjson"),false,new UTF8Encoding(false)){AutoFlush=true};}
                var q=queue=new ConcurrentQueue<string>();
                decoder.RedirectStandardError=true;
                proc=new Process{StartInfo=decoder};
                proc.OutputDataReceived+=(o,e)=>{if(e.Data!=null)q.Enqueue(e.Data);};
                proc.ErrorDataReceived+=(o,e)=>{if(e.Data!=null)Debug.LogWarning(e.Data);};
                proc.Start();proc.BeginOutputReadLine();proc.BeginErrorReadLine();
                Write(new Init{session=session,epoch=epoch,record=dst,history=history,file=file,recalc=calc?folder:"",build=Application.version});
                deadline=Now+(calc?3600:60);
            }catch(Exception ex){Stop(ex.Message);}
        }
        void Write(object x)
        {
            var b=Encoding.UTF8.GetBytes(JsonUtility.ToJson(x)+"\n");var stream=proc.StandardInput.BaseStream;stream.Write(b,0,b.Length);stream.Flush();
        }
        void Update()
        {
            if(proc==null)return;
            try{
                if(queue.TryDequeue(out var msg)){
                    var x=JsonUtility.FromJson<SignalRow>(msg);
                    switch(x.kind){
                        case "ready": names=x.channels;knobs.ch=Array.IndexOf(names,"C3");clock=Now;requested=0;ready=true;state="积窗中";break;
                        case "done":Stop("已重算 "+x.end+" 块 · 见记录目录");return;
                        case "eof":Stop("已到文件末尾");return;
                        case "error":Stop("解码失败 · "+x.reason);return;
                        case "row":
                            if(!waiting||x.session!=session||x.epoch!=epoch||x.seq!=requested||x.fs!=(history?512:250)||x.end!=requested*(history?128:25)){Stop("样本时序错误");return;}
                            waiting=false;row=x;var a=motion.Accept(x,clock+x.end/(double)x.fs);
                            result=a.result;logNext=true;state=x.reason=="WAIT"?"积窗中":"运行中";
                            if(result=="stale"){log?.WriteLine(JsonUtility.ToJson(a));Stop("窗口迟到，请重新开始");return;}break;
                        default:Stop("未知数据");return;
                    }
                }
                if(proc.HasExited&&queue.IsEmpty){Stop("解码进程退出");return;}
                if(!ready){if(Now>deadline)Stop("启动超时");return;}
                var due=clock+(requested+(waiting?0:1))*(history?.25:.1);
                if(Now-due>.25){Stop("解码延迟，已停动");return;}
                if(!waiting&&Now>=due){Write(knobs);requested++;waiting=true;}
                motion.Tick(Time.unscaledDeltaTime);
            }catch(Exception ex){Stop("解码中断 · "+ex.Message);}
        }
        void LateUpdate()
        {
            if(motion==null)return;
            feedback=motion.Read();
            if(logNext){log?.WriteLine(JsonUtility.ToJson(feedback));logNext=false;
                if(testing&&history)Debug.Log("[Studio] history-window "+row.seq+" "+row.command+" ms="+row.ms+" sdkToReadMs="+((feedback.feedback-feedback.apply)*1000));}
            if(route!=0)view.DisplayStudio(motion.q,motion.setup,motion.arm);
            cam.cullingMask=-1;cam.rect=new Rect(.018f,.265f,.585f,.545f);cam.orthographic=true;cam.orthographicSize=zoom;
            var focus=route==0?body.trackingOrigin.position+Vector3.up*1.29f:stand.transform.position+(route==1?view.Focus:FK.World(new Vector3(-.24f,.018f,.236f)));
            cam.transform.rotation=Quaternion.Euler(pitch,yaw,0);cam.transform.position=focus-cam.transform.forward*2;
        }
        void OnApplicationFocus(bool focus){if(!focus&&!testing&&proc!=null)Stop("失焦暂停");}
        int priorFps;
        bool priorBackground,started;
        void OnDestroy()
        {
            Stop("退出");
            if(started)
            {
                Application.targetFrameRate=priorFps;
                Application.runInBackground=priorBackground;
                view?.Dispose();
            }
            if(stand)Destroy(stand);
            if(font)Destroy(font);
            if(bodyColor)Destroy(bodyColor);
            if(clothingColor)Destroy(clothingColor);
        }
    }
}
