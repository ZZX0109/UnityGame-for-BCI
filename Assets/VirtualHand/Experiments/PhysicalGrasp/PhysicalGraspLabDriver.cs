using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.Interaction.Grasp.Preview;
using UnityEngine;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Evidence only. Ownership and the constraint still come from the canonical
    // coordinator and executor. Never count a separating frame as a received step.
    public struct DeskTransferEvidence
    {
        int lastStep, lastObject, consecutive;
        bool overlap, separating;

        public bool Observe(int step, int id, ManualGraspState state, bool originalOwner,
            bool receiverOwner, float clearanceM, bool giverSupport, bool receiverSupport)
        {
            if (lastStep+1!=step || lastObject!=id)
                this=default;
            lastStep=step;
            lastObject=id;
            bool airborne=clearanceM>=ManualGraspDesk.LiftedClearanceM && !float.IsInfinity(clearanceM);
            if (airborne && originalOwner && !receiverOwner && receiverSupport &&
                state==ManualGraspState.Lifted && giverSupport)
            {
                overlap=true;
                separating=false;
                consecutive=0;
                return false;
            }
            // During the giver's release the binding exists for a single physics
            // step with its spring disabled. The receiving pads must stay present.
            if (overlap && !separating && consecutive==0 && airborne && originalOwner &&
                !receiverOwner && state==ManualGraspState.Separating && receiverSupport)
            {
                separating=true;
                return false;
            }
            if (overlap && airborne && receiverOwner && !originalOwner && receiverSupport &&
                state==ManualGraspState.Lifted)
            {
                if (++consecutive<3) return false;
                this=default;
                return true;
            }
            this=default;
            return false;
        }
    }

    public enum PhysicalGraspScenario
    {
        LeftCubePlacement = 0,
        RightSphereRotation = 1,
        CylinderTransport = 2,
        FinePinch = 3,
        LeftToRightHandover = 4,
        RightToLeftHandover = 5,
        IndependentObjects = 6,
        TrackingLossRecovery = 7,
        StaleDuplicateProtection = 8,
        ReleasedObjectIndependence = 9,
        InsufficientContactRefusal = 10,
        MassFrictionComparison = 11,
    }

    /// <summary>
    /// Experiment vocabulary only. Every value maps to one of the coordinator's
    /// existing Pinch/Tripod/Power policies; it never creates a second grasp policy.
    /// </summary>
    public enum PhysicalGraspPattern
    {
        PrecisionPinch = 0,
        Tripod = 1,
        PowerWrap = 2,
        Cylindrical = 3,
        Spherical = 4,
        LateralPinch = 5,
    }

    [Serializable]
    public sealed class PhysicalGraspGoalBinding
    {
        [Min(1)] public int objectId;
        public Collider goalZone;
    }

    /// <summary>
    /// R19 experiment orchestration only. Contact truth, ownership and command
    /// authorization remain in the reused Host/Coordinator/Mapper chain. This
    /// component never parents or writes a grasped object's Transform.
    /// </summary>
    [DefaultExecutionOrder(10)]
    [DisallowMultipleComponent]
    public sealed class PhysicalGraspLabDriver : MonoBehaviour
    {
        public const string SchemaVersion = "neuralife.physical-grasp-lab/1.0.0";
        public const string SourceType = "REPLAY";
        public const string PhysicsSource = "UNITY_SIMULATION";

        // Fitted against the rendered Elena skin with both pad distances
        // about half a millimetre outside the authored sphere.
        const float FinePinchRadiusM = 0.018f;
        const float FinePinchApproachHeightM = 0.032f;
        const float SurfaceReplayLeadM = 0.001f;
        static readonly Vector3 FinePinchCenterOffsetWorldM =
            new Vector3(0.0740f, -0.06055f, 0.1074f);
        static readonly Vector3 HandoverReceiverOffsetWorldM =
            new Vector3(0.00225f, 0.00675f, -0.00125f);
        static readonly Vector3 HandoverIndexOnlyOffsetWorldM =
            new Vector3(0.00075f, 0.00775f, -0.00575f);
        static readonly Vector3 HandoverReceiverApproachWorldM = new Vector3(0.06f, -0.008f, -0.045f);
        static readonly Vector3 LeftGripWithdrawWorldM = new Vector3(-0.040f, 0.072f, -0.020f);
        static readonly Vector3 RightGripWithdrawWorldM = new Vector3(0.060f, -0.008f, -0.040f);
        static readonly Quaternion FinePinchWristRotation = Quaternion.FromToRotation(
            new Vector3(0.609f, 0.793f, 0.012f), Vector3.up);
        // Separate the receiver's approach from the donor's extended fingers.
        // This rotation is around the ball center, so it retains the pad fit.
        static readonly Quaternion HandoverReceiverTurn =
            Quaternion.AngleAxis(170f, Vector3.up) * Quaternion.AngleAxis(-24f, Vector3.right) *
            Quaternion.AngleAxis(85f, Vector3.forward) * Quaternion.AngleAxis(-105f, Vector3.up);

        [Header("Reused production chain")]
        public ContactGraspLabDriver contactDriver;
        public PhysicalGraspExecutor executor;
        public PhysicalGraspBody[] physicalBodies = Array.Empty<PhysicalGraspBody>();
        public GraspGeometryTarget[] targets = Array.Empty<GraspGeometryTarget>();
        public PhysicalGraspGoalBinding[] goalZones = Array.Empty<PhysicalGraspGoalBinding>();

        [Header("Deterministic replay")]
        public bool autoRun = true;
        [Tooltip("When enabled, a task-specific experiment owns replay and physics stepping " +
                 "through this driver's initialized production chain. The R19 scenario loop " +
                 "stays idle; contact, ownership and the physical executor remain unchanged.")]
        public bool externalExperimentControl;
        [Min(0.02f)] public float autoStepIntervalS = 0.12f;
        [Min(0.001f)] public float replaySourceStepS = 1f / 60f;
        [Min(0f)] public float resetSettleDelayS = 0.05f;
        public string exportRelativePath =
            "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspTrace.ndjson";

        [Header("Presentation")]
        public TextMesh statusText;
        public Renderer dropCatcherRenderer;
        public Camera experimentCamera;
        public bool showOnGui = true;
        [SerializeField] bool acceptanceEntry;
        [SerializeField] GameObject manualArmsPrefab;
        [SerializeField] Collider practiceTable;
        [SerializeField] Mesh manualCylinderHull;
        [SerializeField] Material propInspectionMaterial;

        const string UpperLimbScenePath =
            "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";

        [Serializable]
        public sealed class PhysicalTraceRecord
        {
            public string schema_version;
            public string record_kind;
            public string scenario_id;
            public string phase;
            public int stage_index;
            public int stage_repeat;
            public string sample_id;
            public string source_type;
            public string physics_source;
            // Keep Host authorization (source_type) separate from the producer of the target.
            public string right_finger_source;
            public double timestamp_s;
            public bool lifted;
            public float fixed_time_s;
            public int fixed_step_index;
            public bool tracking_running;
            public int object_id;
            public string target_id;
            public string object_shape;
            public string selected_pattern;
            public string grasp_mode;
            public bool has_owner;
            public string owner_hand;
            public long source_epoch;
            public long source_revision;
            public string anchor_update_refusal;
            public Vector3 body_position_world_m;
            public Quaternion body_rotation_world_xyzw;
            public Vector3 linear_velocity_world_mps;
            public Vector3 angular_velocity_world_radps;
            public float mass_kg;
            public float static_friction;
            public float dynamic_friction;
            public bool constraint_active;
            public bool has_binding_snapshot;
            public ulong command_sequence;
            public ulong transition_sequence;
            public Vector3 desired_position_world_m;
            public Quaternion desired_rotation_world_xyzw;
            public Vector3 palm_relative_position_m;
            public Quaternion palm_relative_rotation_xyzw;
            public float position_error_m;
            public float angular_error_deg;
            public float slip_m;
            public float max_observed_slip_m;
            public float applied_force_limit_n;
            public float applied_torque_limit_nm;
            public string goal_zone;
            public bool goal_overlap;
            public bool goal_center_contained;
            public bool expectation_applicable;
            public string expected_constraint_state;
            public bool expected_goal_overlap;
            public bool expectation_met;
            public bool validity;
            public string invalid_reason;
        }

        enum HandDirective
        {
            Away,
            Hold,
            Contact,
            Move,
            Rotate,
            SeekGoal,
            SingleTip,
        }

        enum ConstraintExpectation
        {
            None,
            Bound,
            Unbound,
        }

        sealed class DemoStage
        {
            public PhysicalGraspScenario Scenario;
            public string Phase;
            public GraspGeometryTarget.SurfaceShape PrimaryShape;
            public PhysicalGraspPattern Pattern;
            public HandDirective LeftDirective;
            public HandDirective RightDirective;
            public GraspGeometryTarget.SurfaceShape LeftShape;
            public GraspGeometryTarget.SurfaceShape RightShape;
            public Vector3 LeftMotion;
            public Vector3 RightMotion;
            public Vector3 LeftRotationEuler;
            public Vector3 RightRotationEuler;
            public int Repeats;
            public bool Running = true;
            public long LeftEpoch = 1;
            public long RightEpoch = 1;
            public bool ResetPhysics;
            public float MassKg = float.NaN;
            public float StaticFriction = float.NaN;
            public float DynamicFriction = float.NaN;
            public ConstraintExpectation ExpectConstraint;
            public bool ExpectGoal;
        }

        struct ResetState
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public float MassKg;
            public float StaticFriction;
            public float DynamicFriction;
        }

        struct AnchorState
        {
            public bool HasObservation;
            public GraspObservationIdentity Identity;
            public Pose Pose;
            public double TimestampS;
            public string Refusal;
        }

        readonly List<PhysicalTraceRecord> _records = new List<PhysicalTraceRecord>();
        readonly List<string> _archivedContactSessions = new List<string>();
        readonly List<string> _archivedExecutorSessions = new List<string>();
        readonly Dictionary<Renderer, bool> _authoredRendering = new Dictionary<Renderer, bool>();
        readonly Dictionary<Renderer, Material[]> _opaqueMaterials = new Dictionary<Renderer, Material[]>();
        readonly Dictionary<Material, Material> _inspectionMaterials = new Dictionary<Material, Material>();
        readonly Dictionary<int, PhysicalGraspBody> _bodyById =
            new Dictionary<int, PhysicalGraspBody>();
        readonly Dictionary<int, GraspGeometryTarget> _targetById =
            new Dictionary<int, GraspGeometryTarget>();
        readonly Dictionary<GraspGeometryTarget.SurfaceShape, GraspGeometryTarget> _targetByShape =
            new Dictionary<GraspGeometryTarget.SurfaceShape, GraspGeometryTarget>();
        readonly Dictionary<int, PhysicalGraspGoalBinding> _goalById =
            new Dictionary<int, PhysicalGraspGoalBinding>();
        readonly Dictionary<int, ResetState> _resetById =
            new Dictionary<int, ResetState>();
        readonly Pose[] _replayWristPoses = { Pose.identity, Pose.identity };
        readonly AnchorState[] _anchors = { new AnchorState(), new AnchorState() };

        DemoStage[] _requiredStages;
        DemoStage[] _scenarioStages;
        int _selectedScenarioIndex;
        int _selectedBodyIndex;
        int _selectedPatternIndex;
        int _stageIndex;
        int _stageRepeat;
        int _sampleSequence;
        int _scenarioFixedStep;
        ulong _executorHostStepSequence;
        double _sourceTimestampS;
        float _nextAutoStepTime;
        // Hot reload must not restore this flag without the runtime dictionaries.
        [NonSerialized] bool _initialized;
        bool _autoComplete;
        bool _manualStepRequested;
        bool _finePinchProfileActive;
        bool _presentationDirty = true;
        bool _framingDirty = true;
        bool _showDiagnostics;
        bool _opaqueProps;
        bool _browseScenarios;
        bool _showManualSelection;
        float _framedAspect;
        Camera _framedCamera;
        Pose _authoredCameraPose;
        float _authoredNearClip;
        float _authoredFieldOfView;
        CameraClearFlags _authoredClearFlags;
        Color _authoredBackground;
        float _originalSphereRadiusM;
        Vector3 _originalSphereScale;
        float _originalSphereSpring;
        float _originalSphereDamper;
        Vector3 _surfaceReplayGoal;
        string _lastStatus = "not initialized";
        ManualGraspDesk _manualDesk;
        bool _manualContactReady;
        SeatedHandSide _activeHand = SeatedHandSide.Left;
        Vector2 _manualScroll;
        bool _showArmJoints;
        bool _manualSideView;
        readonly int[] _manualTargetsByHand = { 0, 1 };
        readonly int[] _manualPosesByHand = new int[2];
        GUIStyle _manualStateStyle;
        bool _stepThroughPhase;
        int _manualStepIndex = 2;
        string _deskNotice = string.Empty;
        public bool ManualMode => _manualDesk != null;
        public bool ManualContactReady => _manualContactReady;
        public BilateralUpperLimbController ManualArms => _manualDesk?.Arms;
        internal EegHandPlayback EegInput { get; set; }
        internal string TaskSource="MANUAL", TaskCommand="";
        internal bool IntentControlsFingers;
        public bool EegOwnsRightFingers => IntentControlsFingers || (EegInput && (EegInput.Waiting || EegInput.HasControl));
        internal bool ApplyIntentPose(BilateralTaskId task,bool close)
        {
            if(!ManualContactReady || !IntentControlsFingers || HoiPlayback ||
                (EegInput && (EegInput.HasControl || EegInput.Waiting))) return false;
            // Only an existing finger pose is requested. The wrist and
            // manual contact authority remain on their normal input paths.
            int id=task==BilateralTaskId.PourMilk?602:task==BilateralTaskId.CutPotato?605:
                   task==BilateralTaskId.UnscrewLid?607:task==BilateralTaskId.CapPen?608:610;
            var pose=task==BilateralTaskId.CapPen?ManualGripPose.Pinch:
                     task==BilateralTaskId.UnscrewLid?ManualGripPose.Tripod:ManualGripPose.Wrap;
            return _manualDesk.SetFingerShape(SeatedHandSide.Right,id,close?(ManualGripPose?)pose:null);
        }
        internal bool HoiPlayback => _recorder && _recorder.Replaying;
        internal bool AssessmentOpen => TryGetComponent<FunctionalAssessment>(out var a) && a.Open;
        internal bool TrialRunning => TryGetComponent<FunctionalAssessment>(out var a) && a.TimedTrial;
        internal bool PresetPlaying => TryGetComponent<AdlPresetPlayer>(out var p) && p.Running;
        internal bool PresetBusy => ActiveTraining || (_recorder && _recorder.Busy) || externalExperimentControl || _manualStepRequested ||
            _stepThroughPhase || (autoRun && !_autoComplete);
        internal bool TryReadRightClearance(out int id, out float clearance)
        {
            id = 0;
            clearance = float.PositiveInfinity;
            if (ManualContactReady)
                foreach (var target in _manualDesk.Targets)
                    if (target && contactDriver.TryGetManualGraspProximity(
                        FingerContactHand.Right, target.objectId, out var observation) &&
                        observation.MinimumSkinDistanceM < clearance &&
                        !float.IsInfinity(observation.MinimumSkinDistanceM))
                    {
                        id = target.objectId;
                        clearance = observation.MinimumSkinDistanceM;
                    }
            if (id != 0) return true;
            clearance = 0;
            return false;
        }
        // A left-hand binding may stop a replay, but cannot prevent restoring free right fingers.
        internal bool RightHandOccupied()
        {
            var host = contactDriver.ActiveGraspHost;
            foreach (var target in _manualDesk.Targets)
            {
                if (!target) continue;
                int id = target.objectId;
                if (host && host.TryGetGraspOwner(id, out var owner) && owner == FingerContactHand.Right)
                    return true;
                if (executor.TryGetBinding(id, out var binding) && binding.Valid && binding.OwnerHand == FingerContactHand.Right)
                    return true;
            }
            return false;
        }
        internal bool HasGrasp
        {
            get
            {
                if (executor && executor.ActiveBindingCount > 0) return true;
                var host = contactDriver ? contactDriver.ActiveGraspHost : null;
                if (!host) return false;
                foreach (var target in ManualMode ? _manualDesk.Targets : targets)
                    if (target && host.TryGetGraspOwner(target.objectId, out _)) return true;
                return false;
            }
        }
        public bool ManualSideView
        {
            get => _manualSideView;
            set
            {
                if (_manualSideView == value)
                    return;
                _manualSideView = value;
                _framingDirty = true;
            }
        }

        public IReadOnlyList<PhysicalTraceRecord> Records => _records;
        public PhysicalGraspScenario SelectedScenario =>
            (PhysicalGraspScenario)_selectedScenarioIndex;
        public int SelectedObjectId => physicalBodies.Length == 0
            ? 0 : physicalBodies[_selectedBodyIndex].objectId;
        public PhysicalGraspPattern SelectedPattern =>
            (PhysicalGraspPattern)_selectedPatternIndex;
        public bool AutoComplete => _autoComplete;
        public bool PresetPhaseRunning => _stepThroughPhase;
        public bool ShowDiagnostics
        {
            get => _showDiagnostics;
            set
            {
                if (_showDiagnostics == value)
                    return;
                _showDiagnostics = value;
                _presentationDirty = true;
            }
        }

        public bool OpenUpperLimbControls() =>
            SceneUtility.GetBuildIndexByScenePath(UpperLimbScenePath) >= 0 &&
            SceneManager.LoadSceneAsync(UpperLimbScenePath, LoadSceneMode.Single) != null;

        bool UsesStandalonePresentation => showOnGui && !externalExperimentControl &&
            gameObject.scene == SceneManager.GetActiveScene();

        bool ShowsTransparentProps => propInspectionMaterial && !_opaqueProps && !GuidedHandover &&
            SelectedScenario != PhysicalGraspScenario.FinePinch &&
            SelectedScenario != PhysicalGraspScenario.InsufficientContactRefusal;
        bool GuidedHandover => acceptanceEntry && manualArmsPrefab &&
            UsesStandalonePresentation && SelectedScenario == PhysicalGraspScenario.LeftToRightHandover;

        void Start()
        {
            Initialize();
            if (acceptanceEntry && UsesStandalonePresentation)
                SelectScenario((int)PhysicalGraspScenario.FinePinch);
            _nextAutoStepTime = Time.fixedTime;
            UpdateStatus();
        }

        void FixedUpdate()
        {
            if (!_initialized)
                Initialize();

            if (ManualMode)
            {
                TickManualMode();
                // Both the arm route (-20) and this desk's contact step (+10)
                // have now run. Observe the actual hand before the next command.
                if (EegInput) EegInput.ObserveHand();
                return;
            }
            if (externalExperimentControl)
                return;

            if (_manualStepRequested)
            {
                _manualStepRequested = false;
                ExecuteNextStage(useManualSelections: true);
                return;
            }
            if (_stepThroughPhase)
            {
                int phase = _stageIndex;
                ExecuteNextStage(useManualSelections: false);
                _stepThroughPhase = !_autoComplete && _stageIndex == phase;
                return;
            }

            if (autoRun && !_autoComplete && Time.fixedTime >= _nextAutoStepTime)
            {
                _nextAutoStepTime = Time.fixedTime + (contactDriver.UseReplaySurfaceContact
                    ? 0f : Mathf.Max(0.02f, autoStepIntervalS));
                ExecuteNextStage(useManualSelections: false);
                return;
            }

            // The lab disables the executor's own FixedUpdate so exactly one
            // explicit physics update follows the latest accepted palm sample.
            executor.PhysicsStep(++_executorHostStepSequence,
                Time.fixedDeltaTime);
        }

        void LateUpdate() => RefreshPresentation();

        void OnDisable()
        {
            autoRun = false;
            StopManualMode();
            RestorePresentation();
            if (_initialized && executor != null)
                executor.ReleaseAll();
        }

        internal event Action<PhysicalGraspLabDriver> ManualAnchorsReady;
        public event Action<PhysicalGraspLabDriver> ManualStepCompleted;
        public event Action ManualStopping;
        public Collider DeskTable => practiceTable;
        [NonSerialized] public bool customDeskPanel;
        public const int NearCupHint = -407;
        public void SetGripHint(int id,int reference)
        {
            _manualDesk.GripHints[id]=reference;
            if(reference==NearCupHint)
            {
                foreach(var sampler in _manualDesk.Samplers) sampler.GuardAssessmentCylinder(executor);
                foreach(var target in _manualDesk.Targets)
                    if(target.objectId==id && target.wallM>0)target.FingerStopOffsetM=.0004f;
            }
        }
        internal void ConfigureSideGripApproach()
        {
            _manualDesk.SideGripApproach=true;
            foreach(var sampler in _manualDesk.Samplers)
            {
                sampler.handDriver.SideGripWrap=true;
                // Use the native open-hand basis. Closing the index must not
                // redefine the thumb opposition axis during a vessel wrap.
                sampler.handDriver.useFixedThumbOppositionReference=true;
            }
        }
        public int ManualStep => _scenarioFixedStep;
        public Transform ManualWrist(SeatedHandSide side) => _manualDesk?.Wrists[side==SeatedHandSide.Left?0:1];
        public ElenaSkinContactSampler ManualSampler(SeatedHandSide side) => _manualDesk?.Samplers[side==SeatedHandSide.Left?0:1];
        public IReadOnlyList<GraspGeometryTarget> ManualTargets => _manualDesk?.Targets;
        public bool StartManualMode() => StartManualMode(null);
        int giver=-1;
        int transferTarget;
        internal int CaptureTargetIndex=>giver>=0?transferTarget:0;
        DeskTransferEvidence transferProof;
        bool SupportedBy(FingerContactHand hand,int id)
        {
            if(!contactDriver.TryGetManualGraspProximity(hand,id,out var sample) ||
               !string.IsNullOrEmpty(sample.RejectionReason)) return false;
            int mask=sample.SupportMask & 31;
            return (mask & (mask-1))!=0;
        }
        public int TransferCount { get; private set; }
        public bool StartTransferDesk(int target,SeatedHandSide from)
        {
            if(TrialRunning || PresetPlaying || target<0 || target>=DeskProps.Length || (from!=SeatedHandSide.Left && from!=SeatedHandSide.Right)) return false;
            if(ManualMode) StopManualMode();
            bool left=from==SeatedHandSide.Left;
            // Rebuild the empty trial in the requested orientation, never move a live object.
            if(!StartManualMode(null,(target==0 || target==2)!=left,target)) return false;
            _activeHand=from;
            giver=left?0:1;
            transferTarget=target;
            _manualTargetsByHand[0]=_manualTargetsByHand[1]=target;
            _manualPosesByHand[0]=_manualPosesByHand[1]=(int)(target==3?ManualGripPose.Wrap:ManualGripPose.Pinch);
            return true;
        }

        public bool StartManualMode(PhysicalGraspBody[] taskBodies, bool mirrorLayout=false,int exchangeProp=-1)
        {
            if (taskBodies != null && ManualMode) StopManualMode();
            if (ManualMode)
                return true;
            Initialize();
            if (!manualArmsPrefab || !practiceTable || (taskBodies == null && !manualCylinderHull) ||
                !contactDriver.DeactivateOwnedReplaySource())
            {
                _deskNotice = "无法开启手动接触。请检查桌面、双臂模型和输入来源。";
                return false;
            }

            autoRun = _manualStepRequested = _stepThroughPhase = false;
            executor.ReleaseAll();
            RestorePresentation();
            contactDriver.host.IsEnabled = false;
            foreach (var profile in physicalBodies)
                profile.gameObject.SetActive(false);
            contactDriver.ManualIntent[0]=contactDriver.ManualIntent[1]=taskBodies==null;
            transferProof=default;
            TransferCount=0;
            giver=-1;
            _manualDesk = new ManualGraspDesk(manualArmsPrefab, practiceTable, targets, executor,
                manualCylinderHull, taskBodies,mirrorLayout,exchangeProp);
            _propNames = taskBodies == null ? DeskProps : _manualDesk.Labels;
            _manualTargetsByHand[0]=0;
            _manualTargetsByHand[1]=Math.Min(1, _propNames.Length-1);
            if(taskBodies!=null && taskBodies.Length==1 && (taskBodies[0].objectId==11 || taskBodies[0].objectId==12))
            {
                _activeHand=SeatedHandSide.Right;
                _manualPosesByHand[0]=_manualPosesByHand[1]=(int)(taskBodies[0].objectId==11?ManualGripPose.Tripod:ManualGripPose.Pinch);
            }
            executor.Initialize(_manualDesk.Bodies);
            foreach (var profile in _manualDesk.Bodies)
                profile.body.interpolation = RigidbodyInterpolation.None;

            Array.Clear(_anchors, 0, _anchors.Length);
            _records.Clear();
            _archivedContactSessions.Clear();
            _archivedExecutorSessions.Clear();
            _sampleSequence = _scenarioFixedStep = 0;
            _executorHostStepSequence = 0;
            _presentationDirty = _framingDirty = true;
            _deskNotice = string.Empty;
            return true;
        }

        HoiRecorder _recorder;
        public double LastManualMs {get;private set;}
        public long LastManualBytes {get;private set;}
        void TickManualMode()
        {
            if(!_recorder) _recorder=GetComponent<HoiRecorder>() ?? gameObject.AddComponent<HoiRecorder>();
            _recorder.Submit();
            if (!_manualContactReady)
            {
                if (!_manualDesk.Arms.TryGetManualGraspGrant(out var grant))
                    return;
                _manualContactReady = contactDriver.BeginManualGrasp(_manualDesk.Host,
                    grant, _manualDesk.Samplers, _manualDesk.Wrists, _manualDesk.Targets);
                if (!_manualContactReady)
                {
                    _deskNotice = "双臂到桌面接触的授权未建立。";
                    return;
                }
                _manualDesk.SetTabletopWristRest();
            }

            long startTicks=System.Diagnostics.Stopwatch.GetTimestamp();
            long allocated=GC.GetAllocatedBytesForCurrentThread();
            var bilateral=GetComponent<BilateralTaskMenu>();
            if(bilateral) bilateral.DriveRight(this);
            var previous=bilateral?.ActiveSuite;
            int pair=previous!=null && previous.TrayCarriedByBothHands ? previous.Tray.Id : 0;
            int firstRecord=executor.Records.Count;
            if (!contactDriver.StepManualGrasp(_scenarioFixedStep + 1,pair))
            {
                _recorder.Index?.Cancel("sample_unavailable");
                return;
            }
            RefreshAuthorizedAnchors();
            ManualAnchorsReady?.Invoke(this);
            _manualDesk.CheckLoosePropSupport(contactDriver);
            executor.PhysicsStep(++_executorHostStepSequence, Time.fixedDeltaTime);
            // A carrying hand must give the dynamic prop time to follow the
            // user's wrist motion without a transient invalid skin overlap.
            bool holding = executor.ActiveBindingCount > 0;
            _manualDesk.Arms.maximumJointSpeedDegPerSecond = holding ? 38f : 180f;
            _manualDesk.Arms.maximumJointAccelerationDegPerSecondSquared = holding ? 125f : 720f;
            _manualDesk.ObserveGrasps(contactDriver);
            RecordBodies(null);
            _recorder.Index?.Sample(this,_manualDesk.Bodies,firstRecord);
            LastManualBytes=GC.GetAllocatedBytesForCurrentThread()-allocated;
            LastManualMs=(System.Diagnostics.Stopwatch.GetTimestamp()-startTicks)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            if(giver>=0)
            {
                int id=_manualDesk.Targets[transferTarget].objectId;
                var receiver=(FingerContactHand)(1-giver);
                var original=(FingerContactHand)giver;
                if (!TryGetManualGraspFeedback(id,out var state)) transferProof=default;
                else if (transferProof.Observe(ManualStep,id,state.State,state.Owner==original,
                    state.Owner==receiver,state.TableClearanceM,SupportedBy(original,id),SupportedBy(receiver,id)))
                    TransferCount++;
            }
            long beforeObservers=System.Diagnostics.Stopwatch.GetTimestamp();
            ManualStepCompleted?.Invoke(this);
            if(_recorder && ManualArms && ManualArms.DeskControlTime==Time.fixedTimeAsDouble)
                _recorder.RecordStepCost(ManualStep,ManualArms.DeskControlMs,startTicks,beforeObservers);
        }

        public bool TryYawManualWrist(SeatedHandSide side,float degrees) =>
            ManualContactReady && IsDeskHand(side) && Mathf.Abs(degrees)<=5 &&
            _manualDesk.TryNudgeWrist(side,Vector3.zero,degrees);

        public bool TryNudgeManualWrist(SeatedHandSide side, Vector3 offset) =>
            ManualContactReady && IsDeskHand(side) && _manualDesk.TryNudgeWrist(side, offset);

        public bool TrySetManualGripPose(SeatedHandSide side, int objectId, ManualGripPose? pose, bool prepare=false)
        {
            if ((side == SeatedHandSide.Right && EegOwnsRightFingers) || !ManualContactReady ||
                !IsDeskHand(side) || !_manualDesk.SetFingerShape(side, objectId, pose,prepare))
                return false;
            if (_recorder) _recorder.Index?.PoseAccepted(objectId,side,!pose.HasValue,ManualSampler(side).handDriver);
            return true;
        }

        public bool TryNarrowPinch(SeatedHandSide side) =>
            ManualContactReady && IsDeskHand(side) && !(side==SeatedHandSide.Right && EegOwnsRightFingers) &&
            _manualDesk.SetNarrowPinch(side);

        public bool TryGetManualPropAim(SeatedHandSide side, int objectId, ManualGripPose pose, out Vector3 wristOffset)
        {
            wristOffset = default;
            return ManualContactReady && IsDeskHand(side) && _manualDesk.TryGetPropAim(side, objectId, pose, out wristOffset);
        }

        public bool TryGetManualGraspFeedback(int objectId, out ManualGraspFeedback feedback)
        {
            feedback = default;
            return ManualContactReady && _manualDesk.TryGetFeedback(objectId, out feedback);
        }

        static bool IsDeskHand(SeatedHandSide side) =>
            side == SeatedHandSide.Left || side == SeatedHandSide.Right;

        void StopManualMode()
        {
            if (!ManualMode)
                return;
            if (EegInput) EegInput.DeskClosing();
            ManualStopping?.Invoke();
            contactDriver.EndManualGrasp();
            executor.ReleaseAll();
            _manualContactReady = false;
            _manualDesk.Dispose();
            _manualDesk = null;
            foreach (var profile in physicalBodies)
                profile.gameObject.SetActive(true);
            contactDriver.host.IsEnabled = true;
            _presentationDirty = _framingDirty = true;
        }

        public void UsePresetMode()
        {
            if (!ManualMode || TrialRunning || PresetPlaying)
                return;
            StopManualMode();
            ResetLab();
            _deskNotice = string.Empty;
        }

        public void Initialize()
        {
            if (_initialized)
                return;
            if (contactDriver == null)
                contactDriver = GetComponentInChildren<ContactGraspLabDriver>(true);
            if (executor == null)
                executor = GetComponentInChildren<PhysicalGraspExecutor>(true);
            if (contactDriver == null)
                throw new InvalidOperationException("physical_grasp_contact_driver_missing");
            if (executor == null)
                throw new InvalidOperationException("physical_grasp_executor_missing");

            NormalizeAndValidateSceneBindings();
            ConfigureContactChain();

            executor.initializeOnAwake = false;
            executor.physicsStepInFixedUpdate = false;
            executor.throwOnSubmitRefusal = false;
            executor.Initialize(physicalBodies);
            contactDriver.Initialize();

            CaptureResetStates();
            _requiredStages = BuildRequiredStages();
            RebuildScenarioStages();
            ResetReplayWristPoses();
            _initialized = true;
            PrimeSeparatedReplay();
        }

        /// <summary>
        /// Hand the tracked route to a software lane by detaching the replay
        /// source this lab owns. False means the route is not ours (for example
        /// a trusted device); the caller must refuse rather than clear it.
        /// </summary>
        public bool DeactivateOwnedReplaySource() =>
            contactDriver != null && contactDriver.DeactivateOwnedReplaySource();

        /// <summary>Re-claim the tracked route with this lab's own replay source.</summary>
        public bool ActivateOwnedReplaySource() =>
            contactDriver != null && contactDriver.ActivateOwnedReplaySource();

        public void StartAutoDemo()
        {
            Initialize();
            if (ManualMode)
                return;
            ResetLab();
            autoRun = true;
            _nextAutoStepTime = Time.fixedTime + Mathf.Max(0f, resetSettleDelayS);
            _lastStatus = "automatic deterministic replay started";
            UpdateStatus();
        }

        public void StopAutoDemo()
        {
            autoRun = false;
            _lastStatus = "automatic replay paused";
            UpdateStatus();
        }

        /// <summary>
        /// Queues one selected stage tick for the next real Unity FixedUpdate.
        /// Multiple UI calls before that step coalesce, so they cannot mint
        /// multiple executor identities inside one Host physics step.
        /// </summary>
        public void StepDemo()
        {
            Initialize();
            if (ManualMode)
                return;
            autoRun = false;
            _manualStepRequested = true;
        }

        public void StepPresetPhase()
        {
            Initialize();
            if (!ManualMode && !_autoComplete)
            {
                autoRun = false;
                _stepThroughPhase = true;
            }
        }

        internal InHandOperatorRuntime ActiveTraining {get; set;}

        public void ResetLab()
        {
            if(TrialRunning || PresetPlaying) return;
            Initialize();
            if (ManualMode)
            {
                var menu = GetComponent<BilateralTaskMenu>();
                if (menu && menu.ActiveSuite != null) { menu.RestartTask(); return; }
                var training=ActiveTraining;
                if(training && training.TrainingActive){training.StartAction(training.Action);return;}
                if(giver>=0) { StartTransferDesk(transferTarget,giver==0?SeatedHandSide.Left:SeatedHandSide.Right); return; }
                StopManualMode();
                StartManualMode();
                return;
            }
            autoRun = _stepThroughPhase = false;
            // A newly attached replay source must start from a monotonic clock.
            // Reset before priming the Host's anti-stale separation gate.
            _sourceTimestampS = 0d;
            _archivedContactSessions.Clear();
            _archivedExecutorSessions.Clear();
            ResetPipelineAndBodies();
            _records.Clear();
            _sampleSequence = 0;
            _scenarioFixedStep = 0;
            _executorHostStepSequence = 0;
            _manualStepRequested = false;
            _stageIndex = 0;
            _stageRepeat = 0;
            _autoComplete = false;
            _lastStatus = "reset: Rigidbody poses restored; bindings released";
            UpdateStatus();
        }

        public void SelectScenario(int scenarioIndex)
        {
            int count = Enum.GetValues(typeof(PhysicalGraspScenario)).Length;
            PhysicalGraspScenario previous = SelectedScenario;
            _selectedScenarioIndex = Wrap(scenarioIndex, count);
            _showManualSelection = false;
            _presentationDirty = _framingDirty = true;
            RebuildScenarioStages();
            if (_initialized && previous != SelectedScenario &&
                (previous == PhysicalGraspScenario.FinePinch ||
                 SelectedScenario == PhysicalGraspScenario.FinePinch || GuidedHandover ||
                 previous == PhysicalGraspScenario.LeftToRightHandover && _finePinchProfileActive))
                ResetLab();
            _stageIndex = _stageRepeat = 0;
            _autoComplete = false;
            _lastStatus = "scenario selected";
            UpdateStatus();
        }

        /// <summary>Selects by stable ObjectId, never by array identity.</summary>
        public void SelectObject(int objectId)
        {
            Initialize();
            int index = Array.FindIndex(physicalBodies, value =>
                value != null && value.objectId == objectId);
            if (index < 0)
                throw new ArgumentOutOfRangeException(nameof(objectId),
                    "objectId is not registered in this lab");
            _selectedBodyIndex = index;
            _showManualSelection = !autoRun;
            _presentationDirty = _framingDirty = true;
            _lastStatus = "object selected: " + objectId;
            UpdateStatus();
        }

        public void SelectGraspMode(int patternIndex)
        {
            int count = Enum.GetValues(typeof(PhysicalGraspPattern)).Length;
            _selectedPatternIndex = Wrap(patternIndex, count);
            _lastStatus = "manual pattern selected: " + SelectedPattern;
            UpdateStatus();
        }

        public void SetMass(float massKg)
        {
            Initialize();
            if (!Finite(massKg) || massKg <= 0f)
                throw new ArgumentOutOfRangeException(nameof(massKg));
            ApplyProfile(physicalBodies[_selectedBodyIndex], massKg,
                physicalBodies[_selectedBodyIndex].staticFriction,
                physicalBodies[_selectedBodyIndex].dynamicFriction);
            _lastStatus = "mass applied to object " + SelectedObjectId;
            UpdateStatus();
        }

        public void SetFriction(float staticFriction, float dynamicFriction)
        {
            Initialize();
            if (!Finite(staticFriction) || !Finite(dynamicFriction) ||
                staticFriction < 0f || staticFriction > 1f ||
                dynamicFriction < 0f || dynamicFriction > staticFriction)
                throw new ArgumentOutOfRangeException(nameof(dynamicFriction),
                    "friction must satisfy 0 <= dynamic <= static <= 1");
            PhysicalGraspBody body = physicalBodies[_selectedBodyIndex];
            ApplyProfile(body, body.massKg, staticFriction, dynamicFriction);
            _lastStatus = "friction applied to object " + SelectedObjectId;
            UpdateStatus();
        }

        public string BuildNdjson()
        {
            var builder = new StringBuilder(_records.Count * 640);
            for (int i = 0; i < _records.Count; i++)
                builder.Append(JsonUtility.ToJson(_records[i])).Append('\n');
            return builder.ToString();
        }

        public string Export(string absolutePath)
        {
            if (string.IsNullOrWhiteSpace(absolutePath))
                throw new ArgumentException("export path is required", nameof(absolutePath));
            string directory = Path.GetDirectoryName(absolutePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(absolutePath, BuildNdjson(), new UTF8Encoding(false));
            File.WriteAllText(ExecutorTracePathFor(absolutePath),
                BuildExecutorNdjson(),
                new UTF8Encoding(false));
            File.WriteAllText(ContactTracePathFor(absolutePath),
                BuildContactNdjson(),
                new UTF8Encoding(false));
            _lastStatus = "exported " + _records.Count + " records";
            UpdateStatus();
            return absolutePath;
        }

        public static string ExecutorTracePathFor(string physicalTracePath)
        {
            string directory = Path.GetDirectoryName(physicalTracePath) ?? string.Empty;
            string stem = Path.GetFileNameWithoutExtension(physicalTracePath);
            return Path.Combine(directory, stem + ".executor.ndjson");
        }

        public static string ContactTracePathFor(string physicalTracePath)
        {
            string directory = Path.GetDirectoryName(physicalTracePath) ?? string.Empty;
            string stem = Path.GetFileNameWithoutExtension(physicalTracePath);
            return Path.Combine(directory, stem + ".contacts.ndjson");
        }

        public string BuildContactNdjson() => CombineEvidenceSessions(
            _archivedContactSessions,
            contactDriver != null ? contactDriver.BuildNdjson() : string.Empty);

        public string BuildExecutorNdjson() => CombineEvidenceSessions(
            _archivedExecutorSessions,
            executor != null ? executor.BuildNdjson() : string.Empty);

        [ContextMenu("Export Physical Grasp Trace")]
        public void ExportConfiguredPath()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            if (acceptanceEntry && manualArmsPrefab && exportRelativePath ==
                "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspTrace.ndjson")
            {
                Export(Path.Combine(Application.persistentDataPath, "PhysicalGraspLab", "Replay.ndjson"));
                return;
            }
            Export(Path.GetFullPath(Path.Combine(root, exportRelativePath)));
        }

        void ExecuteNextStage(bool useManualSelections)
        {
            if (_scenarioStages == null || _scenarioStages.Length == 0)
                throw new InvalidOperationException("physical_grasp_scenario_has_no_stages");
            if (_stageIndex >= _scenarioStages.Length)
            {
                CompleteScenario();
                return;
            }

            bool showManualSelection = useManualSelections && !GuidedHandover &&
                SelectedScenario != PhysicalGraspScenario.FinePinch;
            if (_showManualSelection != showManualSelection)
            {
                _showManualSelection = showManualSelection;
                _presentationDirty = _framingDirty = true;
            }
            DemoStage source = _scenarioStages[_stageIndex];
            DemoStage stage = ResolveStage(source, useManualSelections);
            if (_stageRepeat == 0)
                PrepareStage(stage);

            if (GuidedHandover)
                ApplyHandoverDirective(stage);
            else if (stage.Scenario == PhysicalGraspScenario.FinePinch)
                ApplyFinePinchDirective(stage);
            else
                ApplyHandDirective(FingerContactHand.Left, stage.LeftDirective,
                    TryTarget(stage.LeftShape), stage.Pattern, stage.LeftMotion, stage.LeftRotationEuler);
            if (!GuidedHandover)
                ApplyHandDirective(FingerContactHand.Right, stage.RightDirective,
                    TryTarget(stage.RightShape), stage.Pattern, stage.RightMotion,
                    stage.RightRotationEuler);

            contactDriver.SetReplayHandPose(FingerContactHand.Left,
                _replayWristPoses[(int)FingerContactHand.Left]);
            contactDriver.SetReplayHandPose(FingerContactHand.Right,
                _replayWristPoses[(int)FingerContactHand.Right]);

            _sourceTimestampS += Mathf.Max(0.001f, replaySourceStepS);
            contactDriver.StepReplay(stage.Scenario.ToString(), stage.Phase,
                ContactGraspReplayLayout.Separated, _sourceTimestampS,
                stage.LeftEpoch, stage.RightEpoch, stage.Running);
            RefreshAuthorizedAnchors(SeparatingReplayHand(stage));
            executor.PhysicsStep(++_executorHostStepSequence,
                Time.fixedDeltaTime);
            RecordBodies(stage);

            _stageRepeat++;
            if (_stageRepeat >= Mathf.Max(1, stage.Repeats))
            {
                _stageRepeat = 0;
                _stageIndex++;
                if (_stageIndex >= _scenarioStages.Length)
                    CompleteScenario();
            }
            UpdateStatus();
        }

        void CompleteScenario()
        {
            _autoComplete = true;
            autoRun = false;
            _lastStatus = "scenario sequence complete (actual outcomes exported)";
            ExportConfiguredPath();
            UpdateStatus();
        }

        DemoStage ResolveStage(DemoStage source, bool manual)
        {
            if (!manual || GuidedHandover || source.Scenario == PhysicalGraspScenario.FinePinch)
            {
                _selectedPatternIndex = (int)source.Pattern;
                PhysicalGraspBody canonical = BodyForShape(source.PrimaryShape);
                _selectedBodyIndex = Array.IndexOf(physicalBodies, canonical);
                return source;
            }
            return ResolveManualStage(source);
        }

        DemoStage ResolveManualStage(DemoStage source)
        {
            var value = CloneStage(source);
            value.Pattern = SelectedPattern;
            GraspGeometryTarget selectedTarget = _targetById[SelectedObjectId];
            GraspGeometryTarget.SurfaceShape previous = value.PrimaryShape;
            value.PrimaryShape = selectedTarget.shape;
            if (value.LeftShape == previous)
                value.LeftShape = selectedTarget.shape;
            if (value.RightShape == previous)
                value.RightShape = selectedTarget.shape;
            return value;
        }

        void PrepareStage(DemoStage stage)
        {
            if (stage.ResetPhysics)
                ResetPipelineAndBodies(preserveEvidence: _records.Count > 0);

            if (Finite(stage.MassKg) || Finite(stage.StaticFriction) ||
                Finite(stage.DynamicFriction))
            {
                PhysicalGraspBody body = BodyForShape(stage.PrimaryShape);
                ApplyProfile(body,
                    Finite(stage.MassKg) ? stage.MassKg : body.massKg,
                    Finite(stage.StaticFriction) ? stage.StaticFriction : body.staticFriction,
                    Finite(stage.DynamicFriction) ? stage.DynamicFriction : body.dynamicFriction);
            }
        }

        FingerContactHand? SeparatingReplayHand(DemoStage stage)
        {
            if (!contactDriver.UseReplaySurfaceContact)
                return null;
            if (stage.Phase == "precision_release" || stage.Phase == "left_releases")
                return FingerContactHand.Left;
            return stage.Phase == "right_releases" ? FingerContactHand.Right : (FingerContactHand?)null;
        }

        void RefreshAuthorizedAnchors(FingerContactHand? separatingHand = null)
        {
            for (int i = 0; i < 2; i++)
            {
                FingerContactHand hand = (FingerContactHand)i;
                AnchorState state = _anchors[i];
                if (hand == separatingHand)
                    continue;
                if (!contactDriver.TryGetLatestAuthorizedPalm(hand,
                        out GraspObservationIdentity identity, out Pose pose,
                        out double timestampS))
                {
                    state.HasObservation = false;
                    state.Refusal = "missing_authorized_palm";
                    _anchors[i] = state;
                    continue;
                }

                if (ManualMode && TryGetComponent<BilateralTaskMenu>(out var menu))
                    menu.CombineTraySupport(hand,ref pose);
                state.HasObservation = true;
                state.Identity = identity;
                state.Pose = pose;
                state.TimestampS = timestampS;
                if (executor.UpdateAuthorizedAnchor(identity, pose, timestampS,
                        out PhysicalGraspRefusal refusal))
                    state.Refusal = string.Empty;
                else
                    state.Refusal = refusal.ToString();
                _anchors[i] = state;
            }
        }

        void ApplyHandDirective(FingerContactHand hand, HandDirective directive,
                                GraspGeometryTarget target,
                                PhysicalGraspPattern pattern, Vector3 motion,
                                Vector3 rotationEuler)
        {
            int index = (int)hand;
            Pose wrist = _replayWristPoses[index];
            switch (directive)
            {
                case HandDirective.Away:
                    wrist = AwayPose(hand);
                    break;
                case HandDirective.Hold:
                    wrist.position += motion;
                    break;
                case HandDirective.SingleTip:
                    if (target != null && TryFingerPoint(hand,
                            FingerContactFinger.Index, out Vector3 singleTip))
                    {
                        Vector3 outward = hand == FingerContactHand.Left
                            ? Vector3.left : Vector3.right;
                        float radius = Mathf.Max(0.005f, target.DimensionsM.x * 0.5f);
                        Vector3 desired = target.transform.position + outward * radius;
                        wrist.position += desired - singleTip;
                    }
                    break;
                case HandDirective.Contact:
                case HandDirective.Move:
                case HandDirective.Rotate:
                case HandDirective.SeekGoal:
                    if (target != null && TryContactCentroid(hand, pattern,
                            out Vector3 centroid))
                    {
                        wrist.position += target.transform.position - centroid;
                        if (directive == HandDirective.Move)
                            wrist.position += motion;
                        else if (directive == HandDirective.SeekGoal)
                            wrist.position += GoalStep(target.objectId, target.transform.position);
                    }
                    if (directive == HandDirective.Rotate)
                        wrist.rotation = Quaternion.Euler(rotationEuler) * wrist.rotation;
                    break;
            }
            _replayWristPoses[index] = wrist;
        }

        void ApplyFinePinchDirective(DemoStage stage)
        {
            const FingerContactHand hand = FingerContactHand.Left;
            ref Pose wrist = ref _replayWristPoses[(int)hand];
            var sphere = BodyForShape(GraspGeometryTarget.SurfaceShape.Sphere).body;
            switch (stage.Phase)
            {
                case "precision_acquire":
                    if (_stageRepeat == 0)
                        _surfaceReplayGoal = sphere.position;
                    wrist = HandoverGripPose(hand, _surfaceReplayGoal +
                        Vector3.up * (FinePinchApproachHeightM * (1f - Mathf.Clamp01((_stageRepeat + 1) / 8f))));
                    break;
                case "precision_lift":
                case "fine_translation":
                    MoveSurfaceGrip(hand, sphere, stage.LeftMotion * stage.Repeats);
                    break;
                case "precision_release":
                    SeparateSurfaceGrip(hand, ref wrist, LeftGripWithdrawWorldM);
                    break;
                case "precision_withdraw":
                    wrist.position += stage.LeftMotion;
                    break;
            }
        }

        void ApplyHandoverDirective(DemoStage stage)
        {
            const FingerContactHand left = FingerContactHand.Left;
            const FingerContactHand right = FingerContactHand.Right;
            Rigidbody ball = BodyForShape(GraspGeometryTarget.SurfaceShape.Sphere).body;
            ref Pose giver = ref _replayWristPoses[(int)left];
            ref Pose receiver = ref _replayWristPoses[(int)right];
            switch (stage.Phase)
            {
                case "left_acquire":
                    if (_stageRepeat == 0)
                        _surfaceReplayGoal = ball.position;
                    giver = HandoverGripPose(left, _surfaceReplayGoal +
                        Vector3.up * (FinePinchApproachHeightM * (1f - Mathf.Clamp01((_stageRepeat + 1) / 8f))));
                    break;
                case "receiver_failure_single_tip":
                    MoveSurfaceGrip(left, ball, Vector3.up * 0.052f);
                    if (_stageRepeat >= 92 && ball.position.y >= 0.054f)
                    {
                        float approach = 1f - Mathf.Clamp01((_stageRepeat - 91) / 12f);
                        receiver = HandoverGripPose(right, ball.position, indexOnly: true);
                        receiver.position += HandoverReceiverApproachWorldM * approach;
                    }
                    break;
                case "receiver_contact":
                    Vector3 closed = HandoverGripPose(right, ball.position).position;
                    Vector3 single = HandoverGripPose(right, ball.position, indexOnly: true).position;
                    receiver.position = Vector3.Lerp(single, closed, Mathf.Clamp01((_stageRepeat + 1) / 12f));
                    break;
                case "left_releases":
                    SeparateSurfaceGrip(left, ref giver, LeftGripWithdrawWorldM);
                    break;
                case "right_transports":
                    MoveSurfaceGrip(right, ball, Vector3.right * 0.035f);
                    break;
                case "right_releases":
                    SeparateSurfaceGrip(right, ref receiver, RightGripWithdrawWorldM);
                    break;
            }
        }

        void MoveSurfaceGrip(FingerContactHand hand, Rigidbody sphere, Vector3 displacement)
        {
            if (_stageRepeat == 0)
                _surfaceReplayGoal = sphere.position + displacement;
            Vector3 center = sphere.position;
            Vector3 lead = Vector3.ClampMagnitude(_surfaceReplayGoal - center, SurfaceReplayLeadM);
            _replayWristPoses[(int)hand] = HandoverGripPose(hand, center + lead);
        }

        void SeparateSurfaceGrip(FingerContactHand hand, ref Pose wrist, Vector3 outward)
        {
            if (_stageRepeat < 8)
                wrist.position += outward / 8f;
            if (_stageRepeat == 8)
                SetSurfaceGrip(hand, open: true);
        }

        static Pose HandoverGripPose(FingerContactHand hand, Vector3 sphereCenter, bool indexOnly = false)
        {
            if (hand == FingerContactHand.Left)
                return new Pose(sphereCenter - FinePinchCenterOffsetWorldM, FinePinchWristRotation);

            Vector3 offset = new Vector3(-0.0675f, -0.0548f, 0.1084f);
            Quaternion left = FinePinchWristRotation;
            Quaternion mirrored = new Quaternion(left.x, -left.y, -left.z, left.w);
            Vector3 fittedOffset = indexOnly ? HandoverIndexOnlyOffsetWorldM : HandoverReceiverOffsetWorldM;
            return new Pose(sphereCenter - HandoverReceiverTurn * offset - fittedOffset,
                HandoverReceiverTurn * mirrored);
        }

        void SetSurfaceGrip(FingerContactHand hand, bool open)
        {
            contactDriver.SetReplayFingerCurl(hand, FingerContactFinger.Thumb, open ? 0f : 0.64f);
            contactDriver.SetReplayFingerCurl(hand, FingerContactFinger.Index, open ? 0f : 0.71f);
        }

        bool TryContactCentroid(FingerContactHand hand, PhysicalGraspPattern pattern,
                                out Vector3 centroid)
        {
            FingerContactFinger[] fingers = FingersFor(pattern);
            centroid = Vector3.zero;
            Bounds bounds = default;
            for (int i = 0; i < fingers.Length; i++)
            {
                if (!TryFingerPoint(hand, fingers[i], out Vector3 point))
                    return false;
                if (i == 0)
                    bounds = new Bounds(point, Vector3.zero);
                else
                    bounds.Encapsulate(point);
            }
            // Bounds center gives the minimax rigid translation for the full
            // selected finger set. An arithmetic mean is biased toward the
            // four clustered fingers and can leave the abducted Elena thumb
            // outside an otherwise correctly sized surface.
            centroid = bounds.center;
            return true;
        }

        bool TryFingerPoint(FingerContactHand hand, FingerContactFinger finger,
                            out Vector3 point)
        {
            point = default;
            if (contactDriver.handSamplers == null ||
                contactDriver.handSamplers.Length <= (int)hand ||
                contactDriver.handSamplers[(int)hand] == null ||
                !contactDriver.handSamplers[(int)hand].TryGetTipTransform(
                    finger, out Transform tip, out _))
                return false;
            point = tip.position;
            return Finite(point);
        }

        Vector3 GoalStep(int objectId, Vector3 current)
        {
            if (!_goalById.TryGetValue(objectId, out PhysicalGraspGoalBinding binding) ||
                binding.goalZone == null)
                return Vector3.zero;
            Vector3 delta = binding.goalZone.bounds.center - current;
            return Vector3.ClampMagnitude(delta, 0.018f);
        }

        void RecordBodies(DemoStage stage)
        {
            bool manual = stage == null;
            var bodies = manual ? _manualDesk.Bodies : physicalBodies;
            int fixedStepIndex = ++_scenarioFixedStep;
            float scenarioFixedTimeS = fixedStepIndex * Time.fixedDeltaTime;
            for (int i = 0; i < bodies.Length; i++)
            {
                PhysicalGraspBody profile = bodies[i];
                Rigidbody body = profile.body;
                GraspGeometryTarget target = manual ? _manualDesk.Targets[i] : _targetById[profile.objectId];
                bool hasBinding = executor.TryGetBinding(profile.objectId,
                    out PhysicalGraspBindingSnapshot binding);
                bool constraintActive = hasBinding && binding.Valid && binding.Joint != null;
                FingerContactHand owner = default;
                bool hasOwner = contactDriver.ActiveGraspHost != null &&
                    contactDriver.ActiveGraspHost.TryGetGraspOwner(profile.objectId, out owner);
                PhysicalGraspGoalBinding goal = _goalById.TryGetValue(profile.objectId,
                    out PhysicalGraspGoalBinding configuredGoal) ? configuredGoal : null;
                Collider goalCollider = goal != null ? goal.goalZone : null;
                bool goalOverlap = HasGoalOverlap(profile, goalCollider);
                bool goalCenterContained = IsBodyCenterInsideGoal(body, goalCollider);
                bool isPrimary = !manual && target.shape == stage.PrimaryShape;
                // Stage expectations are terminal observations, not claims
                // about the debounce/drive settling samples that precede the
                // final repeat. Every intermediate Rigidbody row remains in
                // the trace, but only the deterministic evaluation point is
                // labelled pass/fail.
                bool evaluationPoint = !manual && _stageRepeat == Mathf.Max(1, stage.Repeats) - 1;
                bool expectationApplicable = isPrimary && evaluationPoint &&
                    (stage.ExpectConstraint != ConstraintExpectation.None || stage.ExpectGoal);
                bool bindingExpectationMet = manual || stage.ExpectConstraint == ConstraintExpectation.None ||
                    (stage.ExpectConstraint == ConstraintExpectation.Bound && constraintActive) ||
                    (stage.ExpectConstraint == ConstraintExpectation.Unbound && !constraintActive);
                bool expectationMet = bindingExpectationMet &&
                    (manual || !stage.ExpectGoal || (goalOverlap && goalCenterContained));

                AnchorState anchor = hasOwner ? _anchors[(int)owner] : default;
                string invalidReason = ValidateObservation(profile, target, out bool valid);
                _records.Add(new PhysicalTraceRecord
                {
                    schema_version = SchemaVersion,
                    record_kind = "rigidbody_sample",
                    scenario_id = manual ? ContactGraspLabDriver.ManualGraspScenario : stage.Scenario.ToString(),
                    phase = manual ? "manual" : stage.Phase,
                    stage_index = _stageIndex,
                    stage_repeat = _stageRepeat,
                    sample_id = "PG-" + (++_sampleSequence).ToString("D7",
                        CultureInfo.InvariantCulture),
                    source_type = manual ? "MANUAL" : SourceType,
                    physics_source = PhysicsSource,
                    right_finger_source = !manual ? SourceType : HoiPlayback ? "HOI_REPLAY" :
                        EegInput && EegInput.HasControl ? EegInput.InputSource : TaskSource,
                    timestamp_s = manual ? Time.fixedTimeAsDouble : _sourceTimestampS,
                    lifted=manual && TryGetManualGraspFeedback(profile.objectId,out var observation) &&
                        observation.State==ManualGraspState.Lifted,
                    fixed_time_s = scenarioFixedTimeS,
                    fixed_step_index = fixedStepIndex,
                    tracking_running = !manual && stage.Running,
                    object_id = profile.objectId,
                    target_id = target.targetId,
                    object_shape = target.shape.ToString(),
                    selected_pattern = manual ? string.Empty : stage.Pattern.ToString(),
                    grasp_mode = constraintActive ? binding.Mode.ToString() : string.Empty,
                    has_owner = hasOwner,
                    owner_hand = hasOwner ? owner.ToString() : string.Empty,
                    source_epoch = hasOwner && anchor.HasObservation
                        ? anchor.Identity.Epoch : 0,
                    source_revision = hasOwner && anchor.HasObservation
                        ? anchor.Identity.Revision : 0,
                    anchor_update_refusal = hasOwner ? anchor.Refusal : string.Empty,
                    body_position_world_m = body != null ? body.position : default,
                    body_rotation_world_xyzw = body != null
                        ? body.rotation : Quaternion.identity,
                    linear_velocity_world_mps = body != null ? body.velocity : default,
                    angular_velocity_world_radps = body != null
                        ? body.angularVelocity : default,
                    mass_kg = profile.massKg,
                    static_friction = profile.staticFriction,
                    dynamic_friction = profile.dynamicFriction,
                    constraint_active = constraintActive,
                    has_binding_snapshot = hasBinding,
                    command_sequence = hasBinding ? binding.LastCommandSequence : 0,
                    transition_sequence = hasBinding ? binding.LastTransitionSequence : 0,
                    desired_position_world_m = hasBinding
                        ? binding.DesiredWorldPositionM : default,
                    desired_rotation_world_xyzw = hasBinding
                        ? binding.DesiredWorldRotationXyzw : Quaternion.identity,
                    palm_relative_position_m = hasBinding
                        ? binding.PalmRelativePositionM : default,
                    palm_relative_rotation_xyzw = hasBinding
                        ? binding.PalmRelativeRotationXyzw : Quaternion.identity,
                    position_error_m = hasBinding ? binding.PositionErrorM : 0f,
                    angular_error_deg = hasBinding ? binding.AngularErrorDeg : 0f,
                    slip_m = hasBinding ? binding.SlipM : 0f,
                    max_observed_slip_m = hasBinding ? binding.MaxObservedSlipM : 0f,
                    applied_force_limit_n = hasBinding ? binding.AppliedForceLimitN : 0f,
                    applied_torque_limit_nm = hasBinding ? binding.AppliedTorqueLimitNm : 0f,
                    goal_zone = goal != null && goal.goalZone != null
                        ? goal.goalZone.name : string.Empty,
                    goal_overlap = goalOverlap,
                    goal_center_contained = goalCenterContained,
                    expectation_applicable = expectationApplicable,
                    expected_constraint_state = manual ? string.Empty : stage.ExpectConstraint.ToString(),
                    expected_goal_overlap = !manual && stage.ExpectGoal,
                    expectation_met = !expectationApplicable || expectationMet,
                    validity = valid,
                    invalid_reason = invalidReason,
                });
            }
        }

        string ValidateObservation(PhysicalGraspBody profile,
                                   GraspGeometryTarget target, out bool valid)
        {
            if (profile == null || profile.body == null)
            {
                valid = false;
                return "missing_rigidbody";
            }
            string geometryReason = target == null ? "missing_target" : string.Empty;
            if (target == null || !target.TryValidate(out geometryReason))
            {
                valid = false;
                return "invalid_geometry:" + geometryReason;
            }
            if (!Finite(profile.body.position) || !Finite(profile.body.rotation) ||
                !Finite(profile.body.velocity) || !Finite(profile.body.angularVelocity))
            {
                valid = false;
                return "non_finite_rigidbody_state";
            }
            valid = true;
            return string.Empty;
        }

        void ResetPipelineAndBodies(bool preserveEvidence = false)
        {
            if (preserveEvidence)
            {
                if (executor.ActiveBindingCount != 0)
                    throw new InvalidOperationException(
                        "profile_reset_requires_authorized_release");
                ArchiveCurrentEvidenceSession();
            }
            executor.ReleaseAll();
            ConfigureFinePinchProfile();
            RestoreBodies();

            bool wasEnabled = contactDriver.enabled;
            if (wasEnabled)
                contactDriver.enabled = false;
            ConfigureContactChain();
            contactDriver.enabled = true;
            contactDriver.Initialize();
            contactDriver.enabled = wasEnabled;

            executor.Initialize(physicalBodies);
            Array.Clear(_anchors, 0, _anchors.Length);
            if (_finePinchProfileActive)
                BodyForShape(GraspGeometryTarget.SurfaceShape.Sphere).body.interpolation = RigidbodyInterpolation.None;
            ResetReplayWristPoses();
            PrimeSeparatedReplay();
            _presentationDirty = _framingDirty = true;
        }

        void ArchiveCurrentEvidenceSession()
        {
            string contacts = contactDriver != null
                ? contactDriver.BuildNdjson() : string.Empty;
            string executorRows = executor != null
                ? executor.BuildNdjson() : string.Empty;
            if (!string.IsNullOrWhiteSpace(contacts))
                _archivedContactSessions.Add(contacts);
            if (!string.IsNullOrWhiteSpace(executorRows))
                _archivedExecutorSessions.Add(executorRows);
        }

        /// <summary>
        /// Feeds explicit, accepted away samples through the same provider and
        /// Host path after a replay-source reset. This clears the Host's frozen
        /// NeedsSeparation gate; it does not synthesize contacts or ownership.
        /// Four samples match the existing R18 recovery settling budget.
        /// </summary>
        void PrimeSeparatedReplay()
        {
            for (int i = 0; i < 4; i++)
            {
                contactDriver.SetReplayHandPose(FingerContactHand.Left,
                    _replayWristPoses[(int)FingerContactHand.Left]);
                contactDriver.SetReplayHandPose(FingerContactHand.Right,
                    _replayWristPoses[(int)FingerContactHand.Right]);
                _sourceTimestampS += Mathf.Max(0.001f, replaySourceStepS);
                contactDriver.StepReplay("R19_RESET", "accepted_separation",
                    ContactGraspReplayLayout.Separated, _sourceTimestampS,
                    leftEpoch: 1, rightEpoch: 1, running: true);
            }
        }

        static string CombineEvidenceSessions(IReadOnlyList<string> archived,
                                              string current)
        {
            var builder = new StringBuilder();
            for (int i = 0; i < archived.Count; i++)
                AppendNdjson(builder, archived[i]);
            AppendNdjson(builder, current);
            return builder.ToString();
        }

        static void AppendNdjson(StringBuilder builder, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            string trimmed = value.TrimEnd('\r', '\n');
            if (builder.Length > 0 && builder[builder.Length - 1] != '\n')
                builder.Append('\n');
            builder.Append(trimmed).Append('\n');
        }

        void ConfigureContactChain()
        {
            if (contactDriver.additionalPreviewCommandSink != null &&
                contactDriver.additionalPreviewCommandSink != executor)
                throw new InvalidOperationException(
                    "physical_grasp_additional_sink_conflict");
            contactDriver.additionalPreviewCommandSink = executor;
            contactDriver.autoRun = false;
            contactDriver.repositionTargetsForReplay = false;
            contactDriver.configureReplayHandPlacement = false;
        }

        void NormalizeAndValidateSceneBindings()
        {
            physicalBodies = (physicalBodies ?? Array.Empty<PhysicalGraspBody>())
                .Where(value => value != null).OrderBy(value => value.objectId).ToArray();
            targets = (targets ?? Array.Empty<GraspGeometryTarget>())
                .Where(value => value != null).OrderBy(value => value.objectId).ToArray();
            if (physicalBodies.Length < 3)
                throw new InvalidOperationException("sphere_cube_cylinder_bodies_required");
            if (physicalBodies.Select(value => value.objectId).Distinct().Count() !=
                physicalBodies.Length)
                throw new InvalidOperationException("physical_body_object_ids_must_be_unique");
            if (targets.Select(value => value.objectId).Distinct().Count() != targets.Length)
                throw new InvalidOperationException("geometry_target_object_ids_must_be_unique");

            _bodyById.Clear();
            _targetById.Clear();
            _targetByShape.Clear();
            for (int i = 0; i < physicalBodies.Length; i++)
            {
                PhysicalGraspBody profile = physicalBodies[i];
                if (!profile.TryValidate(out PhysicalGraspRefusal refusal,
                        out string reason))
                    throw new InvalidOperationException("physical body " +
                        profile.objectId + ": " + refusal + ":" + reason);
                _bodyById.Add(profile.objectId, profile);
            }
            for (int i = 0; i < targets.Length; i++)
            {
                GraspGeometryTarget target = targets[i];
                if (!target.TryValidate(out string reason))
                    throw new InvalidOperationException("geometry target " +
                        target.objectId + ":" + reason);
                if (!_bodyById.ContainsKey(target.objectId))
                    throw new InvalidOperationException("geometry_without_physical_body:" +
                        target.objectId);
                _targetById.Add(target.objectId, target);
                if (!_targetByShape.ContainsKey(target.shape))
                    _targetByShape.Add(target.shape, target);
            }
            foreach (GraspGeometryTarget.SurfaceShape required in new[]
            {
                GraspGeometryTarget.SurfaceShape.Sphere,
                GraspGeometryTarget.SurfaceShape.Box,
                GraspGeometryTarget.SurfaceShape.Cylinder,
            })
                if (!_targetByShape.ContainsKey(required))
                    throw new InvalidOperationException("missing_physical_shape:" + required);

            _goalById.Clear();
            foreach (PhysicalGraspGoalBinding goal in goalZones ??
                     Array.Empty<PhysicalGraspGoalBinding>())
            {
                if (goal == null || goal.objectId <= 0 || goal.goalZone == null)
                    throw new InvalidOperationException("invalid_goal_binding");
                if (!_bodyById.ContainsKey(goal.objectId) || _goalById.ContainsKey(goal.objectId))
                    throw new InvalidOperationException("unknown_or_duplicate_goal_object:" +
                        goal.objectId);
                _goalById.Add(goal.objectId, goal);
            }
            _selectedBodyIndex = Mathf.Clamp(_selectedBodyIndex, 0,
                physicalBodies.Length - 1);
        }

        void CaptureResetStates()
        {
            _resetById.Clear();
            foreach (PhysicalGraspBody profile in physicalBodies)
            {
                _resetById.Add(profile.objectId, new ResetState
                {
                    Position = profile.body.position,
                    Rotation = profile.body.rotation,
                    MassKg = profile.massKg,
                    StaticFriction = profile.staticFriction,
                    DynamicFriction = profile.dynamicFriction,
                });
            }
        }

        void RestoreBodies()
        {
            GraspGeometryTarget sphere = TryTarget(GraspGeometryTarget.SurfaceShape.Sphere);
            foreach (PhysicalGraspBody profile in physicalBodies)
            {
                ResetState state = _resetById[profile.objectId];
                profile.body.velocity = Vector3.zero;
                profile.body.angularVelocity = Vector3.zero;
                Vector3 resetPosition = state.Position;
                bool smallSphere = _finePinchProfileActive && profile.objectId == sphere.objectId;
                if (smallSphere)
                    resetPosition.y += sphere.sphereRadiusM - _originalSphereRadiusM;
                profile.body.position = resetPosition;
                profile.body.rotation = state.Rotation;
                ApplyProfile(profile, smallSphere ? 0.028f : state.MassKg, state.StaticFriction,
                    state.DynamicFriction);
                if (smallSphere)
                    profile.body.interpolation = RigidbodyInterpolation.None;
                profile.body.WakeUp();
            }
            Physics.SyncTransforms();
        }

        void ConfigureFinePinchProfile()
        {
            bool enabled = SelectedScenario == PhysicalGraspScenario.FinePinch || GuidedHandover;
            contactDriver.UseReplaySurfaceContact = enabled;
            if (enabled == _finePinchProfileActive)
                return;

            GraspGeometryTarget sphere = TryTarget(GraspGeometryTarget.SurfaceShape.Sphere);
            PhysicalGraspBody body = _bodyById[sphere.objectId];
            // The authored collider and visible sphere share this child Transform.
            Transform surface = sphere.sceneCollider.transform;
            if (enabled)
            {
                _originalSphereRadiusM = sphere.sphereRadiusM;
                _originalSphereScale = surface.localScale;
                _originalSphereSpring = body.linearSpring;
                _originalSphereDamper = body.linearDamper;
                sphere.sphereRadiusM = FinePinchRadiusM;
                // A 36 mm practice ball has a much smaller inertial load than
                // the large diagnostic sphere. Keep the joint compliant under gravity.
                body.linearSpring = 2100f;
                body.linearDamper = 12f;
                surface.localScale = _originalSphereScale *
                    (FinePinchRadiusM / _originalSphereRadiusM);
                _selectedBodyIndex = Array.IndexOf(physicalBodies, _bodyById[sphere.objectId]);
                _selectedPatternIndex = (int)PhysicalGraspPattern.PrecisionPinch;
            }
            else
            {
                sphere.sphereRadiusM = _originalSphereRadiusM;
                surface.localScale = _originalSphereScale;
                body.linearSpring = _originalSphereSpring;
                body.linearDamper = _originalSphereDamper;
            }
            _finePinchProfileActive = enabled;
        }

        void HideSceneDiagnostics()
        {
            foreach (var goal in _goalById.Values)
                SetRenderersVisible(goal.goalZone, false);
            SetRendererVisible(dropCatcherRenderer, false);
            SetRenderersVisible(statusText, false);
            SetRenderersVisible(contactDriver.statusText, false);
            foreach (var marker in contactDriver.contactPointMarkers)
                SetRenderersVisible(marker, false);
            foreach (var line in contactDriver.contactNormalLines)
                SetRendererVisible(line, false);
        }

        GraspGeometryTarget _replayFocus;

        internal void SetInHandFocus(GraspGeometryTarget target)
        {
            _replayFocus = target;
            _presentationDirty = _framingDirty = true;
        }

        void RefreshPresentation()
        {
            if (!_initialized)
                return;
            if (externalExperimentControl && _replayFocus &&
                gameObject.scene == SceneManager.GetActiveScene())
            {
                float ratio = experimentCamera ? Mathf.Max(0.5f, experimentCamera.aspect) : 1f;
                if (!_presentationDirty && !_framingDirty && Mathf.Approximately(_framedAspect, ratio))
                    return;
                _presentationDirty = _framingDirty = false;
                _framedAspect = ratio;
                var hands = contactDriver.inputRouter.controllerPair;
                SetRenderersVisible(hands.leftWrist, true);
                SetRenderersVisible(hands.rightWrist, false);
                foreach (var item in targets)
                    SetRenderersVisible(item, item == _replayFocus);
                HideSceneDiagnostics();
                FrameWorkArea(_replayFocus.sceneCollider.bounds, new Bounds(), ratio);
                return;
            }
            if (!UsesStandalonePresentation)
            {
                if (_authoredRendering.Count != 0 || _framedCamera)
                    RestorePresentation();
                return;
            }

            float aspect = experimentCamera ? Mathf.Max(0.5f, experimentCamera.aspect) : 1f;
            bool refit = _framingDirty || !Mathf.Approximately(aspect, _framedAspect);
            if (!_presentationDirty && !refit)
                return;
            _presentationDirty = _framingDirty = false;
            _framedAspect = aspect;

            if (ManualMode)
            {
                var manualPair = contactDriver.inputRouter.controllerPair;
                SetRenderersVisible(manualPair.leftWrist, false);
                SetRenderersVisible(manualPair.rightWrist, false);
                HideSceneDiagnostics();
                if (refit)
                    FrameWorkArea(_manualDesk.WorkArea, new Bounds(Vector3.zero, Vector3.zero), aspect);
                return;
            }

            var visibleObjects = new HashSet<int>();
            var visibleGoals = new HashSet<int>();
            bool left = false;
            bool right = false;
            Vector3 leftTravel = Vector3.zero;
            Vector3 rightTravel = Vector3.zero;
            var travel = new Bounds(Vector3.zero, Vector3.zero);
            foreach (DemoStage source in _scenarioStages)
            {
                DemoStage stage = _showManualSelection ? ResolveManualStage(source) : source;
                int objectId = BodyForShape(stage.PrimaryShape).objectId;
                visibleObjects.Add(objectId);
                left |= IncludeHandTarget(stage.LeftDirective, stage.LeftShape, visibleObjects, visibleGoals);
                right |= IncludeHandTarget(stage.RightDirective, stage.RightShape, visibleObjects, visibleGoals);
                if (stage.ExpectGoal)
                    visibleGoals.Add(objectId);

                leftTravel += stage.LeftMotion * stage.Repeats;
                rightTravel += stage.RightMotion * stage.Repeats;
                travel.Encapsulate(leftTravel);
                travel.Encapsulate(rightTravel);
            }

            var pair = contactDriver.inputRouter.controllerPair;
            SetRenderersVisible(pair.leftWrist, left);
            SetRenderersVisible(pair.rightWrist, right);
            Bounds? workArea = null;
            foreach (GraspGeometryTarget target in targets)
            {
                bool visible = visibleObjects.Contains(target.objectId);
                foreach (Renderer renderer in target.GetComponentsInChildren<Renderer>(true))
                {
                    SetRendererVisible(renderer, visible);
                    SetPropTransparency(renderer, visible && ShowsTransparentProps);
                }
                if (visible)
                {
                    Bounds bounds = target.sceneCollider.bounds;
                    if (workArea.HasValue)
                    {
                        Bounds combined = workArea.Value;
                        combined.Encapsulate(bounds);
                        workArea = combined;
                    }
                    else
                        workArea = bounds;
                }
            }
            foreach (PhysicalGraspGoalBinding goal in _goalById.Values)
            {
                bool used = visibleGoals.Contains(goal.objectId);
                SetRenderersVisible(goal.goalZone, _showDiagnostics && used);
                if (used && workArea.HasValue)
                {
                    Bounds combined = workArea.Value;
                    combined.Encapsulate(goal.goalZone.bounds);
                    workArea = combined;
                }
            }

            SetRendererVisible(dropCatcherRenderer, false);
            SetRenderersVisible(statusText, false);
            SetRenderersVisible(contactDriver.statusText, false);
            for (int i = 0; i < contactDriver.contactPointMarkers.Length; i++)
                SetRenderersVisible(contactDriver.contactPointMarkers[i],
                    _showDiagnostics && (i < 5 ? left : right));
            for (int i = 0; i < contactDriver.contactNormalLines.Length; i++)
                SetRendererVisible(contactDriver.contactNormalLines[i],
                    _showDiagnostics && (i < 5 ? left : right));

            if (refit && workArea.HasValue)
                FrameWorkArea(workArea.Value, travel, aspect);
        }

        bool IncludeHandTarget(HandDirective directive, GraspGeometryTarget.SurfaceShape shape,
            HashSet<int> visibleObjects, HashSet<int> visibleGoals)
        {
            if (directive == HandDirective.Away)
                return false;
            int objectId = BodyForShape(shape).objectId;
            visibleObjects.Add(objectId);
            if (directive == HandDirective.SeekGoal)
                visibleGoals.Add(objectId);
            return true;
        }

        void SetRenderersVisible(Component root, bool visible)
        {
            if (!root)
                return;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                SetRendererVisible(renderer, visible);
        }

        void SetRendererVisible(Renderer renderer, bool visible)
        {
            if (!renderer)
                return;
            if (!_authoredRendering.TryGetValue(renderer, out bool authored))
            {
                authored = renderer.forceRenderingOff;
                _authoredRendering.Add(renderer, authored);
            }
            renderer.forceRenderingOff = authored || !visible;
        }

        void SetPropTransparency(Renderer renderer, bool transparent)
        {
            if (_opaqueMaterials.TryGetValue(renderer, out Material[] authored))
            {
                if (!transparent)
                {
                    renderer.sharedMaterials = authored;
                    _opaqueMaterials.Remove(renderer);
                }
                return;
            }

            if (!transparent)
                return;

            authored = renderer.sharedMaterials;
            var visibleThrough = new Material[authored.Length];
            for (int i = 0; i < authored.Length; i++)
            {
                Material material = authored[i];
                if (!material || !material.HasProperty("_Color"))
                {
                    visibleThrough[i] = material;
                    continue;
                }
                if (!_inspectionMaterials.TryGetValue(material, out Material inspection))
                {
                    inspection = new Material(propInspectionMaterial);
                    Color color = material.color;
                    color.a = 0.36f;
                    inspection.color = color;
                    _inspectionMaterials.Add(material, inspection);
                }
                visibleThrough[i] = inspection;
            }
            _opaqueMaterials.Add(renderer, authored);
            renderer.sharedMaterials = visibleThrough;
        }

        void FrameWorkArea(Bounds workArea, Bounds travel, float aspect)
        {
            if (!experimentCamera || !experimentCamera.isActiveAndEnabled)
                return;
            Transform view = experimentCamera.transform;
            if (!_framedCamera)
            {
                _framedCamera = experimentCamera;
                _authoredCameraPose = new Pose(view.localPosition, view.localRotation);
                _authoredNearClip = experimentCamera.nearClipPlane;
                _authoredFieldOfView = experimentCamera.fieldOfView;
                _authoredClearFlags = experimentCamera.clearFlags;
                _authoredBackground = experimentCamera.backgroundColor;
            }

            bool closeUp = !ManualMode && SelectedScenario == PhysicalGraspScenario.FinePinch;
            float sideRoom = ManualMode ? 0.025f : closeUp ? 0.075f : GuidedHandover ? 0.19f : 0.22f;
            float handRoom = ManualMode ? 0.07f : closeUp ? 0.085f : 0.20f;
            workArea.SetMinMax(
                workArea.min + travel.min - new Vector3(sideRoom, 0.02f, sideRoom),
                workArea.max + travel.max + new Vector3(sideRoom, handRoom, sideRoom));

            // A fixed overhead three-quarter view keeps the exchange readable without
            // chasing a Rigidbody, cropping a receiver, or changing the simulation.
            Vector3 towardCamera = ManualMode ? (_manualSideView ?
                new Vector3(-0.23f, 0.74f, 0.92f) : new Vector3(0f, 1f, -0.09f)) :
                closeUp ? new Vector3(0.64f, 0.64f, -0.66f) :
                GuidedHandover ? new Vector3(0f, 0.454f, -0.891f) : new Vector3(0f, 1.12f, -0.95f);
            Quaternion orientation = Quaternion.LookRotation(-towardCamera, Vector3.up);
            Quaternion toView = Quaternion.Inverse(orientation);
            const float fieldOfView = 46f;
            float verticalSlope = Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad) * 0.86f;
            float horizontalSlope = verticalSlope * aspect;
            float distance = 0.1f;
            Vector3 extents = workArea.extents;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 offset = new Vector3(
                    (corner & 1) == 0 ? -extents.x : extents.x,
                    (corner & 2) == 0 ? -extents.y : extents.y,
                    (corner & 4) == 0 ? -extents.z : extents.z);
                Vector3 point = toView * offset;
                distance = Mathf.Max(distance, Mathf.Abs(point.x) / horizontalSlope - point.z,
                    Mathf.Abs(point.y) / verticalSlope - point.z);
            }

            view.SetPositionAndRotation(workArea.center + towardCamera.normalized * distance,
                orientation);
            experimentCamera.fieldOfView = fieldOfView;
            experimentCamera.nearClipPlane = closeUp ? 0.02f : 0.05f;
            experimentCamera.clearFlags = CameraClearFlags.SolidColor;
            experimentCamera.backgroundColor = new Color(0.19f, 0.24f, 0.31f);
        }

        void RestorePresentation()
        {
            foreach (var entry in _authoredRendering)
                if (entry.Key)
                    entry.Key.forceRenderingOff = entry.Value;
            _authoredRendering.Clear();
            foreach (var entry in _opaqueMaterials)
                if (entry.Key)
                    entry.Key.sharedMaterials = entry.Value;
            _opaqueMaterials.Clear();
            foreach (Material material in _inspectionMaterials.Values)
                Destroy(material);
            _inspectionMaterials.Clear();

            if (_framedCamera)
            {
                _framedCamera.transform.SetLocalPositionAndRotation(
                    _authoredCameraPose.position, _authoredCameraPose.rotation);
                _framedCamera.nearClipPlane = _authoredNearClip;
                _framedCamera.fieldOfView = _authoredFieldOfView;
                _framedCamera.clearFlags = _authoredClearFlags;
                _framedCamera.backgroundColor = _authoredBackground;
                _framedCamera = null;
            }
            _presentationDirty = _framingDirty = true;
        }

        void ResetReplayWristPoses()
        {
            _replayWristPoses[(int)FingerContactHand.Left] =
                AwayPose(FingerContactHand.Left);
            _replayWristPoses[(int)FingerContactHand.Right] =
                AwayPose(FingerContactHand.Right);
            if (!_finePinchProfileActive)
                return;

            // Seed the separated pose before the first sample of the replay.
            // The provider filters each joint, so interpolating from a different
            // curl on approach would change the pad spacing during acquisition.
            const FingerContactHand hand = FingerContactHand.Left;
            SetSurfaceGrip(hand, open: false);
            PhysicalGraspBody sphere = BodyForShape(GraspGeometryTarget.SurfaceShape.Sphere);
            Rigidbody ball = sphere.body;
            _replayWristPoses[(int)hand] = new Pose(ball.position + Vector3.up *
                FinePinchApproachHeightM - FinePinchCenterOffsetWorldM,
                FinePinchWristRotation);
            const FingerContactHand right = FingerContactHand.Right;
            int mask = (1 << (int)FingerContactFinger.Thumb) | (1 << (int)FingerContactFinger.Index);
            contactDriver.SetReplayContactTargetObjectId(hand, sphere.objectId);
            contactDriver.SetReplayContactTargetObjectId(right, sphere.objectId);
            contactDriver.SetReplayContactEligibilityMask(hand, mask);
            contactDriver.SetReplayContactEligibilityMask(right, GuidedHandover ? mask : 0);
            if (GuidedHandover)
            {
                Pose receiver = HandoverGripPose(right, ball.position);
                receiver.position += HandoverReceiverApproachWorldM + Vector3.up * 0.10f;
                _replayWristPoses[(int)right] = receiver;
                SetSurfaceGrip(right, open: false);
                for (int finger = (int)FingerContactFinger.Middle; finger <= (int)FingerContactFinger.Little; finger++)
                    contactDriver.SetReplayFingerCurl(right, (FingerContactFinger)finger, 0.60f);
            }
        }

        Pose AwayPose(FingerContactHand hand)
        {
            Vector3 center = Vector3.zero;
            for (int i = 0; i < physicalBodies.Length; i++)
                center += physicalBodies[i].body.position;
            center /= Mathf.Max(1, physicalBodies.Length);
            center += new Vector3(hand == FingerContactHand.Left ? -0.75f : 0.75f,
                0.40f, -0.30f);
            Quaternion rotation = Quaternion.identity;
            if (contactDriver.handSamplers != null &&
                contactDriver.handSamplers.Length > (int)hand &&
                contactDriver.handSamplers[(int)hand] != null &&
                contactDriver.handSamplers[(int)hand].PalmReference != null)
                rotation = contactDriver.handSamplers[(int)hand].PalmReference.rotation;
            return new Pose(center, rotation);
        }

        void ApplyProfile(PhysicalGraspBody profile, float massKg,
                          float staticFriction, float dynamicFriction)
        {
            profile.massKg = massKg;
            profile.staticFriction = staticFriction;
            profile.dynamicFriction = dynamicFriction;
            profile.ApplyProfile();
        }

        void RebuildScenarioStages()
        {
            if (_requiredStages == null)
                return;
            PhysicalGraspScenario selected = SelectedScenario;
            _scenarioStages = _requiredStages.Where(value =>
                value.Scenario == selected).ToArray();
            if (GuidedHandover)
            {
                int[] repeats = { 18, 130, 25, 22, 100, 34 };
                for (int i = 0; i < _scenarioStages.Length; i++)
                {
                    var stage = CloneStage(_scenarioStages[i]);
                    stage.Repeats = repeats[i];
                    stage.Pattern = PhysicalGraspPattern.PrecisionPinch;
                    if (stage.Phase == "receiver_failure_single_tip")
                        stage.LeftMotion = Vector3.up * (0.052f / stage.Repeats);
                    if (stage.Phase == "right_transports")
                        stage.RightMotion = Vector3.right * (0.035f / stage.Repeats);
                    _scenarioStages[i] = stage;
                }
            }
        }

        GraspGeometryTarget TryTarget(GraspGeometryTarget.SurfaceShape shape)
        {
            _targetByShape.TryGetValue(shape, out GraspGeometryTarget target);
            return target;
        }

        PhysicalGraspBody BodyForShape(GraspGeometryTarget.SurfaceShape shape)
        {
            GraspGeometryTarget target = TryTarget(shape);
            if (target == null || !_bodyById.TryGetValue(target.objectId,
                    out PhysicalGraspBody profile))
                throw new InvalidOperationException("missing_physical_shape:" + shape);
            return profile;
        }

        static bool HasGoalOverlap(PhysicalGraspBody profile, Collider goal)
        {
            if (profile == null || profile.colliders == null || goal == null ||
                !goal.enabled || !goal.gameObject.activeInHierarchy)
                return false;

            for (int i = 0; i < profile.colliders.Length; i++)
            {
                Collider bodyCollider = profile.colliders[i];
                if (bodyCollider == null || !bodyCollider.enabled ||
                    !bodyCollider.gameObject.activeInHierarchy ||
                    !bodyCollider.bounds.Intersects(goal.bounds))
                    continue;
                if (Physics.ComputePenetration(
                        bodyCollider, bodyCollider.transform.position,
                        bodyCollider.transform.rotation,
                        goal, goal.transform.position, goal.transform.rotation,
                        out _, out _))
                    return true;
            }
            return false;
        }

        static bool IsBodyCenterInsideGoal(Rigidbody body, Collider goal)
        {
            if (body == null || goal == null || !goal.enabled || !goal.gameObject.activeInHierarchy)
                return false;
            Vector3 center = body.worldCenterOfMass;
            Vector3 closest = goal.ClosestPoint(center);
            return (closest - center).sqrMagnitude <= 1e-6f;
        }

        void UpdateStatus()
        {
            string stage = _scenarioStages != null && _stageIndex < _scenarioStages.Length
                ? _scenarioStages[_stageIndex].Phase : "complete";
            string text = "R19 PhysicalGrasp / " + SelectedScenario + "\n" +
                "stage " + (_stageIndex + 1) + "/" +
                (_scenarioStages != null ? _scenarioStages.Length : 0) + ": " + stage + "\n" +
                "object=" + SelectedObjectId + " pattern=" + SelectedPattern + "\n" +
                "bindings=" + (executor != null ? executor.ActiveBindingCount : 0) +
                " records=" + _records.Count + "\n" + _lastStatus;
            if (statusText != null)
                statusText.text = text;
        }

        void OnGUI()
        {
            if (customDeskPanel) return;
            if (!UsesStandalonePresentation || !_initialized)
                return;

            if (acceptanceEntry && manualArmsPrefab)
            {
                DrawGraspDesk();
                return;
            }
            GUILayout.BeginArea(new Rect(12f, 12f, 344f, 280f));
            GUILayout.BeginVertical(GUI.skin.box);
            if (acceptanceEntry)
            {
                if (GUILayout.Button("Upper limb controls"))
                    OpenUpperLimbControls();

                bool browse = GUILayout.Toggle(_browseScenarios, "Browse all scenarios");
                if (browse != _browseScenarios)
                {
                    _browseScenarios = browse;
                    if (!browse && SelectedScenario != PhysicalGraspScenario.FinePinch)
                        BrowseToScenario((int)PhysicalGraspScenario.FinePinch);
                }
            }

            GUILayout.Label(SelectedScenario + "  |  Replay", GUI.skin.box);
            if (ShowsTransparentProps)
                GUILayout.Label("Transparent props reveal replay overlap.");
            if (!acceptanceEntry || _browseScenarios)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("< Scenario"))
                    BrowseToScenario(_selectedScenarioIndex - 1);
                if (GUILayout.Button("Scenario >"))
                    BrowseToScenario(_selectedScenarioIndex + 1);
                GUILayout.EndHorizontal();
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Step"))
                StepDemo();
            if (GUILayout.Button(autoRun ? "Pause" : "Play replay"))
            {
                if (autoRun) StopAutoDemo(); else StartAutoDemo();
            }
            if (GUILayout.Button("Reset"))
                ResetLab();
            GUILayout.EndHorizontal();

            ShowDiagnostics = GUILayout.Toggle(ShowDiagnostics, "Diagnostics");
            GUILayout.EndVertical();
            GUILayout.EndArea();

            if (_showDiagnostics)
                DrawDiagnostics();
        }

        static readonly string[] DeskModes = { "手动抓握", "预设 Step" };
        static readonly string[] DeskHands = { "左手", "右手" };
        static readonly string[] DeskJoints =
            { "肩屈伸", "肩外展", "肩旋转", "肘屈伸", "前臂旋转", "腕屈伸", "腕侧偏" };
        static readonly string[] DeskFingers =
        {
            "拇指根部", "拇指 MCP", "拇指 IP", "拇指对掌",
            "食指 MCP", "食指 PIP", "食指 DIP", "食指张合",
            "中指 MCP", "中指 PIP", "中指 DIP", "中指张合",
            "无名指 MCP", "无名指 PIP", "无名指 DIP", "无名指张合",
            "小指 MCP", "小指 PIP", "小指 DIP", "小指张合",
        };
        static readonly string[] DeskGripPoses = { "两指捏", "三指捏", "包握" };
        static readonly string[] DeskPhases =
            { "靠近小球并建立两指接触", "抬起小球", "保持捏持，向右搬移",
              "张开两指，让球落回桌面", "手离开球" };
        static readonly string[] DeskHandoverPhases =
            { "左手夹住球", "左手抬球，右食指试触", "右手两指接稳",
              "左手松开，物权交给右手", "右手带球移动", "右手松开，球落回桌面" };
        static readonly string[] DeskPresets = { "左手捏球", "左 → 右交接" };
        string[] _propNames;
        static readonly string[] DeskProps = { "蓝球", "黄球", "长方体", "圆柱" };
        static readonly string[] DeskStepLabels = { "0.5 mm", "1 mm", "5 mm", "20 mm" };
        static readonly float[] DeskStepsM = { 0.0005f, 0.001f, 0.005f, 0.020f };

        void DrawGraspDesk()
        {
            const float width = 360f;
            GUILayout.BeginArea(new Rect(12f, 12f, width, Screen.height - 24f));
            GUILayout.BeginVertical(GUI.skin.box);
            bool previous=GUI.enabled;
            GUI.enabled=previous && !TrialRunning && !PresetPlaying;
            int mode = GUILayout.Toolbar(ManualMode ? 0 : 1, DeskModes, GUILayout.Height(29f));
            if (mode == 0 && !ManualMode)
                StartManualMode();
            else if (mode == 1 && ManualMode)
                UsePresetMode();

            if (TryGetComponent<EegHandPlayback>(out var eeg))
            {
                bool showEeg = GUILayout.Toggle(eeg.enabled, eeg.Recording?.IsEcog == true
                    ? "ECoG · 右手离线回放" : eeg.Recording?.IsDigitCommand == true
                    ? "EEG · 单指伸展指令" : "EEG · 右手离线回放");
                if (showEeg != eeg.enabled) eeg.enabled = showEeg;
            }
            GUI.enabled=previous;

            if (ManualMode)
                DrawManualDeskControls();
            else
                DrawPresetDeskControls();
            if (!string.IsNullOrEmpty(_deskNotice))
                GUILayout.Label(_deskNotice);
            ShowDiagnostics = GUILayout.Toggle(ShowDiagnostics, "诊断");
            GUILayout.EndVertical();
            GUILayout.EndArea();

            if (ShowDiagnostics)
                DrawDiagnostics();
        }

        void DrawPresetDeskControls()
        {
            int active = GuidedHandover ? 1 : 0;
            int selected = GUILayout.Toolbar(active, DeskPresets);
            if (selected != active)
                SelectScenario((int)(selected == 1
                    ? PhysicalGraspScenario.LeftToRightHandover : PhysicalGraspScenario.FinePinch));
            var phases = GuidedHandover ? DeskHandoverPhases : DeskPhases;
            if (_stageIndex < phases.Length)
                GUILayout.Label(string.Format("{0} {1}/{2}  {3}",
                    autoRun || _stepThroughPhase ? "进行中" : "下一步", _stageIndex + 1,
                    phases.Length, phases[_stageIndex]));
            else
                GUILayout.Label("回放结束");
            if (GuidedHandover)
            {
                int id = BodyForShape(GraspGeometryTarget.SurfaceShape.Sphere).objectId;
                string owner = contactDriver.host.TryGetGraspOwner(id, out var hand)
                    ? hand == FingerContactHand.Left ? "左手" : "右手"
                    : "无";
                GUILayout.Label("当前持球 " + owner);
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Step")) StepPresetPhase();
            if (GUILayout.Button(autoRun ? "暂停" : "播放"))
            {
                if (autoRun) StopAutoDemo(); else StartAutoDemo();
            }
            if (GUILayout.Button("复位")) ResetLab();
            GUILayout.EndHorizontal();
        }

        void DrawManualDeskControls()
        {
            int hand = GUILayout.Toolbar(_activeHand == SeatedHandSide.Left ? 0 : 1, DeskHands);
            _activeHand = hand == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!ManualContactReady)
            {
                GUILayout.Label("双臂正在连接桌面接触链。");
                return;
            }

            _manualTargetsByHand[hand] = GUILayout.Toolbar(_manualTargetsByHand[hand], _propNames);
            int target = _manualTargetsByHand[hand];
            int objectId = _manualDesk.Targets[target].objectId;
            _manualPosesByHand[hand] = GUILayout.Toolbar(_manualPosesByHand[hand], DeskGripPoses);
            var pose = (ManualGripPose)_manualPosesByHand[hand];
            DrawManualFeedback(target, (FingerContactHand)hand);
            _manualScroll = GUILayout.BeginScrollView(_manualScroll,
                GUILayout.MaxHeight(Mathf.Max(150f, Screen.height - 215f)));
            GUILayout.BeginHorizontal();
            if(_propNames==DeskProps)
            {
                if(GUILayout.Button("新局 左→右")) { StartTransferDesk(target,SeatedHandSide.Left); GUIUtility.ExitGUI(); }
                if(GUILayout.Button("新局 右→左")) { StartTransferDesk(target,SeatedHandSide.Right); GUIUtility.ExitGUI(); }
                if(giver>=0 && GUILayout.Button("普通桌面")) { StopManualMode(); StartManualMode(); GUIUtility.ExitGUI(); }
                GUILayout.EndHorizontal();
                if(giver>=0)
                {
                    var next=(FingerContactHand)(1-giver);
                    TryGetManualGraspFeedback(_manualDesk.Targets[transferTarget].objectId,out var state);
                    string hint=TransferCount>1?"多次交接，请重试":state.Owner==next?(TransferCount==1?"物权已交接，移走原手，放稳后张开接手":"接手先拿到，未完成交接"):
                        state.Owner.HasValue?"切换接手，建立对向支撑，再张开原手":"先抓起道具移到中间";
                    if (state.Owner.HasValue && state.Owner!=next && TransferCount==0 && ManualContactReady &&
                        contactDriver.TryGetManualGraspProximity(next,_manualDesk.Targets[transferTarget].objectId,out var sample))
                    {
                        bool pair=(sample.SupportMask & (sample.SupportMask-1))!=0 && string.IsNullOrEmpty(sample.RejectionReason);
                        hint=pair?"接手已支撑，可切回原手张开":transferTarget==3?
                            "原手握上端，接手掌心向上从下端包握":transferTarget==0?"原手保持，接手窄捏，两手指节错开后再合拢":"原手保持，接手未稳。分开两手指节，调整腕向";
                    }
                    GUILayout.Label((giver==0?"左→右 ":"右→左 ")+_propNames[transferTarget]+" · "+hint);
                }
                GUILayout.BeginHorizontal();
            }
            bool lockFingers = _activeHand == SeatedHandSide.Right && EegOwnsRightFingers;
            bool previousGui = GUI.enabled;
            GUI.enabled = previousGui && !lockFingers;
            if (GUILayout.Button("张开"))
                TrySetManualGripPose(_activeHand, objectId, null);
            if (GUILayout.Button("预弯"))
                TrySetManualGripPose(_activeHand,objectId,pose,true);
            if (objectId==404 && pose==ManualGripPose.Pinch && GUILayout.Button("窄捏"))
                TryNarrowPinch(_activeHand);
            if (GUILayout.Button("合拢"))
                TrySetManualGripPose(_activeHand, objectId, pose);
            GUI.enabled = previousGui;
            if (GUILayout.Button(ManualSideView ? "切俯视" : "切侧视"))
                ManualSideView = !ManualSideView;
            if (!TrialRunning && GUILayout.Button("复位桌面"))
                ResetLab();
            GUILayout.EndHorizontal();

            if (ManualContactReady)
            {
                GUILayout.BeginHorizontal();
                if(GUILayout.Button("腕向左转 5°")) TryYawManualWrist(_activeHand,-5);
                if(GUILayout.Button("腕向右转 5°")) TryYawManualWrist(_activeHand,5);
                GUILayout.EndHorizontal();
                if (ActiveTraining)
                {
                    var intent=contactDriver.ManualIntent;
                    GUI.enabled=previousGui && !lockFingers && ActiveTraining.OperatorRunning;
                    intent[hand]=GUILayout.Toggle(intent[hand],"允许当前手抓握 · 两侧接触后勾选");
                    GUI.enabled=previousGui;
                    GUILayout.Label(objectId==11?"三指捏 · 从上方下降，合拢后微调":"两指捏 · 从笔侧面靠近 A 环");
                    GUILayout.BeginHorizontal();
                    if(GUILayout.Button("俯 1°")) TiltWrist(Vector3.right);
                    if(GUILayout.Button("仰 1°")) TiltWrist(Vector3.left);
                    if(GUILayout.Button("滚转 −1°")) TiltWrist(Vector3.back);
                    if(GUILayout.Button("滚转 +1°")) TiltWrist(Vector3.forward);
                    GUILayout.EndHorizontal();
                }
                DrawManualAim(objectId, pose);
                DrawWristMovement();
                if (ManualArms.IsGraspTableLimited(_activeHand))
                    GUILayout.Label("桌面限位 · 抬高腕部或调整腕角可继续");
                GUILayout.Label("腕与前臂");
                _showArmJoints = GUILayout.Toggle(_showArmJoints, "同时显示肩和肘");
                DrawDeskJoints();
                if (lockFingers) GUILayout.Label("离线预测正在控制右手手指，停止回放后可手动调整。");
                for (int i = 0; !lockFingers && i < DeskFingers.Length; i++)
                {
                    float previous = ManualArms.GetHandControlValue(_activeHand, i);
                    float next = DeskSlider(DeskFingers[i], previous, 0f, 1f);
                    if (!Mathf.Approximately(previous, next))
                        ManualArms.TrySetHandControl(_activeHand, i, next);
                }
            }
            GUILayout.EndScrollView();
        }

        void DrawManualFeedback(int target, FingerContactHand hand)
        {
            for (int i = 0; i < _manualDesk.Targets.Length; i++)
            {
                if (TryGetManualGraspFeedback(_manualDesk.Targets[i].objectId, out var active) &&
                    active.Owner == hand)
                {
                    target = i;
                    break;
                }
            }
            int id = _manualDesk.Targets[target].objectId;
            if (!TryGetManualGraspFeedback(id, out var feedback))
                return;
            string owner = feedback.Owner.HasValue ? DeskHands[(int)feedback.Owner.Value] + "持有" : "";
            string grip = ManualGripName(feedback.Mode);
            string status;
            switch (feedback.State)
            {
                case ManualGraspState.Lifted:
                    status = $"已抬起 · {owner} · {grip} · 离桌 {feedback.TableClearanceM * 1000f:F1} mm";
                    break;
                case ManualGraspState.Holding:
                    status = $"已抓住 · {owner} · {grip}";
                    break;
                case ManualGraspState.Separating:
                    status = "已离开表面 · 等待确认松手或交接";
                    break;
                case ManualGraspState.Released:
                    status = "已松手 · 待离手并落稳";
                    break;
                case ManualGraspState.Placed:
                    status = "已松手 · 已落桌";
                    break;
                default:
                    status = "未抓住";
                    break;
            }
            if (_manualStateStyle == null)
            {
                _manualStateStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fontStyle = FontStyle.Bold,
                    fontSize = 15,
                    padding = new RectOffset(8, 8, 5, 5),
                    wordWrap = true,
                };
            }
            Color previousColor = GUI.contentColor;
            if (feedback.State == ManualGraspState.Lifted || feedback.State == ManualGraspState.Placed)
                GUI.contentColor = new Color(0.60f, 1f, 0.73f);
            else if (feedback.State == ManualGraspState.Holding)
                GUI.contentColor = new Color(1f, 0.86f, 0.53f);
            GUILayout.Label(_propNames[target] + " " + ManualPropSize(_manualDesk.Targets[target]) + " · " + status,
                _manualStateStyle);
            GUI.contentColor = previousColor;

            if (!contactDriver.TryGetManualGraspProximity(hand, id, out var contact))
                return;
            GUILayout.Label($"指腹距表面（mm）  拇 {Gap(FingerContactFinger.Thumb)}  食 {Gap(FingerContactFinger.Index)}  " +
                $"中 {Gap(FingerContactFinger.Middle)}  无名 {Gap(FingerContactFinger.Ring)}  小 {Gap(FingerContactFinger.Little)}");
            int touched = 0;
            for (int d=0;d<5;d++)
            {
                float gap = contact.DistanceM((FingerContactFinger)d);
                if (gap >= -.002f && gap <= .001f) touched |= 1 << d;
            }
            GUILayout.Label($"握持输入 {(contactDriver.ManualIntent[(int)hand] ? "允许" : "松开")} · 接触 {Convert.ToString(touched,2).PadLeft(5,'0')} 小→拇 · 物理约束");
            if (touched != 0 && contact.SupportMask == 0)
                GUILayout.Label(contact.RejectionReason.Length > 0 ? contact.RejectionReason : "缺少对向支撑");
            if (ShowDiagnostics)
                GUILayout.Label($"手部网格到道具的最小有符号距离 {contact.MinimumSkinDistanceM * 1000f:F2} mm");
            if (feedback.State == ManualGraspState.Unheld || feedback.State == ManualGraspState.Placed)
            {
                if (contact.RejectionReason == "skin_penetration_over_2mm")
                    GUILayout.Label("手与道具重叠较深，请移开手腕。");
                else if (contact.SupportMask != 0)
                    GUILayout.Label("检测到对向指腹接触，保持姿势。");
            }

            string Gap(FingerContactFinger finger) => (contact.DistanceM(finger) * 1000f).ToString("F1");
        }

        static string ManualGripName(GraspMode mode)
        {
            switch (mode)
            {
                case GraspMode.Pinch: return "两指捏";
                case GraspMode.Tripod: return "三指捏";
                case GraspMode.Power: return "包握";
                case GraspMode.FingerCage: return "四指托持";
                default: return string.Empty;
            }
        }

        static string ManualPropSize(GraspGeometryTarget target)
        {
            Vector3 size = target.DimensionsM * 1000f;
            switch (target.shape)
            {
                case GraspGeometryTarget.SurfaceShape.Sphere:
                    return $"Ø{size.x:F0} mm";
                case GraspGeometryTarget.SurfaceShape.Cylinder:
                    return $"Ø{size.x:F0} × {size.y:0.#} mm";
                default:
                    return $"{size.x:F0} × {size.y:F0} × {size.z:F0} mm";
            }
        }

        void DrawManualAim(int objectId, ManualGripPose pose)
        {
            if (executor.TryGetBinding(objectId,out var held) && held.Valid &&
                held.OwnerHand==(_activeHand==SeatedHandSide.Left?FingerContactHand.Left:FingerContactHand.Right))
                return;
            if (!TryGetManualPropAim(_activeHand, objectId, pose, out Vector3 offset))
            {
                GUILayout.Label("把拇指与其他指腹移到道具两侧，再合拢或逐指调整。");
                return;
            }
            if (offset.sqrMagnitude < 0.000001f)
            {
                GUILayout.Label("已到参考腕位，可点「合拢」。");
                return;
            }
            GUILayout.Label(offset.y > 0.001f
                ? "参考腕位 · 张开后先横移，再抬高并前伸"
                : "参考腕位 · 张开手指后移动手腕");
            GUILayout.Label($"X {AimAxis(offset.x, "向右", "向左")}    " +
                $"Z {AimAxis(offset.z, "前伸", "收回")}    Y {AimAxis(offset.y, "抬起", "下降")}");
        }

        static string AimAxis(float offsetM, string positive, string negative) =>
            Mathf.Abs(offsetM) < 0.0005f ? "到位" :
                $"{(offsetM > 0 ? positive : negative)} {Mathf.Abs(offsetM) * 1000f:F1} mm";

        void DrawWristMovement()
        {
            _manualStepIndex = GUILayout.Toolbar(_manualStepIndex, DeskStepLabels);
            float step = DeskStepsM[_manualStepIndex];
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("向左 / X−")) NudgeWrist(Vector3.left * step);
            if (GUILayout.Button("向右 / X+")) NudgeWrist(Vector3.right * step);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("下降 / Y−")) NudgeWrist(Vector3.down * step);
            if (GUILayout.Button("抬起 / Y+")) NudgeWrist(Vector3.up * step);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("收回 / Z−")) NudgeWrist(Vector3.back * step);
            if (GUILayout.Button("前伸 / Z+")) NudgeWrist(Vector3.forward * step);
            GUILayout.EndHorizontal();
        }

        void TiltWrist(Vector3 axis)
        {
            _deskNotice = _manualDesk.TryNudgeWrist(_activeHand,Vector3.zero,1f,axis)
                ? string.Empty : "当前腕角超出活动范围。";
        }

        void NudgeWrist(Vector3 offset)
        {
            bool accepted = TryNudgeManualWrist(_activeHand, offset);
            _deskNotice = accepted ? string.Empty : "当前腕目标超出可达范围或活动限位。";
        }

        void DrawDeskJoints()
        {
            var target = _activeHand == SeatedHandSide.Left ? ManualArms.leftTarget : ManualArms.rightTarget;
            var before = target;
            var rom = ManualArms.romProfile;
            var ranges = new[] { rom.shoulderFlexion, rom.shoulderAbduction, rom.shoulderRotation,
                rom.elbowFlexion, rom.forearmPronation, rom.wristFlexion, rom.wristDeviation };
            for (int i = _showArmJoints ? 0 : 4; i < DeskJoints.Length; i++)
            {
                float value = DeskSlider(DeskJoints[i], target.Get(i), ranges[i].minDeg, ranges[i].maxDeg);
                target = target.With(i, value);
            }
            if (!before.ApproximatelyEquals(target, 0.0001f))
                ManualArms.TrySetJointAngles(_activeHand, target, out _, out _);
        }

        static float DeskSlider(string label, float value, float min, float max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(87f));
            float step=max-min > 1f ? .1f : .005f;
            if(GUILayout.Button("−",GUILayout.Width(23))) value=Mathf.Max(min,value-step);
            float result = GUILayout.HorizontalSlider(value, min, max);
            if(GUILayout.Button("+",GUILayout.Width(23))) result=Mathf.Min(max,result+step);
            GUILayout.Label(result.ToString("F2", CultureInfo.InvariantCulture), GUILayout.Width(48f));
            GUILayout.EndHorizontal();
            return result;
        }

        void ExportDeskManualTrace()
        {
            string directory = Path.Combine(Application.persistentDataPath, "PhysicalGraspLab");
            string path = Path.Combine(directory, "Manual-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff",
                CultureInfo.InvariantCulture) + ".ndjson");
            Export(path);
            _deskNotice = "记录已保存到 " + path;
        }

        void BrowseToScenario(int index)
        {
            var previous = SelectedScenario;
            SelectScenario(index);
            // Crossing FinePinch already resets its calibrated sphere and rig sampling.
            if (previous != PhysicalGraspScenario.FinePinch &&
                SelectedScenario != PhysicalGraspScenario.FinePinch)
                ResetLab();
            DemoStage first = _scenarioStages[0];
            _selectedBodyIndex = Array.IndexOf(physicalBodies, BodyForShape(first.PrimaryShape));
            _selectedPatternIndex = (int)first.Pattern;
        }

        void DrawDiagnostics()
        {
            float width = Mathf.Min(336f, Screen.width - 24f);
            float top = Screen.width >= 740 ? 12f : 184f;
            GUILayout.BeginArea(new Rect(Screen.width - width - 12f, top, width, Screen.height - top - 12f));
            GUILayout.BeginVertical(GUI.skin.box);
            if (statusText)
                GUILayout.Label(statusText.text);
            if (contactDriver.statusText && !ManualMode)
                GUILayout.Label(contactDriver.statusText.text);
            if (ManualMode)
            {
                GUILayout.Label("每次有效观测按拇指、食指的几何接触更新物权。");
                if (GUILayout.Button("导出接触和物权记录"))
                    ExportDeskManualTrace();
                GUILayout.EndVertical();
                GUILayout.EndArea();
                return;
            }
            bool opaque = GUILayout.Toggle(_opaqueProps, "Opaque props");
            if (opaque != _opaqueProps)
            {
                _opaqueProps = opaque;
                _presentationDirty = true;
            }
            bool controlsEnabled = GUI.enabled;
            GUI.enabled &= SelectedScenario != PhysicalGraspScenario.FinePinch;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("< Object"))
                SelectObject(physicalBodies[Wrap(_selectedBodyIndex - 1, physicalBodies.Length)].objectId);
            GUILayout.Label(SelectedObjectId.ToString(CultureInfo.InvariantCulture));
            if (GUILayout.Button("Object >"))
                SelectObject(physicalBodies[Wrap(_selectedBodyIndex + 1, physicalBodies.Length)].objectId);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("< Pattern"))
                SelectGraspMode(_selectedPatternIndex - 1);
            GUILayout.Label(SelectedPattern.ToString());
            if (GUILayout.Button("Pattern >"))
                SelectGraspMode(_selectedPatternIndex + 1);
            GUILayout.EndHorizontal();
            GUI.enabled = controlsEnabled;

            GUILayout.BeginHorizontal();
            PhysicalGraspBody body = physicalBodies[_selectedBodyIndex];
            if (GUILayout.Button("Mass -")) SetMass(Mathf.Max(0.02f, body.massKg - 0.05f));
            if (GUILayout.Button("Mass +")) SetMass(body.massKg + 0.05f);
            if (GUILayout.Button("Friction -"))
            {
                float friction = Mathf.Max(0f, body.staticFriction - 0.10f);
                SetFriction(friction, Mathf.Min(friction, body.dynamicFriction));
            }
            if (GUILayout.Button("Friction +"))
            {
                float friction = Mathf.Min(1f, body.staticFriction + 0.10f);
                SetFriction(friction, Mathf.Min(friction, body.dynamicFriction + 0.10f));
            }
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Export physical trace"))
                ExportConfiguredPath();
            GUILayout.EndVertical();
            GUILayout.EndArea();
        }

        static FingerContactFinger[] FingersFor(PhysicalGraspPattern pattern)
        {
            switch (pattern)
            {
                case PhysicalGraspPattern.PrecisionPinch:
                case PhysicalGraspPattern.LateralPinch:
                    return new[] { FingerContactFinger.Thumb, FingerContactFinger.Index };
                case PhysicalGraspPattern.Tripod:
                    return new[] { FingerContactFinger.Thumb, FingerContactFinger.Index,
                        FingerContactFinger.Middle };
                default:
                    return new[] { FingerContactFinger.Thumb, FingerContactFinger.Index,
                        FingerContactFinger.Middle, FingerContactFinger.Ring };
            }
        }

        static DemoStage[] BuildRequiredStages()
        {
            var stages = new List<DemoStage>();

            stages.Add(S(PhysicalGraspScenario.LeftCubePlacement, "acquire_cube",
                GraspGeometryTarget.SurfaceShape.Box, PhysicalGraspPattern.PowerWrap,
                HandDirective.Contact, HandDirective.Away, 6));
            stages.Add(S(PhysicalGraspScenario.LeftCubePlacement, "carry_to_goal",
                GraspGeometryTarget.SurfaceShape.Box, PhysicalGraspPattern.PowerWrap,
                HandDirective.SeekGoal, HandDirective.Away, 17,
                ConstraintExpectation.Bound));
            stages.Add(S(PhysicalGraspScenario.LeftCubePlacement, "release_in_goal",
                GraspGeometryTarget.SurfaceShape.Box, PhysicalGraspPattern.PowerWrap,
                HandDirective.Away, HandDirective.Away, 5,
                ConstraintExpectation.Unbound, expectGoal: true));

            stages.Add(S(PhysicalGraspScenario.RightSphereRotation, "acquire_sphere",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.Spherical,
                HandDirective.Away, HandDirective.Contact, 6));
            stages.Add(S(PhysicalGraspScenario.RightSphereRotation, "rotate_about_y",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.Spherical,
                HandDirective.Away, HandDirective.Rotate, 12,
                ConstraintExpectation.Bound,
                rightRotation: new Vector3(0f, 8f, 0f)));
            stages.Add(S(PhysicalGraspScenario.RightSphereRotation, "release_sphere",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.Spherical,
                HandDirective.Away, HandDirective.Away, 5,
                ConstraintExpectation.Unbound));

            stages.Add(S(PhysicalGraspScenario.CylinderTransport, "acquire_cylinder",
                GraspGeometryTarget.SurfaceShape.Cylinder, PhysicalGraspPattern.Cylindrical,
                HandDirective.Contact, HandDirective.Away, 6));
            stages.Add(S(PhysicalGraspScenario.CylinderTransport, "transport_z",
                GraspGeometryTarget.SurfaceShape.Cylinder, PhysicalGraspPattern.Cylindrical,
                HandDirective.Move, HandDirective.Away, 12,
                ConstraintExpectation.Bound, leftMotion: new Vector3(0f, 0f, 0.008f)));
            stages.Add(S(PhysicalGraspScenario.CylinderTransport, "release_cylinder",
                GraspGeometryTarget.SurfaceShape.Cylinder, PhysicalGraspPattern.Cylindrical,
                HandDirective.Away, HandDirective.Away, 5,
                ConstraintExpectation.Unbound));

            stages.Add(S(PhysicalGraspScenario.FinePinch, "precision_acquire",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.PrecisionPinch,
                HandDirective.Contact, HandDirective.Away, 18,
                ConstraintExpectation.Bound));
            stages.Add(S(PhysicalGraspScenario.FinePinch, "precision_lift",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.PrecisionPinch,
                HandDirective.Hold, HandDirective.Away, 125,
                ConstraintExpectation.Bound, leftMotion: new Vector3(0f, 0.000448f, 0f)));
            stages.Add(S(PhysicalGraspScenario.FinePinch, "fine_translation",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.PrecisionPinch,
                HandDirective.Hold, HandDirective.Away, 188,
                ConstraintExpectation.Bound, leftMotion: new Vector3(0.0005f, 0f, 0f)));
            stages.Add(S(PhysicalGraspScenario.FinePinch, "precision_release",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.PrecisionPinch,
                HandDirective.Away, HandDirective.Away, 18,
                ConstraintExpectation.Unbound));
            stages.Add(S(PhysicalGraspScenario.FinePinch, "precision_withdraw",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.PrecisionPinch,
                HandDirective.Hold, HandDirective.Away, 16,
                ConstraintExpectation.Unbound, leftMotion: new Vector3(0f, 0.001f, -0.001f)));

            stages.Add(S(PhysicalGraspScenario.LeftToRightHandover, "left_acquire",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.Tripod,
                HandDirective.Contact, HandDirective.Away, 6));
            stages.Add(S(PhysicalGraspScenario.LeftToRightHandover,
                "receiver_failure_single_tip",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.Tripod,
                HandDirective.Contact, HandDirective.SingleTip, 3,
                ConstraintExpectation.Bound));
            stages.Add(S(PhysicalGraspScenario.LeftToRightHandover, "receiver_contact",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.Tripod,
                HandDirective.Contact, HandDirective.Contact, 6,
                ConstraintExpectation.Bound));
            stages.Add(S(PhysicalGraspScenario.LeftToRightHandover, "left_releases",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.Tripod,
                HandDirective.Away, HandDirective.Contact, 6,
                ConstraintExpectation.Bound));
            stages.Add(S(PhysicalGraspScenario.LeftToRightHandover, "right_transports",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.Tripod,
                HandDirective.Away, HandDirective.Move, 2,
                ConstraintExpectation.Bound,
                rightMotion: new Vector3(0.002f, 0f, 0f)));
            stages.Add(S(PhysicalGraspScenario.LeftToRightHandover, "right_releases",
                GraspGeometryTarget.SurfaceShape.Sphere, PhysicalGraspPattern.Tripod,
                HandDirective.Away, HandDirective.Away, 5,
                ConstraintExpectation.Unbound));

            stages.Add(S(PhysicalGraspScenario.RightToLeftHandover, "right_acquire",
                GraspGeometryTarget.SurfaceShape.Cylinder, PhysicalGraspPattern.Cylindrical,
                HandDirective.Away, HandDirective.Contact, 6));
            stages.Add(S(PhysicalGraspScenario.RightToLeftHandover, "receiver_contact",
                GraspGeometryTarget.SurfaceShape.Cylinder, PhysicalGraspPattern.Cylindrical,
                HandDirective.Contact, HandDirective.Contact, 6,
                ConstraintExpectation.Bound));
            stages.Add(S(PhysicalGraspScenario.RightToLeftHandover, "right_releases",
                GraspGeometryTarget.SurfaceShape.Cylinder, PhysicalGraspPattern.Cylindrical,
                HandDirective.Contact, HandDirective.Away, 6,
                ConstraintExpectation.Bound));
            stages.Add(S(PhysicalGraspScenario.RightToLeftHandover, "left_transports",
                GraspGeometryTarget.SurfaceShape.Cylinder, PhysicalGraspPattern.Cylindrical,
                HandDirective.Move, HandDirective.Away, 5,
                ConstraintExpectation.Bound,
                leftMotion: new Vector3(-0.006f, 0f, 0f)));
            stages.Add(S(PhysicalGraspScenario.RightToLeftHandover, "left_releases",
                GraspGeometryTarget.SurfaceShape.Cylinder, PhysicalGraspPattern.Cylindrical,
                HandDirective.Away, HandDirective.Away, 5,
                ConstraintExpectation.Unbound));

            DemoStage independentAcquire = S(PhysicalGraspScenario.IndependentObjects,
                "two_objects_acquire", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Contact,
                HandDirective.Contact, 7);
            independentAcquire.RightShape = GraspGeometryTarget.SurfaceShape.Sphere;
            stages.Add(independentAcquire);
            DemoStage independentMove = S(PhysicalGraspScenario.IndependentObjects,
                "independent_motion", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Move, HandDirective.Move, 10,
                ConstraintExpectation.Bound, leftMotion: new Vector3(-0.005f, 0f, 0f),
                rightMotion: new Vector3(0.005f, 0f, 0f));
            independentMove.RightShape = GraspGeometryTarget.SurfaceShape.Sphere;
            stages.Add(independentMove);
            stages.Add(S(PhysicalGraspScenario.IndependentObjects, "release_both",
                GraspGeometryTarget.SurfaceShape.Box, PhysicalGraspPattern.PowerWrap,
                HandDirective.Away, HandDirective.Away, 5,
                ConstraintExpectation.Unbound));

            DemoStage trackedAcquire = S(PhysicalGraspScenario.TrackingLossRecovery,
                "tracked_acquire", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Contact,
                HandDirective.Away, 6);
            trackedAcquire.LeftEpoch = 11;
            trackedAcquire.RightEpoch = 11;
            stages.Add(trackedAcquire);
            DemoStage loss = S(PhysicalGraspScenario.TrackingLossRecovery,
                "tracking_loss", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Hold,
                HandDirective.Away, 4, ConstraintExpectation.Unbound);
            loss.Running = false;
            loss.LeftEpoch = loss.RightEpoch = 11;
            stages.Add(loss);
            DemoStage recoverySeparation = S(PhysicalGraspScenario.TrackingLossRecovery,
                "new_epoch_separation", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Away,
                HandDirective.Away, 4, ConstraintExpectation.Unbound);
            recoverySeparation.LeftEpoch = recoverySeparation.RightEpoch = 12;
            stages.Add(recoverySeparation);
            DemoStage recover = S(PhysicalGraspScenario.TrackingLossRecovery,
                "recovered_acquire", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Contact,
                HandDirective.Away, 7);
            recover.LeftEpoch = recover.RightEpoch = 12;
            stages.Add(recover);
            DemoStage recoveredMove = S(PhysicalGraspScenario.TrackingLossRecovery,
                "recovered_transport", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Move,
                HandDirective.Away, 2, ConstraintExpectation.Bound,
                leftMotion: new Vector3(0f, 0.005f, 0f));
            recoveredMove.LeftEpoch = recoveredMove.RightEpoch = 12;
            stages.Add(recoveredMove);
            DemoStage recoveredRelease = S(PhysicalGraspScenario.TrackingLossRecovery,
                "recovered_release",
                GraspGeometryTarget.SurfaceShape.Box, PhysicalGraspPattern.PowerWrap,
                HandDirective.Away, HandDirective.Away, 5,
                ConstraintExpectation.Unbound);
            recoveredRelease.LeftEpoch = recoveredRelease.RightEpoch = 12;
            stages.Add(recoveredRelease);

            DemoStage ordered = S(PhysicalGraspScenario.StaleDuplicateProtection,
                "ordered_epoch_20", GraspGeometryTarget.SurfaceShape.Sphere,
                PhysicalGraspPattern.PrecisionPinch, HandDirective.Contact,
                HandDirective.Away, 6);
            ordered.LeftEpoch = ordered.RightEpoch = 20;
            stages.Add(ordered);
            DemoStage stale = S(PhysicalGraspScenario.StaleDuplicateProtection,
                "epoch_regression_attempt", GraspGeometryTarget.SurfaceShape.Sphere,
                PhysicalGraspPattern.PrecisionPinch, HandDirective.Contact,
                HandDirective.Away, 3);
            stale.LeftEpoch = stale.RightEpoch = 19;
            stages.Add(stale);
            DemoStage staleRecoverySeparation = S(
                PhysicalGraspScenario.StaleDuplicateProtection,
                "fresh_epoch_separation", GraspGeometryTarget.SurfaceShape.Sphere,
                PhysicalGraspPattern.PrecisionPinch, HandDirective.Away,
                HandDirective.Away, 4, ConstraintExpectation.Unbound);
            staleRecoverySeparation.LeftEpoch = staleRecoverySeparation.RightEpoch = 21;
            stages.Add(staleRecoverySeparation);
            DemoStage resume = S(PhysicalGraspScenario.StaleDuplicateProtection,
                "fresh_epoch_reacquire", GraspGeometryTarget.SurfaceShape.Sphere,
                PhysicalGraspPattern.PrecisionPinch, HandDirective.Contact,
                HandDirective.Away, 6);
            resume.LeftEpoch = resume.RightEpoch = 21;
            stages.Add(resume);
            DemoStage freshHold = S(PhysicalGraspScenario.StaleDuplicateProtection,
                "fresh_epoch_hold", GraspGeometryTarget.SurfaceShape.Sphere,
                PhysicalGraspPattern.PrecisionPinch, HandDirective.Hold,
                HandDirective.Away, 4, ConstraintExpectation.Bound);
            freshHold.LeftEpoch = freshHold.RightEpoch = 21;
            stages.Add(freshHold);
            DemoStage orderedRelease = S(PhysicalGraspScenario.StaleDuplicateProtection,
                "release_after_ordering_check", GraspGeometryTarget.SurfaceShape.Sphere,
                PhysicalGraspPattern.PrecisionPinch, HandDirective.Away,
                HandDirective.Away, 5, ConstraintExpectation.Unbound);
            orderedRelease.LeftEpoch = orderedRelease.RightEpoch = 21;
            stages.Add(orderedRelease);

            stages.Add(S(PhysicalGraspScenario.ReleasedObjectIndependence,
                "acquire_for_release", GraspGeometryTarget.SurfaceShape.Cylinder,
                PhysicalGraspPattern.Cylindrical, HandDirective.Contact,
                HandDirective.Away, 6));
            stages.Add(S(PhysicalGraspScenario.ReleasedObjectIndependence,
                "move_before_release", GraspGeometryTarget.SurfaceShape.Cylinder,
                PhysicalGraspPattern.Cylindrical, HandDirective.Move,
                HandDirective.Away, 7, ConstraintExpectation.Bound,
                leftMotion: new Vector3(0f, 0.006f, 0f)));
            stages.Add(S(PhysicalGraspScenario.ReleasedObjectIndependence,
                "authorized_release", GraspGeometryTarget.SurfaceShape.Cylinder,
                PhysicalGraspPattern.Cylindrical, HandDirective.Away,
                HandDirective.Away, 5, ConstraintExpectation.Unbound));
            stages.Add(S(PhysicalGraspScenario.ReleasedObjectIndependence,
                "post_release_hand_motion", GraspGeometryTarget.SurfaceShape.Cylinder,
                PhysicalGraspPattern.Cylindrical, HandDirective.Hold,
                HandDirective.Away, 8, ConstraintExpectation.Unbound,
                leftMotion: new Vector3(0.012f, 0f, 0f)));

            stages.Add(S(PhysicalGraspScenario.InsufficientContactRefusal,
                "single_index_attempts_power", GraspGeometryTarget.SurfaceShape.Sphere,
                PhysicalGraspPattern.PowerWrap, HandDirective.SingleTip,
                HandDirective.Away, 7, ConstraintExpectation.Unbound));
            stages.Add(S(PhysicalGraspScenario.InsufficientContactRefusal,
                "withdraw_single_contact", GraspGeometryTarget.SurfaceShape.Sphere,
                PhysicalGraspPattern.PowerWrap, HandDirective.Away,
                HandDirective.Away, 4, ConstraintExpectation.Unbound));

            DemoStage low = S(PhysicalGraspScenario.MassFrictionComparison,
                "low_mass_low_friction_acquire", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Contact,
                // Keep the acquisition inside this phase even when analytic
                // nearest-surface selection reaches the cube one frame later
                // at a floating-point boundary. Nine samples leave one full
                // debounce sample of margin without changing grasp policy.
                HandDirective.Away, 9);
            low.ResetPhysics = true;
            low.MassKg = 0.10f;
            low.StaticFriction = 0.25f;
            low.DynamicFriction = 0.15f;
            stages.Add(low);
            stages.Add(S(PhysicalGraspScenario.MassFrictionComparison,
                "low_profile_motion", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Move,
                HandDirective.Away, 9, ConstraintExpectation.Bound,
                leftMotion: new Vector3(0f, 0.008f, 0f)));
            stages.Add(S(PhysicalGraspScenario.MassFrictionComparison,
                "low_profile_release", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Away,
                HandDirective.Away, 5, ConstraintExpectation.Unbound));
            DemoStage high = S(PhysicalGraspScenario.MassFrictionComparison,
                "high_mass_high_friction_acquire", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Contact,
                HandDirective.Away, 9);
            high.ResetPhysics = true;
            high.MassKg = 0.80f;
            high.StaticFriction = 0.90f;
            high.DynamicFriction = 0.75f;
            stages.Add(high);
            stages.Add(S(PhysicalGraspScenario.MassFrictionComparison,
                "high_profile_motion", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Move,
                HandDirective.Away, 9, ConstraintExpectation.Bound,
                leftMotion: new Vector3(0f, 0.008f, 0f)));
            stages.Add(S(PhysicalGraspScenario.MassFrictionComparison,
                "high_profile_release", GraspGeometryTarget.SurfaceShape.Box,
                PhysicalGraspPattern.PowerWrap, HandDirective.Away,
                HandDirective.Away, 5, ConstraintExpectation.Unbound));

            return stages.ToArray();
        }

        static DemoStage S(PhysicalGraspScenario scenario, string phase,
                           GraspGeometryTarget.SurfaceShape shape,
                           PhysicalGraspPattern pattern,
                           HandDirective left, HandDirective right, int repeats,
                           ConstraintExpectation expectation = ConstraintExpectation.None,
                           bool expectGoal = false,
                           Vector3 leftMotion = default,
                           Vector3 rightMotion = default,
                           Vector3 leftRotation = default,
                           Vector3 rightRotation = default)
        {
            return new DemoStage
            {
                Scenario = scenario,
                Phase = phase,
                PrimaryShape = shape,
                Pattern = pattern,
                LeftDirective = left,
                RightDirective = right,
                LeftShape = shape,
                RightShape = shape,
                LeftMotion = leftMotion,
                RightMotion = rightMotion,
                LeftRotationEuler = leftRotation,
                RightRotationEuler = rightRotation,
                Repeats = repeats,
                ExpectConstraint = expectation,
                ExpectGoal = expectGoal,
            };
        }

        static DemoStage CloneStage(DemoStage value)
        {
            return new DemoStage
            {
                Scenario = value.Scenario,
                Phase = value.Phase,
                PrimaryShape = value.PrimaryShape,
                Pattern = value.Pattern,
                LeftDirective = value.LeftDirective,
                RightDirective = value.RightDirective,
                LeftShape = value.LeftShape,
                RightShape = value.RightShape,
                LeftMotion = value.LeftMotion,
                RightMotion = value.RightMotion,
                LeftRotationEuler = value.LeftRotationEuler,
                RightRotationEuler = value.RightRotationEuler,
                Repeats = value.Repeats,
                Running = value.Running,
                LeftEpoch = value.LeftEpoch,
                RightEpoch = value.RightEpoch,
                ResetPhysics = value.ResetPhysics,
                MassKg = value.MassKg,
                StaticFriction = value.StaticFriction,
                DynamicFriction = value.DynamicFriction,
                ExpectConstraint = value.ExpectConstraint,
                ExpectGoal = value.ExpectGoal,
            };
        }

        static int Wrap(int value, int count)
        {
            if (count <= 0) return 0;
            int result = value % count;
            return result < 0 ? result + count : result;
        }

        static bool Finite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Finite(Vector3 value) =>
            Finite(value.x) && Finite(value.y) && Finite(value.z);
        static bool Finite(Quaternion value)
        {
            float norm = Quaternion.Dot(value, value);
            return Finite(value.x) && Finite(value.y) && Finite(value.z) &&
                   Finite(value.w) && Finite(norm) && norm > 1e-10f;
        }
    }
}
