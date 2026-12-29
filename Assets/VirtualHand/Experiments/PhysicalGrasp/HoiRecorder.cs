using System;
using System.IO;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Read-only observer. Playback submits only arm targets and per-joint inputs.
    public sealed class HoiRecorder : MonoBehaviour
    {
        [Serializable] public class Frame
        {
            public string schema="hoi/2",kind="input",source,session,version,rightSource,rightCommand;
            public int step,render;
            public float dt;
            public double fixedS,receivedS,contactAndPhysicsMs;
            public long contactAndPhysicsBytes;
            public bool overlay;
            public UpperLimbPoseSnapshot input;
            public bool left,right;
            public Matrix4x4 origin;
            public UnityEngine.Random.State random;
            public int[] targets;
        }

        struct Previous
        {
            public ulong generation;
            public long epoch,revision;
            public int step,vertex;
            public double stamp;
            public Vector3 p;
        }
        readonly Dictionary<(int,int,int),Previous> history=new Dictionary<(int,int,int),Previous>();
        PhysicalGraspLabDriver lab;
        StreamWriter output;
        internal DeskGraspIndex Index {get;private set;}
        void OnApplicationFocus(bool focus){if(!focus)Index?.Cancel("focus_lost");}
        Unity.Profiling.ProfilerRecorder frameGc;
        int firstFrame;
        int lastDraw=-1;
        string folder,source;
        int cursor,seq;
        StreamReader playback;
        public bool Overlay;
        bool paused,one;
        float previousSpeed;
        public string Folder => folder;
        void Awake() { lab=GetComponent<PhysicalGraspLabDriver>(); }
        void OnEnable()
        {
            lab.ManualStepCompleted+=Observe;
            if(TryGetComponent<BilateralTaskMenu>(out var menu)) menu.TaskObserved+=RecordTask;
            OnEnableCamera();
            lab.ManualStopping+=End;
        }
        void OnDisable()
        {
            lab.ManualStepCompleted-=Observe;
            if(TryGetComponent<BilateralTaskMenu>(out var menu)) menu.TaskObserved-=RecordTask;
            Camera.onPostRender-=Draw;
            lab.ManualStopping-=End;
            End();
        }
        public void Begin(string path,string inputSource="Desktop")
        {
            End();
            Directory.CreateDirectory(path);
            folder=path;
            source=inputSource;
            output=new StreamWriter(Path.Combine(path,"events.ndjson"),false);
            output.AutoFlush=false;
            Index=new DeskGraspIndex(Path.Combine(path,"index.ndjson"),inputSource);
            lastDraw=lastPaint=-1;
            firstFrame=Time.frameCount;
            frameGc=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory,
                "GC Allocated In Frame",1);
            cursor=lab.contactDriver.Records.Count;
            foreach(var item in lab.ManualTargets)
                output.WriteLine(JsonUtility.ToJson(new Initial(item)));
        }

        [Serializable] class TaskFrame
        {
            public string kind="task",task,status;
            public int step,render,slices;
            public float receivedL,spillL,turns,depthM,capTipDepthM,validPourSeconds,spillLimitL;
            public float remainingL,flowLPerSecond,jugKg,cupKg;
            public bool practice,bothSupported,pourInterrupted;
            public bool insertionBlocked,pourBlocked,streamBlocked,carryBlocked;
            public bool paused,poured,unlockedAndLifted,inserted,capRetained,capLatched,twoSupports,delivered;
        }

        void RecordTask(BilateralTaskSuite s)
        {
            if(output==null) return;
            output.WriteLine(JsonUtility.ToJson(new TaskFrame {
                step=lab.ManualStep,render=Time.frameCount,task=s.ActiveTask.ToString(),status=s.StatusLine,
                insertionBlocked=s.InsertionBlocked,pourBlocked=s.PourBlocked,streamBlocked=s.StreamBlocked,carryBlocked=s.CarryBlocked,practice=s.Practice,bothSupported=s.BothSupported,
                validPourSeconds=s.ValidPourSeconds,spillLimitL=s.SpillLimitL,pourInterrupted=s.PourInterrupted,
                receivedL=s.MilkInCupL,spillL=s.MilkSpilledL,paused=s.PourPausedMidway,poured=s.PourSuccess,
                remainingL=s.RemainingMilkL,flowLPerSecond=s.FlowLPerSecond,jugKg=s.Jug.Body.mass,cupKg=s.Cup.Body.mass,
                turns=s.LidTurnProgress,unlockedAndLifted=s.LidLiftedOff,depthM=s.CapInsertDepthM,inserted=s.CapSeated,
                capTipDepthM=s.CapTipDepthM,capRetained=s.CapRetained,capLatched=s.CapLatched,
                twoSupports=s.TrayCarriedByBothHands,delivered=s.TrayDelivered,slices=s.SliceThicknessesM.Count
            }));
        }

        [Serializable] class Initial
        {
            public string kind="initial",basis="Unity rigidbody + skin vertex",units="m";
            public float enter=.001f,exit=.004f,deep=-.002f,acquireDot=-.4f,retainDot=-.1f;
            public int id;
            public Vector3 position,dimensions,gripSize;
            public float gripSpacing;
            [NonSerialized] public bool hasGrip;
            public Quaternion rotation;
            public float wall;
            public Initial(GraspGeometryTarget item)
            {
                id=item.objectId;
                position=item.transform.position;
                rotation=item.transform.rotation;
                dimensions=item.DimensionsM;
                gripSpacing=item.gripSpacingM;
                gripSize=item.gripSizeM;
                wall=item.wallM;
            }
        }

        public void End()
        {
            if(frameGc.Valid) frameGc.Dispose();
            frameGc=default;
            Index?.Dispose();
            Index=null;
            output?.Dispose();
            output=null;
            playback?.Dispose();
            playback=null;
            replayGeometry.Clear();
            HoldReplayInput=false;
            history.Clear();
            if(paused) Time.timeScale=previousSpeed;
            paused=one=false;
            try{Task.WaitAll(pending.ToArray());}
            finally{pending.Clear();}
        }

        public bool Replaying => playback!=null;
        internal bool HoldReplayInput { get; set; }
        internal bool Busy => Replaying || output!=null || paused;
        public string ReplayEndReason { get; private set; }
        Frame prior;
        // Full HOI streams declare their targets in order. The bundled input-only
        // clips have no initial rows and continue to use the original frame guards.
        readonly List<Initial> replayGeometry=new List<Initial>();

        bool GeometryMatches()
        {
            if(replayGeometry.Count==0)return true;
            var targets=lab.ManualTargets;
            if(targets==null || replayGeometry.Count!=targets.Count)return false;
            for(int i=0;i<targets.Count;i++)
            {
                var item=targets[i];
                var row=replayGeometry[i];
                // A recording can begin mid-grasp. Position and rotation describe
                // the observed state, never an instruction to restore that state.
                if(!item || row.id!=item.objectId || !row.dimensions.Equals(item.DimensionsM) ||
                    row.wall!=item.wallM || (row.hasGrip && (row.gripSpacing!=item.gripSpacingM ||
                    !row.gripSize.Equals(item.gripSizeM))))return false;
            }
            return true;
        }

        public void Replay(string path)
        {
            if (lab && lab.EegOwnsRightFingers) { ReplayEndReason="eeg_active"; return; }
            End();
            prior=null;
            ReplayEndReason="";
            playback=new StreamReader(path);
            source="Replay";
        }
        internal void ReplayPreset(MemoryStream trajectory)
        {
            if(lab && lab.EegOwnsRightFingers){
                trajectory.Dispose();
                ReplayEndReason="eeg_active";
                return;
            }
            End();
            prior=null;
            ReplayEndReason="";
            playback=new StreamReader(trajectory);
            source="Replay";
        }
        static bool ValidChannels(float[] values)
        {
            if(values==null || values.Length!=20) return false;
            foreach(float v in values) if(!(v>=0 && v<=1)) return false;
            return true;
        }
        string ValidateFrame(Frame frame)
        {
            if(frame==null || frame.schema!="hoi/2" || frame.dt!=Time.fixedDeltaTime ||
                frame.step<=0 || double.IsInfinity(frame.fixedS) || !(frame.fixedS>=0) ||
                string.IsNullOrWhiteSpace(frame.session) || string.IsNullOrWhiteSpace(frame.source))
                return "invalid_frame";
            if(prior!=null)
            {
                if(prior.source!=frame.source || prior.session!=frame.session) return "source_changed";
                if(frame.step!=prior.step+1 || frame.fixedS<=prior.fixedS) return "discontinuous_input";
            }
            if(!GeometryMatches())return "geometry_changed";
            if(frame.targets==null || frame.targets.Length!=lab.ManualTargets.Count) return "target_changed";
            for(int j=0;j<frame.targets.Length;j++)
                if(frame.targets[j]!=lab.ManualTargets[j].objectId) return "target_changed";
            var origin=lab.ManualArms.trackingOrigin;
            if(!origin || !(origin.localToWorldMatrix==frame.origin) || (prior!=null && !(prior.origin==frame.origin)))
                return "origin_changed";
            var a=frame.input;
            if(a==null || !a.leftTarget.IsFinite || !a.rightTarget.IsFinite ||
                !ValidChannels(a.leftHandControls20) || !ValidChannels(a.rightHandControls20)) return "invalid_pose";
            return "";
        }
        internal void Submit()
        {
            if(playback==null || !lab.ManualContactReady || HoldReplayInput) return;
            while(!playback.EndOfStream)
            {
                string line=playback.ReadLine();
                if(line.Contains("\"initial\""))
                {
                    Initial row;
                    try { row=JsonUtility.FromJson<Initial>(line); }
                    catch(ArgumentException) { StopReplay("malformed_frame"); return; }
                    if(row!=null && row.kind=="initial")
                    {
                        // Archived headers predate grip metadata. When present,
                        // size and spacing must travel together.
                        row.hasGrip=line.Contains("\"gripSize\"");
                        if(prior!=null || row.units!="m" || !line.Contains("\"wall\"") ||
                            row.hasGrip!=line.Contains("\"gripSpacing\"") ||
                            replayGeometry.Count>=lab.ManualTargets.Count)
                        { StopReplay("geometry_changed"); return; }
                        replayGeometry.Add(row);
                        continue;
                    }
                }
                if(!line.Contains("\"kind\":\"input\"")) continue;
                Frame frame;
                try { frame=JsonUtility.FromJson<Frame>(line); }
                catch(ArgumentException) { StopReplay("malformed_frame"); return; }
                string refusal=ValidateFrame(frame);
                if(refusal!=""){StopReplay(refusal);return;}
                var arms=lab.ManualArms;
                var a=frame.input;
                if(!arms.TrySetBilateralJointAngles(a.leftTarget,a.rightTarget,out _,out _) ||
                    !arms.TrySetHandControls(SeatedHandSide.Left,a.leftHandControls20) ||
                    !arms.TrySetHandControls(SeatedHandSide.Right,a.rightHandControls20))
                { StopReplay("arm_refused");return; }
                lab.contactDriver.ManualIntent[0]=frame.left;
                lab.contactDriver.ManualIntent[1]=frame.right;
                prior=frame;
                return;
            }
            StopReplay(prior==null && replayGeometry.Count>0 ? "missing_input" : "finished");
        }
        void StopReplay(string reason)
        {
            ReplayEndReason=reason;
            lab.contactDriver.ManualIntent[0]=lab.contactDriver.ManualIntent[1]=false;
            End();
        }
        [Serializable] class TrainingFrame
        {
            public string kind="training",action,phase,refusal;
            public int step,render,mask,top,requests,stableSteps;
            public float angle,projection,shift,palmTurn,relativeSlide;
            public bool firstBand,alternated;
        }

        [Serializable] class Point
        {
            public string kind="skin",basis="deformed_mesh",state,refusal,source;
            public int step,render,id,hand,digit,vertex,mask;
            public long epoch,revision;
            public ulong generation;
            public double stamp;
            public Vector3 finger,surface,normal;
            public float gap,slipM,errorM,angularErrorDeg,tangentMps;
            public bool valid,velocityValid,held;
            public float minimumFullSkinM;
        }

        [Serializable] class StepCost
        {
            public string kind="step_cost";
            public int step;
            public double armMs,manualMs,observerMs;
        }

        // The arm controller runs at -20. The lab runs at +10. Sum active
        // spans only, excluding callbacks between them and this record itself.
        internal void RecordStepCost(int step,double armMs,long start,long beforeObservers)
        {
            if(output==null) return;
            long end=System.Diagnostics.Stopwatch.GetTimestamp();
            double ms=1000.0/System.Diagnostics.Stopwatch.Frequency;
            output.WriteLine(JsonUtility.ToJson(new StepCost{step=step,armMs=armMs,
                manualMs=(beforeObservers-start)*ms,observerMs=(end-beforeObservers)*ms}));
        }

        // JsonUtility materializes the complete string before the next sample.
        // Buffers are local to this recorder and never enter the history.
        readonly Point pointBuffer=new Point();
        readonly View renderBuffer=new View();

        void Observe(PhysicalGraspLabDriver driver)
        {
            if(one) { Time.timeScale=0; one=false; }
            if(output==null) return;
            var route=driver.contactDriver;
            int step=driver.ManualStep;
            var frame=new Frame{source=source,rightSource=driver.TaskSource,rightCommand=driver.TaskCommand,version=Application.unityVersion,session=Path.GetFileName(folder),step=step,
                contactAndPhysicsMs=lab.LastManualMs,contactAndPhysicsBytes=lab.LastManualBytes,overlay=Overlay,
                render=Time.frameCount,dt=Time.fixedDeltaTime,fixedS=Time.fixedTimeAsDouble,
                receivedS=Time.realtimeSinceStartupAsDouble,input=driver.ManualArms.CapturePoseSnapshot(),
                left=route.ManualIntent[0],right=route.ManualIntent[1],random=UnityEngine.Random.state,
                origin=driver.ManualArms.trackingOrigin.localToWorldMatrix,targets=new int[lab.ManualTargets.Count]};
            for(int i=0;i<frame.targets.Length;i++) frame.targets[i]=lab.ManualTargets[i].objectId;
            output.WriteLine(JsonUtility.ToJson(frame));
            if(frame.targets.Length==1 && (frame.targets[0]==11 || frame.targets[0]==12))
            {
                var op=driver.ActiveTraining;
                if(op && op.TrainingActive) output.WriteLine(JsonUtility.ToJson(new TrainingFrame{
                    step=step,render=Time.frameCount,action=op.Action.ToString(),phase=op.Phase.ToString(),
                    stableSteps=op.StableSteps,refusal=op.LastRefusal,mask=op.ActiveMask,top=op.PipShownOnTop,requests=op.TargetUpdates,
                    palmTurn=op.PalmTurn,relativeSlide=op.RelativeSlide,angle=op.AccumulatedFlipDeg,projection=op.CurrentGripM,shift=op.GripShiftM,
                    firstBand=op.FirstBandSeen,alternated=op.SupportChanged}));
            }
            while(cursor<route.Records.Count)
                output.WriteLine(JsonUtility.ToJson(route.Records[cursor++]));
            foreach(var item in lab.ManualTargets)
            {
                int id=item.objectId;
                bool bound=lab.executor.TryGetBinding(id,out var b) && b.Valid;
                var body=item.GetComponent<Rigidbody>();
                lab.TryGetManualGraspFeedback(id,out var feedback);
                string state=feedback.State.ToString();
                for(int h=0;h<2;h++)
                {
                    var hand=(FingerContactHand)h;
                    if(!route.TryGetLatestAuthorizedPalm(hand,out var identity,out _,out var time) ||
                        !route.TryGetManualGraspProximity(hand,id,out var contact)) continue;
                    for(int d=0;d<5;d++)
                    {
                        var sample=contact.Sample(d);
                        var projection=sample.Surface;
                        var key=(id,h,d);
                        bool held=bound && b.OwnerHand==hand;
                        var r=pointBuffer;
                        r.step=step;
                        r.id=id;
                        r.hand=h;
                        r.digit=d;
                        r.render=Time.frameCount;
                        r.source=source;
                        r.stamp=time;
                        r.epoch=identity.Epoch;
                        r.revision=identity.Revision;
                        r.vertex=sample.SourceVertexIndex;
                        r.mask=contact.SupportMask;
                        r.valid=sample.Valid;
                        r.refusal=contact.RejectionReason;
                        r.minimumFullSkinM=contact.MinimumSkinDistanceM;
                        r.held=held;
                        r.generation=held?b.BindingGeneration:0;
                        r.state=state;
                        r.gap=projection.SignedDistanceM;
                        r.normal=projection.SurfaceNormalWorld;
                        r.finger=sample.HandSurfaceWorldM;
                        r.surface=projection.SurfaceWorldM;
                        r.slipM=b.SlipM;
                        r.errorM=b.PositionErrorM;
                        r.angularErrorDeg=b.AngularErrorDeg;
                        // Velocity is defined only for a consecutive valid pair.
                        r.tangentMps=0;
                        r.velocityValid=false;
                        if(held && r.valid && (r.mask&(1<<d))!=0 && r.gap>=-.002f && r.gap<=.004f)
                        {
                            if(history.TryGetValue(key,out var last) && last.generation==r.generation &&
                                last.vertex==r.vertex && last.epoch==r.epoch && last.revision<r.revision &&
                                last.step+1==step && time>last.stamp && time-last.stamp<.1)
                            {
                                var relative=(r.finger-last.p)/(float)(time-last.stamp)-body.GetPointVelocity(r.finger);
                                r.tangentMps=Vector3.ProjectOnPlane(relative,r.normal).magnitude;
                                r.velocityValid=true;
                            }
                            history[key]=new Previous{epoch=r.epoch,revision=r.revision,stamp=time,step=step,
                                generation=r.generation,vertex=r.vertex,p=r.finger};
                        }
                        else history.Remove(key);
                        output.WriteLine(JsonUtility.ToJson(r));
                    }
                }
            }
        }

        void Update()
        {
            if(!lab.ManualContactReady || KeyboardHandPoseProvider.TaskMenuOpen || lab.TrialRunning) return;
            if(TryGetComponent<AdlPresetPlayer>(out var preset) && preset.Running) return;
            if(Input.GetKeyDown(KeyCode.F7)) Overlay=!Overlay;
            if(!lab.EegOwnsRightFingers && Input.GetKeyDown(KeyCode.Pause))
            {
                if(!paused) previousSpeed=Time.timeScale;
                paused=!paused;
                Time.timeScale=paused?0:previousSpeed;
            }
            if(paused && Input.GetKeyDown(KeyCode.Period)){one=true;Time.timeScale=previousSpeed;}
            if(!lab.EegOwnsRightFingers && Input.GetKeyDown(KeyCode.F10))
            {
                if(output==null) Begin(Path.Combine(Application.persistentDataPath,"HOI",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")));
                else End();
            }
            if(Input.GetKeyDown(KeyCode.F11) && output!=null) Capture("manual");
            if(Input.GetKeyDown(KeyCode.F12) && output==null && folder!=null) Replay(Path.Combine(folder,"events.ndjson"));
        }
        int lastPaint=-1;
        Material lines;
        void OnDestroy(){if(lines) Destroy(lines);}
        void OnGUI()
        {
            if(!lab.ManualContactReady) return;
            if(output!=null && Event.current.type==EventType.Repaint && lastPaint!=lab.ManualStep)
            {
                lastPaint=lab.ManualStep;
                output.WriteLine(JsonUtility.ToJson(new View{kind="ui_repaint",frame=Time.frameCount,step=lastPaint,t=Time.realtimeSinceStartupAsDouble}));
            }
            if(!Overlay) return;
            float y=Screen.height-44-23*lab.ManualTargets.Count;
            GUI.Box(new Rect(8,y,810,Screen.height-y-6),
                $"Desktop • driven skeleton / raw joints N/A • {lab.experimentCamera.name} • frame {Time.frameCount} / step {lab.ManualStep} • {(paused?"paused":"live")} • Pause / .");
            foreach(var target in lab.ManualTargets)
            {
                y+=23;
                for(int h=0;h<2;h++)
                    if(lab.contactDriver.TryGetManualGraspProximity((FingerContactHand)h,target.objectId,out var o))
                        GUI.Label(new Rect(16+h*400,y,397,24),
                            $"{(FingerContactHand)h} #{target.objectId} {o.MinimumSkinDistanceM*1000:F2} mm  {o.RejectionReason}");
            }
        }
        void OnEnableCamera() => Camera.onPostRender+=Draw;
        void Draw(Camera cam)
        {
            if(!Overlay || !lab.ManualContactReady) return;
            if(!lines)
            {
                lines=new Material(Shader.Find("Hidden/Internal-Colored")){hideFlags=HideFlags.HideAndDontSave};
                lines.SetInt("_ZTest",8);
                lines.SetInt("_ZWrite",0);
            }
            lines.SetPass(0);
            GL.PushMatrix();
            GL.Begin(GL.LINES);
            void Segment(Vector3 a,Vector3 b,Color color){GL.Color(color);GL.Vertex(a);GL.Vertex(b);}
            for(int h=0;h<2;h++)
            {
                var skin=lab.ManualSampler(h==0?SeatedHandSide.Left:SeatedHandSide.Right).skinRenderer;
                foreach(var bone in skin.bones)
                    if(bone && bone.parent) Segment(bone.position,bone.parent.position,Color.cyan);
                foreach(var item in lab.ManualTargets)
                {
                    if(!lab.contactDriver.TryGetManualGraspProximity((FingerContactHand)h,item.objectId,out var contact)) continue;
                    for(int d=0;d<5;d++)
                    {
                        var sample=contact.Sample(d);
                        if(!sample.Valid) continue;
                        Vector3 p=sample.Surface.SurfaceWorldM;
                        if(sample.Surface.SignedDistanceM>.025f) continue;
                        Segment(sample.HandSurfaceWorldM,p,Color.yellow);
                        Segment(p,p+.014f*sample.Surface.SurfaceNormalWorld,Color.magenta);
                    }
                    if(lab.executor.TryGetBinding(item.objectId,out var b) && b.Valid && (int)b.OwnerHand==h)
                        Segment(skin.rootBone.position,b.DesiredWorldPositionM,Color.red);
                }
            }
            foreach(var item in lab.ManualTargets)
                foreach(var col in item.GetComponentsInChildren<Collider>())
                {
                    if(!col.enabled) continue;
                    var tr=col.transform;
                    if(col is BoxCollider box)
                    {
                        for(int a=0;a<8;a++)
                        {
                            var v=new Vector3(a&1,(a>>1)&1,(a>>2)&1)-Vector3.one*.5f;
                            var point=box.center+Vector3.Scale(box.size,v);
                            for(int d=0;d<3;d++) if((a&(1<<d))==0)
                            {
                                var end=point; end[d]+=box.size[d];
                                Segment(tr.TransformPoint(point),tr.TransformPoint(end),Color.green);
                            }
                        }
                    }
                    else if(col is SphereCollider sphere)
                    {
                        var scale=tr.lossyScale;
                        float radius=sphere.radius*Mathf.Max(Mathf.Abs(scale.x),Mathf.Max(Mathf.Abs(scale.y),Mathf.Abs(scale.z)));
                        var center=tr.TransformPoint(sphere.center);
                        for(int d=0;d<3;d++)
                        {
                            var axis=Vector3.zero; axis[d]=1;
                            var r=Vector3.zero; r[(d+1)%3]=radius;
                            for(int k=0;k<32;k++)
                                Segment(center+Quaternion.AngleAxis(k*11.25f,axis)*r,
                                    center+Quaternion.AngleAxis((k+1)*11.25f,axis)*r,Color.green);
                        }
                    }
                    else if(col is MeshCollider mc && mc.sharedMesh && mc.sharedMesh.isReadable)
                    {
                        var mesh=mc.sharedMesh;
                        var v=mesh.vertices;
                        var tri=mesh.triangles;
                        for(int k=0;k+2<tri.Length;k+=3)
                            for(int d=0;d<3;d++)
                                Segment(tr.TransformPoint(v[tri[k+d]]),
                                    tr.TransformPoint(v[tri[k+(d+1)%3]]),Color.green);
                    }
                }
            GL.End();
            GL.PopMatrix();
            if(output!=null && cam==lab.experimentCamera && lastDraw!=lab.ManualStep)
            {
                lastDraw=lab.ManualStep;
                output.WriteLine(JsonUtility.ToJson(new View{kind="overlay_draw",frame=Time.frameCount,
                    step=lastDraw,t=Time.realtimeSinceStartupAsDouble}));
            }
        }
        [Serializable] class View { public string kind="render"; public int frame,step; public double t;
            public long previousFrameGcBytes=-1; }
        void LateUpdate()
        {
            if(output==null) return;
            renderBuffer.frame=Time.frameCount;
            renderBuffer.step=lab.ManualStep;
            renderBuffer.t=Time.realtimeSinceStartupAsDouble;
            renderBuffer.previousFrameGcBytes=Time.frameCount>firstFrame && frameGc.Valid && frameGc.Count>0
                ? frameGc.LastValue : -1;
            output.WriteLine(JsonUtility.ToJson(renderBuffer));
        }

#if UNITY_EDITOR
        public bool TraceOnly { get; set; }
#endif
        [Serializable] class CaptureCost
        {
            public string kind="capture_cost",key;
            public int frame,step;
            public double begin,end,meshMs;
        }

        // Snapshot on the Unity thread. Formatting OBJ and encoding PNG on that
        // thread can starve both hands of fresh observations in the next step.
        readonly Queue<Task> pending=new Queue<Task>();
        public void Capture(string label)
        {
            if(output==null || !lab.ManualContactReady) return;
#if UNITY_EDITOR
            if(TraceOnly) return;
#endif
            var cost=new CaptureCost{step=lab.ManualStep,frame=Time.frameCount,begin=Time.realtimeSinceStartupAsDouble};
            string key=$"{lab.ManualStep:D5}-{Time.frameCount:D5}-{++seq:D2}-{label}";
            var dir=Path.Combine(folder,"captures");
            Directory.CreateDirectory(dir);
            string path=Path.Combine(dir,key);
            while(pending.Count>0 && (pending.Peek().IsCompleted || pending.Count>=3))
                pending.Dequeue().GetAwaiter().GetResult();
            var jobs=new List<Action>();
            foreach(var item in lab.ManualTargets)
            {
                var parts=new List<Part>();
                foreach(var filter in item.GetComponentsInChildren<MeshFilter>())
                    parts.Add(new Part(filter.sharedMesh,filter.transform));
                string destination=path+"-"+item.objectId+".obj";
                jobs.Add(()=>Export(destination,parts));
            }
            foreach(var side in new[]{SeatedHandSide.Left,SeatedHandSide.Right})
            {
                var skin=lab.ManualSampler(side).skinRenderer;
                var mesh=new Mesh();
                try{
                    skin.BakeMesh(mesh,true);
                    var parts=new[]{new Part(mesh,skin.transform)};
                    string destination=path+"-"+side+".obj";
                    jobs.Add(()=>Export(destination,parts));
                }finally{Destroy(mesh);}
            }
            cost.key=key;
            cost.meshMs=1000*(Time.realtimeSinceStartupAsDouble-cost.begin);
            var backup=RenderTexture.active;
            var active=Overlay;
            var cam=new GameObject("HOI capture").AddComponent<Camera>();
            var rt=RenderTexture.GetTemporary(960,600,24);
            var pixels=new Texture2D(960,600,TextureFormat.RGB24,false);
            try
            {
                var eye=lab.experimentCamera;
                cam.CopyFrom(eye);
                cam.enabled=false;
                cam.targetTexture=rt;
                cam.aspect=1.6f;
                cam.transform.SetPositionAndRotation(eye.transform.position,eye.transform.rotation);
                void Shot(string suffix)
                {
                    cam.Render();
                    RenderTexture.active=rt;
                    pixels.ReadPixels(new Rect(0,0,960,600),0,0);
                    var bytes=pixels.GetRawTextureData();
                    var format=pixels.graphicsFormat;
                    jobs.Add(()=>File.WriteAllBytes(path+"-"+suffix+".png",
                        ImageConversion.EncodeArrayToPNG(bytes,format,960,600)));
                }
                Overlay=false;
                Shot("desk");
                // After the binding is released, keep the selected exchange
                // object in frame, including the open-hand and settled shots.
                Vector3 p=lab.ManualTargets[lab.CaptureTargetIndex].transform.position;
                foreach(var target in lab.ManualTargets)
                    if(lab.executor.TryGetBinding(target.objectId,out var bound) && bound.Valid)
                    { p=target.transform.position; break; }
                // The original desk shot keeps the player's exact camera. On
                // diagnostic views frame both vessels, including the raised hand.
                bool pouring=TryGetComponent<BilateralTaskMenu>(out var menu) &&
                    menu.ActiveSuite!=null && menu.Selected==BilateralTaskId.PourMilk;
                if(pouring)
                {
                    var suite=menu.ActiveSuite;
                    p=(suite.Cup.Position+suite.Jug.Position)*.5f+Vector3.up*.025f;
                }
                cam.transform.position=p+(pouring?new Vector3(-.51f,.24f,.34f):new Vector3(.35f,.21f,-.21f));
                cam.transform.LookAt(p);
                cam.nearClipPlane=.005f;
                Shot("side");
                cam.transform.position=p+new Vector3(0,.12f,pouring ? .65f : .45f);
                cam.transform.LookAt(p);
                Shot("front");
                cam.transform.position=p+Vector3.up*.52f;
                cam.transform.LookAt(p,Vector3.forward);
                Shot("top");
                Overlay=true;
                Shot("overlay");
            }
            finally
            {
                Overlay=active;
                cam.targetTexture=null;
                RenderTexture.active=backup;
                RenderTexture.ReleaseTemporary(rt);
                Destroy(cam.gameObject);
                Destroy(pixels);
            }
            pending.Enqueue(Task.Run(()=>{foreach(var job in jobs)job();}));
            cost.end=Time.realtimeSinceStartupAsDouble;
            output.WriteLine(JsonUtility.ToJson(cost));
        }
        readonly struct Part
        {
            public readonly Vector3[] vertices;
            public readonly int[] triangles;
            public Part(Mesh mesh,Transform transform)
            {
                vertices=mesh.vertices;
                for(int i=0;i<vertices.Length;i++)vertices[i]=transform.TransformPoint(vertices[i]);
                triangles=mesh.triangles;
            }
        }
        static void Export(string path,IEnumerable<Part> parts)
        {
            using(var f=new StreamWriter(path,false))
            {
                int first=1;
                foreach(var part in parts)
                {
                    foreach(var w in part.vertices)
                        f.WriteLine(FormattableString.Invariant($"v {w.x:R} {w.y:R} {w.z:R}"));
                    var index=part.triangles;
                    for(int i=0;i<index.Length;i+=3)
                        f.WriteLine($"f {first+index[i]} {first+index[i+1]} {first+index[i+2]}");
                    first+=part.vertices.Length;
                }
            }
        }
    }
}
