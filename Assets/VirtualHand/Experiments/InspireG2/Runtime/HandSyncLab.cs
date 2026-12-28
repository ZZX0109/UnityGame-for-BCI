using System;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.RehabGlove;
using UnityEngine;

namespace Neuralife.G2
{
    [Serializable] public sealed class SyncFrame
    {
        public string session="HS03", trial, build, hand="Right",clock="sim_tick_25ms", intent,quality,
            source="SIM", device="ElenaFF / ZRH300-image / TianGong-01adf773-SI-1",
            origin="synthetic", nature="preset_targets_simulated_responses", assist="off",
            pressure="unavailable", sensor_bend="unavailable", tactile="simulated", units="control01,bend01,rad,mm";
        public int seq,t_ms,sdkSeq=-1,sdkMs=-1;
        public string sdkRun,termination,wristSource;
        public bool device_authorized;
        public float[] elena_goal,elena,glove_goal,glove,glove_pose_goal,glove_pose,rh5_goal,rh5,followers;
        public bool[] zone_valid;
        public string[] zone_state;
        public string followers_nature="estimated",glove_nature="estimated",rh5_nature="simulated";
        [NonSerialized] public LoadTrace EL,G,RH;
        // Unity otherwise serializes missing objects as populated default instances.
        public string ToLine()
        {
            static string Trace(LoadTrace s)
            {
                if(s==null)return "null";
                var slip=s.slip_mm?.ToString("R",System.Globalization.CultureInfo.InvariantCulture)??"null";
                return JsonUtility.ToJson(s).TrimEnd('}')+",\"slip_mm\":"+slip+"}";
            }
            return JsonUtility.ToJson(this).TrimEnd('}').Replace(":[]",":null")+
                ",\"EL\":"+Trace(EL)+",\"G\":"+Trace(G)+",\"RH\":"+Trace(RH)+"}";
        }
    }

    public sealed partial class HandSyncLab:MonoBehaviour
    {
        public GameObject elenaPair;
        public TextAsset intentDemo;
        public string revision;
        public HandSyncTrial Trial {get;private set;}
        public SyncFrame Row {get;private set;}
        public bool Playing=true;
        public float MotorSpeed { get; private set; } = 1;
        partial void BeginMotor(MotorSession motor);
        partial void ObserveMotor();
        public HandRigDriver Bare=>bare.driver;
        public HandRigDriver Worn=>wearer.driver;
        public SkinnedMeshRenderer Garment=>wearer.garment.GetComponent<SkinnedMeshRenderer>();
        public bool Detailed=>view.detailed;
        Mechanism model;
        SyncWearer bare,wearer;
        BenchView view;
        readonly Camera[] cameras=new Camera[3];
        readonly RenderTexture[] targets=new RenderTexture[3];
        Material material;
        public float[] InputPose {get;private set;}
        // Keep one bounded, synthetic manual take for deterministic re-simulation.
        const int MaxTake=40*120;
        readonly System.Collections.Generic.List<float[]> take=new System.Collections.Generic.List<float[]>();
        public bool Reviewing {get;private set;}
        public int LastFrame=>Trial.Motor!=null?(Trial.Motor.Duration+24)/25:Trial.History!=null?(Trial.History.EndMs+24)/25:Trial.Clip==SyncClip.Free?(Reviewing?take.Count-1:MaxTake-1):
            Trial.Clip==SyncClip.Replay?54:Trial.Clip==SyncClip.Fault?96:HandSyncTrial.Frames-1;
        double elapsed;
        string archivePath;
        bool redraw;
        Transform Group(string label,int i)
        {
            var root=new GameObject(label).transform;
            root.SetParent(transform,false);
            root.position=Vector3.right*(i*3);
            var cam=new GameObject(label+" view").AddComponent<Camera>();
            cam.transform.SetParent(transform,false);
            cam.enabled=false;cam.orthographic=true;cam.nearClipPlane=.005f;cam.farClipPlane=1.7f;
            cam.clearFlags=CameraClearFlags.SolidColor;
            cam.backgroundColor=new Color(.068f,.129f,.18f);
            cam.targetTexture=targets[i]=new RenderTexture(600,600,24);
            cameras[i]=cam;
            return root;
        }
        void Awake()
        {
            model=Mechanism.Load();
            material=new Material(Shader.Find("Standard")){color=new Color(.98f,.61f,.16f)};
            bare=new SyncWearer(elenaPair,Group("Elena",0),false,material);
            wearer=new SyncWearer(elenaPair,Group("ZRH300",1),true,material);
            var robot=Group("RH5DG2",2);
            view=new BenchView(robot,cameras[2],model);
            InputPose=(float[])PoseLibrary.OpenPose(bare.driver).Clone();
            Restart(SyncClip.Fist);
        }
        void OnDestroy()
        {
            EndRecord();Trial?.Motor?.Dispose();view?.Dispose();
            if(scopeImage)Destroy(scopeImage);
            Trial?.History?.Dispose();bare?.Dispose();wearer?.Dispose();
            foreach(var rt in targets)if(rt)Destroy(rt);
            if(material)Destroy(material);
        }
        public int WrapMode=2;
        public float InitialOffset,InitialYaw;
        public void Restart(SyncClip clip,string file=null,bool review=false,SdkHistory sdk=null,MotorSession motor=null)
        {
            if(Trial?.Motor!=null) StopMotor("switch");
            if(Trial?.History!=null){
                if(!Trial.Stopped)AbortHistory("switch");
                Trial.History.Dispose();
            }
            EndRecord();
            Reviewing=clip==SyncClip.Free && review && take.Count>0;
            if(!Reviewing)take.Clear();R2Replay replay=null;
            if(clip==SyncClip.Replay && sdk==null)
            {
                replay=new R2Replay();
                if(string.IsNullOrEmpty(file))
                {
                    file=Path.Combine(Application.persistentDataPath,"HS03-"+GetInstanceID()+".csv");
                    File.WriteAllText(file,intentDemo.text);
                }
                replay.Begin(-1,0,file);
            }
            archivePath=file;
            Trial=new HandSyncTrial(model,bare.driver,clip,replay,sdk,motor);
            if(motor!=null){Trial.WrapMode=2;BeginMotor(motor);}
            if(clip==SyncClip.Cylinder){
                Trial.Config.wrapOffset=InitialOffset; Trial.Config.wrapYaw=InitialYaw;
                Trial.WrapMode=WrapMode;
            }
            elapsed=0;
            bare.Reset();wearer.Reset();
            Advance();
        }
        public void Seek(int frame)
        {
            Playing=false;
            if(Trial.History!=null || Trial.Motor!=null)return;
            if(Trial.Clip==SyncClip.Free && !Reviewing)return;
            if(Trial.Clip==SyncClip.Free)frame=Mathf.Clamp(frame,0,LastFrame);
            if(frame<Trial.Index)Restart(Trial.Clip,archivePath,Reviewing);
            while(Trial.Index<frame && !Trial.Stopped)Advance();
        }
        public void Advance()
        {
            if(Trial.Motor==null){AdvanceCore();return;}
            if(Trial.Stopped)return;
            try
            {
                AdvanceCore();
                ObserveMotor();
            }
            catch(Exception ex)
            {
                StopMotor("simulation_error");
                Debug.LogException(ex);
            }
        }

