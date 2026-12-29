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
using Neuralife.VirtualHand.Interaction.Manipulation;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public enum InHandManipulationScenario
    {
        SphereTranslation = 0,
        CylinderTranslation = 1,
        CylinderRotationX = 2,
        CylinderRotationY = 3,
        FingerTransferRegrasp = 4,
        TrackingLossRecovery = 5,
        WristDrivenNegativeControl = 6,
        SphereTranslationOutward = 7,
        SphereRotation = 8,
        BoxRotation = 9,
        FingerGaiting = 10,
        SlipDropRecovery = 11,
        PresetTrajectoryNegativeControl = 12,
        GraspModeSwitch = 13,
    }

    /// <summary>
    /// Stage 2 orchestration over the accepted R19 chain. It drives replay
    /// joints through the existing provider/router/rig, derives a bounded
    /// palm-local target from actual Elena skin points, and asks the sole R19
    /// executor to move its existing soft constraint. It owns no contact,
    /// ownership, source-authority or physical-constraint state.
    /// </summary>
    [DefaultExecutionOrder(30)]
    [DisallowMultipleComponent]
    public sealed class InHandManipulationLabDriver : MonoBehaviour
    {
        public const string SchemaVersion = "neuralife.r19-inhand/1.2.0";
        public const string SourceType = "REPLAY";
        public const string PhysicsSource = "UNITY_SIMULATION";
        const float AcquisitionCorrectionGain = 0.25f;
        const float MaxAcquisitionCorrectionM = 0.02f;
        const float AcquisitionClearanceM = 0.18f;
        const float AcquisitionClearanceFraction = 0.50f;
        const float DesiredAcquisitionSignedDistanceM = -0.0055f;
        const float AcquisitionEnterDistanceM = -0.0051f;
        const int AcquisitionReadyFrames = 2;
        const float MaxAcquisitionRotationDeg = 3f;

        [Header("Reused R19 chain")]
        public PhysicalGraspLabDriver physicalLab;
        public ContactGraspLabDriver contactDriver;
        public PhysicalGraspExecutor executor;
        public PalmAcceptedObservationRecorder palmRecorder;

        [Header("Stage 2 free-space physics isolation")]
        public bool gravityCompensatedFreeSpace = true;
        public Collider supportSurfaceCollider;

        [Header("Stage 2 replay")]
        public InHandManipulationScenario initialScenario;
        public bool autoRun = true;
        [Min(0.02f)] public float autoStepIntervalS = 0.08f;
        [Min(0.001f)] public float replaySourceStepS = 1f / 60f;
        [Min(0.0001f)] public float wristPositionBoundM = 0.001f;
        [Range(0.01f, 10f)] public float wristRotationBoundDeg = 1f;
        [Min(0f)] public float contactDistanceLimitM = 0.006f;
        [Min(0f)] public float maxContactPenetrationM = 0.008f;
        [Min(0.001f)] public float colliderProbeDistanceM = 0.03f;
        [Min(0f)] public float colliderSurfaceToleranceM = 0.003f;
        [Min(0.00000001f)] public float injectedSlipLimitM = 0.0000001f;
        [Min(0.001f)] public float slipImpulseVelocityMps = 0.10f;
        const string DefaultTracePath =
            "Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationTrace.ndjson";
        public string exportRelativePath = DefaultTracePath;

        [Header("Presentation")]
        public TextMesh statusText;

        [Serializable]
        public sealed class TraceRecord
        {
            public string schema_version;
            public string scenario_id;
            public string trajectory_id;
            public string phase;
            public int stage_index;
            public int stage_repeat;
            public int fixed_step_index;
            public string sample_id;
            public string source_type;
            public string physics_source;
            public bool gravity_compensated;
            public bool support_collision_ignored;
            public bool whole_skin_clear;
            public bool gravity_supported_sample;
            public string coordinate_frame;
            public string length_unit;
            public string angle_unit;
            public string time_unit;
            public double source_timestamp_s;
            public float fixed_time_s;
            public string hand;
            public int object_id;
            public string target_id;
            public string object_shape;
            public long source_epoch;
            public long source_revision;
            public ulong command_sequence;
            public ulong transition_sequence;
            public float[] finger_controls_20;
            public float finger_control_delta_l2;
            public int requested_finger_mask;
            public int contact_eligibility_mask;
            public int active_finger_mask;
            public int acquisition_surface_ready_frames;
            public float[] acquisition_surface_signed_distances_m;
            public float[] acquisition_collider_signed_distances_m;
            public string acquisition_gate_reason;
            public Vector3[] active_tip_palm_local_positions_m;
            public Vector3[] active_tip_bone_palm_local_positions_m;
            public Vector3[] active_hand_surface_world_positions_m;
            public Vector3[] active_analytic_surface_world_positions_m;
            public Vector3[] active_surface_normals_world;
            public Vector3[] active_collider_surface_world_positions_m;
            public float[] active_surface_signed_distances_m;
            public float[] active_collider_signed_distances_m;
            public float[] active_analytic_collider_surface_errors_m;
            public Vector3 palm_world_position_m;
            public Quaternion palm_world_rotation_xyzw;
            public float wrist_translation_from_reference_m;
            public float wrist_rotation_from_reference_rad;
            public bool wrist_within_bound;
            public Vector3 object_world_position_m;
            public Quaternion object_world_rotation_xyzw;
            public Vector3 actual_palm_relative_position_m;
            public Quaternion actual_palm_relative_rotation_xyzw;
            public Vector3 initial_palm_relative_position_m;
            public Quaternion initial_palm_relative_rotation_xyzw;
            public Vector3 relative_displacement_m;
            public float relative_displacement_norm_m;
            public float relative_rotation_rad;
            public Vector3 requested_palm_relative_position_m;
            public Quaternion requested_palm_relative_rotation_xyzw;
            public bool rotation_axis_constraint_enabled;
            public Vector3 rotation_axis_constraint_palm_local;
            public Vector3 desired_palm_relative_position_m;
            public Quaternion desired_palm_relative_rotation_xyzw;
            public bool target_request_accepted;
            public bool target_request_preview_clamped;
            public bool target_update_accepted;
            public int target_commit_count;
            public ulong target_commit_host_physics_step;
            public bool target_clamped;
            public string target_refusal;
            public int contact_set_ready_frames;
            public bool has_owner;
            public string owner_hand;
            public string grasp_mode;
            public bool constraint_active;
            public int active_binding_count;
            public int binding_joint_instance_id;
            public ulong binding_generation;
            public float slip_m;
            public float max_slip_m;
            public float slip_limit_m;
            public string fault_injection;
            public float impulse_velocity_delta_mps;
            public float passive_contact_impulse_ns;
            public float pre_drop_position_error_m;
            public float injected_slip_limit_m;
            public string pose_source;
            public string base_geometry_orientation_observability;
            public string orientation_observability;
            public string orientation_unobservable_reason;
            public string symmetry_axis;
            public Vector3 symmetry_axis_object_local;
            public bool axial_spin_observable;
            public bool marker_enabled;
            public bool has_marker_pose;
            public Vector3 marker_world_position_m;
            public Quaternion marker_world_rotation_xyzw;
            public Vector3 marker_object_local_position_m;
            public Quaternion marker_object_local_rotation_xyzw;
            public string terminal;
            public string actuation_kind;
            public bool manipulation_counted;
            public string exclusion_reason;
            public bool direct_object_transform_write;
            public string validity_scope;
            public bool pose_validity;
            public bool geometry_evaluated;
            public bool geometry_validity;
            public bool collider_validation_evaluated;
            public bool collider_validation_validity;
            public string collider_validation_reason;
            public bool authorization_evaluated;
            public bool authorization_validity;
            public bool validity;
            public string invalid_reason;
        }

        enum StageAction
        {
            Acquire,
            Reference,
            ManipulateTranslation,
            ManipulateRotation,
            ContactSetRebase,
            ZeroMotionNegativeControl,
            PresetTrajectoryNegativeControl,
            SlipThresholdFailure,
            TrackingLost,
            RecoverySeparation,
            WristNegativeControl,
            Release,
            Settle,
        }

        struct ExecutorStepOutcome
        {
            public string Terminal;
            public int CommitCount;
            public bool CommitAccepted;
            public bool CommitClamped;
            public string CommitRefusal;
            public ulong CommitHostPhysicsStep;
        }

        sealed class Stage
        {
            public string Phase;
            public GraspGeometryTarget.SurfaceShape Shape;
            public StageAction Action;
            public int Repeats;
            public int FingerMask;
            public float[] StartCurls;
            public float[] EndCurls;
            public long Epoch = 1;
            public bool Running = true;
            public Vector3 WristDeltaM;
            public Vector3 PresetDeltaPalmM;
            public bool RequireRotationBasis;
        }

        readonly List<TraceRecord> _records = new List<TraceRecord>();
        readonly Pose[] _trackedWrist = { Pose.identity, Pose.identity };
        readonly Pose[] _awayTrackedWrist = { Pose.identity, Pose.identity };

        Stage[] _stages = Array.Empty<Stage>();
        int _stageIndex;
        int _stageRepeat;
        int _sampleSequence;
        int _fixedStepIndex;
        ulong _executorHostStepSequence;
        int _executorRecordCursor;
        double _sourceTimestampS;
        float _nextAutoStep;
        [NonSerialized] bool _initialized;
        readonly SkinVolumeGuard skinGuard=new SkinVolumeGuard();
        bool skinClear;
        bool appliedCompensation;
        bool _autoComplete;
        bool _locked;
        bool _manualStepRequested;
        Pose _lockedTrackedWrist;
        Pose _lockedPalm;
        bool _referenceValid;
        InHandConstellation _referenceConstellation;
        Pose _referenceObjectPalm;
        float _referenceTipRadius;
        Pose _initialObjectPalm;
        bool _initialObjectPalmValid;
        float[] _referenceControls = new float[20];
        Pose _lastRequestedTarget = Pose.identity;
        bool _lastTargetAccepted;
        bool _lastTargetClamped;
        string _lastTargetRefusal = string.Empty;
        int _lastActiveMask;
        Vector3[] _lastActiveTipPalm = Array.Empty<Vector3>();
        Vector3[] _lastActiveTipBonePalm = Array.Empty<Vector3>();
        Vector3[] _lastActiveHandWorld = Array.Empty<Vector3>();
        Vector3[] _lastActiveAnalyticSurfaceWorld = Array.Empty<Vector3>();
        Vector3[] _lastActiveSurfaceNormalsWorld = Array.Empty<Vector3>();
        Vector3[] _lastActiveColliderSurfaceWorld = Array.Empty<Vector3>();
        float[] _lastActiveSignedDistances = Array.Empty<float>();
        float[] _lastActiveColliderSignedDistances = Array.Empty<float>();
        float[] _lastActiveColliderSurfaceErrors = Array.Empty<float>();
        bool _lastColliderValidationEvaluated;
        bool _lastColliderValidationValid;
        string _lastColliderValidationReason = string.Empty;
        PhysicalGraspBody _slipOverrideBody;
        float _savedSlipLimitM;
        bool _slipLimitOverridden;
        float _faultPreDropErrorM;
        float _faultInjectedSlipLimitM;
        float _faultImpulseVelocityMps;
        bool _faultImpulseApplied;
        int _acquisitionSurfaceReadyFrames;
        int _contactSetReadyFrames;
        ulong _transferGeneration;
        float[] _acquisitionSignedDistances = Array.Empty<float>();
        float[] _acquisitionColliderSignedDistances = Array.Empty<float>();
        string _acquisitionGateReason = string.Empty;
        int _lastContactEligibilityMask;

        public IReadOnlyList<TraceRecord> Records => _records;
        public InHandManipulationScenario SelectedScenario { get; private set; }
        public bool AutoComplete => _autoComplete;

        void Start()
        {
            Initialize();
#if UNITY_EDITOR
            // The editor launcher selects the requested task several frames after Start.
            if (StandaloneReplay && !Application.isBatchMode) autoRun = false;
#endif
            SelectScenario((int)initialScenario);
            if (autoRun)
                StartAutoDemo();
        }

        bool pausedPhysics;
        void SetPhysicsPaused(bool pause)
        {
            // Only suspend the standalone lab's default scene. Never take over a scripted stepper.
            if (pause && StandaloneReplay && UnityEngine.SceneManagement.SceneManager.sceneCount == 1)
            {
                if (Physics.simulationMode == SimulationMode.FixedUpdate)
                {
                    Physics.simulationMode = SimulationMode.Script;
                    pausedPhysics = true;
                }
            }
            else if (pausedPhysics)
            {
                if (Physics.simulationMode == SimulationMode.Script)
                    Physics.simulationMode = SimulationMode.FixedUpdate;
                pausedPhysics = false;
            }
        }

        void FixedUpdate()
        {
            if (!_initialized)
                Initialize();
            // The display interval spaces out samples; it must not add unobserved
            // gravity/constraint steps between them. Run and Step share the same tick.
            bool due = autoRun && !_autoComplete && Time.fixedTime >= _nextAutoStep;
            SetPhysicsPaused(!_manualStepRequested && !due);
            if (_manualStepRequested)
            {
                _manualStepRequested = false;
                ExecuteNextStage();
                return;
            }
            if (!due)
                return;
            _nextAutoStep = Time.fixedTime + Mathf.Max(0.02f, autoStepIntervalS);
            ExecuteNextStage();
        }

        bool StandaloneReplay => gameObject.scene.name == "InHandManipulationLab";

        void OnGUI()
        {
            if (!StandaloneReplay || !_initialized || _stages == null)
                return;
            TraceRecord last = _records.Count > 0 ? _records[_records.Count - 1] : null;
            GUILayout.BeginArea(new Rect(12, 12, Mathf.Min(448, Screen.width - 24), 155), GUI.skin.box);
            GUILayout.Label("In-hand replay  /  " + SelectedScenario + "  /  simulation");
            int mode=GUILayout.Toolbar(appliedCompensation?0:1,new[]{"研究回放 · 重力补偿","重力 + 桌面碰撞"});
            if((mode==0)!=appliedCompensation){
                StopAutoDemo();gravityCompensatedFreeSpace=mode==0;ResetLab();GUIUtility.ExitGUI();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("<")) { StopAutoDemo(); SelectScenario((int)SelectedScenario - 1); }
            if (GUILayout.Button(">")) { StopAutoDemo(); SelectScenario((int)SelectedScenario + 1); }
            if (GUILayout.Button(_autoComplete ? "Replay" : autoRun ? "Pause" : "Run"))
            {
                if (_autoComplete) StartAutoDemo();
                else autoRun = !autoRun;
            }
            if (GUILayout.Button("Step") && !_autoComplete) StepDemo();
            if (GUILayout.Button("Reset")) { StopAutoDemo(); ResetLab(); }
            GUILayout.EndHorizontal();
            if (last != null)
            {
                GUILayout.Label(last.phase + "  /  " + (last.has_owner ? last.grasp_mode : "unowned"));
                GUILayout.Label(last.target_refusal == "acquisition_timeout" ? "未建立有效抓握 · 已停止，请复位" :
                    last.target_refusal?.StartsWith("transfer_") == true ? last.target_refusal :
                    _autoComplete ? "回放结束 · 以有效采样为准" : !last.whole_skin_clear ? "蒙皮相交或缺少有效观测 · 不计分" :
                    appliedCompensation ? "重力补偿 · 仅研究回放" : "重力开启 · 检查实际支撑");
            }
            GUILayout.EndArea();
        }

        bool SurfaceCylinder => SelectedScenario == InHandManipulationScenario.CylinderTranslation ||
            SelectedScenario == InHandManipulationScenario.CylinderRotationX ||
            SelectedScenario == InHandManipulationScenario.CylinderRotationY;
        bool WidePinch => SelectedScenario == InHandManipulationScenario.GraspModeSwitch;
        bool EdgeTransfer => SelectedScenario == InHandManipulationScenario.FingerTransferRegrasp ||
            SelectedScenario == InHandManipulationScenario.FingerGaiting;
        bool GuardedApproach => SurfaceCylinder || SelectedScenario==InHandManipulationScenario.BoxRotation ||
            EdgeTransfer || SelectedScenario==InHandManipulationScenario.GraspModeSwitch;

        GraspGeometryTarget _sweptProp;
        float _originalFingerStop;
        Vector3 _referencePadBones;
        Vector3[] _referenceRotationTips;

        // Least squares rotation around the declared palm axis. Projecting
        // only the sign of an unconstrained 3-D angle folds tilt into spin.
        float SignedTipTurn(Vector3 axis)
        {
            var centre = TipBoneCentroid();
            float sine = 0f, cosine = 0f;
            for (int i = 0; i < _lastActiveTipBonePalm.Length; i++)
            {
                var a = Vector3.ProjectOnPlane(_referenceRotationTips[i] - _referencePadBones, axis);
                var b = Vector3.ProjectOnPlane(_lastActiveTipBonePalm[i] - centre, axis);
                sine += Vector3.Dot(axis, Vector3.Cross(a, b));
                cosine += Vector3.Dot(a, b);
            }
            return Mathf.Atan2(sine, cosine) * Mathf.Rad2Deg;
        }
        Vector3 TipBoneCentroid()
        {
            var sum = Vector3.zero;
            foreach (var tip in _lastActiveTipBonePalm) sum += tip;
            return sum / _lastActiveTipBonePalm.Length;
        }

        void RestoreFingerSweep()
        {
            if (!_sweptProp) return;
            _sweptProp.FingerStopOffsetM = _originalFingerStop;
            var hand = contactDriver.handSamplers[0];
            if (hand && hand.handDriver && hand.handDriver.GraspDeskSampler == hand)
            {
                hand.handDriver.GraspDeskSampler = null;
                hand.handDriver.WidePinch = false;
                hand.handDriver.GuardFreeRing = false;
                hand.handDriver.GuardEdgeSpread = false;
                hand.handDriver.SetEdgeGrip(false, false);
                hand.handDriver.SlidingSurface = null;
                hand.handDriver.RollingPads = 0;
                hand.handDriver.ResetPadOffsets();
            }
            _sweptProp = null;
        }

        void OnDisable()
        {
            SetPhysicsPaused(false);
            if (_initialized && physicalLab && StandaloneReplay)
                physicalLab.SetInHandFocus(null);
            autoRun = false;
            RestoreSlipLimit();
            RestoreStage2Environment();
            RestoreFingerSweep();
            if (_initialized && contactDriver) contactDriver.UseReplaySurfaceContact = false;
            if (_initialized && executor != null)
                executor.ReleaseAll();
        }

        public void Initialize()
        {
            if (_initialized)
                return;
            if (physicalLab == null)
                physicalLab = GetComponentInParent<PhysicalGraspLabDriver>(true) ??
                              FindObjectOfType<PhysicalGraspLabDriver>(true);
            if (physicalLab == null)
                throw new InvalidOperationException("stage2_physical_lab_missing");
            physicalLab.externalExperimentControl = true;
            physicalLab.autoRun = false;
            physicalLab.Initialize();
            contactDriver = contactDriver != null ? contactDriver : physicalLab.contactDriver;
            executor = executor != null ? executor : physicalLab.executor;
            palmRecorder = palmRecorder != null ? palmRecorder : contactDriver.palmRuntimeRecorder;
            if (contactDriver == null || executor == null || palmRecorder == null)
                throw new InvalidOperationException("stage2_reused_chain_incomplete");
            if (contactDriver.handSamplers == null || contactDriver.handSamplers.Length != 2 ||
                contactDriver.handSamplers.Any(value => value == null ||
                    !value.TryResolve(out _)))
                throw new InvalidOperationException("stage2_elena_samplers_required");
            if (physicalLab.physicalBodies == null || physicalLab.physicalBodies.Length < 3 ||
                physicalLab.targets == null || physicalLab.targets.Length < 3)
                throw new InvalidOperationException("stage2_r19_bodies_required");
            _initialized = true;
        }

        public void SelectScenario(int scenarioIndex)
        {
            Initialize();
            int count = Enum.GetValues(typeof(InHandManipulationScenario)).Length;
            int wrapped = scenarioIndex % count;
            if (wrapped < 0) wrapped += count;
            SelectedScenario = (InHandManipulationScenario)wrapped;
            _stages = BuildStages(SelectedScenario);
            ResetLab();
        }

        public void StartAutoDemo()
        {
            Initialize();
            ResetLab();
            autoRun = true;
            _nextAutoStep = Time.fixedTime;
        }

        public void StopAutoDemo() => autoRun = _manualStepRequested = false;

        public void StepDemo()
        {
            Initialize();
            if (_autoComplete) return;
            autoRun = false;
            _manualStepRequested = true;
        }

        public void ResetLab()
        {
            Initialize();
            RestoreSlipLimit();
            physicalLab.ResetLab();
            if (StandaloneReplay && _stages != null && _stages.Length != 0)
                physicalLab.SetInHandFocus(Target(_stages[0].Shape));
            ApplyStage2Environment();
            contactDriver.UseReplaySurfaceContact = true;
            RestoreFingerSweep();
            if (GuardedApproach)
            {
                var hand = contactDriver.handSamplers[0];
                _sweptProp = Target(_stages[0].Shape);
                _originalFingerStop = _sweptProp.FingerStopOffsetM;
                _sweptProp.FingerStopOffsetM = Mathf.Max(_originalFingerStop,
                    HandRigDriver.DesktopGraspPenetrationToleranceM + SlideGapM);
                hand.ConfigureGraspDesk(new[] { _sweptProp },
                    supportSurfaceCollider ? supportSurfaceCollider.bounds : default, null);
                hand.handDriver.GraspDeskSampler = hand;
                hand.handDriver.SlidingSurface = _sweptProp;
                hand.handDriver.GuardFreeRing = SurfaceCylinder ||
                    SelectedScenario == InHandManipulationScenario.BoxRotation;
                hand.handDriver.WidePinch = WidePinch;
                hand.handDriver.GuardEdgeSpread = EdgeTransfer || WidePinch;
                // Interpolate between the loaded and extended little-finger
                // approach planes. Keep the chosen plane through handover.
                hand.handDriver.EdgeExtension = EdgeTransfer
                    ? Mathf.InverseLerp(.10f, .05f, _stages[0].StartCurls[4]) : 0f;
                hand.handDriver.SetEdgeGrip(hand.handDriver.GuardEdgeSpread, false);
            }
            palmRecorder.ClearAcceptedRuntimeObservations();
            _records.Clear();
            _extensionClearance = 0f;
            _stageIndex = _stageRepeat = _sampleSequence = _fixedStepIndex = 0;
            _executorHostStepSequence = 0;
            _manualStepRequested = false;
            _executorRecordCursor = executor.Records.Count;
            _autoComplete = false;
            _locked = false;
            _referenceValid = false;
            _initialObjectPalmValid = false;
            _lastRequestedTarget = Pose.identity;
            _lastTargetAccepted = _lastTargetClamped = false;
            _lastTargetRefusal = string.Empty;
            _lastActiveMask = 0;
            _lastContactEligibilityMask = 0;
            _contactSetReadyFrames = 0;
            ClearActiveGeometry();
            _faultPreDropErrorM = 0f;
            _faultInjectedSlipLimitM = 0f;
            _faultImpulseVelocityMps = 0f;
            _faultImpulseApplied = false;
            ReadTrackedWrist(FingerContactHand.Left, out _trackedWrist[0]);
            ReadTrackedWrist(FingerContactHand.Right, out _trackedWrist[1]);
            _awayTrackedWrist[0] = _trackedWrist[0];
            _awayTrackedWrist[1] = _trackedWrist[1];
            _sourceTimestampS = Math.Max(
                contactDriver.trackedProvider.GetFrame(SeatedHandSide.Left).timestamp,
                contactDriver.trackedProvider.GetFrame(SeatedHandSide.Right).timestamp);
            if (!PalmRelativePoseSample.IsFinite(_sourceTimestampS) || _sourceTimestampS < 0d)
                _sourceTimestampS = 0d;
            UpdateStatus("reset");
        }

        void ExecuteNextStage()
        {
            if (_stageIndex >= _stages.Length)
            {
                CompleteScenario();
                return;
            }

            Stage stage = _stages[_stageIndex];
            if (_stageRepeat == 0)
                PrepareStage(stage);
            float u = stage.Repeats <= 1 ? 1f :
                Mathf.Clamp01(_stageRepeat / (float)(stage.Repeats - 1));
            if (EdgeTransfer &&
                stage.Action == StageAction.RecoverySeparation)
                contactDriver.handSamplers[0].handDriver.SetEdgeGrip(false, false);
            ApplyFingerCurls(FingerContactHand.Left, stage.StartCurls,
                stage.EndCurls, u);
            ApplyFingerCurls(FingerContactHand.Right, OpenCurls, OpenCurls, 1f);
            ApplyWrist(stage, u);

            GraspGeometryTarget target = Target(stage.Shape);
            int contactEligibility = ContactEligibilityMask(stage);
            if (stage.Action == StageAction.Acquire &&
                _acquisitionSurfaceReadyFrames < AcquisitionReadyFrames)
                contactEligibility = 0;
            // Never grant contact simply because the acquisition timer expired.
            if (contactEligibility != 0 && !PalmClearOfSphere(target,
                    contactDriver.handSamplers[0].PalmReference.position))
                contactEligibility = 0;
            _lastContactEligibilityMask = contactEligibility;
            contactDriver.SetReplayContactEligibilityMask(
                FingerContactHand.Left, contactEligibility);
            contactDriver.SetReplayContactEligibilityMask(
                FingerContactHand.Right, 0);
            contactDriver.SetReplayContactTargetObjectId(
                FingerContactHand.Left, target.objectId);
            contactDriver.SetReplayContactTargetObjectId(
                FingerContactHand.Right, 0);

            contactDriver.SetReplayHandPose(FingerContactHand.Left, _trackedWrist[0]);
            contactDriver.SetReplayHandPose(FingerContactHand.Right, _trackedWrist[1]);
            _sourceTimestampS += Mathf.Max(0.001f, replaySourceStepS);
            contactDriver.StepReplay(SelectedScenario.ToString(), stage.Phase,
                ContactGraspReplayLayout.Separated, _sourceTimestampS,
                stage.Epoch, stage.Epoch, stage.Running);

            bool hasObservation = contactDriver.TryGetLatestAuthorizedPalm(
                FingerContactHand.Left, out GraspObservationIdentity identity,
                out Pose palmPose, out double timestampS);
            string anchorRefusal = string.Empty;
            if (hasObservation && !executor.UpdateAuthorizedAnchor(identity, palmPose,
                    timestampS, out PhysicalGraspRefusal anchorFailure))
                anchorRefusal = anchorFailure.ToString();
            else if (!hasObservation)
                anchorRefusal = "missing_authorized_palm";

            PhysicalGraspBody body = Body(target.objectId);
            bool hasBinding = executor.TryGetBinding(target.objectId,
                out PhysicalGraspBindingSnapshot beforeTarget);
            bool transfer=stage.Action==StageAction.ContactSetRebase;
            _transferSampleValid=false;
            bool authorized=hasObservation && anchorRefusal.Length==0 && hasBinding && beforeTarget.Valid && !beforeTarget.Separated &&
                beforeTarget.OwnerHand==FingerContactHand.Left;
            if(transfer && (!authorized || _transferGeneration!=beforeTarget.BindingGeneration)){
                _referenceValid=false;
                _contactSetReadyFrames=0;
            }
            var sampler=contactDriver.handSamplers[0];
            if ((EdgeTransfer || WidePinch) &&
                stage.Epoch == _stages[0].Epoch && stage.Action != StageAction.RecoverySeparation)
                sampler.handDriver.SetEdgeGrip(EdgeTransfer, authorized);
            skinClear=hasObservation && sampler.TryReadAcceptedSkin(identity.Epoch,identity.Revision,out var observed) &&
                skinGuard.Clear(sampler,observed,target.transform.worldToLocalMatrix,target.shape,target.DimensionsM*.5f);
            if(hasObservation && !skinClear){
                _lastTargetAccepted=_lastTargetClamped=false;
                _lastTargetRefusal="skin_intersection_or_missing_mesh";
                _acquisitionSurfaceReadyFrames=_contactSetReadyFrames=0;
                _lastActiveMask=ActiveMaskFor(target.objectId);
                ClearActiveGeometry();
            }
            else if (authorized &&
                (stage.Action == StageAction.Reference ||
                 stage.Action == StageAction.ContactSetRebase ||
                 stage.Action == StageAction.ManipulateTranslation ||
                 stage.Action == StageAction.ManipulateRotation ||
                 (SurfaceSlide && stage.Action == StageAction.Settle)))
                ProcessFingerTarget(stage, target, body, identity, palmPose,
                    timestampS, beforeTarget);
            else if (authorized &&
                     stage.Action == StageAction.PresetTrajectoryNegativeControl)
            {
                Pose baseline = _referenceValid
                    ? _referenceObjectPalm : ObjectInPalm(palmPose, body.body);
                // Constrain the original negative-control command to the intersection
                // of both pad surfaces. It remains a preset and cannot earn credit.
                var hand = contactDriver.handSamplers[0];
                Vector3 command = palmPose.position + palmPose.rotation *
                    (baseline.position + stage.PresetDeltaPalmM * u);
                if (!hand.TryReadAcceptedSkin(identity.Epoch,identity.Revision,out var skin) ||
                    !FitSlideCenter(hand, skin, hand.DistalFingerByVertex, target.sphereRadiusM + SlideGapM,
                        out var center, command) ||
                    !skinGuard.Clear(hand, skin, Matrix4x4.Translate(-center), target.shape, target.DimensionsM*.5f))
                {
                    _lastTargetAccepted = _lastTargetClamped = false;
                    _lastTargetRefusal = "preset_surface_fit_failed";
                }
                else
                {
                    _lastRequestedTarget = new Pose(
                        Quaternion.Inverse(palmPose.rotation) * (center - palmPose.position),
                        baseline.rotation);
                    _lastTargetAccepted =
                        executor.TryUpdateAuthorizedPalmRelativeTarget(
                            target.objectId, identity, palmPose, _lastRequestedTarget,
                            timestampS, out PhysicalGraspRefusal presetRefusal,
                            out _lastTargetClamped);
                    _lastTargetRefusal = _lastTargetAccepted
                        ? "preset_object_trajectory_excluded_from_active_evidence"
                        : presetRefusal.ToString();
                }
                _lastActiveMask = ActiveMaskFor(target.objectId);
                ClearActiveGeometry();
            }
            else
            {
                _lastTargetAccepted = _lastTargetClamped = false;
                _lastTargetRefusal = hasObservation && anchorRefusal.Length!=0 ? anchorRefusal : hasObservation ?
                    (hasBinding ? string.Empty : "missing_binding") :
                    "missing_authorized_palm:" +
                    contactDriver.LastReplayDiagnostic;
                _lastActiveMask = ActiveMaskFor(target.objectId);
                ClearActiveGeometry();
            }

            if (stage.Action == StageAction.SlipThresholdFailure && authorized)
                ApplySlipFailure(body, beforeTarget, palmPose);

            if (SurfaceCylinder || SelectedScenario==InHandManipulationScenario.BoxRotation)
                contactDriver.handSamplers[0].handDriver.RollingPads =
                    hasBinding && (stage.Action == StageAction.ManipulateRotation || stage.Action == StageAction.Settle) ?
                    ActiveMaskFor(target.objectId) & stage.FingerMask : 0;

            bool targetRequestAccepted = _lastTargetAccepted;
            bool targetRequestPreviewClamped = _lastTargetClamped;
            ulong targetBindingGeneration = executor.TryGetBinding(
                    target.objectId, out PhysicalGraspBindingSnapshot stepBinding)
                ? stepBinding.BindingGeneration
                : 0;
            executor.PhysicsStep(++_executorHostStepSequence,
                Time.fixedDeltaTime);
            ExecutorStepOutcome executorOutcome = ConsumeExecutorStep(
                target.objectId, hasObservation ? identity : default,
                targetBindingGeneration);
            if (hasObservation && executorOutcome.Terminal == PhysicalGraspTerminal.SlipDropped.ToString())
                contactDriver.host.NotifyPhysicalSlip(target.objectId, FingerContactHand.Left, identity.Epoch);

            float passiveContactImpulseNs = 0f;
            if (stage.Action == StageAction.SlipThresholdFailure && _slipLimitOverridden &&
                skinClear && target.shape == GraspGeometryTarget.SurfaceShape.Sphere &&
                !executor.TryGetBinding(target.objectId, out _) &&
                !contactDriver.host.TryGetGraspOwner(target.objectId, out _) &&
                sampler.TryReadAcceptedSkin(identity.Epoch, identity.Revision, out var releasedSkin))
                passiveContactImpulseNs = ResolveReleasedSphereContact(body.body,
                    target.sphereRadiusM, releasedSkin, Time.fixedDeltaTime);

            if (targetRequestAccepted)
            {
                _lastTargetAccepted = executorOutcome.CommitCount == 1 &&
                    executorOutcome.CommitAccepted;
                _lastTargetClamped = _lastTargetAccepted &&
                    executorOutcome.CommitClamped;
                if (!_lastTargetAccepted)
                    _lastTargetRefusal =
                        !string.IsNullOrEmpty(executorOutcome.CommitRefusal)
                            ? "commit:" + executorOutcome.CommitRefusal
                            : "missing_or_duplicate_relative_target_commit";
            }
            bool live=executor.TryGetBinding(target.objectId,out var afterStep) && afterStep.Valid && !afterStep.Separated &&
                afterStep.OwnerHand==FingerContactHand.Left && afterStep.BindingGeneration==targetBindingGeneration;
            if(!authorized || !live || !skinClear || (transfer && !_transferSampleValid)){
                _referenceValid=false;
                _contactSetReadyFrames=0;
            }
            if(transfer)_transferGeneration=live?afterStep.BindingGeneration:0;
            Record(stage, target, body, hasObservation, identity, palmPose,
                timestampS, anchorRefusal, executorOutcome,
                targetRequestAccepted, targetRequestPreviewClamped, passiveContactImpulseNs);

            if (stage.Action == StageAction.Acquire)
            {
                if (contactEligibility != 0 && skinClear && authorized && live &&
                    ActiveMaskFor(target.objectId) == stage.FingerMask)
                    _stageRepeat = stage.Repeats - 1;
                else if (_stageRepeat >= stage.Repeats - 1)
                {
                    // Do not let the following reference stage bypass the entry gate.
                    StopInvalidStage("acquisition_timeout");
                    return;
                }
            }

            // A commanded overlap is not a transferred load. The routed fingers
            // can still be flexing when the nominal overlap timer expires.
            if (transfer && (!live || (_stageRepeat >= stage.Repeats - 1 &&
                (_contactSetReadyFrames<2 || !_referenceValid))))
            {
                const int maxExtraSteps = 48;
                if (!live || _stageRepeat >= stage.Repeats - 1 + maxExtraSteps)
                {
                    // Stop here rather than transferring load to an unverified set.
                    StopInvalidStage(live ? "transfer_timeout" : "transfer_lost");
                    return;
                }
                _stageRepeat++;
                UpdateStatus(stage.Phase);
                return;
            }
            _stageRepeat++;
            if (_stageRepeat >= Mathf.Max(1, stage.Repeats))
            {
                _stageRepeat = 0;
                _stageIndex++;
                if (_stageIndex >= _stages.Length)
                    CompleteScenario();
            }
            UpdateStatus(stage.Phase);
        }

        void StopInvalidStage(string failure)
        {
            _records[_records.Count - 1].target_refusal = failure;
            executor.ReleaseAll();
            _stageIndex = _stages.Length;
            CompleteScenario();
            UpdateStatus(failure);
        }

        void PrepareStage(Stage stage)
        {
            if (stage.Action != StageAction.SlipThresholdFailure)
                RestoreSlipLimit();
            // Capture the load after the withdrawing thumb stops contributing.
            if (stage.Action == StageAction.ManipulateTranslation &&
                _stageIndex > 0 && _stages[_stageIndex - 1].Action == StageAction.ContactSetRebase)
                _referenceValid = false;
            if (stage.Action == StageAction.Reference ||
                stage.Action == StageAction.ContactSetRebase)
            {
                _referenceValid = false;
                _contactSetReadyFrames = 0;
                _locked = true;
                _lockedTrackedWrist = _trackedWrist[(int)FingerContactHand.Left];
                Transform palm = contactDriver.handSamplers[0].PalmReference;
                _lockedPalm = new Pose(palm.position, palm.rotation);
            }
            if (stage.Action == StageAction.Acquire)
            {
                _blockedWristTravel = default;
                if (SurfaceSlide)
                {
                    _extensionClearance = _stages.Any(s => s.Action == StageAction.ManipulateTranslation &&
                        s.EndCurls[1] < s.StartCurls[1]) ? 0.0004f : 0f;
                }
                _acquisitionSurfaceReadyFrames = 0;
                _acquisitionSignedDistances = Array.Empty<float>();
                _acquisitionColliderSignedDistances = Array.Empty<float>();
                _acquisitionGateReason = "not_evaluated";
            }
            if (stage.Action == StageAction.RecoverySeparation ||
                stage.Action == StageAction.TrackingLost)
            {
                _referenceValid = false;
                _locked = false;
            }
            if (stage.Action == StageAction.SlipThresholdFailure)
            {
                GraspGeometryTarget target = Target(stage.Shape);
                _slipOverrideBody = Body(target.objectId);
                _savedSlipLimitM = _slipOverrideBody.maxSlipM;
                _faultPreDropErrorM = 0f;
                _faultInjectedSlipLimitM = 0f;
                _faultImpulseVelocityMps = 0f;
                _faultImpulseApplied = false;
            }
        }

        void ApplySlipFailure(PhysicalGraspBody profile,
            PhysicalGraspBindingSnapshot binding, Pose palmPose)
        {
            if (profile == null || profile.body == null || !binding.Valid)
                return;

            if (!_faultImpulseApplied)
            {
                float impulse = Mathf.Max(0.001f, slipImpulseVelocityMps);
                profile.body.AddForce(palmPose.rotation * Vector3.right * impulse,
                    ForceMode.VelocityChange);
                _faultImpulseVelocityMps = impulse;
                _faultImpulseApplied = true;
                return;
            }

            float error = Vector3.Distance(profile.body.position,
                binding.DesiredWorldPositionM);
            if (!_slipLimitOverridden && error > 0.000001f)
            {
                _faultPreDropErrorM = error;
                _faultInjectedSlipLimitM = Mathf.Max(
                    Mathf.Max(0.00000001f, injectedSlipLimitM), error * 0.5f);
                profile.maxSlipM = Mathf.Min(_savedSlipLimitM,
                    _faultInjectedSlipLimitM);
                _slipLimitOverridden = true;
                return;
            }

            if (!_slipLimitOverridden)
            {
                float impulse = Mathf.Max(0.001f, slipImpulseVelocityMps);
                profile.body.AddForce(palmPose.rotation * Vector3.right * impulse,
                    ForceMode.VelocityChange);
                _faultImpulseVelocityMps += impulse;
            }
        }

        // During fault injection the hand pose stays fixed. Once the joint has
        // actually released, constrain only inward normal travel against the
        // accepted skin for the next physics step. No attraction or friction.
        static float ResolveReleasedSphereContact(Rigidbody body, float radius,
            IReadOnlyList<Vector3> skin, float dt)
        {
            if (!body || body.isKinematic || !(radius > 0f) || !(dt > 0f))
                return 0f;
            Vector3 centre = body.position;
            Vector3 free = body.velocity + (body.useGravity ? Physics.gravity * dt : Vector3.zero);
            if (!Finite(centre) || !Finite(free)) return 0f;

            const float roundoffM = 0.000005f;
            float reach = radius + free.magnitude * dt;
            Vector3 resolved = free;
            for (int i = 0; i < skin.Count; i++)
            {
                Vector3 offset = centre - skin[i];
                if (offset.sqrMagnitude >= reach * reach) continue;
                float distance = offset.magnitude;
                if (!(distance > 0f)) continue;
                Vector3 normal = offset / distance;
                float closing = -Vector3.Dot(resolved, normal);
                float allowed = Mathf.Max(0f, distance - radius - roundoffM) / dt;
                if (closing > allowed)
                    resolved += normal * (closing - allowed);
            }
            Vector3 impulse = body.mass * (resolved - free);
            if (!Finite(impulse) || !(impulse.sqrMagnitude > 0f)) return 0f;
            body.AddForce(impulse, ForceMode.Impulse);
            return impulse.magnitude;
        }

        void RestoreSlipLimit()
        {
            if (_slipLimitOverridden && _slipOverrideBody != null)
                _slipOverrideBody.maxSlipM = _savedSlipLimitM;
            _slipOverrideBody = null;
            _savedSlipLimitM = 0f;
            _slipLimitOverridden = false;
        }

        // Gravity support and contact filtering are independent. Verify actual
        // collider pairs so an external filter cannot silently count as a clear table.
        bool IgnoreReplayTable
        {
            get
            {
                if(!supportSurfaceCollider)return false;
                foreach(var profile in physicalLab.physicalBodies)
                    if(profile!=null&&profile.colliders!=null)
                        foreach(var part in profile.colliders)
                            if(part&&Physics.GetIgnoreCollision(part,supportSurfaceCollider))return true;
                return false;
            }
        }

        void ApplyStage2Environment()
        {
            appliedCompensation=gravityCompensatedFreeSpace;
            foreach (PhysicalGraspBody profile in physicalLab.physicalBodies)
            {
                if (profile == null || profile.body == null)
                    continue;
                profile.body.useGravity = !appliedCompensation;
                if (supportSurfaceCollider == null || profile.colliders == null)
                    continue;
                foreach (Collider bodyCollider in profile.colliders)
                    if (bodyCollider != null)
                        Physics.IgnoreCollision(bodyCollider,
                            supportSurfaceCollider, false);
            }
        }

        void RestoreStage2Environment()
        {
            if (!_initialized || physicalLab == null)
                return;
            foreach (PhysicalGraspBody profile in physicalLab.physicalBodies ??
                     Array.Empty<PhysicalGraspBody>())
            {
                if (profile == null || profile.body == null)
                    continue;
                profile.body.useGravity = true;
                if (supportSurfaceCollider == null || profile.colliders == null)
                    continue;
                foreach (Collider bodyCollider in profile.colliders)
                    if (bodyCollider != null)
                        Physics.IgnoreCollision(bodyCollider,
                            supportSurfaceCollider, false);
            }
        }

        void ClearActiveGeometry()
        {
            _lastActiveTipPalm = Array.Empty<Vector3>();
            _lastActiveTipBonePalm = Array.Empty<Vector3>();
            _lastActiveHandWorld = Array.Empty<Vector3>();
            _lastActiveAnalyticSurfaceWorld = Array.Empty<Vector3>();
            _lastActiveSurfaceNormalsWorld = Array.Empty<Vector3>();
            _lastActiveColliderSurfaceWorld = Array.Empty<Vector3>();
            _lastActiveSignedDistances = Array.Empty<float>();
            _lastActiveColliderSignedDistances = Array.Empty<float>();
            _lastActiveColliderSurfaceErrors = Array.Empty<float>();
            _lastColliderValidationEvaluated = false;
            _lastColliderValidationValid = false;
            _lastColliderValidationReason = string.Empty;
        }

        void ApplyWrist(Stage stage, float u)
        {
            switch (stage.Action)
            {
                case StageAction.Acquire:
                    if (SurfaceSlide || WidePinch)
                    {
                        ApproachSlide(Target(stage.Shape), stage.FingerMask, u);
                        break;
                    }
                    int alignmentMask = stage.FingerMask;
                    float desiredAcquisitionDepthM =
                        stage.Phase == "fresh_epoch_reacquire"
                            ? -0.007f
                            : SelectedScenario ==
                                  InHandManipulationScenario.GraspModeSwitch ||
                              SelectedScenario ==
                                  InHandManipulationScenario.FingerTransferRegrasp ||
                              SelectedScenario ==
                                  InHandManipulationScenario.FingerGaiting
                                ? -0.0065f
                            : DesiredAcquisitionSignedDistanceM;
                    AlignWristToTarget(stage.Shape, stage.FingerMask,
                        alignmentMask, desiredAcquisitionDepthM, u);
                    break;
                case StageAction.Release:
                    if (_sweptProp) contactDriver.handSamplers[0].handDriver.ResetPadOffsets();
                    // Keep the wrist fixed for the first release sample. During opening,
                    // allow only the existing wrist clearance while still
                    // bound. Lift vertically so the pads clear the surface.
                    var id = Target(stage.Shape).objectId;
                    bool held = contactDriver.host.TryGetGraspOwner(id, out _) ||
                        (executor.TryGetBinding(id, out var bound) && bound.Valid && !bound.Separated);
                    var wrist = _trackedWrist[0];
                    float ceiling = _awayTrackedWrist[0].position.y;
                    if (held) ceiling = Mathf.Min(ceiling, _lockedTrackedWrist.position.y + wristPositionBoundM);
                    if (u > 0f) wrist.position.y = Mathf.MoveTowards(wrist.position.y,
                        Mathf.Max(ceiling, wrist.position.y), MaxAcquisitionCorrectionM);
                    _trackedWrist[0] = wrist;
                    break;
                case StageAction.RecoverySeparation:
                    _trackedWrist[0] = _awayTrackedWrist[0];
                    break;
                case StageAction.WristNegativeControl:
                    _trackedWrist[0] = new Pose(
                        _lockedTrackedWrist.position + stage.WristDeltaM * u,
                        _lockedTrackedWrist.rotation);
                    break;
                case StageAction.TrackingLost:
                    if (_locked)
                        _trackedWrist[0] = _lockedTrackedWrist;
                    break;
                default:
                    if (_locked)
                        _trackedWrist[0] = _lockedTrackedWrist;
                    break;
            }
            _trackedWrist[1] = _awayTrackedWrist[1];
        }

        // Recovery and fault fixtures must also start on the pad surface.
        bool SurfaceSlide => SelectedScenario == InHandManipulationScenario.PresetTrajectoryNegativeControl ||
            SelectedScenario == InHandManipulationScenario.SphereRotation ||
            SelectedScenario == InHandManipulationScenario.SphereTranslation ||
            SelectedScenario == InHandManipulationScenario.SphereTranslationOutward ||
            SelectedScenario == InHandManipulationScenario.TrackingLossRecovery ||
            SelectedScenario == InHandManipulationScenario.SlipDropRecovery ||
            SelectedScenario == InHandManipulationScenario.WristDrivenNegativeControl;

        // Elena's local palm normal with a small roll toward the thumb pad.
        static readonly Vector3 PadDirection = Quaternion.AngleAxis(4f,Vector3.up) * Vector3.left;
        // Extending fingers sweep toward the surface before the first routed
        // motion can be accepted. Reserve clearance within the same contact band.
        // Whole-face audit: a triangle interior can be 0.19 mm closer
        // than the vertex used by the Host. Reserve that chord error as well.
        const float SlideGapM = 0.00027f;
        float _extensionClearance;
        Vector3 _blockedWristTravel;

        bool FitSlideCenter(ElenaSkinContactSampler hand, IReadOnlyList<Vector3> skin,
            IReadOnlyList<int> labels, float radius, out Vector3 center, Vector3? preferred = null)
        {
            center = default;

            // Bias the two-pad bisector toward the future support side.
            // Fit only the two actually requested contacts at acquisition.
            var n = hand.PalmReference.rotation * (WidePinch
                ? new Vector3(-.74874f, .26070f, -.60945f).normalized : PadDirection);
            bool tripod = SelectedScenario == InHandManipulationScenario.SphereRotation;
            Vector3 a = default, b = default, c = default;
            int countA = 0, countB = 0;
            for (int i = 0; i < skin.Count; i++)
            {
                if (labels[i] == 0) { a += skin[i]; countA++; }
                if (labels[i] == 1) { b += skin[i]; countB++; }
            }
            if (countA == 0 || countB == 0) return false;
            Vector3 seed = preferred ?? ((a / countA + b / countB) * 0.5f + n * radius);
            center = seed;
            // The centre of a sphere touching two vertices lies on the
            // perpendicular bisector circle. Re-evaluate both support points
            // on the entire distal patches when the centre changes.
            for (int pass = 0; pass < (tripod ? 14 : 6); pass++)
            {
                float da = float.PositiveInfinity, db = float.PositiveInfinity, dc = float.PositiveInfinity;
                for (int i = 0; i < skin.Count; i++)
                {
                    int f = labels[i];
                    if (f != 0 && f != 1 && !(tripod && f == 2)) continue;
                    float d = (skin[i] - center).sqrMagnitude;
                    if (f == 0 && d < da) { da = d; a = skin[i]; }
                    if (f == 1 && d < db) { db = d; b = skin[i]; }
                    if (f == 2 && d < dc) { dc = d; c = skin[i]; }
                }
                if (tripod)
                {
                    // Intersect the three measured pad spheres. Only the solution
                    // on the palm-facing side can be reached from the approach.
                    Vector3 ab = b - a, ac = c - a;
                    Vector3 cross = Vector3.Cross(ab, ac);
                    if (!float.IsFinite(dc) || cross.sqrMagnitude < 1e-12f) return false;
                    Vector3 offset = (ab.sqrMagnitude * Vector3.Cross(ac, cross) +
                        ac.sqrMagnitude * Vector3.Cross(cross, ab)) / (2f * cross.sqrMagnitude);
                    float height2 = radius * radius - offset.sqrMagnitude;
                    if (height2 <= 0f) return false;
                    Vector3 normal = Vector3.Dot(cross,n) < 0f ? -cross.normalized : cross.normalized;
                    Vector3 fit = a + offset + normal * Mathf.Sqrt(height2);
                    if ((fit - center).sqrMagnitude < 1e-12f) { center = fit; return true; }
                    center = fit;
                    continue;
                }
                Vector3 half = (a - b) * 0.5f, mid = (a + b) * 0.5f;
                float h2 = radius * radius - half.sqrMagnitude;
                if (h2 <= 0 || half.sqrMagnitude < 1e-10f) return false;
                Vector3 dir = Vector3.ProjectOnPlane(seed - mid, half).normalized;
                if (dir.sqrMagnitude < 0.99f) return false;
                Vector3 next = mid + dir * Mathf.Sqrt(h2);
                if ((next - center).sqrMagnitude < 1e-12f) { center = next; return true; }
                center = next;
            }
            return false;
        }

        void ApproachSlide(GraspGeometryTarget target, int fingerMask, float u)
        {
            var hand = contactDriver.handSamplers[0];
            var palm = hand.PalmReference;
            Vector3 error;
            if (u < AcquisitionClearanceFraction)
            {
                var turn = Quaternion.FromToRotation(palm.rotation * PadDirection, Vector3.down);
                var rotation = _trackedWrist[0].rotation;
                _trackedWrist[0].rotation = Quaternion.RotateTowards(rotation, turn * rotation, MaxAcquisitionRotationDeg);
                error = target.transform.position + Vector3.up * (target.sphereRadiusM + 0.32f) - palm.position;
            }
            else
            {
                // Integrate the original free approach separately. Project only
                // the routed wrist back to the non-penetrating pad surface.
                float radius = target.sphereRadiusM;
                if (!hand.TryReadBakedSkin(out var skin, out var labels) ||
                    !FitSlideCenter(hand, skin, labels, radius + DesiredAcquisitionSignedDistanceM, out var free) ||
                    !FitSlideCenter(hand, skin, labels, radius + SlideGapM + _extensionClearance, out var stop))
                {
                    _acquisitionSurfaceReadyFrames = 0;
                    _blockedWristTravel = default;
                    return;
                }
                Vector3 command = _blockedWristTravel + Vector3.ClampMagnitude(
                    (target.transform.position - free - _blockedWristTravel) * AcquisitionCorrectionGain,
                    MaxAcquisitionCorrectionM);
                Vector3 limit = target.transform.position - stop;
                Vector3 push = (stop - free).normalized;
                float excess = Mathf.Max(0f, Vector3.Dot(command - limit, push));
                // During a wide pinch the two free/stop solutions can
                // select different thumb vertices. Follow the clear solution
                // even if their chord points away from the approach normal.
                Vector3 accepted = WidePinch || excess > 0f
                    ? Vector3.ClampMagnitude(limit, MaxAcquisitionCorrectionM) : command;
                _trackedWrist[0].position += accepted;
                bool ok = hand.TrySampleAllClosestSurfaces(target, out var samples);
                UpdateAcquisitionSurfaceReadiness(target, samples, ok, fingerMask);
                _blockedWristTravel = command - accepted;
                return;
            }
            _trackedWrist[0].position += Vector3.ClampMagnitude(error * AcquisitionCorrectionGain, MaxAcquisitionCorrectionM);
        }

        void AlignWristToTarget(GraspGeometryTarget.SurfaceShape shape,
            int contactMask, int alignmentMask, float desiredSignedDistanceM,
            float stageProgress)
        {
            GraspGeometryTarget target = Target(shape);
            ElenaSkinContactSampler sampler = contactDriver.handSamplers[0];
            ElenaSkinContactSampler.SkinSample[] samples;
            bool hasSkin = sampler.TrySampleAllClosestSurfaces(target, out samples);
            var before = _trackedWrist[0];
            Vector3 centroid = Vector3.zero;
            int count = 0;
            for (int finger = 0; finger < 5; finger++)
            {
                if ((alignmentMask & (1 << finger)) == 0)
                    continue;
                if (hasSkin && samples[finger].Valid)
                    centroid += samples[finger].HandSurfaceWorldM;
                else if (sampler.TryGetTipTransform((FingerContactFinger)finger,
                             out Transform tip, out _))
                    centroid += tip.position;
                else
                    continue;
                count++;
            }
            if (count == 0)
                return;
            centroid /= count;
            UpdateAcquisitionSurfaceReadiness(target, samples, hasSkin,
                contactMask);
            // Router/rig output trails replay input by at least one fixed step.
            // Applying the complete observed error again before that response
            // arrives winds the source pose up and makes acquisition diverge.
            // A damped, metre-bounded feedback step converges without bypassing
            // the provider/router/rig path or moving the target.
            // Translate laterally above the target first. The final approach
            // averages actual Elena skin-to-surface corrections instead of
            // driving the hand to the object centre (which is penetration, not
            // admissible contact evidence).
            Vector3 error;
            bool boxTransfer = EdgeTransfer;
            if (stageProgress < AcquisitionClearanceFraction)
            {
                if (GuardedApproach)
                {
                    // On the power-to-pinch path the thumb wraps the front edge.
                    // Seed the wrist from the measured Elena three-pad plane,
                    // then use live skin projections to refine the four contacts.
                    var turn = boxTransfer
                        ? Quaternion.Inverse(sampler.PalmReference.rotation *
                            (alignmentMask == Mask(0, 1)
                                ? Quaternion.LookRotation(new Vector3(.41603f, -.89970f, -.13215f),
                                    new Vector3(.90125f, .38860f, .19166f))
                                : Quaternion.Slerp(
                                    Quaternion.LookRotation(new Vector3(.64027f, -.76086f, -.10553f),
                                        new Vector3(.74433f, .58059f, .32999f)),
                                    Quaternion.LookRotation(new Vector3(.74801f, -.66224f, -.04377f),
                                        new Vector3(.64289f, .70663f, .29557f)),
                                    sampler.handDriver.EdgeExtension)))
                        : Quaternion.FromToRotation(sampler.PalmReference.rotation * PadDirection, Vector3.down);
                    _trackedWrist[0].rotation = Quaternion.RotateTowards(before.rotation,
                        (turn * before.rotation).normalized, MaxAcquisitionRotationDeg).normalized;
                }
                float extent = Mathf.Max(0.01f, target.DimensionsM.magnitude);
                Vector3 probe = target.transform.position +
                                Vector3.up * (extent + AcquisitionClearanceM);
                if (!target.TryProject(probe, out var top))
                    return;
                Vector3 desiredCentroid = top.SurfaceWorldM +
                    top.SurfaceNormalWorld * AcquisitionClearanceM;
                error = desiredCentroid - centroid;
                if (boxTransfer && hasSkin && samples[0].Valid)
                    error.z = target.transform.position.z + target.DimensionsM.z * .5f +
                        SlideGapM - samples[0].HandSurfaceWorldM.z;
            }
            else if (boxTransfer)
            {
                if (!hasSkin || !samples[0].Valid) return;
                // Solve the three top pads and the thumb edge together below.
                error = Vector3.zero;
            }
            else
            {
                if (!hasSkin)
                    return;
                if (!TrySolveAcquisitionTwist(target, samples, alignmentMask,
                    SlideGapM,
                        sampler.PalmReference.position,
                        out Vector3 translationM, out Vector3 rotationRad))
                    return;
                error = translationM;
                // Small coplanar residuals need a final angular correction.
                // Keep the original rate cap and full skin sweep.
                bool nearCap = SelectedScenario == InHandManipulationScenario.CylinderRotationX;
                for (int f = 0; nearCap && f < 3; f++)
                    nearCap = samples[f].Valid && samples[f].Surface.SurfaceNormalWorld.y > .999f &&
                              samples[f].Surface.SignedDistanceM < .002f;
                Vector3 dampedRotation = rotationRad * (nearCap ? .65f : AcquisitionCorrectionGain);
                float rotationDeg = Mathf.Min(MaxAcquisitionRotationDeg,
                    dampedRotation.magnitude * Mathf.Rad2Deg);
                if (rotationDeg > 0.0001f)
                {
                    Quaternion delta = Quaternion.AngleAxis(rotationDeg,
                        dampedRotation.normalized);
                    _trackedWrist[0].rotation =
                        PalmRelativePoseSample.Canonicalize(
                            delta * _trackedWrist[0].rotation);
                }
            }
            // A released dynamic body can retain valid residual velocity. Pure
            // proportional wrist pursuit then settles shallow by roughly
            // velocity * replay-step / gain and never crosses the frozen FSM
            // enter depth. Feed the observed Rigidbody velocity forward through
            // the same routed wrist command; never write the object pose/velocity.
            Rigidbody targetBody = target.GetComponent<Rigidbody>();
            Vector3 velocityFeedForward = targetBody != null &&
                                          Finite(targetBody.velocity)
                ? targetBody.velocity * Time.fixedDeltaTime
                : Vector3.zero;
            Vector3 correction = Vector3.ClampMagnitude(
                error * AcquisitionCorrectionGain + velocityFeedForward,
                MaxAcquisitionCorrectionM);
            if (stageProgress >= AcquisitionClearanceFraction &&
                GuardedApproach)
            {
                // Keep the supporting patch on the finite top face when wrist
                // rotation carries the pads sideways, away from the initial probe.
                Vector3 patch = target.transform.position;
                if (SelectedScenario == InHandManipulationScenario.CylinderRotationY)
                {
                    // Approach on the descending side of the cap so the rolling
                    // contact is closer to the supporting rim on the table.
                    Vector3 radial = Vector3.Cross(Vector3.up, sampler.PalmReference.up);
                    patch += radial.normalized * (target.cylinderRadiusM * .64f);
                }
                else if (SelectedScenario == InHandManipulationScenario.CylinderRotationX)
                {
                    // The palm and the free digits overhang the near rim when
                    // rolling about X. Keep the three pads on the finite cap.
                    var along = Vector3.ProjectOnPlane(sampler.PalmReference.up, Vector3.up).normalized;
                    patch -= target.cylinderRadiusM * (.355f * along + .658f * Vector3.Cross(Vector3.up, along));
                }
                Vector3 lateral = Vector3.ProjectOnPlane(patch - centroid, Vector3.up);
                if (boxTransfer)
                {
                    lateral.z = patch.z + target.DimensionsM.z * .5f + SlideGapM - samples[0].HandSurfaceWorldM.z;
                }
                correction = Vector3.ClampMagnitude(Vector3.up * correction.y +
                    lateral * AcquisitionCorrectionGain, MaxAcquisitionCorrectionM);
            }
            _trackedWrist[0].position += correction;
            if (!GuardedApproach || stageProgress < AcquisitionClearanceFraction) return;
            if (!sampler.TryReadBakedSkin(out var skin, out _))
            {
                _trackedWrist[0] = before;
                _acquisitionSurfaceReadyFrames = 0;
                return;
            }
            var pivot = sampler.PalmReference.position;
            var turnDelta = (_trackedWrist[0].rotation * Quaternion.Inverse(before.rotation)).normalized;
            bool flatBox = SelectedScenario == InHandManipulationScenario.BoxRotation;
            if (boxTransfer || flatBox)
            {
                // Fit the upper face to the measured index, middle and ring
                // pads. The thumb must clear the front edge during descent.
                var labels = sampler.DistalFingerByVertex;
                // A precision pinch has one pad on top. Unloaded digits
                // still participate in the skin sweep, never the plane fit.
                int supportCount = alignmentMask == Mask(0, 1) ? 1 : 3;
                var normal = Vector3.up;
                Span<Vector3> pads = stackalloc Vector3[3];
                Span<float> depths = stackalloc float[3];
                for (int pass = 0; pass < 6; pass++)
                {
                    depths.Fill(float.PositiveInfinity);
                    for (int i = 0; i < skin.Count; i++)
                    {
                        int digit = labels[i];
                        int f = flatBox ? (digit == 3 ? 2 : digit == 2 ? -1 : digit) : digit - 1;
                        if ((uint)f >= supportCount) continue;
                        float d = Vector3.Dot(skin[i], normal);
                        if (d < depths[f]) { pads[f] = skin[i]; depths[f] = d; }
                    }
                    if (supportCount == 1 && Finite(depths[0])) break;
                    if (!Finite(depths[0] + depths[1] + depths[2])) { _trackedWrist[0] = before; return; }
                    Vector3 axis = Vector3.Cross(pads[1] - pads[0], pads[2] - pads[0]).normalized;
                    if (axis.sqrMagnitude < .5f) break;
                    var next = axis.y > 0 ? axis : -axis;
                    if ((next - normal).sqrMagnitude < 1e-12f) break;
                    normal = next;
                }
                turnDelta = Quaternion.RotateTowards(Quaternion.identity,
                    Quaternion.FromToRotation(normal, Vector3.up), MaxAcquisitionRotationDeg).normalized;
                var corner = target.transform.position + target.DimensionsM * .5f;
                float top = float.PositiveInfinity;
                for (int j = 0; j < supportCount; j++)
                    top = Mathf.Min(top, (pivot + turnDelta * (pads[j] - pivot)).y);
                float dy = corner.y + SlideGapM - top;
                float dz = float.NegativeInfinity;
                for (int i = 0; !flatBox && i < skin.Count; i++)
                {
                    if (labels[i] != 0) continue;
                    Vector3 v = pivot + turnDelta * (skin[i] - pivot);
                    float above = Mathf.Max(0f, v.y + dy - corner.y);
                    if (above > SlideGapM) continue;
                    dz = Mathf.Max(dz, corner.z - v.z + Mathf.Sqrt(SlideGapM * SlideGapM - above * above));
                }
                if (!Finite(dz)) dz = correction.z;
                if (flatBox)
                {
                    // The middle pad lies below the plane through the other
                    // three supports. Unload it while still above the surface.
                    float residual = float.NegativeInfinity;
                    Vector3 point = default;
                    for (int i = 0; i < skin.Count; ++i)
                    {
                        if (labels[i] != 2) continue;
                        float depth = top - (pivot + turnDelta * (skin[i] - pivot)).y;
                        if (depth > residual) { residual = depth; point = skin[i]; }
                    }
                    if (residual > .00001f && dy < 0f)
                        sampler.handDriver.AdjustPad(2, point,
                            normal * Mathf.Min(.00075f, residual * .65f));
                    dy *= .6f;
                }
                // Clear the thumb laterally before descent. Clamping a diagonal
                // step can otherwise drive the thumb straight into the rim.
                if (supportCount == 1 || sampler.handDriver.EdgeExtension > 0f)
                {
                    const float roundingMargin = .00001f;
                    dz += roundingMargin;
                    dy = dz > roundingMargin * 2f ? 0f : dy * AcquisitionCorrectionGain;
                }
                correction = Vector3.ClampMagnitude(new Vector3(correction.x, dy, dz), MaxAcquisitionCorrectionM);
                _trackedWrist[0].rotation = (turnDelta * before.rotation).normalized;
                _trackedWrist[0].position = before.position + correction;
            }
            // Evaluate the proposed rigid motion on the entire skin, including
            // the palm and inactive digits. Keep the unconsumed input separate.
            var motion = Matrix4x4.TRS(pivot + correction - turnDelta * pivot, turnDelta, Vector3.one);
            float gap = ElenaSkinContactSampler.MeasurePropClearance(target, skin, motion);
            if (float.IsPositiveInfinity(gap)) return; // outside the sampler's broad phase
            if (!Finite(gap))
            {
                _trackedWrist[0] = before;
                _acquisitionSurfaceReadyFrames = 0;
                return;
            }
            // Leave clearance for coupled palm motion while all pads
            // are still approaching. Fade out as the first pad makes contact.
            float guardGap = SlideGapM;
            if (SelectedScenario == InHandManipulationScenario.CylinderRotationX)
            {
                float nearest = Mathf.Min(samples[0].Surface.SignedDistanceM,
                    Mathf.Min(samples[1].Surface.SignedDistanceM, samples[2].Surface.SignedDistanceM));
                guardGap += Mathf.Clamp((nearest - SlideGapM) * .25f, 0f, .0005f);
            }
            if (gap < guardGap)
            {
                float height = 0f;
                for (int pass = 0; pass < 6 && gap < guardGap; pass++)
                {
                    float step = guardGap - gap + 0.000002f;
                    height += step;
                    motion.m13 += step;
                    gap = ElenaSkinContactSampler.MeasurePropClearance(target, skin, motion);
                }
                if (gap < 0 || !Finite(gap) || height > MaxAcquisitionCorrectionM)
                {
                    _trackedWrist[0] = before;
                    _acquisitionSurfaceReadyFrames = 0;
                    return;
                }
                _trackedWrist[0].position += Vector3.up * height;
            }
            if(!skinGuard.Clear(sampler,skin,target.transform.worldToLocalMatrix*motion,target.shape,target.DimensionsM*.5f)){
                _trackedWrist[0]=before;_acquisitionSurfaceReadyFrames=0;return;
            }
            if (SelectedScenario == InHandManipulationScenario.CylinderRotationX &&
                gap <= guardGap + .00005f && _blockedWristTravel.sqrMagnitude > 0f)
                sampler.handDriver.DistributeBlockedMotion(samples, contactMask, _blockedWristTravel, SlideGapM);
            // Integrate the original negative-depth command in free space only.
            if (TrySolveAcquisitionTwist(target, samples, alignmentMask, desiredSignedDistanceM,
                    pivot, out var free, out _))
                _blockedWristTravel += Vector3.ClampMagnitude((free - _blockedWristTravel) *
                    AcquisitionCorrectionGain, MaxAcquisitionCorrectionM) -
                    (_trackedWrist[0].position - before.position);
        }

        static bool PalmClearOfSphere(GraspGeometryTarget target, Vector3 palm)
        {
            if (target.shape != GraspGeometryTarget.SurfaceShape.Sphere)
                return true;
            return target.TryProject(palm, out var projection) &&
                projection.GeometryValid && projection.SignedDistanceM >= 0f;
        }

        void UpdateAcquisitionSurfaceReadiness(GraspGeometryTarget target,
            ElenaSkinContactSampler.SkinSample[] samples, bool hasSkin,
            int fingerMask)
        {
            bool clear = PalmClearOfSphere(target,
                contactDriver.handSamplers[0].PalmReference.position);
            if (!hasSkin || !clear)
            {
                _acquisitionSurfaceReadyFrames = 0;
                _acquisitionSignedDistances = Array.Empty<float>();
                _acquisitionColliderSignedDistances = Array.Empty<float>();
                _acquisitionGateReason = clear ? "skin_snapshot_unavailable" :
                    "palm_inside_sphere";
                return;
            }
            var analytic = new List<float>();
            var colliderDistances = new List<float>();
            int count = 0;
            for (int finger = 0; finger < 5; finger++)
            {
                if ((fingerMask & (1 << finger)) == 0)
                    continue;
                count++;
                ElenaSkinContactSampler.SkinSample sample = samples[finger];
                analytic.Add(sample.Surface.SignedDistanceM);
                if (!sample.Valid || !sample.Surface.GeometryValid ||
                    (sample.Surface.SignedDistanceM < 0f || sample.Surface.SignedDistanceM > SlideGapM + _extensionClearance + 0.00005f ||
                           !target.TryProject(sample.HandSurfaceWorldM + _blockedWristTravel, out var unbounded) ||
                    !unbounded.GeometryValid || unbounded.SignedDistanceM > AcquisitionEnterDistanceM))
                {
                    _acquisitionSurfaceReadyFrames = 0;
                    _acquisitionSignedDistances = analytic.ToArray();
                    _acquisitionColliderSignedDistances =
                        colliderDistances.ToArray();
                    _acquisitionGateReason = "analytic_enter_band";
                    return;
                }
                if (!TryMeasureColliderSurface(target, sample, out _,
                        out float colliderSigned, out _, out string colliderReason))
                {
                    colliderDistances.Add(colliderSigned);
                    _acquisitionSurfaceReadyFrames = 0;
                    _acquisitionSignedDistances = analytic.ToArray();
                    _acquisitionColliderSignedDistances =
                        colliderDistances.ToArray();
                    _acquisitionGateReason = colliderReason;
                    return;
                }
                colliderDistances.Add(colliderSigned);
                if (
                    colliderSigned > contactDistanceLimitM ||
                    colliderSigned < -maxContactPenetrationM)
                {
                    _acquisitionSurfaceReadyFrames = 0;
                    _acquisitionSignedDistances = analytic.ToArray();
                    _acquisitionColliderSignedDistances =
                        colliderDistances.ToArray();
                    _acquisitionGateReason = "collider_enter_band";
                    return;
                }
            }
            _acquisitionSignedDistances = analytic.ToArray();
            _acquisitionColliderSignedDistances = colliderDistances.ToArray();
            _acquisitionSurfaceReadyFrames = count > 0
                ? Mathf.Min(AcquisitionReadyFrames,
                    _acquisitionSurfaceReadyFrames + 1)
                : 0;
            _acquisitionGateReason = count > 0 ? string.Empty : "empty_mask";
        }

        static bool TrySolveAcquisitionTwist(GraspGeometryTarget target,
            ElenaSkinContactSampler.SkinSample[] samples, int fingerMask,
            float desiredSignedDistanceM,
            Vector3 pivotWorld, out Vector3 translationM,
            out Vector3 rotationRad)
        {
            translationM = Vector3.zero;
            rotationRad = Vector3.zero;
            // Six normal equations, with the right-hand side in the last
            // column. Never share scratch state between hands or physics steps.
            Span<double> augmented = stackalloc double[6 * 7];
            augmented.Clear();
            Span<double> row = stackalloc double[6];
            int count = 0;
            for (int finger = 0; finger < 5; finger++)
            {
                if ((fingerMask & (1 << finger)) == 0 ||
                    !samples[finger].Valid ||
                    !samples[finger].Surface.GeometryValid)
                    continue;
                Vector3 n = samples[finger].Surface.SurfaceNormalWorld.normalized;
                Vector3 lever = samples[finger].HandSurfaceWorldM - pivotWorld;
                Vector3 rotationJacobian = Vector3.Cross(lever, n);
                row[0] = n.x;
                row[1] = n.y;
                row[2] = n.z;
                row[3] = rotationJacobian.x;
                row[4] = rotationJacobian.y;
                row[5] = rotationJacobian.z;
                double residual = desiredSignedDistanceM -
                                  samples[finger].Surface.SignedDistanceM;
                for (int i = 0; i < 6; i++)
                {
                    augmented[i * 7 + 6] += row[i] * residual;
                    for (int j = 0; j < 6; j++)
                        augmented[i * 7 + j] += row[i] * row[j];
                }
                count++;
            }
            if (count == 0)
                return false;

            // Finger contacts alone leave the wrist orientation underdetermined.
            // When the pivot approaches the sphere, include the outward normal
            // in the same least-squares fit. Rotation has zero lever at the pivot.
            const float palmClearanceM = 0.018f;
            if (target.shape == GraspGeometryTarget.SurfaceShape.Sphere &&
                target.TryProject(pivotWorld, out var palm) && palm.GeometryValid &&
                palm.SignedDistanceM < palmClearanceM)
            {
                Vector3 n = palm.SurfaceNormalWorld.normalized;
                for (int i = 0; i < 3; i++)
                {
                    augmented[i * 7 + 6] += n[i] * (palmClearanceM - palm.SignedDistanceM);
                    for (int j = 0; j < 3; j++)
                        augmented[i * 7 + j] += n[i] * n[j];
                }
            }

            // Translation and wrist rotation have different units. Damping the
            // rotational block more strongly keeps the solution conservative,
            // while still allowing the Box four-finger plane to fit within the
            // 8 mm surface band when translation alone is underdetermined.
            for (int i = 0; i < 3; i++) augmented[i * 7 + i] += 1e-5;
            for (int i = 3; i < 6; i++) augmented[i * 7 + i] += 5e-4;
            if (!TrySolveLinear6(augmented))
                return false;
            translationM = new Vector3((float)augmented[6], (float)augmented[13],
                (float)augmented[20]);
            rotationRad = new Vector3((float)augmented[27], (float)augmented[34],
                (float)augmented[41]);
            return Finite(translationM) && Finite(rotationRad);
        }

        static bool TrySolveLinear6(Span<double> augmented)
        {
            const int size = 6;
            for (int pivot = 0; pivot < size; pivot++)
            {
                int best = pivot;
                for (int row = pivot + 1; row < size; row++)
                    if (Math.Abs(augmented[row * 7 + pivot]) >
                        Math.Abs(augmented[best * 7 + pivot]))
                        best = row;
                if (Math.Abs(augmented[best * 7 + pivot]) < 1e-12)
                    return false;
                if (best != pivot)
                    for (int column = pivot; column <= size; column++)
                    {
                        double swap = augmented[pivot * 7 + column];
                        augmented[pivot * 7 + column] = augmented[best * 7 + column];
                        augmented[best * 7 + column] = swap;
                    }
                double divisor = augmented[pivot * 7 + pivot];
                for (int column = pivot; column <= size; column++)
                    augmented[pivot * 7 + column] /= divisor;
                for (int row = 0; row < size; row++)
                {
                    if (row == pivot) continue;
                    double factor = augmented[row * 7 + pivot];
                    for (int column = pivot; column <= size; column++)
                        augmented[row * 7 + column] -=
                            factor * augmented[pivot * 7 + column];
                }
            }
            for (int i = 0; i < size; i++)
                if (!double.IsFinite(augmented[i * 7 + 6])) return false;
            return true;
        }

        // Called only after TryBuildCurrentConstellation validates the active set.
        float TipRadius()
        {
            Vector3 centroid = Vector3.zero;
            foreach (Vector3 tip in _lastActiveTipBonePalm)
                centroid += tip;
            return centroid.magnitude / _lastActiveTipBonePalm.Length;
        }

        bool _transferSampleValid;
        void ProcessFingerTarget(Stage stage, GraspGeometryTarget target,
            PhysicalGraspBody body, GraspObservationIdentity identity,
            Pose palmPose, double timestampS, PhysicalGraspBindingSnapshot binding)
        {
            if (!PalmClearOfSphere(target, palmPose.position))
            {
                _lastTargetAccepted = _lastTargetClamped = false;
                _lastTargetRefusal = "palm_inside_sphere";
                ClearActiveGeometry();
                return;
            }
            if (!TryBuildCurrentConstellation(stage, target, identity, palmPose,
                    out InHandConstellation current, out Vector3[] palmPoints,
                    out string reason))
            {
                _lastTargetAccepted = _lastTargetClamped = false;
                _lastTargetRefusal = reason;
                _lastActiveTipPalm = palmPoints ?? Array.Empty<Vector3>();
                return;
            }

            _lastActiveTipPalm = palmPoints;
            _lastActiveMask = (int)current.FingerMask;
            if(stage.Action==StageAction.ContactSetRebase){
                _transferSampleValid=true;
                _contactSetReadyFrames=Mathf.Min(2,_contactSetReadyFrames+1);
                if(_contactSetReadyFrames<2){
                    _lastTargetAccepted=_lastTargetClamped=false;
                    // Until two consecutive observations agree, the stable set
                    // still mismatches. Preserve the raw mask and dwell in the trace.
                    _lastTargetRefusal = "contact_set_mismatch";
                    return;
                }
            }
            Pose actualObjectPalm = ObjectInPalm(palmPose, body.body);
            if (!_referenceValid)
            {
                if (!executor.TryRebaseAuthorizedPalmRelativeTarget(
                        target.objectId, identity, palmPose, timestampS,
                        out PhysicalGraspRefusal rebaseRefusal))
                {
                    _lastTargetAccepted = _lastTargetClamped = false;
                    _lastTargetRefusal = "reference_rebase:" + rebaseRefusal;
                    return;
                }
                _referenceConstellation = current;
                _referenceTipRadius = TipRadius();
                if (SurfaceCylinder || SelectedScenario == InHandManipulationScenario.BoxRotation)
                {
                    _referencePadBones = TipBoneCentroid();
                    _referenceRotationTips = _lastActiveTipBonePalm;
                }
                _referenceObjectPalm = actualObjectPalm;
                _referenceValid = true;
                Array.Copy(contactDriver.handSamplers[0].handDriver.LastControls,
                    _referenceControls, 20);
                if (!_initialObjectPalmValid)
                {
                    _initialObjectPalm = actualObjectPalm;
                    _initialObjectPalmValid = true;
                }
                _lastRequestedTarget = actualObjectPalm;
                _lastTargetAccepted = false;
                _lastTargetClamped = false;
                _lastTargetRefusal = "reference_captured";
                return;
            }

            // Reference and contact-set rebase both capture one immutable
            // baseline. Re-submitting later samples as manipulation moves the
            // object while a finger is entering/leaving and can itself break
            // the contact set being measured. Actual translation/rotation has
            // dedicated manipulation stages below.
            if (stage.Action == StageAction.Reference ||
                stage.Action == StageAction.ContactSetRebase)
            {
                _lastTargetAccepted = false;
                _lastTargetClamped = false;
                _lastTargetRefusal = stage.Action == StageAction.Reference
                    ? "reference_held"
                    : "contact_set_rebase_held";
                return;
            }

            // Do not move the physical target with a sub-threshold routed
            // sample that the evidence contract will reject on the same frame.
            // Keeping the existing 0.05 routed-control threshold on both sides
            // prevents excluded warm-up motion from breaking the contact set.
            if ((stage.Action == StageAction.ManipulateRotation ||
                 stage.Shape == GraspGeometryTarget.SurfaceShape.Sphere) &&
                ControlDelta(contactDriver.handSamplers[0].handDriver.LastControls,
                    _referenceControls) < 0.05f)
            {
                _lastTargetAccepted = false;
                _lastTargetClamped = false;
                _lastTargetRefusal = "insufficient_finger_actuation";
                return;
            }

            bool includeRotation = stage.Action == StageAction.ManipulateRotation;
            if (!InHandManipulationMath.TrySolvePalmRelativeTarget(
                    _referenceConstellation, current, _referenceObjectPalm,
                    includeRotation, out Pose requested, out reason))
            {
                _lastTargetAccepted = _lastTargetClamped = false;
                _lastTargetRefusal = reason;
                return;
            }

            const float maxPinchSlideMps = 0.015f;
            float maxSlide = maxPinchSlideMps * replaySourceStepS;
            if (SurfaceSlide)
            {
                var hand = contactDriver.handSamplers[0];
                if (!hand.TryReadAcceptedSkin(identity.Epoch,identity.Revision,out var skin) ||
                    !FitSlideCenter(hand, skin, hand.DistalFingerByVertex, target.sphereRadiusM + SlideGapM, out var goal))
                {
                    _lastTargetAccepted = _lastTargetClamped = false;
                    _lastTargetRefusal = "pad_fit_failed";
                    return;
                }
                // Keep the original speed budget. Spend it on maintaining the
                // measured gap first, then use the remaining tangential travel.
                Vector3 step = goal - body.body.position;
                if (step.sqrMagnitude > maxSlide * maxSlide)
                {
                    Vector3 normal = -(_lastActiveSurfaceNormalsWorld[0] + _lastActiveSurfaceNormalsWorld[1]).normalized;
                    float closest = Mathf.Min(_lastActiveSignedDistances[0], _lastActiveSignedDistances[1]);
                    // A tripod can lose the far pad if the two-pad reserve is
                    // applied on top of the spherical fit. Include all normals.
                    bool tripod = _lastActiveSignedDistances.Length == 3;
                    if (tripod)
                    {
                        normal = -(_lastActiveSurfaceNormalsWorld[0] + _lastActiveSurfaceNormalsWorld[1] +
                            _lastActiveSurfaceNormalsWorld[2]).normalized;
                        closest = Mathf.Min(closest, _lastActiveSignedDistances[2]);
                    }
                    // Centre the three measured gaps within the existing 1 mm
                    // contact band. The closest pad retains a positive mesh margin.
                    float desiredGap = SlideGapM + 0.00008f;
                    if (tripod)
                    {
                        int near = 0, far = 0;
                        for (int i = 1; i < 3; ++i)
                        {
                            if (_lastActiveSignedDistances[i] < _lastActiveSignedDistances[near]) near = i;
                            if (_lastActiveSignedDistances[i] > _lastActiveSignedDistances[far]) far = i;
                        }
                        float spread = _lastActiveSignedDistances[far] - closest;
                        desiredGap = Mathf.Clamp((.001f - spread) * .5f, .00017f, SlideGapM);
                        if (spread > .0002f)
                        {
                            // The derivative of a pad gap with respect to sphere
                            // translation is minus its outward normal. Use the
                            // worst pair to recover contact within the slide budget.
                            normal = -_lastActiveSurfaceNormalsWorld[near];
                            Vector3 towardFar = Vector3.ProjectOnPlane(
                                _lastActiveSurfaceNormalsWorld[far], normal).normalized;
                            Vector3 travel = Vector3.ProjectOnPlane(step, normal);
                            if (Vector3.Dot(towardFar, travel) > 0f)
                            {
                                float weight = .5f * Mathf.InverseLerp(.0002f, .0004f, spread);
                                step = Vector3.Lerp(travel.normalized, towardFar, weight).normalized *
                                    travel.magnitude;
                            }
                        }
                    }
                    float radial = Mathf.Clamp(desiredGap - closest, -maxSlide, maxSlide);
                    float tangent = Mathf.Sqrt(Mathf.Max(0f, maxSlide * maxSlide - radial * radial));
                    step = normal * radial + Vector3.ClampMagnitude(Vector3.ProjectOnPlane(step, normal), tangent);
                }
                requested.position = actualObjectPalm.position + Quaternion.Inverse(palmPose.rotation) * step;
                if (stage.Action == StageAction.Settle && SelectedScenario == InHandManipulationScenario.SphereRotation)
                    requested.rotation = binding.PalmRelativeRotationXyzw;
            }
            else if (SurfaceCylinder && !includeRotation)
            {
                // The closest skin vertex can change under rolling contact.
                // Transport along the cap using the same material landmarks
                // every frame, after the skin/collider checks on all pads.
                var normal = Quaternion.Inverse(palmPose.rotation) * target.transform.up;
                var tangent = Vector3.ProjectOnPlane(TipBoneCentroid() - _referencePadBones, normal);
                requested.position = _referenceObjectPalm.position + tangent;
            }
            else if (!includeRotation && stage.Shape == GraspGeometryTarget.SurfaceShape.Sphere)
            {
                Vector3 radial = _referenceObjectPalm.position.normalized;
                float travel = TipRadius() - _referenceTipRadius;
                Vector3 skinTravel = requested.position - _referenceObjectPalm.position;
                if (Vector3.Dot(radial, skinTravel) * travel < 0f)
                    requested.position = _referenceObjectPalm.position + radial * travel;
                // Bound the response to a change of nearest skin sample.
                requested.position = Vector3.MoveTowards(actualObjectPalm.position,
                    requested.position, maxSlide);
            }
            // Pure roll of a sphere has no translational lever arm at the
            // pad centroid. Keep its original centre as the compliant target.
            // The measured tripod still supplies the complete angular delta.
            if (!SurfaceSlide && includeRotation && stage.Shape == GraspGeometryTarget.SurfaceShape.Sphere)
                requested.position = _referenceObjectPalm.position;
            if (includeRotation && SelectedScenario == InHandManipulationScenario.BoxRotation)
            {
                // All four pads bear on the same supported top face. Fit the
                // in-plane rigid motion from material landmarks so a change
                // of closest vertex cannot lever the box through the fingers.
                Vector3 up = Quaternion.Inverse(palmPose.rotation) * target.transform.up;
                Quaternion turn = Quaternion.AngleAxis(SignedTipTurn(up), up);
                requested.rotation = PalmRelativePoseSample.Canonicalize(turn * _referenceObjectPalm.rotation);
                Vector3 centre = TipBoneCentroid() + turn * (_referenceObjectPalm.position - _referencePadBones);
                requested.position = _referenceObjectPalm.position +
                    Vector3.ProjectOnPlane(centre - _referenceObjectPalm.position, up);
            }
            if (includeRotation && TryGetPalmRotationAxisConstraint(
                    SelectedScenario, out Vector3 constrainedAxis))
            {
                float turnDeg=SignedTipTurn(constrainedAxis);
                requested.rotation = PalmRelativePoseSample.Canonicalize(
                    Quaternion.AngleAxis(turnDeg, constrainedAxis) *
                    _referenceObjectPalm.rotation);
                // Both axes use the actual pad arc and the finite cylinder.
                if (SurfaceCylinder)
                {
                    Quaternion turn = requested.rotation *
                        Quaternion.Inverse(_referenceObjectPalm.rotation);
                    requested.position = current.CentroidPalmM + turn *
                        (_referenceObjectPalm.position - _referenceConstellation.CentroidPalmM);
                    // Tilting about the centroid can bury the leading pad.
                    // Leave normal clearance at the nearest measured vertex.
                    if (!contactDriver.handSamplers[0].TryReadAcceptedSkin(identity.Epoch,identity.Revision,out var vertices))
                    {
                        _lastTargetAccepted = _lastTargetClamped = false;
                        _lastTargetRefusal = "missing_skin";
                        return;
                    }
                    // Search the bounded arc for a simultaneous fit between the pads
                    // and the table. Never lift the object into the skin to fix one gap.
                    float low=0, high=1;
                    Pose best=actualObjectPalm;
                    var world=target.transform.localToWorldMatrix;
                    for(int i=0;i<8;i++)
                    {
                        float fraction=i==0 ? 1f : (low+high)*.5f;
                        var rotation=Quaternion.Slerp(actualObjectPalm.rotation,requested.rotation,fraction);
                        var center=palmPose.position + palmPose.rotation *
                            Vector3.Lerp(actualObjectPalm.position,requested.position,fraction);
                        var orientation=palmPose.rotation*rotation;
                        var axis=orientation*Vector3.up;
                        float extent=Mathf.Abs(axis.y)*target.cylinderHeightM*.5f+
                            target.cylinderRadiusM*Vector3.ProjectOnPlane(axis,Vector3.up).magnitude;
                        if(supportSurfaceCollider)
                            center.y=Mathf.Max(center.y,supportSurfaceCollider.bounds.max.y+extent+.00005f);
                        var proposed=Matrix4x4.TRS(center,orientation,Vector3.one);
                        float clearance=ElenaSkinContactSampler.MeasurePropClearance(target,vertices,
                            world*proposed.inverse);
                        if (!Finite(clearance))
                        {
                            _lastTargetAccepted = _lastTargetClamped = false;
                            _lastTargetRefusal = "invalid_clearance";
                            return;
                        }
                        if (clearance < .00017f || !skinGuard.Clear(contactDriver.handSamplers[0],vertices,proposed.inverse,target.shape,target.DimensionsM*.5f))
                        {
                            high=fraction;
                            continue;
                        }
                        best=new Pose(Quaternion.Inverse(palmPose.rotation)*(center-palmPose.position),rotation);
                        low=fraction;
                        if(i==0)break;
                    }
                    if(low==0){_lastTargetAccepted=_lastTargetClamped=false;_lastTargetRefusal="no_clear_arc";return;}
                    requested=best;
                }
            }

            var worldGoal=Matrix4x4.TRS(palmPose.position+palmPose.rotation*requested.position,
                palmPose.rotation*requested.rotation,Vector3.one);
            var guardHand=contactDriver.handSamplers[0];
            if(!guardHand.TryReadAcceptedSkin(identity.Epoch,identity.Revision,out var check) ||
                !skinGuard.Clear(guardHand,check,worldGoal.inverse,target.shape,target.DimensionsM*.5f)){
                _lastTargetAccepted=_lastTargetClamped=false;_lastTargetRefusal="proposed_skin_intersection";return;
            }
            _lastRequestedTarget = requested;
            _lastTargetAccepted = executor.TryUpdateAuthorizedPalmRelativeTarget(
                target.objectId, identity, palmPose, requested, timestampS,
                out PhysicalGraspRefusal refusal, out _lastTargetClamped);
            _lastTargetRefusal = _lastTargetAccepted ? string.Empty : refusal.ToString();
        }

        bool TryBuildCurrentConstellation(Stage stage, GraspGeometryTarget target,
            GraspObservationIdentity identity, Pose palmPose,
            out InHandConstellation constellation, out Vector3[] palmPoints,
            out string reason)
        {
            constellation = default;
            palmPoints = Array.Empty<Vector3>();
            reason = string.Empty;
            ClearActiveGeometry();
            _lastActiveMask = ActiveMaskFor(target.objectId);
            if (_lastActiveMask != stage.FingerMask)
            {
                reason = "contact_set_mismatch";
                return false;
            }

            ElenaSkinContactSampler sampler = contactDriver.handSamplers[0];
            var tipBoneLocals = new List<Vector3>();
            for (int finger = 0; finger < 5; finger++)
            {
                if ((stage.FingerMask & (1 << finger)) == 0)
                    continue;
                if (!sampler.TryGetTipTransform((FingerContactFinger)finger,
                        out Transform tipBone, out _))
                {
                    reason = "missing_elena_tip_bone:" +
                             ((FingerContactFinger)finger);
                    return false;
                }
                if (!InHandManipulationMath.TryWorldToPalmPoint(palmPose,
                        tipBone.position, out Vector3 tipBoneLocal, out reason))
                    return false;
                tipBoneLocals.Add(tipBoneLocal);
            }
            _lastActiveTipBonePalm = tipBoneLocals.ToArray();
            ElenaSkinContactSampler.SkinSample[] samples;
            bool sampled = sampler.TrySampleObjectClearance(target, identity.Epoch, identity.Revision,
                    out samples, out _, out _, out _);
            if (!sampled)
            {
                reason = "elena_skin_snapshot_unavailable";
                return false;
            }

            var points = new List<InHandFingerPoint>();
            var locals = new List<Vector3>();
            var handWorld = new List<Vector3>();
            var analyticWorld = new List<Vector3>();
            var surfaceNormals = new List<Vector3>();
            var colliderWorld = new List<Vector3>();
            var signedDistances = new List<float>();
            var colliderSignedDistances = new List<float>();
            var colliderSurfaceErrors = new List<float>();
            for (int finger = 0; finger < 5; finger++)
            {
                if ((stage.FingerMask & (1 << finger)) == 0)
                    continue;
                ElenaSkinContactSampler.SkinSample sample = samples[finger];
                signedDistances.Add(sample.Surface.SignedDistanceM);
                if (!sample.Valid || !sample.Surface.GeometryValid ||
                    !Finite(sample.Surface.SignedDistanceM) ||
                    sample.Surface.SignedDistanceM > contactDistanceLimitM ||
                    sample.Surface.SignedDistanceM < -maxContactPenetrationM)
                {
                    StoreActiveGeometry(locals, handWorld, analyticWorld,
                        surfaceNormals, colliderWorld, signedDistances,
                        colliderSignedDistances, colliderSurfaceErrors, false,
                        false, "analytic_surface_gate_failed");
                    palmPoints = locals.ToArray();
                    reason = "finger_surface_gate_failed:" +
                             ((FingerContactFinger)finger);
                    return false;
                }
                handWorld.Add(sample.HandSurfaceWorldM);
                analyticWorld.Add(sample.Surface.SurfaceWorldM);
                surfaceNormals.Add(sample.Surface.SurfaceNormalWorld);
                if (!TryMeasureColliderSurface(target, sample,
                        out Vector3 colliderSurface,
                        out float colliderSignedDistance,
                        out float colliderSurfaceError,
                        out string colliderReason))
                {
                    colliderWorld.Add(colliderSurface);
                    colliderSignedDistances.Add(colliderSignedDistance);
                    colliderSurfaceErrors.Add(colliderSurfaceError);
                    StoreActiveGeometry(locals, handWorld, analyticWorld,
                        surfaceNormals, colliderWorld, signedDistances,
                        colliderSignedDistances, colliderSurfaceErrors, true,
                        false, colliderReason);
                    palmPoints = locals.ToArray();
                    reason = "finger_collider_gate_failed:" +
                             ((FingerContactFinger)finger) + ":" +
                             colliderReason;
                    return false;
                }
                colliderWorld.Add(colliderSurface);
                colliderSignedDistances.Add(colliderSignedDistance);
                colliderSurfaceErrors.Add(colliderSurfaceError);
                points.Add(new InHandFingerPoint((FingerContactFinger)finger,
                    sample.HandSurfaceWorldM));
                if (!InHandManipulationMath.TryWorldToPalmPoint(palmPose,
                        sample.HandSurfaceWorldM, out Vector3 local, out reason))
                {
                    StoreActiveGeometry(locals, handWorld, analyticWorld,
                        surfaceNormals, colliderWorld, signedDistances,
                        colliderSignedDistances, colliderSurfaceErrors, true,
                        false, reason);
                    palmPoints = locals.ToArray();
                    return false;
                }
                locals.Add(local);
            }
            StoreActiveGeometry(locals, handWorld, analyticWorld,
                surfaceNormals, colliderWorld, signedDistances,
                colliderSignedDistances, colliderSurfaceErrors, true, true,
                string.Empty);
            palmPoints = locals.ToArray();
            bool requireRotation = stage.Action == StageAction.ManipulateRotation ||
                                   stage.RequireRotationBasis;
            return InHandManipulationMath.TryBuildConstellation(palmPose, points,
                requireRotation, out constellation, out reason);
        }

        void StoreActiveGeometry(List<Vector3> locals, List<Vector3> handWorld,
            List<Vector3> analyticWorld, List<Vector3> surfaceNormals,
            List<Vector3> colliderWorld, List<float> signedDistances,
            List<float> colliderSignedDistances, List<float> colliderSurfaceErrors,
            bool colliderEvaluated, bool colliderValid, string colliderReason)
        {
            _lastActiveTipPalm = locals.ToArray();
            _lastActiveHandWorld = handWorld.ToArray();
            _lastActiveAnalyticSurfaceWorld = analyticWorld.ToArray();
            _lastActiveSurfaceNormalsWorld = surfaceNormals.ToArray();
            _lastActiveColliderSurfaceWorld = colliderWorld.ToArray();
            _lastActiveSignedDistances = signedDistances.ToArray();
            _lastActiveColliderSignedDistances = colliderSignedDistances.ToArray();
            _lastActiveColliderSurfaceErrors = colliderSurfaceErrors.ToArray();
            _lastColliderValidationEvaluated = colliderEvaluated;
            _lastColliderValidationValid = colliderValid;
            _lastColliderValidationReason = colliderReason ?? string.Empty;
        }

        bool TryMeasureColliderSurface(GraspGeometryTarget target,
            ElenaSkinContactSampler.SkinSample sample,
            out Vector3 colliderSurfaceWorld, out float colliderSignedDistanceM,
            out float analyticColliderSurfaceErrorM, out string reason)
        {
            colliderSurfaceWorld = Vector3.zero;
            colliderSignedDistanceM = float.NaN;
            analyticColliderSurfaceErrorM = float.NaN;
            reason = string.Empty;
            Collider collider = target != null ? target.sceneCollider : null;
            if (collider == null || !collider.enabled ||
                !collider.gameObject.activeInHierarchy)
            {
                reason = "missing_active_scene_collider";
                return false;
            }

            Vector3 normal = sample.Surface.SurfaceNormalWorld.normalized;
            float probeDistance = Mathf.Max(colliderProbeDistanceM,
                collider.bounds.extents.magnitude + 0.02f);
            Vector3 probe = sample.Surface.SurfaceWorldM +
                            normal * probeDistance;
            colliderSurfaceWorld = collider.ClosestPoint(probe);
            if (!Finite(colliderSurfaceWorld) ||
                Vector3.Distance(colliderSurfaceWorld, probe) <= 0.000001f)
            {
                reason = "collider_closest_point_unavailable";
                return false;
            }

            analyticColliderSurfaceErrorM = Vector3.Distance(
                sample.Surface.SurfaceWorldM, colliderSurfaceWorld);
            colliderSignedDistanceM = Vector3.Dot(
                sample.HandSurfaceWorldM - colliderSurfaceWorld, normal);
            if (!Finite(analyticColliderSurfaceErrorM) ||
                !Finite(colliderSignedDistanceM))
            {
                reason = "non_finite_collider_measurement";
                return false;
            }
            if (analyticColliderSurfaceErrorM > colliderSurfaceToleranceM)
            {
                reason = "analytic_collider_surface_mismatch";
                return false;
            }
            if (Mathf.Abs(colliderSignedDistanceM -
                    sample.Surface.SignedDistanceM) > colliderSurfaceToleranceM)
            {
                reason = "analytic_collider_distance_mismatch";
                return false;
            }
            if (colliderSignedDistanceM > contactDistanceLimitM ||
                colliderSignedDistanceM < -maxContactPenetrationM)
            {
                reason = "collider_surface_gate_failed";
                return false;
            }
            return true;
        }

        int ActiveMaskFor(int objectId)
        {
            int mask = 0;
            foreach (FingerContactEvent value in contactDriver.LastContactEvents)
            {
                if (value.Hand != FingerContactHand.Left || value.ObjectId != objectId)
                    continue;
                if (value.Type == FingerContactEventType.Down ||
                    value.Type == FingerContactEventType.Held ||
                    value.Type == FingerContactEventType.Contact)
                    mask |= 1 << (int)value.Finger;
            }
            return mask;
        }

        void Record(Stage stage, GraspGeometryTarget target, PhysicalGraspBody profile,
            bool hasObservation, GraspObservationIdentity identity, Pose palmPose,
            double timestampS, string anchorRefusal,
            ExecutorStepOutcome executorOutcome, bool targetRequestAccepted,
            bool targetRequestPreviewClamped, float passiveContactImpulseNs)
        {
            bool hasBinding = executor.TryGetBinding(target.objectId,
                out PhysicalGraspBindingSnapshot binding);
            bool hasOwner = contactDriver.host.TryGetGraspOwner(target.objectId,
                out FingerContactHand owner);
            Pose actualPalm = hasObservation
                ? ObjectInPalm(palmPose, profile.body) : Pose.identity;
            float[] controls = (float[])contactDriver.handSamplers[0]
                .handDriver.LastControls.Clone();
            float controlDelta = ControlDelta(controls, _referenceControls);
            float wristTranslation = _locked && hasObservation
                ? Vector3.Distance(_lockedPalm.position, palmPose.position) : 0f;
            float wristRotationDeg = _locked && hasObservation
                ? Quaternion.Angle(_lockedPalm.rotation, palmPose.rotation) : 0f;
            bool wristWithin = hasObservation && (!_locked ||
                wristTranslation <= wristPositionBoundM &&
                wristRotationDeg <= wristRotationBoundDeg);
            bool geometryEvaluated = _lastActiveSignedDistances.Length > 0;
            bool geometryValid = geometryEvaluated &&
                _lastActiveMask == stage.FingerMask &&
                skinClear && _lastActiveSignedDistances.All(d => d >= 0f) &&
                _lastColliderValidationEvaluated &&
                _lastColliderValidationValid &&
                _lastActiveSignedDistances.Length ==
                    _lastActiveColliderSignedDistances.Length &&
                _lastActiveSignedDistances.Length ==
                    _lastActiveColliderSurfaceErrors.Length &&
                _lastActiveSignedDistances.All(value => Finite(value) &&
                    value <= contactDistanceLimitM &&
                    value >= -maxContactPenetrationM) &&
                _lastActiveColliderSignedDistances.All(value => Finite(value) &&
                    value <= contactDistanceLimitM &&
                    value >= -maxContactPenetrationM) &&
                _lastActiveColliderSurfaceErrors.All(value => Finite(value) &&
                    value <= colliderSurfaceToleranceM);
            bool countableAction = stage.Action == StageAction.ManipulateTranslation ||
                                   stage.Action == StageAction.ManipulateRotation;
            bool counted = countableAction && _lastTargetAccepted && _referenceValid && hasBinding && binding.Valid &&
                hasOwner && owner == FingerContactHand.Left && wristWithin &&
                controlDelta >= 0.05f && geometryValid &&
                PalmClearOfSphere(target, palmPose.position);
            string exclusion = counted ? string.Empty : hasObservation && !skinClear ? "skin_intersection_or_missing_mesh" : ExclusionReason(stage,
                hasObservation, hasBinding, hasOwner, owner, wristWithin,
                controlDelta, anchorRefusal);
            Pose desired = hasBinding
                ? new Pose(binding.PalmRelativePositionM,
                    binding.PalmRelativeRotationXyzw) : Pose.identity;
            Transform orientationMarker =
                target.transform.Find("OrientationMarker");
            bool hasMarker = orientationMarker != null;
            Pose initial = _initialObjectPalmValid ? _initialObjectPalm : actualPalm;
            bool sampleValid = hasObservation && Finite(palmPose.position) &&
                Finite(palmPose.rotation) && Finite(profile.body.position) &&
                Finite(profile.body.rotation);
            bool authorizationEvaluated = hasObservation;
            bool authorizationValid = hasObservation &&
                string.IsNullOrEmpty(anchorRefusal);
            bool axisConstraintEnabled = TryGetPalmRotationAxisConstraint(
                SelectedScenario, out Vector3 axisConstraint);

            var row = new TraceRecord
            {
                schema_version = SchemaVersion,
                scenario_id = SelectedScenario.ToString(),
                trajectory_id = SelectedScenario.ToString(),
                phase = stage.Phase,
                stage_index = _stageIndex,
                stage_repeat = _stageRepeat,
                fixed_step_index = ++_fixedStepIndex,
                sample_id = "IH-" + (++_sampleSequence).ToString("D6",
                    CultureInfo.InvariantCulture),
                source_type = SourceType,
                physics_source = PhysicsSource,
                gravity_compensated = appliedCompensation,
                whole_skin_clear = skinClear,
                gravity_supported_sample = counted && !appliedCompensation && profile.body.useGravity && supportSurfaceCollider && !IgnoreReplayTable,
                support_collision_ignored = supportSurfaceCollider != null && IgnoreReplayTable,
                coordinate_frame = "WORLD_AND_RIGID_PALM_LOCAL",
                length_unit = "m",
                angle_unit = "rad",
                time_unit = "s",
                source_timestamp_s = hasObservation ? timestampS : _sourceTimestampS,
                fixed_time_s = Time.fixedTime,
                hand = "left",
                object_id = target.objectId,
                target_id = target.targetId,
                object_shape = target.shape.ToString().ToLowerInvariant(),
                source_epoch = hasObservation ? identity.Epoch : 0,
                source_revision = hasObservation ? identity.Revision : 0,
                command_sequence = hasBinding ? binding.LastCommandSequence : 0,
                transition_sequence = hasBinding ? binding.LastTransitionSequence : 0,
                finger_controls_20 = controls,
                finger_control_delta_l2 = controlDelta,
                requested_finger_mask = stage.FingerMask,
                contact_eligibility_mask = _lastContactEligibilityMask,
                active_finger_mask = _lastActiveMask,
                acquisition_surface_ready_frames =
                    _acquisitionSurfaceReadyFrames,
                acquisition_surface_signed_distances_m =
                    _acquisitionSignedDistances,
                acquisition_collider_signed_distances_m =
                    _acquisitionColliderSignedDistances,
                acquisition_gate_reason = _acquisitionGateReason,
                active_tip_palm_local_positions_m = _lastActiveTipPalm,
                active_tip_bone_palm_local_positions_m =
                    _lastActiveTipBonePalm,
                active_hand_surface_world_positions_m = _lastActiveHandWorld,
                active_analytic_surface_world_positions_m =
                    _lastActiveAnalyticSurfaceWorld,
                active_surface_normals_world = _lastActiveSurfaceNormalsWorld,
                active_collider_surface_world_positions_m =
                    _lastActiveColliderSurfaceWorld,
                active_surface_signed_distances_m = _lastActiveSignedDistances,
                active_collider_signed_distances_m =
                    _lastActiveColliderSignedDistances,
                active_analytic_collider_surface_errors_m =
                    _lastActiveColliderSurfaceErrors,
                palm_world_position_m = hasObservation ? palmPose.position : Vector3.zero,
                palm_world_rotation_xyzw = hasObservation ? palmPose.rotation : Quaternion.identity,
                wrist_translation_from_reference_m = wristTranslation,
                wrist_rotation_from_reference_rad = wristRotationDeg * Mathf.Deg2Rad,
                wrist_within_bound = wristWithin,
                object_world_position_m = profile.body.position,
                object_world_rotation_xyzw = profile.body.rotation,
                actual_palm_relative_position_m = actualPalm.position,
                actual_palm_relative_rotation_xyzw = actualPalm.rotation,
                initial_palm_relative_position_m = initial.position,
                initial_palm_relative_rotation_xyzw = initial.rotation,
                relative_displacement_m = actualPalm.position - initial.position,
                relative_displacement_norm_m = Vector3.Distance(actualPalm.position,
                    initial.position),
                relative_rotation_rad = InHandManipulationMath.QuaternionAngleRad(
                    initial.rotation, actualPalm.rotation),
                requested_palm_relative_position_m = _lastRequestedTarget.position,
                requested_palm_relative_rotation_xyzw = _lastRequestedTarget.rotation,
                rotation_axis_constraint_enabled = axisConstraintEnabled,
                rotation_axis_constraint_palm_local = axisConstraintEnabled
                    ? axisConstraint : Vector3.zero,
                desired_palm_relative_position_m = desired.position,
                desired_palm_relative_rotation_xyzw = desired.rotation,
                target_request_accepted = targetRequestAccepted,
                target_request_preview_clamped =
                    targetRequestPreviewClamped,
                target_update_accepted = _lastTargetAccepted,
                target_commit_count = executorOutcome.CommitCount,
                target_commit_host_physics_step =
                    executorOutcome.CommitHostPhysicsStep,
                target_clamped = _lastTargetClamped,
                target_refusal = _lastTargetRefusal,
                contact_set_ready_frames = _contactSetReadyFrames,
                has_owner = hasOwner,
                owner_hand = hasOwner ? owner.ToString().ToLowerInvariant() : string.Empty,
                grasp_mode = hasBinding ? binding.Mode.ToString() :
                    GraspMode.None.ToString(),
                constraint_active = hasBinding,
                active_binding_count = executor.ActiveBindingCount,
                binding_joint_instance_id = hasBinding && binding.Joint != null
                    ? binding.Joint.GetInstanceID() : 0,
                binding_generation = hasBinding
                    ? binding.BindingGeneration : 0,
                slip_m = hasBinding ? binding.SlipM : 0f,
                max_slip_m = hasBinding ? binding.MaxObservedSlipM : 0f,
                slip_limit_m = profile.maxSlipM,
                fault_injection = stage.Action == StageAction.SlipThresholdFailure
                    ? "RIGIDBODY_VELOCITY_CHANGE_AND_TEMP_SLIP_LIMIT"
                    : string.Empty,
                impulse_velocity_delta_mps = _faultImpulseVelocityMps,
                passive_contact_impulse_ns = passiveContactImpulseNs,
                pre_drop_position_error_m = _faultPreDropErrorM,
                injected_slip_limit_m = _faultInjectedSlipLimitM,
                pose_source = "UNITY_RIGIDBODY_TRANSFORM",
                base_geometry_orientation_observability =
                    BaseGeometryObservability(target),
                orientation_observability = OrientationObservability(target),
                orientation_unobservable_reason =
                    OrientationUnobservableReason(target),
                symmetry_axis = SymmetryAxisName(target),
                symmetry_axis_object_local = SymmetryAxis(target),
                axial_spin_observable = AxialSpinObservable(target),
                marker_enabled = hasMarker,
                has_marker_pose = hasMarker,
                marker_world_position_m = hasMarker
                    ? orientationMarker.position : Vector3.zero,
                marker_world_rotation_xyzw = hasMarker
                    ? PalmRelativePoseSample.Canonicalize(
                        orientationMarker.rotation) : Quaternion.identity,
                marker_object_local_position_m = hasMarker
                    ? orientationMarker.localPosition : Vector3.zero,
                marker_object_local_rotation_xyzw = hasMarker
                    ? PalmRelativePoseSample.Canonicalize(
                        orientationMarker.localRotation) : Quaternion.identity,
                terminal = executorOutcome.Terminal,
                actuation_kind = ActuationKind(stage.Action),
                manipulation_counted = counted,
                exclusion_reason = exclusion,
                direct_object_transform_write = false,
                validity_scope = "POSE_RECORD_ONLY",
                pose_validity = sampleValid,
                geometry_evaluated = geometryEvaluated,
                geometry_validity = geometryValid,
                collider_validation_evaluated =
                    _lastColliderValidationEvaluated,
                collider_validation_validity = _lastColliderValidationValid,
                collider_validation_reason = _lastColliderValidationReason,
                authorization_evaluated = authorizationEvaluated,
                authorization_validity = authorizationValid,
                validity = sampleValid,
                invalid_reason = sampleValid ? string.Empty :
                    (!hasObservation ? "missing_authorized_palm" :
                        "non_finite_palm_or_rigidbody_pose"),
            };
            _records.Add(row);
        }

        ExecutorStepOutcome ConsumeExecutorStep(int objectId,
            GraspObservationIdentity identity, ulong bindingGeneration)
        {
            var outcome = new ExecutorStepOutcome
            {
                Terminal = string.Empty,
                CommitRefusal = string.Empty,
            };
            IReadOnlyList<PhysicalGraspRecord> records = executor.Records;
            int start = Mathf.Clamp(_executorRecordCursor, 0, records.Count);
            for (int i = start; i < records.Count; i++)
            {
                PhysicalGraspRecord value = records[i];
                if (value.object_id != objectId)
                    continue;
                if (!string.IsNullOrEmpty(value.terminal) &&
                    !string.Equals(value.terminal,
                        PhysicalGraspTerminal.None.ToString(),
                        StringComparison.Ordinal))
                    outcome.Terminal = value.terminal;
                bool sameIdentity = identity.IsValid &&
                    value.source_epoch == identity.Epoch &&
                    value.source_revision == identity.Revision;
                bool sameBinding = bindingGeneration > 0 &&
                    value.binding_generation == bindingGeneration;
                if (sameIdentity && sameBinding &&
                    value.host_physics_step == _executorHostStepSequence &&
                    string.Equals(value.event_type, "relative_target_commit",
                        StringComparison.Ordinal))
                {
                    outcome.CommitCount++;
                    outcome.CommitAccepted |= value.accepted;
                    outcome.CommitClamped |= value.relative_target_clamped;
                    outcome.CommitHostPhysicsStep = value.host_physics_step;
                }
                else if (sameIdentity && sameBinding &&
                    value.host_physics_step == _executorHostStepSequence &&
                    string.Equals(value.event_type,
                        "relative_target_commit_refused",
                        StringComparison.Ordinal))
                {
                    outcome.CommitRefusal = value.refusal;
                    outcome.CommitHostPhysicsStep = value.host_physics_step;
                }
            }
            _executorRecordCursor = records.Count;
            return outcome;
        }

        static string ExclusionReason(Stage stage, bool hasObservation,
            bool hasBinding, bool hasOwner, FingerContactHand owner,
            bool wristWithin, float controlDelta, string anchorRefusal)
        {
            if (stage.Action == StageAction.WristNegativeControl)
                return "wrist_driven_negative_control";
            if (stage.Action == StageAction.ZeroMotionNegativeControl)
                return "zero_finger_motion_negative_control";
            if (stage.Action == StageAction.PresetTrajectoryNegativeControl)
                return "preset_object_trajectory_negative_control";
            if (stage.Action == StageAction.SlipThresholdFailure)
                return "physics_fault_injection";
            if (stage.Action != StageAction.ManipulateTranslation &&
                stage.Action != StageAction.ManipulateRotation)
                return "non_manipulation_phase";
            if (!hasObservation) return "missing_authorized_palm";
            if (!string.IsNullOrEmpty(anchorRefusal)) return "anchor:" + anchorRefusal;
            if (!hasBinding) return "missing_binding";
            if (!hasOwner || owner != FingerContactHand.Left) return "owner_mismatch";
            if (!wristWithin) return "wrist_bound_exceeded";
            if (controlDelta < 0.05f) return "insufficient_finger_actuation";
            return "target_update_refused";
        }

        void CompleteScenario()
        {
            if (_autoComplete)
                return;
            _autoComplete = true;
            autoRun = false;
            ExportConfiguredPath();
            UpdateStatus("complete");
        }

        public string BuildNdjson()
        {
            var builder = new StringBuilder(_records.Count * 1024);
            foreach (TraceRecord record in _records)
                builder.Append(JsonUtility.ToJson(record)).Append('\n');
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
            File.WriteAllText(PhysicalGraspLabDriver.ContactTracePathFor(absolutePath),
                contactDriver.BuildNdjson(), new UTF8Encoding(false));
            File.WriteAllText(PhysicalGraspLabDriver.ExecutorTracePathFor(absolutePath),
                executor.BuildNdjson(), new UTF8Encoding(false));
            File.WriteAllText(PalmTracePathFor(absolutePath), palmRecorder.BuildNdjson(),
                new UTF8Encoding(false));
            return absolutePath;
        }

        public static string PalmTracePathFor(string tracePath)
        {
            string directory = Path.GetDirectoryName(tracePath) ?? string.Empty;
            string stem = Path.GetFileNameWithoutExtension(tracePath);
            return Path.Combine(directory, stem + ".palm.ndjson");
        }

        [ContextMenu("Export Stage 2 In-Hand NDJSON")]
        public void ExportConfiguredPath()
        {
            // The authored trace in Assets is a tracked fixture, not a session log.
            if (!Application.isEditor || (StandaloneReplay && exportRelativePath == DefaultTracePath))
            {
                string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff");
                string path = Export(Path.Combine(Application.persistentDataPath, "InHand",
                    SelectedScenario + "-" + stamp + ".ndjson"));
                Debug.Log("[InHand] Trace: " + path);
                return;
            }
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            Export(Path.GetFullPath(Path.Combine(root, exportRelativePath)));
        }

        void ApplyFingerCurls(FingerContactHand hand, float[] start,
            float[] end, float u)
        {
            for (int finger = 0; finger < 5; finger++)
            {
                float from = start != null && start.Length > finger ? start[finger] : 0f;
                float to = end != null && end.Length > finger ? end[finger] : from;
                contactDriver.SetReplayFingerCurl(hand, (FingerContactFinger)finger,
                    Mathf.Lerp(from, to, u));
            }
        }

        bool ReadTrackedWrist(FingerContactHand hand, out Pose pose)
        {
            SeatedHandSide side = hand == FingerContactHand.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var frame = contactDriver.trackedProvider.GetFrame(side);
            if (!frame.wristPositionValid || !frame.wristRotationValid)
            {
                pose = Pose.identity;
                return false;
            }
            pose = new Pose(frame.wristPosition, frame.wristRotation);
            return true;
        }

        GraspGeometryTarget Target(GraspGeometryTarget.SurfaceShape shape) =>
            physicalLab.targets.Single(value => value != null && value.shape == shape);

        PhysicalGraspBody Body(int objectId) =>
            physicalLab.physicalBodies.Single(value => value != null &&
                value.objectId == objectId);

        static Pose ObjectInPalm(Pose palm, Rigidbody body)
        {
            Quaternion palmRotation = PalmRelativePoseSample.Canonicalize(palm.rotation);
            return new Pose(
                Quaternion.Inverse(palmRotation) * (body.position - palm.position),
                PalmRelativePoseSample.Canonicalize(
                    Quaternion.Inverse(palmRotation) * body.rotation));
        }

        static float ControlDelta(float[] current, float[] reference)
        {
            if (current == null || reference == null || current.Length != 20 ||
                reference.Length != 20)
                return 0f;
            float sum = 0f;
            for (int i = 0; i < 20; i++)
            {
                float delta = current[i] - reference[i];
                sum += delta * delta;
            }
            return Mathf.Sqrt(sum);
        }

        void UpdateStatus(string phase)
        {
            if (statusText == null)
                return;
            statusText.text = "R19 Stage 2 / " + SelectedScenario + "\n" +
                phase + "\nrecords: " + _records.Count +
                "  binding: " + executor.ActiveBindingCount;
        }

        static int ContactEligibilityMask(Stage stage)
        {
            switch (stage.Action)
            {
                case StageAction.Release:
                case StageAction.RecoverySeparation:
                case StageAction.TrackingLost:
                    return 0;
                default:
                    return stage.FingerMask;
            }
        }

        static bool TryGetPalmRotationAxisConstraint(
            InHandManipulationScenario scenario, out Vector3 axis)
        {
            switch (scenario)
            {
                case InHandManipulationScenario.CylinderRotationX:
                    axis = Vector3.right;
                    return true;
                case InHandManipulationScenario.CylinderRotationY:
                    axis = Vector3.up;
                    return true;
                default:
                    axis = Vector3.zero;
                    return false;
            }
        }

        static string ActuationKind(StageAction action)
        {
            if (action == StageAction.ManipulateTranslation ||
                action == StageAction.ManipulateRotation ||
                action == StageAction.ContactSetRebase)
                return "FINGER_REPLAY";
            if (action == StageAction.WristNegativeControl)
                return "WRIST_REPLAY_NEGATIVE_CONTROL";
            if (action == StageAction.ZeroMotionNegativeControl)
                return "FIXED_WRIST_ZERO_FINGER_NEGATIVE_CONTROL";
            if (action == StageAction.PresetTrajectoryNegativeControl)
                return "PRESET_OBJECT_TRAJECTORY_NEGATIVE_CONTROL";
            if (action == StageAction.SlipThresholdFailure)
                return "PHYSICS_FAULT_INJECTION";
            return "LIFECYCLE_REPLAY";
        }

        static Stage[] BuildStages(InHandManipulationScenario scenario)
        {
            switch (scenario)
            {
                case InHandManipulationScenario.SphereTranslation:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Sphere,
                        "sphere", false,
                        SpherePinch(),
                        C(0.74f, 0.74f, 0.10f, 0.08f, 0.08f), Mask(0, 1));
                case InHandManipulationScenario.CylinderTranslation:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Cylinder,
                        "cylinder", false,
                        C(0.34f, 0.34f, 0.34f, 0.08f, 0.08f),
                        C(0.62f, 0.62f, 0.34f, 0.08f, 0.08f), Mask(0, 1, 2));
                case InHandManipulationScenario.CylinderRotationX:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Cylinder,
                        "cylinder-x", true,
                        // Near-uniform flexion of the maximum-area tripod frame
                        // produces a palm-X-relative rotation in the routed
                        // 20-channel Elena pose (validated from actual tips).
                        C(0.10f, 0.175f, 0.10f, 0.08f, 0.08f),
                        C(0.30f, 0.25f, 0.175f, 0.08f, 0.08f),
                        Mask(0, 1, 2));
                case InHandManipulationScenario.CylinderRotationY:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Cylinder,
                        "cylinder-y", true,
                        // Differential thumb/index/middle flexion tilts the
                        // tripod basis around palm Y without moving the wrist.
                        C(0.40f, 0.10f, 0.70f, 0.08f, 0.08f),
                        C(0.43f, 0.22f, 0.58f, 0.08f, 0.08f),
                        Mask(0, 1, 2));
                case InHandManipulationScenario.FingerTransferRegrasp:
                    return TransferStages();
                case InHandManipulationScenario.TrackingLossRecovery:
                    return RecoveryStages();
                case InHandManipulationScenario.WristDrivenNegativeControl:
                    return NegativeControlStages();
                case InHandManipulationScenario.SphereTranslationOutward:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Sphere,
                        "sphere-outward", false,
                        SpherePinch(),
                        C(0.62f, 0.62f, 0.10f, 0.08f, 0.08f), Mask(0, 1));
                case InHandManipulationScenario.SphereRotation:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Sphere,
                        "sphere-rotation", true,
                        C(0.68f, 0.68f, 0.68f, 0.08f, 0.08f),
                        C(0.68f, 0.68f, 0.75f, 0.08f, 0.08f), Mask(0, 1, 2));
                case InHandManipulationScenario.BoxRotation:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Box,
                        "box-rotation", true,
                        C(0.30f, 0.26f, 0.62f, 0.42f, 0.08f),
                        C(0.30f, 0.27f, 0.69f, 0.42f, 0.08f), Mask(0, 1, 2, 3));
                case InHandManipulationScenario.FingerGaiting:
                    return FingerGaitingStages();
                case InHandManipulationScenario.SlipDropRecovery:
                    return SlipDropRecoveryStages();
                case InHandManipulationScenario.PresetTrajectoryNegativeControl:
                    return PresetNegativeStages();
                case InHandManipulationScenario.GraspModeSwitch:
                    return GraspModeSwitchStages();
                default:
                    throw new ArgumentOutOfRangeException(nameof(scenario));
            }
        }

        static Stage[] PositiveStages(GraspGeometryTarget.SurfaceShape shape,
            string prefix, bool rotation, float[] start, float[] end, int mask) =>
            new[]
            {
                S(prefix + "_acquire", shape, StageAction.Acquire,
                    AcquireRepeats(shape), mask,
                    start, start),
                S(prefix + "_reference", shape, StageAction.Reference,
                    rotation ? 12 : 3, mask,
                    start, start, requireRotationBasis: rotation),
                S(prefix + "_zero_finger_motion", shape,
                    StageAction.ZeroMotionNegativeControl, 5, mask, start, start),
                S(prefix + (rotation ? "_finger_rotation" : "_finger_translation"),
                    shape, rotation ? StageAction.ManipulateRotation :
                        StageAction.ManipulateTranslation, rotation ? 60 : 20,
                    mask, start, end),
                S(prefix + "_settle", shape, StageAction.Settle,
                    60, mask,
                    end, end),
                S(prefix + "_release", shape, StageAction.Release, 6, mask,
                    end, OpenCurls),
            };

        static Stage[] TransferStages()
        {
            int power = Mask(0, 1, 2, 3);
            int substituted = Mask(0, 1, 2, 4);
            int all = Mask(0, 1, 2, 3, 4);
            int otherFingersOnly = Mask(1, 2, 3, 4);
            int thumbIndex = Mask(0, 1);
            float[] baseCurls = C(0.45f, 0.45f, 0.45f, 0.45f, 0.10f);
            // Acquisition fits the four power pads before the little finger
            // requests overlap. Keep the original overlap curl in
            // the strict surface band; driving the short little finger to 1.0
            // buried its entire distal mesh about 50 mm inside the box and was
            // not admissible contact evidence.
            float[] allCurls = C(0.45f, 0.45f, 0.45f, 0.45f, 0.18f);
            float[] substitutedCurls = C(0.45f, 0.45f, 0.45f, 0.02f, 0.18f);
            float[] otherFingersCurls = C(0.02f, 0.45f, 0.45f, 0.45f, 0.18f);
            // Four 0.03 control deltas keep the routed L2 magnitude above the
            // same 0.05 evidence/actuation gate without pushing any fingertip
            // outside the strict analytic/PhysX surface band.
            float[] otherFingersDriveCurls = C(0.02f, 0.48f, 0.48f, 0.48f, 0.21f);
            // Preserve the supporting fingers until the thumb has returned.
            float[] returned = (float[])otherFingersDriveCurls.Clone();
            returned[0] = allCurls[0];
            float[] pinchCurls = C(0.45f, 0.45f, 0.08f, 0.08f, 0.08f);
            // Ease off the supporting fingers before opening fully at separation.
            // A snap to the open pose also pulls the index pad off the corner.
            float[] finalPair = C(returned[0], returned[1], 0.28f, 0.28f, 0.08f);
            return new[]
            {
                S("power_acquire", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.Acquire,
                    AcquireRepeats(GraspGeometryTarget.SurfaceShape.Box), power,
                    baseCurls, baseCurls),
                S("power_reference", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.Reference, 3, power, baseCurls, baseCurls),
                S("little_overlap", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, all, baseCurls, allCurls),
                S("ring_to_little_transfer", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, substituted, allCurls,
                    substitutedCurls),
                S("ring_regrasp", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, all, substitutedCurls, allCurls),
                // Establish the coordinator's explicit four-finger cage before
                // releasing Thumb.  This keeps the same owner, Joint and
                // binding while the object is physically supported by the
                // other fingers instead of turning the transfer into a drop.
                S("thumb_release_to_other_fingers",
                    GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, otherFingersOnly,
                    allCurls, otherFingersCurls),
                S("other_fingers_active_translation",
                    GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ManipulateTranslation, 16, otherFingersOnly,
                    otherFingersCurls, otherFingersDriveCurls),
                S("thumb_return_overlap",
                    GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, all,
                    otherFingersDriveCurls, returned),
                S("other_fingers_release_to_thumb",
                    GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, thumbIndex,
                    returned, finalPair),
                // After proving a continuous round-trip transfer on the same
                // binding, separate on a fresh epoch and reacquire through the
                // same authorized chain to retain the explicit regrasp case.
                S("thumb_transfer_fresh_epoch_separation",
                    GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.RecoverySeparation, 5, thumbIndex,
                    OpenCurls, OpenCurls, 2),
                S("fresh_epoch_thumb_reacquire",
                    GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.Acquire,
                    AcquireRepeats(GraspGeometryTarget.SurfaceShape.Box),
                    thumbIndex, pinchCurls, pinchCurls, 2),
                S("fresh_epoch_thumb_reference",
                    GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.Reference, 3, thumbIndex,
                    pinchCurls, pinchCurls, 2),
                S("transfer_release", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.Release, 6, thumbIndex,
                    pinchCurls, OpenCurls, 2),
            };
        }

        static Stage[] RecoveryStages()
        {
            int mask = Mask(0, 1);
            float[] start = SpherePinch();
            float[] end = C(0.74f, 0.74f, 0.10f, 0.08f, 0.08f);
            return new[]
            {
                S("initial_acquire", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire,
                    AcquireRepeats(GraspGeometryTarget.SurfaceShape.Sphere),
                    mask, start, start),
                S("initial_reference", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Reference, 3, mask, start, start),
                S("tracking_loss", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.TrackingLost, 3, mask, start, start, 1, false),
                S("fresh_epoch_separation", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.RecoverySeparation, 5, mask, OpenCurls, OpenCurls, 2),
                S("fresh_epoch_reacquire", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire,
                    AcquireRepeats(GraspGeometryTarget.SurfaceShape.Sphere),
                    mask, start, start, 2),
                S("recovered_reference", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Reference, 3, mask, start, start, 2),
                S("recovered_finger_translation", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.ManipulateTranslation, 14, mask, start, end, 2),
                S("recovered_release", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Release, 6, mask, end, OpenCurls, 2),
            };
        }

        static Stage[] NegativeControlStages()
        {
            int mask = Mask(0, 1);
            float[] curls = SpherePinch();
            Stage negative = S("wrist_motion_only",
                GraspGeometryTarget.SurfaceShape.Sphere,
                StageAction.WristNegativeControl, 14, mask, curls, curls);
            negative.WristDeltaM = new Vector3(0.02f, 0f, 0f);
            return new[]
            {
                S("negative_acquire", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire,
                    AcquireRepeats(GraspGeometryTarget.SurfaceShape.Sphere),
                    mask, curls, curls),
                S("negative_reference", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Reference, 3, mask, curls, curls),
                negative,
                S("negative_release", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Release, 6, mask, curls, OpenCurls),
            };
        }

        static Stage[] FingerGaitingStages()
        {
            int baseMask = Mask(0, 1, 2, 3);
            int all = Mask(0, 1, 2, 3, 4);
            int littleSupport = Mask(0, 1, 2, 4);
            float[] baseCurls = C(0.45f, 0.45f, 0.45f, 0.45f, 0.05f);
            float[] allCurls = C(0.45f, 0.45f, 0.45f, 0.45f, 0.13f);
            // Avoid fully extending the released ring finger. It must reach
            // the original support set before the next digit leaves.
            float[] littleCurls = C(0.45f, 0.45f, 0.45f, 0.20f, 0.13f);
            return new[]
            {
                S("gait_acquire", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.Acquire,
                    AcquireRepeats(GraspGeometryTarget.SurfaceShape.Box), baseMask,
                    baseCurls, baseCurls),
                S("gait_reference", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.Reference, 3, baseMask, baseCurls, baseCurls),
                S("gait_cycle1_overlap_little", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, all, baseCurls, allCurls),
                S("gait_cycle1_release_ring", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, littleSupport, allCurls,
                    littleCurls),
                S("gait_cycle1_recontact_ring", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, all, littleCurls, allCurls),
                S("gait_cycle1_release_little", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, baseMask, allCurls, baseCurls),
                S("gait_cycle2_overlap_little", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, all, baseCurls, allCurls),
                S("gait_cycle2_release_ring", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, littleSupport, allCurls,
                    littleCurls),
                S("gait_cycle2_recontact_ring", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, all, littleCurls, allCurls),
                S("gait_final_regrasp", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.ContactSetRebase, 8, all, allCurls, allCurls),
                S("gait_release", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.Release, 6, all, allCurls, OpenCurls),
            };
        }

        static Stage[] SlipDropRecoveryStages()
        {
            int mask = Mask(0, 1);
            float[] start = SpherePinch();
            float[] end = C(0.74f, 0.74f, 0.10f, 0.08f, 0.08f);
            return new[]
            {
                S("slip_acquire", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire,
                    AcquireRepeats(GraspGeometryTarget.SurfaceShape.Sphere),
                    mask, start, start),
                S("slip_reference", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Reference, 3, mask, start, start),
                S("slip_limit_failure", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.SlipThresholdFailure, 5, mask, start, start),
                S("slip_recovery_separation",
                    GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.RecoverySeparation, 6, mask, OpenCurls, OpenCurls, 2),
                S("slip_fresh_epoch_reacquire",
                    GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire,
                    AcquireRepeats(GraspGeometryTarget.SurfaceShape.Sphere),
                    mask, start, start, 2),
                S("slip_recovered_reference",
                    GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Reference, 3, mask, start, start, 2),
                S("slip_recovered_translation",
                    GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.ManipulateTranslation, 14, mask, start, end, 2),
                S("slip_recovered_release",
                    GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Release, 6, mask, end, OpenCurls, 2),
            };
        }

        static Stage[] PresetNegativeStages()
        {
            int mask = Mask(0, 1);
            float[] curls = SpherePinch();
            return new[]
            {
                S("preset_acquire", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire,
                    AcquireRepeats(GraspGeometryTarget.SurfaceShape.Sphere),
                    mask, curls, curls),
                S("preset_reference", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Reference, 3, mask, curls, curls),
                P("preset_trajectory_not_executed",
                    GraspGeometryTarget.SurfaceShape.Sphere, 12, mask, curls,
                    new Vector3(0.025f, 0.01f, 0f)),
                S("preset_release", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Release, 6, mask, curls, OpenCurls),
            };
        }

        static Stage[] GraspModeSwitchStages()
        {
            int pinch = Mask(0, 1);
            int tripod = Mask(0, 1, 2);
            int power = Mask(0, 1, 2, 3);
            float[] pinchCurls = C(0.50f, 0.42f, 0.05f, 0.05f, 0.05f);
            float[] tripodCurls = C(0.50f, 0.42f, 0.12f, 0.05f, 0.05f);
            float[] powerCurls = C(0.50f, 0.42f, 0.12f, 0.12f, 0.05f);
            return new[]
            {
                S("mode_switch_acquire", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire,
                    AcquireRepeats(GraspGeometryTarget.SurfaceShape.Sphere),
                    pinch, pinchCurls, pinchCurls),
                S("mode_power_reference", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Reference, 8, power, powerCurls, powerCurls),
                S("mode_partial_release_tripod_contacts",
                    GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.ContactSetRebase, 8, tripod, powerCurls,
                    tripodCurls),
                S("mode_partial_release_pinch_contacts",
                    GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.ContactSetRebase, 8, pinch, tripodCurls,
                    pinchCurls),
                S("mode_regrasp_power_contacts",
                    GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.ContactSetRebase, 8, power, pinchCurls,
                    powerCurls),
                S("mode_release", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Release, 6, power, powerCurls, OpenCurls),
            };
        }

        static Stage P(string phase, GraspGeometryTarget.SurfaceShape shape,
            int repeats, int mask, float[] curls, Vector3 deltaPalmM)
        {
            Stage value = S(phase, shape,
                StageAction.PresetTrajectoryNegativeControl, repeats, mask,
                curls, curls);
            value.PresetDeltaPalmM = deltaPalmM;
            return value;
        }

        static Stage S(string phase, GraspGeometryTarget.SurfaceShape shape,
            StageAction action, int repeats, int mask, float[] start, float[] end,
            long epoch = 1, bool running = true,
            bool requireRotationBasis = false) => new Stage
        {
            Phase = phase,
            Shape = shape,
            Action = action,
            Repeats = repeats,
            FingerMask = mask,
            StartCurls = start,
            EndCurls = end,
            Epoch = epoch,
            Running = running,
            RequireRotationBasis = requireRotationBasis,
        };

        static int AcquireRepeats(GraspGeometryTarget.SurfaceShape shape)
        {
            switch (shape)
            {
                case GraspGeometryTarget.SurfaceShape.Cylinder: return 120;
                case GraspGeometryTarget.SurfaceShape.Box: return 120;
                default: return 140;
            }
        }

        static int Mask(params int[] fingers)
        {
            int value = 0;
            for (int i = 0; i < fingers.Length; i++)
                value |= 1 << fingers[i];
            return value;
        }

        static bool MarkerEnabled(GraspGeometryTarget target) =>
            target != null && target.transform.Find("OrientationMarker") != null;

        static string OrientationObservability(GraspGeometryTarget target)
        {
            if (target == null)
                return "INVALID_TARGET";
            switch (target.shape)
            {
                case GraspGeometryTarget.SurfaceShape.Sphere:
                    return MarkerEnabled(target)
                        ? "FULL_TRANSFORM_VIA_ASYMMETRIC_MARKER"
                        : "UNOBSERVABLE_FROM_IDEAL_SPHERE_GEOMETRY";
                case GraspGeometryTarget.SurfaceShape.Cylinder:
                    return MarkerEnabled(target)
                        ? "AXIS_AND_AXIAL_SPIN_VIA_MARKER"
                        : "AXIS_ONLY_AXIAL_SPIN_UNOBSERVABLE";
                case GraspGeometryTarget.SurfaceShape.Box:
                    return "FULL_ORIENTATION_FROM_ASYMMETRIC_GEOMETRY";
                default:
                    return "SURFACE_NORMAL_ONLY";
            }
        }

        static string BaseGeometryObservability(GraspGeometryTarget target)
        {
            if (target == null)
                return "INVALID_TARGET";
            switch (target.shape)
            {
                case GraspGeometryTarget.SurfaceShape.Sphere:
                    return "UNOBSERVABLE_SPHERICAL_SYMMETRY";
                case GraspGeometryTarget.SurfaceShape.Cylinder:
                    return "AXIS_DIRECTION_ONLY_AXIAL_SPIN_UNOBSERVABLE";
                case GraspGeometryTarget.SurfaceShape.Box:
                    return "FULL_SHAPE_ORIENTATION";
                default:
                    return "SURFACE_NORMAL_ONLY";
            }
        }

        static string OrientationUnobservableReason(GraspGeometryTarget target)
        {
            if (target == null)
                return "invalid_target";
            switch (target.shape)
            {
                case GraspGeometryTarget.SurfaceShape.Sphere:
                    return "ideal_sphere_surface_has_no_orientation";
                case GraspGeometryTarget.SurfaceShape.Cylinder:
                    return "symmetric_cylinder_surface_has_no_axial_spin_cue";
                default:
                    return string.Empty;
            }
        }

        static string SymmetryAxisName(GraspGeometryTarget target)
        {
            if (target == null)
                return "invalid";
            if (target.shape == GraspGeometryTarget.SurfaceShape.Sphere)
                return "all_axes";
            if (target.shape == GraspGeometryTarget.SurfaceShape.Cylinder)
                return "object_local_y";
            return "none";
        }

        static Vector3 SymmetryAxis(GraspGeometryTarget target) =>
            target != null &&
            target.shape == GraspGeometryTarget.SurfaceShape.Cylinder
                ? Vector3.up : Vector3.zero;

        static bool AxialSpinObservable(GraspGeometryTarget target) =>
            target != null &&
            target.shape == GraspGeometryTarget.SurfaceShape.Cylinder &&
            MarkerEnabled(target);

        // Start with a curled pad pair. At the legacy open approach the
        // large replay sphere can enclose the palm despite two valid pads.
        static float[] SpherePinch() => C(0.68f, 0.68f, 0.10f, 0.08f, 0.08f);

        static float[] C(float thumb, float index, float middle,
            float ring, float little) =>
            new[] { thumb, index, middle, ring, little };

        static readonly float[] OpenCurls = C(0f, 0f, 0f, 0f, 0f);

        static bool Finite(Vector3 value) =>
            PalmRelativePoseSample.IsFinite(value);
        static bool Finite(Quaternion value) =>
            PalmRelativePoseSample.IsUsableRotation(value);
        static bool Finite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
