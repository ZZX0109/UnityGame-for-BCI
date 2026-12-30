using System;
using System.Linq;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using UnityEngine;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    [DefaultExecutionOrder(20)]
    public sealed class BilateralTaskMenu : MonoBehaviour
    {
        public PhysicalGraspLabDriver lab;
        public Collider deskTable;
        // Serialized legacy wiring only. Empty transforms have no source grant.
        [HideInInspector] public Transform leftHandTarget, rightHandTarget;
        [HideInInspector] public bool leftGrip,rightGrip;
        BilateralTaskSuite _suite;
        LineRenderer _stream;
        public bool StreamBlocked => _suite!=null && _suite.StreamBlocked;
        public bool ShowingMilk => _stream && _stream.enabled;
        internal BilateralTaskSuite ActiveSuite => _suite;
        public int CutSliceCount => _suite!=null && Selected==BilateralTaskId.CutPotato
            ? _suite.SliceThicknessesM.Count : 0;
        public float Turns=>_suite?.LidTurnProgress ?? 0;
        public bool TwoSupports=>_suite!=null && _suite.TrayCarriedByBothHands;
        public float ReceivedL=>_suite?.MilkInCupL ?? 0;
        public bool PausedMidway=>_suite!=null && _suite.PourPausedMidway;
        public bool CapRetained => _suite!=null && _suite.CapRetained;
        public string Status => _suite?.StatusLine ?? "";
        internal event Action<BilateralTaskSuite> TaskObserved;
        public BilateralTaskId Selected => _suite?.ActiveTask ?? BilateralTaskId.PourMilk;
        public bool HasScored=>_suite!=null && (_suite.PourSuccess || _suite.CapRetained ||
            _suite.LidLiftedOff || _suite.TrayDelivered || _suite.SliceThicknessesM.Count>=3);
        public bool HasAnyBinding=>lab && lab.executor && lab.executor.ActiveBindingCount!=0;
        public bool FreeCup { get; private set; }
        [Min(0)] public float spillLimitMl=30;
        bool _paired;
        ulong _generation;
        Vector3 _center,_baseline,_localLeft,_localRight;
        Pose _owner;
        // Relative soft driver only. It cannot grant a binding or a score.
        Pose _sharedInPalm;
        long _trayEpoch;
        FingerContactHand _trayOwner;
        bool _hasTrayFrame;
        Rect _window=new Rect(0,12,550,235);
        string _error="";
        void Awake()
        {
            if(!lab) lab=GetComponent<PhysicalGraspLabDriver>();
            _window.x=Mathf.Max(12,Screen.width-_window.width-12);
        }

        readonly R2Replay r2=new R2Replay();
        static readonly string[] SourceNames={"手动","模拟","断连","历史提示","历史预测"};
        int source;
        bool? applied;
        public string RightSource=>r2.Source;
        public string RightCommand=>r2.Command;
        internal void DriveRight(PhysicalGraspLabDriver driver)
        {
            if(!r2.Enabled || FreeCup) return;
            bool request=r2.Advance(Time.realtimeSinceStartupAsDouble);
            if(r2.DrivePose && applied!=request)
            {
                if(!driver.ApplyIntentPose(Selected,request))
                {
                    r2.Stop("手型输入被拒绝");
                    request=false;
                }
                else applied=request;
            }
            driver.contactDriver.ManualIntent[1]=request;
            driver.TaskCommand=r2.Command;
        }
        public void StopIntent()
        {
            if(!r2.Enabled) return;
            r2.Stop("已停止");
            if(lab && lab.ManualContactReady) DriveRight(lab);
        }
        void OnApplicationPause(bool pause) { if(pause) StopIntent(); }
        void OnApplicationFocus(bool focus) { if(!focus) StopIntent(); }
        bool CanSelectSource(int index) => index>=0 && index<SourceNames.Length && !HasAnyBinding &&
            !(lab && (lab.HoiPlayback || lab.TrialRunning || lab.PresetPlaying));
        public bool SelectSource(int index)
        {
            if(!CanSelectSource(index)) return false;
            source=index;
            if(_suite!=null && !FreeCup) RestartTask();
            return true;
        }

        public bool BeginTask(BilateralTaskId id,bool freeCup=false,bool practice=false)
        => BeginAssessmentDesk(id,freeCup,practice,null);

        // Recorded joints already contain the approach. Keep the original hand
        // mapping and collision sweeps, without applying the manual wrist solver
        // or its coupled finger remapping a second time. ResetDesk uses BeginTask.
        internal bool BeginRecordedPour()
        {
            if(Selected!=BilateralTaskId.PourMilk || !CanSelectSource(0))return false;
            int previous=source;
            source=0;
            if(BeginAssessmentDesk(Selected,false,false,null,recordedJoints:true))return true;
            source=previous;
            return false;
        }

        internal bool BeginAssessmentDesk(BilateralTaskId id,bool freeCup,bool practice,Func<BilateralTaskSuite,IEnumerable<BilateralProp>> configure,bool recordedJoints=false)
        {
            if(!lab || lab.PresetPlaying || (configure==null && lab.TrialRunning) || !deskTable || !Enum.IsDefined(typeof(BilateralTaskId),id)) return false;
            if(lab.ManualMode) lab.UsePresetMode();
            FreeCup=freeCup;
            _suite=new BilateralTaskSuite(deskTable,Debug.Log) { SimDeltaTime=Time.fixedDeltaTime, Practice=practice, SpillLimitL=Mathf.Max(0,spillLimitMl)/1000f };
            _suite.BottleDesk=id==BilateralTaskId.UnscrewLid && configure==null && !freeCup;
            // Single-tool practice uses the original solid board and tool.
            // Only the formal task has a separate blade and requires two holds.
            bool cutDesk=id==BilateralTaskId.CutPotato && !freeCup && configure==null;
            _suite.DirectCutDesk=cutDesk && !practice;
            if(!freeCup && configure==null && (id==BilateralTaskId.CarryTray || id==BilateralTaskId.CapPen || id==BilateralTaskId.PourMilk && !practice))_suite.HomeProps=id;
            _suite.SideGripDesk=id==BilateralTaskId.PourMilk && !freeCup && !practice && configure==null;
            _suite.StreamClear=StreamClear;

            _suite.BuildAll();
            _suite.SelectTask(freeCup?BilateralTaskId.PourMilk:id);
            if(freeCup) _suite.Jug.Root.SetActive(false);
            var bodies=(configure?.Invoke(_suite)??_suite.ActiveProps).Where(p=>p.Root.activeSelf).Select(p=>p.Profile).ToArray();
            if(!lab.StartManualMode(bodies))
            {
                Clear();
                _error="Desktop hand source unavailable";
                return false;
            }
            _error="";
            lab.ManualArms.ProtectCarriedVessels=!freeCup && id==BilateralTaskId.PourMilk;
            if(_suite.SideGripDesk && !recordedJoints) lab.ConfigureSideGripApproach(_suite.Cup.Id);
            if(_suite.DirectCutDesk)_suite.ProtectBlade(lab);
            if(cutDesk || _suite.BottleDesk)
            {
                foreach (var side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
                    lab.ManualSampler(side).GuardTaskRelease(lab.executor, lab.contactDriver.ManualIntent);
            }
            if(_suite.ServingTray){
                lab.ManualSampler(SeatedHandSide.Left).ExtraClearance=_suite.RailClearance;
                lab.ManualSampler(SeatedHandSide.Right).ExtraClearance=_suite.RailClearance;
            }
            applied=null;
            if(!FreeCup) r2.Begin((int)id,source);
            lab.TaskSource=r2.Source;
            lab.TaskCommand=r2.Command;
            lab.IntentControlsFingers=r2.DrivePose;
            if(r2.Enabled && !FreeCup) lab.contactDriver.ManualIntent[1]=false;
            if(!practice && !freeCup && configure==null && !GetComponent<AdlPresetPlayer>()) gameObject.AddComponent<AdlPresetPlayer>();
            lab.ManualStepCompleted+=Observe;
            lab.ManualStopping+=Clear;
            return true;
        }

        public void RestartTask() => BeginTask(Selected,FreeCup,_suite!=null && _suite.Practice);
        void Clear()
        {
            RestoreStep();
            if(lab.ManualArms){
                lab.ManualArms.CarriedToolClear=null;
                lab.ManualSampler(SeatedHandSide.Left).ExtraClearance=null;
                lab.ManualSampler(SeatedHandSide.Right).ExtraClearance=null;
            }
            if(r2.Enabled && !FreeCup && lab.contactDriver) lab.contactDriver.ManualIntent[1]=false;
            lab.TaskSource="MANUAL";
            lab.TaskCommand="";
            lab.IntentControlsFingers=false;
            r2.Clear();
#if UNITY_EDITOR
            evidence?.Dispose(); evidence=null;
#endif
            lab.ManualStepCompleted-=Observe;
            lab.ManualStopping-=Clear;
            _hasTrayFrame=_paired=FreeCup=leftGrip=rightGrip=false;
            if(_stream)
            {
                _stream.enabled=false;
                Destroy(_stream.gameObject);
                _stream=null;
            }
            _suite?.DestroyAll();
            _suite=null;
        }
        // In this standalone task a falling pen can cross the 1 mm
        // bottom during one 20 ms tick. Subdivide the same physics time,
        // never rewind transforms, score the substeps or advance inputs.
        // Only own the default scene when there is no other scene/stepper.
        bool stepping;
        void RestoreStep()
        {
            if(stepping && Physics.simulationMode==SimulationMode.Script)
                Physics.simulationMode=SimulationMode.FixedUpdate;
            stepping=false;
        }
        void FixedUpdate()
        {
            RestoreStep();
            if(_suite==null || Selected!=BilateralTaskId.CapPen || _suite.Pen.Held || _suite.CapLatched ||
               _suite.CapTipDepthM<=0 || Physics.simulationMode!=SimulationMode.FixedUpdate ||
               UnityEngine.SceneManagement.SceneManager.sceneCount!=1 || gameObject.scene.name!="PhysicalGraspLab")return;
            // A still kinematic holder can report sleep while its release is pending.
            // Keep the same integration interval until the tip clears the cap.
            Vector3 tip=_suite.Pen.Position-_suite.Pen.Rotation*Vector3.up*(_suite.Pen.Size.y*.5f);
            if((tip-_suite.Cap.Position).sqrMagnitude>.04f*.04f)return;
            var pen=_suite.Pen.Body;var cap=_suite.Cap.Body;
            if(pen.IsSleeping() && cap.IsSleeping())return;
            float dt=Time.fixedDeltaTime;
            float travel=((pen.GetPointVelocity(tip)-cap.GetPointVelocity(tip)).magnitude+
                Physics.gravity.magnitude*dt)*dt;
            int n=Mathf.Clamp(Mathf.CeilToInt(travel/.0005f),1,Mathf.CeilToInt(dt/.00125f));
            if(n<=1)return;
            Physics.simulationMode=SimulationMode.Script;
            stepping=true;
#if UNITY_EDITOR
            var start=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            try { SimulateInsertion(n); }
            catch { RestoreStep(); throw; }
#if UNITY_EDITOR
            simulateMs=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
#endif
        }
        void SimulateInsertion(int n)
        {
            for(int i=0;i<n;i++)
            {
                Physics.Simulate(Time.fixedDeltaTime/n);
#if UNITY_EDITOR
                if(evidence!=null){
                    var pen=_suite.Pen;
                    var cap=_suite.Cap;
                    Vector3 p=pen.Body.position-pen.Body.rotation*Vector3.up*(pen.Size.y*.5f);
                    float depth=cap.Size.y*.5f-Vector3.Dot(p-cap.Body.position,cap.Body.rotation*Vector3.up);
                    deepest=Mathf.Max(deepest,depth);
                    if(depth>cap.Size.y-.001f)pastFloor++;
                    samples++;
                }
#endif
            }
        }
        void Update()=>RestoreStep();
        void OnDisable() { RestoreStep(); if(_suite!=null && lab) lab.UsePresetMode(); }

#if UNITY_EDITOR
        System.IO.StreamWriter evidence;
        float deepest;
        int samples,pastFloor;
        double simulateMs;
        void RecordObservation()
        {
            var dir=Environment.GetEnvironmentVariable("NL21_ADL");
            if(string.IsNullOrEmpty(dir))return;
            if(evidence==null){
                deepest=0;samples=pastFloor=0;simulateMs=0;
                string file=System.IO.Path.Combine(dir,Selected+"-"+Guid.NewGuid().ToString("N")+".csv");
                evidence=new System.IO.StreamWriter(file,false);
                evidence.WriteLine("step,coreMs,fixedSeconds,mode,success,details");
                Debug.Log("ADL21 simulation "+file);
            }
            var s=_suite;
            string Format(FormattableString value)=>FormattableString.Invariant(value);
            string details;
            switch(Selected){
                case BilateralTaskId.PourMilk:
                    var lip=s.MilkStream?.origin;
                    details=Format($"{s.Cup.SupportMask},{s.Jug.SupportMask},{s.BothSupported},{s.MilkInCupL*1000},{s.MilkSpilledL*1000},{s.PourBlocked},{lip?.x},{lip?.y},{lip?.z},{Vector3.Angle(s.Jug.Rotation*Vector3.up,Vector3.up)}");
                    break;
                case BilateralTaskId.CutPotato:
                    var local=Quaternion.Inverse(s.Board.Rotation)*(s.Knife.Position-s.Potato.Position);
                    details=Format($"{s.BothSupported},{s.SliceThicknessesM.Count},{local.x},{local.y},{local.z},{s.MeasuredToolGap*1000}");
                    break;
                case BilateralTaskId.UnscrewLid:
                    details=Format($"{s.Jar.Position.x},{s.Jar.Position.z},{s.Lid.Held},{s.LidTurnProgress},{s.LidLiftedOff},{(Quaternion.Inverse(s.Jar.Rotation)*(s.Lid.Position-s.Jar.Position)).y-.5f*(s.Lid.Size.y+s.Jar.Size.y)-(s.BottleDesk?.018f:0)}");
                    break;
                case BilateralTaskId.CapPen:
                    details=Format($"{s.Cap.Held},{s.Pen.Held},{Vector3.Angle(s.Cap.Rotation*Vector3.up,s.Pen.Rotation*Vector3.up)},{s.CapInsertDepthM*1000},{s.InsertionBlocked},{s.CapSeated},{Vector3.ProjectOnPlane(s.Pen.Position-s.Pen.Rotation*Vector3.up*(s.Pen.Size.y*.5f)-s.Cap.Position,s.Cap.Rotation*Vector3.up).magnitude*1000}");
                    break;
                default:
                    var delta=Quaternion.Inverse(s.Tray.Rotation)*(s.CupOnTray.Position-s.Tray.Position);
                    details=Format($"{s.TrayCarriedByBothHands},{s.StableSteps},{delta.x},{delta.y},{delta.z},{s.TrayDropped},{s.TrayTiltedSpill}");
                    break;
            }
            if(Selected==BilateralTaskId.CapPen)
            {
                details+=FormattableString.Invariant($",{samples},{deepest*1000:R},{pastFloor},{simulateMs:F5}");
                simulateMs=0;
            }
            evidence.WriteLine(Format($"{lab.ManualStep},{lab.LastManualMs},{Time.fixedDeltaTime},{(s.Practice?"practice":"standard")},{HasScored},{details}"));
        }
#endif

        void Observe(PhysicalGraspLabDriver source)
        {
            _suite.ReadBindings(source);
            if(!FreeCup)
            {
                _suite.TickTask();
                if(Selected==BilateralTaskId.PourMilk) ShowMilk();
                TaskObserved?.Invoke(_suite);
#if UNITY_EDITOR
                RecordObservation();
#endif
            }
        }

        bool StreamClear(Ray ray,float length)
        {
            for(int i=0;i<2;i++)
            {
                var sampler=lab.ManualSampler(i==0?SeatedHandSide.Left:SeatedHandSide.Right);
                if(!sampler || !lab.contactDriver.TryGetLatestAuthorizedPalm((FingerContactHand)i,out var id,out _,out _) ||
                    !sampler.ClearsSnapshotSegment(id.Epoch,id.Revision,ray,length,BilateralTaskSuite.StreamRadiusM+.002f))
                    return false;
            }
            return true;
        }

        void ShowMilk()
        {
            if(!_suite.MilkStream.HasValue)
            {
                if(_stream) _stream.enabled=false;
                return;
            }
            // Keep the feedback out of the recorded prop meshes and physics.
            if(!_stream)
            {
                var go=new GameObject("Milk flow");
                go.transform.SetParent(transform,false);
                _stream=go.AddComponent<LineRenderer>();
                _stream.sharedMaterial=_suite.Jug.Root.GetComponentInChildren<MeshRenderer>().sharedMaterial;
                var block=new MaterialPropertyBlock();
                block.SetColor("_Color",new Color(1f,.98f,.90f));
                _stream.SetPropertyBlock(block);
                _stream.useWorldSpace=true;
                _stream.positionCount=2;
                _stream.startWidth=.012f;
                _stream.endWidth=.007f;
                _stream.numCapVertices=4;
            }
            var ray=_suite.MilkStream.Value;
            float width=Mathf.Sqrt(_suite.FlowLPerSecond/BilateralTaskSuite.PourFlowRateLPerSecond);
            _stream.startWidth=.010f*width;
            _stream.endWidth=.007f*width;
            float length=_suite.StreamToCupM ??
                (deskTable.Raycast(ray,out var hit,2f) ? hit.distance : 2f);
            _stream.SetPosition(0,ray.origin);
            _stream.SetPosition(1,ray.GetPoint(length));
            _stream.enabled=true;
        }

        internal void CombineTraySupport(FingerContactHand hand,ref Pose pose)
        {
            if(Selected!=BilateralTaskId.CarryTray) return;
            if(!lab.executor.TryGetBinding(_suite.Tray.Id,out var binding) || !binding.Valid || binding.Separated)
            {
                _hasTrayFrame=_paired=false;
                return;
            }
            if(binding.OwnerHand!=hand) return;
            // RefreshAuthorizedAnchors supplies the current authorized owner palm.
            // Drop the offset across release, transfer, session change and re-entry.
            var raw=pose;
            if(!_hasTrayFrame || _generation!=binding.BindingGeneration ||
                _trayOwner!=hand || _trayEpoch!=binding.SourceEpoch)
            {
                _generation=binding.BindingGeneration;
                _trayOwner=hand;
                _trayEpoch=binding.SourceEpoch;
                _hasTrayFrame=_paired=false;
            }
            else
                pose=new Pose(raw.position+raw.rotation*_sharedInPalm.position,
                              raw.rotation*_sharedInPalm.rotation);
            if(!_suite.Support(lab,SeatedHandSide.Left,out var a) || !_suite.Support(lab,SeatedHandSide.Right,out var b) ||
                !lab.contactDriver.TryGetLatestAuthorizedPalm(FingerContactHand.Left,out _,out _,out var t0) ||
                !lab.contactDriver.TryGetLatestAuthorizedPalm(FingerContactHand.Right,out _,out _,out var t1) ||
                Math.Abs(t0-t1)>.0001)
            {
                _paired=false;
                return;
            }
            var left=lab.ManualWrist(SeatedHandSide.Left);
            var right=lab.ManualWrist(SeatedHandSide.Right);
            var mid=(a+b)*.5f;
            if(!_paired)
            {
                // Recheck both live supports on every sample. Keep a stable driver
                // within the binding: changing the nearest skin vertex is not wrist motion.
                _localLeft=left.InverseTransformPoint(a);
                _localRight=right.InverseTransformPoint(b);
                _center=mid;
                _baseline=b-a;
                _owner=pose;
                _paired=true;
            }
            a=left.TransformPoint(_localLeft);
            b=right.TransformPoint(_localRight);
            mid=(a+b)*.5f;
            var rotation=Quaternion.FromToRotation(_baseline,b-a);
            pose=new Pose(mid+rotation*(_owner.position-_center),rotation*_owner.rotation);
            // Loss of the secondary grip should change only who drives the
            // anchor, not the last valid relative pose in the owner's frame.
            var inverse=Quaternion.Inverse(raw.rotation);
            _sharedInPalm=new Pose(inverse*(pose.position-raw.position),inverse*pose.rotation);
            _hasTrayFrame=true;
        }

        FunctionalAssessment assessment;
        void OnGUI()
        {
            if(!lab || !lab.showOnGui || lab.externalExperimentControl) return;
            _window=GUILayout.Window(0x6211,_window,DrawMenu,"ADL  |  Desktop  •  Skin / constraint");
        }
        static readonly string[] Labels={"倒奶","切片","拧盖","盖笔帽","端托盘"};
        static readonly string[] Guides={"左手持续持杯，右手持壶倾倒后回正","左手扣稳土豆左端，右手握刀柄，从右端切三片","左手扶瓶身，右手逆时针旋盖三圈，上提 40 mm","对准开口再插入 24 mm，保持手指避让","双手捏住左右盘沿，平稳提起并移至目标区"};
        // Discrete pose references for the fixed formal 94 mm layout. The operator
        // advances each target. Never feed a trajectory, a prop pose or a grip request.
        public enum SideCue { Upright, Outside, Approach, Wrap, Oppose, Recenter }
        static readonly string[] CueNames={"立掌","绕外侧","靠近","围指","对掌"};
        static readonly float[] OpenSide={.25f,.22f,.18f,.06f,.06f,.17f,.12f,.5f,.06f,.17f,.12f,.5f,.06f,.17f,.12f,.5f,.06f,.17f,.12f,.5f};
        static readonly float[] WrapSide={.7f,.45f,.45f,.16f,.18f,.68f,.38f,.5f,.24f,.65f,.37f,.5f,.25f,.75f,.33f,.5f,.32f,.68f,.3f,.5f};
        static readonly float[] OpposeSide={.7f,.45f,.45f,.31f,.18f,.68f,.38f,.5f,.252f,.65f,.37f,.5f,.25f,.75f,.33f,.5f,.332f,.68f,.3f,.5f};

        bool CanCue(SeatedHandSide side)
        {
            if(side!=SeatedHandSide.Left && side!=SeatedHandSide.Right)return false;
            if(_suite==null || !_suite.SideGripDesk || source!=0 || r2.Enabled || !lab ||
                !lab.ManualContactReady || lab.externalExperimentControl || lab.HoiPlayback ||
                lab.PresetPlaying || lab.TrialRunning || lab.EegOwnsRightFingers ||
                !lab.ManualArms || lab.ManualArms.HasActiveJointControlSource(side) ||
                lab.contactDriver.ManualIntent[side==SeatedHandSide.Left?0:1])return false;
            if(HasAnyBinding)
                foreach(var target in lab.ManualTargets)
                    if(lab.executor.TryGetBinding(target.objectId,out var b) && b.Valid &&
                        b.OwnerHand==(side==SeatedHandSide.Left?FingerContactHand.Left:FingerContactHand.Right))
                        return false;
            return true;
        }

        public bool TrySideCue(SeatedHandSide side,SideCue cue)
        {
            if(!CanCue(side))return false;
            var arms=lab.ManualArms;
            if(cue==SideCue.Wrap || cue==SideCue.Oppose)
                return arms.TrySetHandControls(side,cue==SideCue.Wrap?WrapSide:OpposeSide);
            var sampler=lab.ManualSampler(side);
            var driver=sampler ? sampler.handDriver : null;
            if(cue==SideCue.Recenter)
                return driver && driver.SideGripWrap && !driver.CanStartCalibratedGrip &&
                    arms.TrySetHandControls(side,BilateralUpperLimbController.CreateNeutralHandControls20());
            if(cue==SideCue.Upright && (!driver || !driver.CanStartCalibratedGrip))return false;
            var a=side==SeatedHandSide.Left?arms.LeftCurrent:arms.RightCurrent;
            // Symmetric joint-space landmarks calibrated on the synthetic side grasp.
            // Submit through the same ROM, rate and collision limits as the sliders.
            switch(cue)
            {
                case SideCue.Upright:
                    a=a.With(4,0).With(5,0).With(6,0);
                    break;
                case SideCue.Outside:
                    a=a.With(0,45.0536f).With(1,11.6622f).With(2,-3.9462f).With(3,57.4244f)
                        .With(4,6.3328f).With(5,16.7851f).With(6,-21.1543f);
                    break;
                case SideCue.Approach:
                    a=a.With(0,53.3135f).With(1,4.0743f).With(2,-3.4823f).With(3,39.9052f)
                        .With(4,3.835f).With(5,26.1014f).With(6,-11.6214f);
                    break;
                default:return false;
            }
            if(!arms.TrySetJointAngles(side,a,out _,out _))return false;
            if(cue!=SideCue.Upright)return true;
            if(!arms.TrySetHandControls(side,OpenSide))return false;
            // Choose the calibrated mapping only after both commands are
            // admitted. Subsequent wrist updates must retain it through release.
            return driver.BeginCalibratedSideGrip();
        }

        void DrawCues(SeatedHandSide side)
        {
            bool wasEnabled=GUI.enabled;
            GUILayout.BeginHorizontal();
            GUILayout.Label(side==SeatedHandSide.Left?"左杯":"右壶");
            GUI.enabled=wasEnabled && CanCue(side);
            var sampler=GUI.enabled ? lab.ManualSampler(side) : null;
            bool center=sampler && sampler.handDriver && sampler.handDriver.SideGripWrap &&
                !sampler.handDriver.CanStartCalibratedGrip;
            if(GUILayout.Button(center?"先回正":CueNames[0]))
                TrySideCue(side,center?SideCue.Recenter:SideCue.Upright);
            for(int i=1;i<CueNames.Length;i++)
                if(GUILayout.Button(CueNames[i]))TrySideCue(side,(SideCue)i);
            GUI.enabled=wasEnabled;
            GUILayout.EndHorizontal();
        }

        void DrawMenu(int id)
        {
            if(!assessment) assessment=GetComponent<FunctionalAssessment>() ?? gameObject.AddComponent<FunctionalAssessment>();
            if(assessment.Draw()) { GUI.DragWindow(); return; }
            GUILayout.BeginHorizontal();
            bool enabledBefore=GUI.enabled;
            GUI.enabled=enabledBefore && !HasAnyBinding && !lab.HoiPlayback;
            int next=GUILayout.Toolbar(source,SourceNames);
            if(next!=source) SelectSource(next);
            GUI.enabled=enabledBefore;
            if(r2.Enabled && GUILayout.Button("停止右手")) StopIntent();
            GUILayout.EndHorizontal();
            if(r2.Enabled) GUILayout.Label($"{RightSource} · {RightCommand} · {r2.Error}   "+
                (r2.DrivePose?"预设协同，腕部手动":"仅请求，姿态手动"));
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("Free cup")) BeginTask(BilateralTaskId.PourMilk,true);
            foreach(BilateralTaskId task in Enum.GetValues(typeof(BilateralTaskId)))
                if(GUILayout.Button(Labels[(int)task])) BeginTask(task);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("桌面练习 · 倒奶")) BeginTask(BilateralTaskId.PourMilk,false,true);
            if(GUILayout.Button("桌面练习 · 切片")) BeginTask(BilateralTaskId.CutPotato,false,true);
            GUILayout.EndHorizontal();
            if(_suite!=null)
            {
                if(!FreeCup) GUILayout.Label(_suite.Practice?"桌面练习 · 不计入双手成绩":"双手 · "+Guides[(int)Selected]);
                GUILayout.Label(!lab.ManualContactReady?"Waiting for fresh arm input":FreeCup?"Free cup 601":_suite.StatusLine);
                if(_suite.SideGripDesk && source==0 && !lab.PresetPlaying && !lab.HoiPlayback && !lab.TrialRunning)
                {
                    GUILayout.Label("侧握姿势辅助 · 每步停稳再点下一项，贴合后勾选抓握。受阻可重试。");
                    DrawCues(SeatedHandSide.Left);
                    DrawCues(SeatedHandSide.Right);
                }
                GUILayout.BeginHorizontal();
                var intent=lab.contactDriver.ManualIntent;
                intent[0]=GUILayout.Toggle(intent[0],"左手抓握");
                if(r2.Enabled && !FreeCup) GUILayout.Label(intent[1]?"右手请求抓握":"右手未请求");
                else intent[1]=GUILayout.Toggle(intent[1],"右手抓握");
                if(GUILayout.Button("重试")) RestartTask();
                if(GUILayout.Button("退出")) lab.UsePresetMode();
                GUILayout.EndHorizontal();
            }
            else GUILayout.Label(_error);
            GUI.DragWindow();
        }
    }
}