        void AdvanceCore()
        {
            if(Trial.Stopped)return;
            var t=Trial;
            if(t.Clip==SyncClip.Free)
            {
                if(t.Index>=LastFrame){Playing=false;EndRecord();return;}
                if(Reviewing)Array.Copy(take[t.Index+1],InputPose,20);
            }
            bool active=t.Step(InputPose);
            if(!Reviewing && t.Clip==SyncClip.Free)take.Add((float[])t.Elena.Clone());
            Row=new SyncFrame{trial=t.Clip.ToString(),build=revision+"-S21",seq=t.Index,t_ms=t.Index*25,
                intent=t.Command,quality=t.Issue??"OK",source=t.Source,
                origin=Reviewing || t.Clip==SyncClip.Replay?"offline_replay":"synthetic"};
            if(t.Motor!=null)
            {
                var m=t.Motor;
                Row.session=m.Id;Row.trial=m.Task.ToString();Row.origin=m.Gate.Origin;
                Row.source=m.Gate.Last?.model;Row.nature="simulated_response";
                Row.assist=m.Assisted?"fixed_wrist":"off";
                Row.wristSource=m.Assisted?"support_gated_80mm":"stationary";
                Row.termination=m.Gate.Termination;
                if(!active){bare.Reset();wearer.Reset();}
            }
            if(t.History!=null)
            {
                var h=t.History;
                Row.sdkRun=h.Run;Row.sdkSeq=h.Sequence;Row.sdkMs=h.SampleMs;
                Row.source="history";Row.nature=h.Profile=="PRED"?"estimated":"preset";
                Row.trial="SDK-"+h.Profile;Row.termination=h.Termination;
                Row.assist="display_hold";Row.wristSource="fixed_test_lift_after_stable_support";
                if(active){
                    Row.EL=bare.Apply(t.Elena,t.Config);
                    Row.elena_goal=t.Elena;Row.elena=(float[])Bare.LastControls.Clone();
                    WriteFrame();redraw=true;return;
                }
                // STOP cancels the command, clears the solver and suppresses the stale image.
                bare.Reset();
            }
            if(!active){WriteFrame();EndRecord();Playing=false;redraw=true;return;}
            if(t.Config.wrap&&t.WrapMode>=3)Row.assist="glove_preposition_only";
            Row.EL=bare.Apply(t.Elena,t.Config);
            Row.G=wearer.Apply(t.Worn,t.Config,t.Bend?.requested);
            wearer.garment.Show(GloveView.Worn,t.Glove?.Bend,t.Glove==null?0:31,-1,true,false);
            Row.elena_goal=t.Elena;
            Row.elena=(float[])bare.driver.LastControls.Clone();
            if(t.Worn!=null && t.Config.wrap){
                Row.glove_pose_goal=t.Worn;
                Row.glove_pose=(float[])wearer.driver.LastControls.Clone();
            }
            Row.glove_goal=t.Bend?.requested; Row.glove=t.Glove?.Bend;
            Row.rh5_goal=t.Target.q; Row.rh5=t.Actual.q;Row.followers=t.Followers;
            Row.zone_valid=t.Actual.zones.Select(z=>z!=null && z.valid).ToArray();
            Row.zone_state=t.Actual.zones.Select(z=>z?.valid==true?z.state:"missing").ToArray();
            if(t.Config.wrap)
            {
                var motion=t.Robot.Motion;
                var gaps=new float[5];
                for(int d=0;d<5;d++)
                    gaps[d]=1000*ContactGeometry.Distance(t.Kinematics.pad[d],t.Config,
                        ContactGeometry.Center(t.Config)+motion.Relative,FK.Radius,out _,out _);
                Row.RH=LoadTrace.Read(motion,gaps,t.Actual.contacts,t.Config);
            }
            WriteFrame();
            redraw=true;
        }
        public void RenderViews(bool correctSurface=true)
        {
            if(Trial.Stopped)return;
            var t=Trial;
            if(correctSurface){bare.ResolveSurface();wearer.ResolveSurface();}
            else{bare.RestoreSurface();wearer.RestoreSurface();}
            if(t.History==null)view.Draw(t.Actual.q,null,t.Actual,t.Config,ContactGeometry.Center(t.Config),
                ContactGeometry.Axis(t.Config),false,t.Robot.Motion);
            for(int i=0;i<(t.History==null?3:1);i++)
            {
                var h=i==0?bare:wearer;
                var cam=cameras[i];
                bool robot=i==2;
                var focus=robot?Vector3.right*6+FK.World(new Vector3(.035f,0,.115f)+(t.Robot.Motion?.hand??Vector3.zero)):
                    h.root.position+h.focus;
                var dir=robot?new Vector3(.48f,-.24f,.84f).normalized:h.look;
                cam.orthographicSize=robot?.148f:.155f;
                cam.transform.SetPositionAndRotation(focus-dir*.55f,Quaternion.LookRotation(dir,robot?Vector3.up:h.Up));
                cam.Render();
            }
            redraw=false;
        }
        public Texture View(int i)=>targets[i];
        void Update()
        {
            if(!Playing || Trial.Stopped)return;
            if(Trial.Motor!=null)
            {
                if(Time.unscaledDeltaTime>.25f){StopMotor("timeout");return;}
                if(Trial.Motor.Waiting)
                {
                    try { Trial.Motor.Step(0); }
                    catch(Exception) { StopMotor("invalid_live"); }
                    if(Trial.Motor.Gate.Stopped)StopMotor(Trial.Motor.Gate.Termination);
                    return;
                }
                elapsed+=Time.unscaledDeltaTime*(Trial.Motor.Live?1:MotorSpeed);
                while(elapsed>=HandSyncTrial.Dt && !Trial.Stopped)
                {
                    elapsed-=HandSyncTrial.Dt;
                    Advance();
                }
                return;
            }
            if(Trial.History!=null && Time.unscaledDeltaTime>.25f){AbortHistory("timeout");return;}
            elapsed+=Math.Min(.15,Time.unscaledDeltaTime);
            while(elapsed>=HandSyncTrial.Dt && !Trial.Stopped)
            {
                if(Trial.Clip!=SyncClip.Replay && Trial.Index>=LastFrame)
                {EndRecord();Playing=false;break;}
                elapsed-=HandSyncTrial.Dt;
                Advance();
            }
        }
        void LateUpdate(){if(redraw)RenderViews();}
        public void StopMotor(string reason)
        {
            if(Trial?.Motor==null || Trial.Stopped)return;
            Playing=false;
            Trial.Halt(reason);
            reason=Trial.Issue;
            bare.Reset();wearer.Reset();
            Row=new SyncFrame{session=Trial.Motor.Id,trial=Trial.Motor.Task.ToString(),
                seq=Trial.Index+1,t_ms=(Trial.Index+1)*25,intent="STOP",termination=reason,
                origin=Trial.Motor.Gate.Origin,nature="simulated_response",source=Trial.Motor.Gate.Last?.model,
                quality=reason,assist=Trial.Motor.Assisted?"fixed_wrist":"off"};
            ObserveMotor();
        }
        public void AbortHistory(string reason)
        {
            StopMotor(reason);
            Playing=false;
            if(Trial?.History==null || Trial.Stopped)return;
            Trial.History.Cancel(reason);
            Advance();
        }
        void OnApplicationFocus(bool focus){if(!focus)AbortHistory("focus");}
        void OnApplicationPause(bool paused){if(paused)AbortHistory("pause");}
        void OnDisable(){if(Trial?.History!=null || Trial?.Motor!=null)AbortHistory("disabled");}
    }
}
