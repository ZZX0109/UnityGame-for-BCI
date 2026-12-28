using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.InputSystem.XR;
using Neuralife.VirtualHand.RehabGlove;
using UnityEngine.XR;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.GloveVR
{
    public enum ScreenMode { Setup, Align, Confirm, Live, Paused, Stop, Result, Replay, Settings, Grip, Tasks }
    public sealed partial class GloveVrLab : MonoBehaviour
    {
        public Camera head;
        public Transform space;
        public Transform[] wrist=new Transform[2];
        public Font font;
        public TextAsset build,exampleData;
        [HideInInspector] public string revision;
        readonly Dictionary<SkinnedMeshRenderer,Material> original=new();
        Material blue;
        public BareHandTrackingSource optical;
        public GloveRehabRuntime rig;
        public WristInput wristMode;
        public DigitInput digits;
        public int side=1;
        public bool contact;
        public Exercise task;
        public ScreenMode page;
        public readonly VrReadOnly device=new();
        public readonly WristFit[] fit=new WristFit[2];
        public readonly WristHistory[] history={new(),new()};
        public readonly float[][] bends={new float[5],new float[5]};
        public VrDesk desk;
        public ExerciseSession score;
        public int origin,segment,omitted;
        public HandRigDriver Driver(int i)=>i==0?rig.leftDriver:rig.rightDriver;
        public static SeatedHandSide Hand(int i)=>i==0?SeatedHandSide.Left:SeatedHandSide.Right;
        public bool Dual=>task==Exercise.Both;
        public bool Follow=>digits==DigitInput.Mirror||digits==DigitInput.MirrorOptical;
        public bool OpticalDigits=>digits==DigitInput.Optical||digits==DigitInput.MirrorOptical;
        public string Last {get;private set;}
        public string Root {get;private set;}
        public string note="";
        public string Reason {get;private set;}="";
        public bool simulation;
        public bool debug;
        public double DemoTime;
        public int liveWrites;
        public bool Aligned;
        internal bool proof;
        public VrPanel panel;
        VrRecord log;
        long lastDynamic=-1,sequence,lastEpoch=-1;
        int deviceEpoch;
        double now,start,lastInput,previous,clock;
        float below=.46f,distance=.42f;
        Timeline timeline;
        VrStep[] replay;
        bool freeze;
        float speed=1;
        readonly List<XRInputSubsystem> subsystems=new();
        string Key(int i)=>"Elena-2."+wristMode+"."+i;
        string FingerKey(int i)=>OpticalDigits?OptKey(i):Key(i)+"."+digits;
        string FingerFile(int i)=>Path.Combine(Root,FingerKey(i)+".json");
        public void Boot()
        {
            if(desk!=null)return;
            #if UNITY_STANDALONE_WIN || UNITY_EDITOR
            proof=Array.IndexOf(Environment.GetCommandLineArgs(),"-gloveProof")>=0;
            #endif
            simulation=Application.platform!=RuntimePlatform.Android;
            Root=Path.Combine(Application.persistentDataPath,"NeuralifeGloveVR");
            if(proof){Application.runInBackground=true;Root=Path.Combine(Environment.CurrentDirectory,"Proof",DateTime.UtcNow.ToString("yyyyMMddHHmmss"));}
            Directory.CreateDirectory(Root);
            SessionFiles.Recover(Root);
            if(string.IsNullOrEmpty(revision))revision=build.text.Trim();
            foreach(var folder in Directory.GetDirectories(Root)){
                if(!File.Exists(folder+"/vr.json")&&File.Exists(folder+"/wrist.jsonl")&&!File.Exists(folder+"/incomplete.txt"))
                    File.WriteAllText(folder+"/incomplete.txt","VR session not sealed");
            }
            Last=Directory.GetDirectories(Root).Where(x=>File.Exists(x+"/vr.json")&&!x.EndsWith(".part")).OrderBy(x=>x).LastOrDefault();
            if(simulation){
                head.GetComponent<TrackedPoseDriver>().enabled=false;
                head.transform.localPosition=Vector3.zero;head.transform.localRotation=Quaternion.Euler(28,0,0);
            }
            wristMode=simulation?WristInput.Simulated:WristInput.Optical;
            rig.enabled=false;rig.personalized=true;
            rig.Bind(device.Source);
            desk=new VrDesk(this);
            for(int i=0;i<2;i++)wear[i]=GloveVisualBinder.Mount(Driver(i),wrist[i]);
            panel=new VrPanel(this);
            if(simulation)Configure();else {side=1;QuickGrip(true);}
            #if UNITY_STANDALONE_WIN || UNITY_EDITOR
            if(proof)StartCoroutine(Array.IndexOf(Environment.GetCommandLineArgs(),"-wearCheck")>=0?WearCheck():Proof());
            else {
                var args=Environment.GetCommandLineArgs();int k=Array.IndexOf(args,"-gloveReview");
                if(k>=0&&k+1<args.Length){try{Replay(args[k+1]);}catch(Exception e){Fail(e);}}
            }
            #endif
        }
        void Start()=>Boot();
        void OnEnable()=>Application.onBeforeRender+=CheckOrigins;
        void OnDisable(){
            Application.onBeforeRender-=CheckOrigins;
            foreach(var sys in subsystems)sys.trackingOriginUpdated-=Recenter;
            subsystems.Clear();
        }
        void CheckOrigins(){
            if(subsystems.Count!=0||simulation)return;
            SubsystemManager.GetSubsystems(subsystems);
            foreach(var sys in subsystems)sys.trackingOriginUpdated+=Recenter;
        }
        void Recenter(XRInputSubsystem sys){
            Interrupt("origin");Aligned=false;origin++;Clear();
            if(log!=null)Page(ScreenMode.Align);
            panel?.Place(true);
        }
        void OnApplicationFocus(bool focus){if(!focus&&!proof)Interrupt("focus");}
        void OnApplicationPause(bool pause){if(pause&&!proof){Interrupt("suspend");poseReady=false;}}
        void OnApplicationQuit(){if(log!=null)Finish("quit");}
        void OnDestroy(){log?.Dispose();timeline?.Dispose();if(blue)Destroy(blue);}
        readonly GloveVisualBinder[] wear=new GloveVisualBinder[2];
        public GloveView View { get; private set; }
        public string ModelName=>View==GloveView.Bare?"裸手":View==GloveView.Worn?"示意手套":"手套诊断";
        int VisualMask(int i)
        {
            if(!wrist[i].gameObject.activeSelf)return 0;
            if(page==ScreenMode.Replay && timeline!=null && timeline.Count>0){
                var row=replay[timeline.Count-1];
                return (row.mirrored?side:i)==0?(row.leftSeq>0?31:0):(row.rightSeq>0?31:0);
            }
            if(page!=ScreenMode.Live)return 0;
            int from=Follow?side:i;
            return rig.Processed[from]?.ValidMask??0;
        }
        int SupportMask(int i)=>i!=side||!contact?-1:
            page==ScreenMode.Replay?(timeline.Count>0 && replay[timeline.Count-1].geometry?replay[timeline.Count-1].mask:-1):
            page==ScreenMode.Live&&rig.Processed[i]!=null?score.Support.Mask:-1;
        void LateUpdate()
        {
            for(int i=0;i<2;i++)if(wear[i]){
                bool mirror=Follow&&i!=side;
                wear[i].Show(View,bends[i],VisualMask(i),Math.Max(0,SupportMask(i)),
                    digits==DigitInput.Demo||digits==DigitInput.Mirror,mirror);
            }
        }
        public string VisualDetail(){
            string Line(int i)=>GloveVisualBinder.Diagnostics(i,bends[i],VisualMask(i),SupportMask(i));
            return Dual?Line(0)+"\n"+Line(1):Line(side)+(Follow?"   对侧镜像示范":"");
        }
        void VisualSource()
        {
            if(!blue)blue=new Material(desk.post.GetComponent<Renderer>().sharedMaterial){color=VrDesk.Ink(0x2FB9EA)};
            for(int i=0;i<2;i++)foreach(var skin in wrist[i].GetComponentsInChildren<SkinnedMeshRenderer>(true)){
                if(skin.TryGetComponent<GloveVisualBinder>(out _))continue;
                if(!original.ContainsKey(skin))original[skin]=skin.sharedMaterial;
                skin.sharedMaterial=Follow&&i!=side?blue:original[skin];
            }
        }
        void Update()
        {
            if(proof)return;
            try
            {
                now=Time.realtimeSinceStartupAsDouble;
                if(!poseReady && !simulation && head.transform.forward.sqrMagnitude>.5f){
                    if(UnityEngine.XR.InputDevices.GetDeviceAtXRNode(XRNode.Head).TryGetFeatureValue(CommonUsages.isTracked,out bool valid)&&valid){
                        poseReady=true;if(!Aligned){Position(false);if(log!=null)Page(ScreenMode.Align);}
                    }
                }
                if(!simulation&&poseReady&&(!UnityEngine.XR.InputDevices.GetDeviceAtXRNode(XRNode.Head).TryGetFeatureValue(CommonUsages.isTracked,out bool ok)||!ok)){
                    Interrupt("head");poseReady=false;Aligned=false;return;
                }
                panel.Input();
                if(page==ScreenMode.Live&&!simulation&&panel.Hovering){panel.Draw();return;}
                if(page==ScreenMode.Replay){Playback(Time.unscaledDeltaTime);panel.Draw();return;}
                if(page==ScreenMode.Live)log.Frame(Time.unscaledDeltaTime);
                Step(now);
                if(!contact||page!=ScreenMode.Live)desk.Feedback(page==ScreenMode.Live?score:null);
                panel.Draw();
            }
            catch(Exception e){Fail(e);}
        }
        bool poseReady;
        void Fail(Exception e){
            Debug.LogException(e);note="记录或输入异常，请检查后重试";
            log?.Dispose();log=null;timeline?.Dispose();timeline=null;
            page=ScreenMode.Setup;panel.Refresh();
        }
        void Clear()
        {
            window.Reset();desk.ResetSurface();adjustUntil=closeUntil=nextDirection=0;
            rig.ClearObservations();device.Flush();segment++;
            foreach(var h in history)h.Reset();
            previous=0;lastInput=now;
        }
        readonly CurlWindow window=new();
        readonly GloveFrame[] preview={GloveFrame.Neutral(SeatedHandSide.Left,0,GloveProvenance.Preset,"preview"),
            GloveFrame.Neutral(SeatedHandSide.Right,0,GloveProvenance.Preset,"preview")};
        double previewAt=double.NegativeInfinity;
        public bool PreviewReady=>now-previewAt<=.15;
        string OptKey(int i)=>"Elena-2.Optical.fingers."+i;
        // Explicit initial optical response, independent of the wrist source. Saved personal spans take precedence.
        internal static FitProfile DefaultResponse(string key)=>new FitProfile{
            key=key,version="optical-v2",open=new[]{.19f,.05f,.06f,.04f,.04f},
            closed=new[]{.64f,.76f,.76f,.74f,.72f},middle=new[]{.5f,.5f,.5f,.5f,.5f}};
        void PreviewFingers(bool fresh){
            if(!fresh||!OpticalDigits)return;
            for(int i=0;i<2;i++){
                if(Follow&&i!=side||page==ScreenMode.Live&&(Dual||i==side))continue;
                var joints=Optical(i);
                var value=preview[i];
                if(!(i==0?optical.LeftFresh:optical.RightFresh)||!joints.IsTracked||
                   now-joints.UpdatedAt>.15||!VrMath.Optical(joints,value.Bend)){
                    if(i==side){window.Reset();previewAt=double.NegativeInfinity;}
                    continue;
                }
                if(i==side){previewAt=joints.UpdatedAt;window.Add(previewAt,value.Bend);}
                var fitProfile=rig.Fit[i];
                if(fitProfile!=null)for(int j=0;j<5;j++)value.Bend[j]=fitProfile.Normalize(j,value.Bend[j]);
                Display(i,value);
                if(Follow)Display(1-i,GloveMirror.Mirror(value,Hand(1-i),1));
            }
        }
        void QuickGrip(bool spatial){
            task=Exercise.Ball;digits=DigitInput.Optical;contact=spatial;
            wristMode=spatial?WristInput.Optical:WristInput.Fixed;
            Configure();Page(ScreenMode.Grip);
        }
        public void Configure()
        {
            if(log!=null)Finish("change");
            timeline?.Dispose();timeline=null;
            Clear();score=null;Reason="";note="";open=null;previewAt=double.NegativeInfinity;Aligned=false;sequence=0;lastDynamic=-1;
            if(Follow&&Dual)task=Exercise.Ball;
            if((task!=Exercise.Ball&&task!=Exercise.Opposition)||wristMode==WristInput.Fixed)contact=false;
            rig.presentation=task;
            for(int i=0;i<2;i++){
                var key=Key(i);
                fit[i]=!proof&&PlayerPrefs.HasKey(key)?JsonUtility.FromJson<WristFit>(PlayerPrefs.GetString(key)):new WristFit{side=i,source=wristMode.ToString()};
                rig.Fit[i]=OpticalDigits?DefaultResponse(FingerKey(i)):null;
                if(File.Exists(FingerFile(i))){
                    var f=JsonUtility.FromJson<FitProfile>(File.ReadAllText(FingerFile(i)));
                    if(f.Valid(FingerKey(i)))rig.Fit[i]=f;
                }
                wrist[i].gameObject.SetActive(true);
                Display(i,GloveFrame.Neutral(Hand(i),0,GloveProvenance.Preset,"rest"));
            }
            VisualSource();
            page=ScreenMode.Setup;
            if(origin==0||proof)Position(false);
            else desk.Place();
            panel.Refresh();
        }
        public void Position(bool confirm)
        {
            var q=VrMath.Anchor(new Pose(head.transform.position,head.transform.rotation),below,distance);
            desk.root.SetPositionAndRotation(q.position,q.rotation);
            desk.Place();panel.Place();origin++;Clear();
            for(int i=0;i<2;i++)WriteWrist(i,desk.Mark(i));
            Aligned=confirm;
        }
        void WriteWrist(int i,Pose pose)=>wrist[i].SetPositionAndRotation(pose.position,pose.rotation);
        public void ApplyLocal(int i,Pose pose)
        {
            var p=fit[i].Apply(pose);
            wrist[i].SetLocalPositionAndRotation(p.position,p.rotation);
        }
        public void Display(int i,GloveFrame f)
        {
            rig.Display(f);Array.Copy(f.Bend,bends[i],5);
            var actual=Driver(i).LastControls;
            for(int j=0;j<20;j++)if(Mathf.Abs(actual[j]-rig.Channels(i)[j])>1e-5f)throw new Exception("Competing finger writer");
        }
        internal BareHandJointFrame Optical(int i)=>i==0?optical.Left:optical.Right;
        bool Must(int i)=>i==side||Dual;
        public Pose Local(Pose p)=>new Pose(space.InverseTransformPoint(p.position),Quaternion.Inverse(space.rotation)*p.rotation);
        void Capture(double time,bool fresh)
        {
            for(int i=0;i<2;i++){
                if(Follow&&i!=side){wrist[i].gameObject.SetActive(true);WriteWrist(i,desk.Mark(i));continue;}
                bool visible=true;
                if(wristMode==WristInput.Optical){
                    var frame=Optical(i);
                    visible=frame.TryGetJoint(XRHandJointID.Wrist,out Pose p)&&time-frame.UpdatedAt<=.15;
                    if(fresh){
                        var w=WristSample.At(optical.DynamicSequence,optical.Epoch,time,p);
                        w.valid=w.valid&&visible&&(i==0?optical.LeftFresh:optical.RightFresh);
                        if(w.valid)w.time=frame.UpdatedAt;
                        history[i].Add(w);
                    }
                    visible&=history[i].Latest.valid;
                }else{
                    var mark=desk.Mark(i);
                    if(wristMode==WristInput.Simulated&&Must(i)&&contact){
                        float mix=digits==DigitInput.Manual?ManualAmount():VrMath.Wave(DemoTime);
                        mark.position-=desk.root.forward*(.072f*(1-Mathf.Clamp01(mix*2.8f)));
                    }
                    // Synthetic wrists are evaluated at the optical observation time, never retimed after pairing.
                    double stamp=OpticalDigits&&fresh&&Optical(i).IsTracked?Optical(i).UpdatedAt:time;
                    if(!OpticalDigits||fresh)history[i].Add(WristSample.At(sequence,origin,stamp,Local(mark)));
                    visible=history[i].Latest.valid;
                }
                if(wrist[i].gameObject.activeSelf!=visible)wrist[i].gameObject.SetActive(visible);
                if(visible)ApplyLocal(i,history[i].Latest.pose);
            }
        }
        readonly R2Replay clip=new R2Replay();
        public string ReplayCommand=>clip.Command;
        internal bool IntentPreview=>clip.Enabled && !contact;
        public bool Begin()
        {
            if(!Aligned||log!=null||wristMode==WristInput.Fixed&&contact)return false;
            if(digits==DigitInput.Device&&!device.Source.IsConnected){note="设备未连接";return false;}
            if(!simulation&&!poseReady){note="等待头显定位";return false;}
            if(OpticalDigits&&!PreviewReady){note="先把训练手放到视野中，再确认";return false;}
            if(wristMode==WristInput.Optical&&(!history[side].Latest.valid||Dual&&!history[1-side].Latest.valid)){
                note="请让手腕进入视野";return false;}
            clip.Clear();
            if(digits==DigitInput.Demo)
            {
                clip.BeginSimulation();
                if(clip.Enabled && (side!=1 || Dual || (contact && wristMode==WristInput.Simulated)))
                {
                    note="单手意图回放仅使用右手，接触训练需真实腕位";
                    clip.Clear();
                    return false;
                }
            }
            var info=new SessionInfo{
                version=SessionFiles.Schema,task=task,goal=task==Exercise.Finger?5:3,contact=contact,
                hand=Hand(side),smoothing=.55f,geometry=contact?SessionInfo.GuardedSphere:"vr-fixed-1",subject="LOCAL",wear="VR-"+wristMode,
                primaryFit=rig.Fit[side],secondaryFit=rig.Fit[1-side],calibration=rig.Fit[side]?.version??"factory",
                id=DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N").Substring(0,6),
                source=clip.Enabled?"R2-"+clip.Source:digits==DigitInput.Device?device.Source.Name:"vr-"+digits,kind=Follow?InputKind.Mirror:
                    digits==DigitInput.Device?InputKind.Sensor:digits==DigitInput.Manual?InputKind.Manual:InputKind.Standard};
            rig.SetSmoothing(info.smoothing);Clear();score=new ExerciseSession(info);
            history[0]=new WristHistory();history[1]=new WristHistory();
            start=now;
            if(clip.Enabled)
            {
                clip.Advance(start);
                if(!contact) desk.Place();
            }
            omitted=liveWrites=0;DemoTime=0;Reason="";
            deviceEpoch=device.Source.Epoch;
            log=new VrRecord(this,Root);Page(ScreenMode.Live);return true;
        }
        float ManualAmount()=>Input.GetKey(KeyCode.Space)||Input.GetMouseButton(1)?1:0;
        GloveFrame Synthetic(int i,double time)
        {
            var f=GloveFrame.Neutral(Hand(i),time,GloveProvenance.Preset,score.Info.source);
            f.ReceivedS=now;f.Role=score.Info.kind.ToString();f.Sequence=sequence;f.Epoch=segment;
            if(clip.Enabled)
            {
                if(clip.Closed) Array.Fill(f.Bend,.72f);
            }
            else if(OpticalDigits){if(!VrMath.Optical(Optical(i),f.Bend))return null;}
            else if(digits==DigitInput.Manual){
                for(int j=0;j<5;j++)f.Bend[j]=Input.GetKey(KeyCode.Alpha1+j)?1:ManualAmount();
            }else f.Bend=VrMath.Demo(task,score.Done,VrMath.Wave(DemoTime));
            return f;
        }
        public void Step(double time)
        {
            // Capture always restores the observed wrists before measuring the skin.
            // Apply the visual barrier only after all queued samples have been scored.
            if(page==ScreenMode.Result||page==ScreenMode.Replay){now=time;return;}
            Observe(time);
            if(!contact||!desk.ball.gameObject.activeSelf)return;
            for(int i=0;i<2;i++){
                if(!wrist[i].gameObject.activeSelf)continue;
                var shift=desk.SurfaceOffset(i);
                if(shift.sqrMagnitude>0)WriteWrist(i,new Pose(wrist[i].position+shift,wrist[i].rotation));
            }
        }
        void Observe(double time)
        {
            now=time;sequence++;
            bool fresh=lastDynamic!=optical.DynamicSequence;
            lastDynamic=optical.DynamicSequence;
            if(lastEpoch!=optical.Epoch&&lastEpoch>=0&&(wristMode==WristInput.Optical||OpticalDigits)){
                window.Reset();open=null;previewAt=double.NegativeInfinity;Interrupt("epoch");
            }
            lastEpoch=optical.Epoch;
            if(page==ScreenMode.Result||page==ScreenMode.Replay)return;
            if(page==ScreenMode.Live&&previous>0)DemoTime+=Math.Min(time-previous,.1);
            previous=time;
            Capture(time,fresh);
            PreviewFingers(fresh);
            if(page!=ScreenMode.Live)return;
            if(wristMode==WristInput.Optical&&(!history[side].Latest.valid||Dual&&!history[1-side].Latest.valid||time-history[side].Latest.time>.15||Dual&&time-history[1-side].Latest.time>.15)){
                if(fresh||now-lastInput>.15)Interrupt("wrist");return;
            }
            if(now-lastInput>.30){Interrupt("stale");return;}
            if(digits==DigitInput.Device){Drain();return;}
            if((OpticalDigits||wristMode==WristInput.Optical)&&!fresh)return;
            double stamp=OpticalDigits||wristMode==WristInput.Optical?Optical(side).UpdatedAt:time;
            if(OpticalDigits&&(!(side==0?optical.LeftFresh:optical.RightFresh)||Dual&&(!optical.LeftFresh||!optical.RightFresh))){Interrupt("joints");return;}
            if(clip.Enabled)
            {
                clip.Advance(time);
                if(clip.Command=="STOP"){Interrupt("R2 STOP");return;}
            }
            var a=Synthetic(side,stamp);var b=Dual?Synthetic(1-side,stamp):null;
            Consume(a,b,default,default);
        }
        void Drain()
        {
            if(device.Invalidated){Interrupt("invalid");return;}
            if(!device.Source.IsConnected||deviceEpoch!=device.Source.Epoch){Interrupt("disconnect");return;}
            for(int j=0;j<512&&page==ScreenMode.Live;j++){
                bool got=device.Pop(Hand(side),now,out var f,out var a);
                if(!Dual){if(!got)return;Consume(f,null,a,default);continue;}
                bool second=device.Pop(Hand(1-side),now,out var g,out var b);
                if(!got&&!second)return;
                if(!got||!second){omitted++;Interrupt("missing");return;}
                Consume(f,g,a,b);
            }
        }
        readonly GloveFrame[] empty=new GloveFrame[2];
        readonly WristSample[] ws=new WristSample[2];
        readonly VrReadOnly.Stamp[] stamps=new VrReadOnly.Stamp[2];
        public void Consume(GloveFrame a,GloveFrame b,VrReadOnly.Stamp sa,VrReadOnly.Stamp sb)
        {
            if(page!=ScreenMode.Live)return;
            stamps[side]=sa;stamps[1-side]=sb;
            for(int i=0;i<2;i++){
                var r=i==side?a:b;
                rig.Processed[i]=null;ws[i]=history[i].Latest;
                if(!Must(i)){rig.Raw[i]=null;if(Follow)ws[i]=default;continue;}
                if(r==null||!string.IsNullOrEmpty(r.Fault)||r.Mirror||r.Origin!=(digits==DigitInput.Device?GloveProvenance.Measured:GloveProvenance.Preset)||
                   SampleGate.Check(true,r,rig.Raw[i],Hand(i),now,score.Info.maxAge,true)!=SampleStatus.Fresh){
                    omitted++;Interrupt(r==null?"joints":string.IsNullOrEmpty(r.Fault)?"invalid":r.Fault);return;}
                if(wristMode!=WristInput.Fixed&&!history[i].Match(r.TimeS,stamps[i].error,out ws[i])){
                    omitted++;Interrupt("unsynced");return;}
            }
            for(int i=0;i<2;i++)if(Must(i)){
                var r=rig.Raw[i]=i==side?a:b;
                ApplyLocal(i,ws[i].pose);
                var obs=rig.Processed[i]=rig.Pipeline.Process(r,rig.Fit[i],0);
                Display(i,obs);
            }
            var primary=rig.Processed[side];
            if(Follow)Display(1-side,GloveMirror.Mirror(primary,Hand(1-side),1));
            if(contact)desk.Sense(score,primary);
            var reason=score.Ingest(primary,rig.Processed[1-side]);
            lastInput=now;liveWrites++;
            if(contact){ObserveContact();desk.Feedback(score);}
            log.Write(now-start,reason,rig.Raw,rig.Processed,ws,stamps,reason);
            if(score.Stage==Phase.Complete)Finish("complete");
        }
        public void Interrupt(string why)
        {
            if(page!=ScreenMode.Live||log==null)return;
            double elapsed=Math.Max(0,now-start);
            if(clip.Enabled) clip.Stop(why);
            Reason=why;
            string key=why switch{"stale" or "order" or "overflow" or "missing" or "invalid" or "epoch" or "pause"=>why,_=>"disconnect"};
            score.Break(key);
            for(int i=0;i<2;i++)ws[i]=default;
            Array.Clear(stamps,0,stamps.Length);
            log.Write(elapsed,key,empty,empty,ws,stamps,why);
            Clear();desk.Feedback(null);Page(ScreenMode.Paused);
        }
        public void Resume()
        {
            if(log==null||!Aligned||!simulation&&!poseReady)return;
            if(clip.Enabled){note="回放已中断，请结束后重新开始";return;}
            if(digits==DigitInput.Device&&!device.Source.IsConnected){note="设备未连接";return;}
            if(wristMode==WristInput.Optical&&(!history[side].Latest.valid||Dual&&!history[1-side].Latest.valid)){note="请让手腕进入视野";return;}
            deviceEpoch=device.Source.Epoch;
            Reason="";DemoTime=0;Clear();Page(ScreenMode.Live);
        }
        public void Finish(string reason)
        {
            if(log==null)return;
            var active=log;log=null;device.Flush();
            try{active.Finish(Math.Max(0,now-start),reason);Last=active.Folder;}
            finally{active.Dispose();}
            Clear();
            if(clip.Enabled && !contact) { clip.Clear(); desk.Place(); }
            Page(ScreenMode.Result);
        }
        public void Page(ScreenMode next){page=next;note="";panel.Refresh();}
    }
}
