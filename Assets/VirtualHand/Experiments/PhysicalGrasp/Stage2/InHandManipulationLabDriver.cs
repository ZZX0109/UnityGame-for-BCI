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
        public const string SchemaVersion = "neuralife.r19-inhand/1.1.0";
        public const string SourceType = "REPLAY";
        public const string PhysicsSource = "UNITY_SIMULATION";
        const float AcquisitionCorrectionGain = 0.25f;
        const float MaxAcquisitionCorrectionM = 0.02f;
        const float AcquisitionClearanceM = 0.18f;
        const float AcquisitionClearanceFraction = 0.70f;

        [Header("Reused R19 chain")]
        public PhysicalGraspLabDriver physicalLab;
        public ContactGraspLabDriver contactDriver;
        public PhysicalGraspExecutor executor;
        public PalmAcceptedObservationRecorder palmRecorder;

        [Header("Stage 2 replay")]
        public InHandManipulationScenario initialScenario;
        public bool autoRun = true;
        [Min(0.02f)] public float autoStepIntervalS = 0.08f;
        [Min(0.001f)] public float replaySourceStepS = 1f / 60f;
        [Min(0.0001f)] public float wristPositionBoundM = 0.001f;
        [Range(0.01f, 10f)] public float wristRotationBoundDeg = 1f;
        [Min(0f)] public float contactDistanceLimitM = 0.006f;
        [Min(0f)] public float maxContactPenetrationM = 0.16f;
        [Min(0.00000001f)] public float injectedSlipLimitM = 0.0000001f;
        [Min(0.001f)] public float slipImpulseVelocityMps = 0.10f;
        public string exportRelativePath =
            "Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationTrace.ndjson";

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
            public Vector3[] active_tip_palm_local_positions_m;
            public float[] active_surface_signed_distances_m;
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
            public bool target_update_accepted;
            public bool target_clamped;
            public string target_refusal;
            public bool has_owner;
            public string owner_hand;
            public string grasp_mode;
            public bool constraint_active;
            public int active_binding_count;
            public int binding_joint_instance_id;
            public float slip_m;
            public float max_slip_m;
            public float slip_limit_m;
            public string fault_injection;
            public float impulse_velocity_delta_mps;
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
        int _executorRecordCursor;
        double _sourceTimestampS;
        float _nextAutoStep;
        bool _initialized;
        bool _autoComplete;
        bool _locked;
        Pose _lockedTrackedWrist;
        Pose _lockedPalm;
        bool _referenceValid;
        InHandConstellation _referenceConstellation;
        Pose _referenceObjectPalm;
        Pose _initialObjectPalm;
        bool _initialObjectPalmValid;
        float[] _referenceControls = new float[20];
        Pose _lastRequestedTarget = Pose.identity;
        bool _lastTargetAccepted;
        bool _lastTargetClamped;
        string _lastTargetRefusal = string.Empty;
        int _lastActiveMask;
        Vector3[] _lastActiveTipPalm = Array.Empty<Vector3>();
        float[] _lastActiveSignedDistances = Array.Empty<float>();
        PhysicalGraspBody _slipOverrideBody;
        float _savedSlipLimitM;
        bool _slipLimitOverridden;
        float _faultPreDropErrorM;
        float _faultInjectedSlipLimitM;
        float _faultImpulseVelocityMps;
        bool _faultImpulseApplied;

        public IReadOnlyList<TraceRecord> Records => _records;
        public InHandManipulationScenario SelectedScenario { get; private set; }
        public bool AutoComplete => _autoComplete;

        void Start()
        {
            Initialize();
            SelectScenario((int)initialScenario);
            if (autoRun)
                StartAutoDemo();
        }

        void FixedUpdate()
        {
            if (!_initialized)
                Initialize();
            if (!autoRun || _autoComplete || Time.fixedTime < _nextAutoStep)
                return;
            _nextAutoStep = Time.fixedTime + Mathf.Max(0.02f, autoStepIntervalS);
            ExecuteNextStage();
        }

        void OnDisable()
        {
            autoRun = false;
            RestoreSlipLimit();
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

        public void StopAutoDemo() => autoRun = false;

        public void StepDemo()
        {
            Initialize();
            autoRun = false;
            ExecuteNextStage();
        }

        public void ResetLab()
        {
            Initialize();
            RestoreSlipLimit();
            physicalLab.ResetLab();
            palmRecorder.ClearAcceptedRuntimeObservations();
            _records.Clear();
            _stageIndex = _stageRepeat = _sampleSequence = _fixedStepIndex = 0;
            _executorRecordCursor = executor.Records.Count;
            _autoComplete = false;
            _locked = false;
            _referenceValid = false;
            _initialObjectPalmValid = false;
            _lastRequestedTarget = Pose.identity;
            _lastTargetAccepted = _lastTargetClamped = false;
            _lastTargetRefusal = string.Empty;
            _lastActiveMask = 0;
            _lastActiveTipPalm = Array.Empty<Vector3>();
            _lastActiveSignedDistances = Array.Empty<float>();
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
                _stageRepeat / (float)(stage.Repeats - 1);
            ApplyFingerCurls(FingerContactHand.Left, stage.StartCurls,
                stage.EndCurls, u);
            ApplyFingerCurls(FingerContactHand.Right, OpenCurls, OpenCurls, 1f);
            ApplyWrist(stage, u);

            int contactEligibility = ContactEligibilityMask(stage);
            contactDriver.SetReplayContactEligibilityMask(
                FingerContactHand.Left, contactEligibility);
            contactDriver.SetReplayContactEligibilityMask(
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

            GraspGeometryTarget target = Target(stage.Shape);
            PhysicalGraspBody body = Body(target.objectId);
            bool hasBinding = executor.TryGetBinding(target.objectId,
                out PhysicalGraspBindingSnapshot beforeTarget);
            if (hasObservation && hasBinding &&
                (stage.Action == StageAction.Reference ||
                 stage.Action == StageAction.ContactSetRebase ||
                 stage.Action == StageAction.ManipulateTranslation ||
                 stage.Action == StageAction.ManipulateRotation))
                ProcessFingerTarget(stage, target, body, identity, palmPose,
                    timestampS, beforeTarget);
            else if (hasObservation && hasBinding &&
                     stage.Action == StageAction.PresetTrajectoryNegativeControl)
            {
                Pose baseline = _referenceValid
                    ? _referenceObjectPalm : ObjectInPalm(palmPose, body.body);
                _lastRequestedTarget = new Pose(
                    baseline.position + stage.PresetDeltaPalmM * u,
                    baseline.rotation);
                _lastTargetAccepted =
                    executor.TryUpdateAuthorizedPalmRelativeTarget(
                        target.objectId, identity, palmPose, _lastRequestedTarget,
                        timestampS, out PhysicalGraspRefusal presetRefusal,
                        out _lastTargetClamped);
                _lastTargetRefusal = _lastTargetAccepted
                    ? "preset_object_trajectory_excluded_from_active_evidence"
                    : presetRefusal.ToString();
                _lastActiveMask = ActiveMaskFor(target.objectId);
                _lastActiveTipPalm = Array.Empty<Vector3>();
                _lastActiveSignedDistances = Array.Empty<float>();
            }
            else
            {
                _lastTargetAccepted = _lastTargetClamped = false;
                _lastTargetRefusal = hasObservation ?
                    (hasBinding ? string.Empty : "missing_binding") :
                    "missing_authorized_palm:" +
                    contactDriver.LastReplayDiagnostic;
                _lastActiveMask = ActiveMaskFor(target.objectId);
                _lastActiveTipPalm = Array.Empty<Vector3>();
                _lastActiveSignedDistances = Array.Empty<float>();
            }

            if (stage.Action == StageAction.SlipThresholdFailure &&
                hasObservation && hasBinding)
                ApplySlipFailure(body, beforeTarget, palmPose);

            executor.PhysicsStep(Time.fixedDeltaTime);
            string terminal = ConsumeExecutorTerminal(target.objectId);
            Record(stage, target, body, hasObservation, identity, palmPose,
                timestampS, anchorRefusal, terminal);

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

        void PrepareStage(Stage stage)
        {
            if (stage.Action != StageAction.SlipThresholdFailure)
                RestoreSlipLimit();
            if (stage.Action == StageAction.Reference ||
                stage.Action == StageAction.ContactSetRebase)
            {
                _referenceValid = false;
                _locked = true;
                _lockedTrackedWrist = _trackedWrist[(int)FingerContactHand.Left];
                Transform palm = contactDriver.handSamplers[0].PalmReference;
                _lockedPalm = new Pose(palm.position, palm.rotation);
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

        void RestoreSlipLimit()
        {
            if (_slipLimitOverridden && _slipOverrideBody != null)
                _slipOverrideBody.maxSlipM = _savedSlipLimitM;
            _slipOverrideBody = null;
            _savedSlipLimitM = 0f;
            _slipLimitOverridden = false;
        }

        void ApplyWrist(Stage stage, float u)
        {
            switch (stage.Action)
            {
                case StageAction.Acquire:
                    AlignWristToTarget(stage.Shape, stage.FingerMask, u);
                    break;
                case StageAction.Release:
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

        void AlignWristToTarget(GraspGeometryTarget.SurfaceShape shape,
            int fingerMask, float stageProgress)
        {
            GraspGeometryTarget target = Target(shape);
            ElenaSkinContactSampler sampler = contactDriver.handSamplers[0];
            Vector3 centroid = Vector3.zero;
            int count = 0;
            for (int finger = 0; finger < 5; finger++)
            {
                if ((fingerMask & (1 << finger)) == 0 ||
                    !sampler.TryGetTipTransform((FingerContactFinger)finger,
                        out Transform tip, out _))
                    continue;
                centroid += tip.position;
                count++;
            }
            if (count == 0)
                return;
            centroid /= count;
            // Router/rig output trails replay input by at least one fixed step.
            // Applying the complete observed error again before that response
            // arrives winds the source pose up and makes acquisition diverge.
            // A damped, metre-bounded feedback step converges without bypassing
            // the provider/router/rig path or moving the target.
            // Translate laterally above the target first. This avoids acquiring
            // a nearer object while crossing the shared three-object lab, then
            // descends onto the requested shape during the final 30%.
            Vector3 desiredCentroid = target.transform.position;
            if (stageProgress < AcquisitionClearanceFraction)
                desiredCentroid += Vector3.up * AcquisitionClearanceM;
            Vector3 error = desiredCentroid - centroid;
            Vector3 correction = Vector3.ClampMagnitude(
                error * AcquisitionCorrectionGain, MaxAcquisitionCorrectionM);
            _trackedWrist[0].position += correction;
        }

        void ProcessFingerTarget(Stage stage, GraspGeometryTarget target,
            PhysicalGraspBody body, GraspObservationIdentity identity,
            Pose palmPose, double timestampS, PhysicalGraspBindingSnapshot binding)
        {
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

            // A Reference stage captures one immutable baseline. Re-submitting
            // the same constellation on later reference samples is not finger
            // manipulation and can move the constraint before the experiment
            // action begins. ContactSetRebase intentionally continues after its
            // one-shot capture so an overlap/transfer stage can remain live.
            if (stage.Action == StageAction.Reference)
            {
                _lastTargetAccepted = false;
                _lastTargetClamped = false;
                _lastTargetRefusal = "reference_held";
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

            if (includeRotation && TryGetPalmRotationAxisConstraint(
                    SelectedScenario, out Vector3 constrainedAxis))
            {
                Quaternion fingerDelta = PalmRelativePoseSample.Canonicalize(
                    current.RotationPalm *
                    Quaternion.Inverse(_referenceConstellation.RotationPalm));
                float angleDeg = Quaternion.Angle(Quaternion.identity,
                    fingerDelta);
                float sign = Mathf.Sign(Vector3.Dot(
                    new Vector3(fingerDelta.x, fingerDelta.y, fingerDelta.z),
                    constrainedAxis));
                if (Mathf.Approximately(sign, 0f))
                    sign = 1f;
                requested.rotation = PalmRelativePoseSample.Canonicalize(
                    Quaternion.AngleAxis(sign * angleDeg, constrainedAxis) *
                    _referenceObjectPalm.rotation);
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
            _lastActiveSignedDistances = Array.Empty<float>();
            _lastActiveMask = ActiveMaskFor(target.objectId);
            if (_lastActiveMask != stage.FingerMask)
            {
                reason = "contact_set_mismatch";
                return false;
            }

            ElenaSkinContactSampler sampler = contactDriver.handSamplers[0];
            if (!sampler.TrySampleAllClosestSurfaces(target, identity.Epoch,
                    identity.Revision, out ElenaSkinContactSampler.SkinSample[] samples))
            {
                reason = "elena_skin_snapshot_unavailable";
                return false;
            }

            var points = new List<InHandFingerPoint>();
            var locals = new List<Vector3>();
            var signedDistances = new List<float>();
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
                    _lastActiveSignedDistances = signedDistances.ToArray();
                    reason = "finger_surface_gate_failed:" +
                             ((FingerContactFinger)finger);
                    return false;
                }
                points.Add(new InHandFingerPoint((FingerContactFinger)finger,
                    sample.HandSurfaceWorldM));
                if (!InHandManipulationMath.TryWorldToPalmPoint(palmPose,
                        sample.HandSurfaceWorldM, out Vector3 local, out reason))
                    return false;
                locals.Add(local);
            }
            _lastActiveSignedDistances = signedDistances.ToArray();
            palmPoints = locals.ToArray();
            bool requireRotation = stage.Action == StageAction.ManipulateRotation ||
                                   stage.RequireRotationBasis;
            return InHandManipulationMath.TryBuildConstellation(palmPose, points,
                requireRotation, out constellation, out reason);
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
            double timestampS, string anchorRefusal, string terminal)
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
            bool countableAction = stage.Action == StageAction.ManipulateTranslation ||
                                   stage.Action == StageAction.ManipulateRotation;
            bool counted = countableAction && _lastTargetAccepted && hasBinding &&
                hasOwner && owner == FingerContactHand.Left && wristWithin &&
                controlDelta >= 0.05f;
            string exclusion = counted ? string.Empty : ExclusionReason(stage,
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
            bool geometryEvaluated = _lastActiveSignedDistances.Length > 0;
            bool geometryValid = geometryEvaluated &&
                _lastActiveMask == stage.FingerMask &&
                _lastActiveSignedDistances.All(value => Finite(value) &&
                    value <= contactDistanceLimitM &&
                    value >= -maxContactPenetrationM);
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
                contact_eligibility_mask = ContactEligibilityMask(stage),
                active_finger_mask = _lastActiveMask,
                active_tip_palm_local_positions_m = _lastActiveTipPalm,
                active_surface_signed_distances_m = _lastActiveSignedDistances,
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
                target_update_accepted = _lastTargetAccepted,
                target_clamped = _lastTargetClamped,
                target_refusal = _lastTargetRefusal,
                has_owner = hasOwner,
                owner_hand = hasOwner ? owner.ToString().ToLowerInvariant() : string.Empty,
                grasp_mode = hasBinding ? binding.Mode.ToString() :
                    GraspMode.None.ToString(),
                constraint_active = hasBinding,
                active_binding_count = executor.ActiveBindingCount,
                binding_joint_instance_id = hasBinding && binding.Joint != null
                    ? binding.Joint.GetInstanceID() : 0,
                slip_m = hasBinding ? binding.SlipM : 0f,
                max_slip_m = hasBinding ? binding.MaxObservedSlipM : 0f,
                slip_limit_m = profile.maxSlipM,
                fault_injection = stage.Action == StageAction.SlipThresholdFailure
                    ? "RIGIDBODY_VELOCITY_CHANGE_AND_TEMP_SLIP_LIMIT"
                    : string.Empty,
                impulse_velocity_delta_mps = _faultImpulseVelocityMps,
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
                terminal = terminal,
                actuation_kind = ActuationKind(stage.Action),
                manipulation_counted = counted,
                exclusion_reason = exclusion,
                direct_object_transform_write = false,
                validity_scope = "POSE_RECORD_ONLY",
                pose_validity = sampleValid,
                geometry_evaluated = geometryEvaluated,
                geometry_validity = geometryValid,
                authorization_evaluated = authorizationEvaluated,
                authorization_validity = authorizationValid,
                validity = sampleValid,
                invalid_reason = sampleValid ? string.Empty :
                    (!hasObservation ? "missing_authorized_palm" :
                        "non_finite_palm_or_rigidbody_pose"),
            };
            _records.Add(row);
        }

        string ConsumeExecutorTerminal(int objectId)
        {
            string terminal = string.Empty;
            IReadOnlyList<PhysicalGraspRecord> records = executor.Records;
            int start = Mathf.Clamp(_executorRecordCursor, 0, records.Count);
            for (int i = start; i < records.Count; i++)
            {
                PhysicalGraspRecord value = records[i];
                if (value.object_id == objectId &&
                    !string.IsNullOrEmpty(value.terminal) &&
                    !string.Equals(value.terminal,
                        PhysicalGraspTerminal.None.ToString(),
                        StringComparison.Ordinal))
                    terminal = value.terminal;
            }
            _executorRecordCursor = records.Count;
            return terminal;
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
                        C(0.38f, 0.38f, 0.10f, 0.08f, 0.08f),
                        C(0.68f, 0.68f, 0.10f, 0.08f, 0.08f), Mask(0, 1));
                case InHandManipulationScenario.CylinderTranslation:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Cylinder,
                        "cylinder", false,
                        C(0.34f, 0.34f, 0.34f, 0.08f, 0.08f),
                        C(0.62f, 0.62f, 0.62f, 0.08f, 0.08f), Mask(0, 1, 2));
                case InHandManipulationScenario.CylinderRotationX:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Cylinder,
                        "cylinder-x", true,
                        // Near-uniform flexion of the maximum-area tripod frame
                        // produces a palm-X-relative rotation in the routed
                        // 20-channel Elena pose (validated from actual tips).
                        C(0.10f, 0.175f, 0.10f, 0.08f, 0.08f),
                        C(0.625f, 0.70f, 0.625f, 0.08f, 0.08f), Mask(0, 1, 2));
                case InHandManipulationScenario.CylinderRotationY:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Cylinder,
                        "cylinder-y", true,
                        // Differential thumb/index/middle flexion tilts the
                        // tripod basis around palm Y without moving the wrist.
                        C(0.40f, 0.10f, 0.70f, 0.08f, 0.08f),
                        C(0.475f, 0.40f, 0.40f, 0.08f, 0.08f), Mask(0, 1, 2));
                case InHandManipulationScenario.FingerTransferRegrasp:
                    return TransferStages();
                case InHandManipulationScenario.TrackingLossRecovery:
                    return RecoveryStages();
                case InHandManipulationScenario.WristDrivenNegativeControl:
                    return NegativeControlStages();
                case InHandManipulationScenario.SphereTranslationOutward:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Sphere,
                        "sphere-outward", false,
                        C(0.68f, 0.68f, 0.10f, 0.08f, 0.08f),
                        C(0.38f, 0.38f, 0.10f, 0.08f, 0.08f), Mask(0, 1));
                case InHandManipulationScenario.SphereRotation:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Sphere,
                        "sphere-rotation", true,
                        C(0.30f, 0.25f, 0.62f, 0.08f, 0.08f),
                        C(0.32f, 0.72f, 0.22f, 0.08f, 0.08f), Mask(0, 1, 2));
                case InHandManipulationScenario.BoxRotation:
                    return PositiveStages(GraspGeometryTarget.SurfaceShape.Box,
                        "box-rotation", true,
                        C(0.30f, 0.26f, 0.62f, 0.42f, 0.08f),
                        C(0.32f, 0.72f, 0.22f, 0.42f, 0.08f), Mask(0, 1, 2, 3));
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
                S(prefix + "_reference", shape, StageAction.Reference, 3, mask,
                    start, start, requireRotationBasis: rotation),
                S(prefix + "_zero_finger_motion", shape,
                    StageAction.ZeroMotionNegativeControl, 5, mask, start, start),
                S(prefix + (rotation ? "_finger_rotation" : "_finger_translation"),
                    shape, rotation ? StageAction.ManipulateRotation :
                        StageAction.ManipulateTranslation, rotation ? 30 : 20,
                    mask, start, end),
                S(prefix + "_settle", shape, StageAction.Settle, 12, mask,
                    end, end),
                S(prefix + "_release", shape, StageAction.Release, 6, mask,
                    end, OpenCurls),
            };

        static Stage[] TransferStages()
        {
            int power = Mask(0, 1, 2, 3);
            int substituted = Mask(0, 1, 2, 4);
            int all = Mask(0, 1, 2, 3, 4);
            float[] baseCurls = C(0.45f, 0.45f, 0.45f, 0.45f, 0.10f);
            float[] allCurls = C(0.45f, 0.45f, 0.45f, 0.45f, 0.55f);
            float[] substitutedCurls = C(0.45f, 0.45f, 0.45f, 0.02f, 0.55f);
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
                S("transfer_release", GraspGeometryTarget.SurfaceShape.Box,
                    StageAction.Release, 6, all, allCurls, OpenCurls),
            };
        }

        static Stage[] RecoveryStages()
        {
            int mask = Mask(0, 1);
            float[] start = C(0.38f, 0.38f, 0.08f, 0.08f, 0.08f);
            float[] end = C(0.62f, 0.62f, 0.08f, 0.08f, 0.08f);
            return new[]
            {
                S("initial_acquire", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire, 40, mask, start, start),
                S("initial_reference", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Reference, 3, mask, start, start),
                S("tracking_loss", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.TrackingLost, 3, mask, start, start, 1, false),
                S("fresh_epoch_separation", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.RecoverySeparation, 5, mask, OpenCurls, OpenCurls, 2),
                S("fresh_epoch_reacquire", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire, 40, mask, start, start, 2),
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
            float[] curls = C(0.40f, 0.40f, 0.08f, 0.08f, 0.08f);
            Stage negative = S("wrist_motion_only",
                GraspGeometryTarget.SurfaceShape.Sphere,
                StageAction.WristNegativeControl, 14, mask, curls, curls);
            negative.WristDeltaM = new Vector3(0.02f, 0f, 0f);
            return new[]
            {
                S("negative_acquire", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire, 40, mask, curls, curls),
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
            float[] allCurls = C(0.45f, 0.45f, 0.45f, 0.45f, 0.55f);
            float[] littleCurls = C(0.45f, 0.45f, 0.45f, 0.02f, 0.55f);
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
            float[] start = C(0.38f, 0.38f, 0.08f, 0.08f, 0.08f);
            float[] end = C(0.64f, 0.64f, 0.08f, 0.08f, 0.08f);
            return new[]
            {
                S("slip_acquire", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire, 40, mask, start, start),
                S("slip_reference", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Reference, 3, mask, start, start),
                S("slip_limit_failure", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.SlipThresholdFailure, 5, mask, start, start),
                S("slip_recovery_separation",
                    GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.RecoverySeparation, 6, mask, OpenCurls, OpenCurls, 2),
                S("slip_fresh_epoch_reacquire",
                    GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire, 40, mask, start, start, 2),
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
            float[] curls = C(0.40f, 0.40f, 0.08f, 0.08f, 0.08f);
            return new[]
            {
                S("preset_acquire", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire, 40, mask, curls, curls),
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
            float[] pinchCurls = C(0.42f, 0.42f, 0.05f, 0.05f, 0.05f);
            float[] tripodCurls = C(0.42f, 0.42f, 0.52f, 0.05f, 0.05f);
            float[] powerCurls = C(0.42f, 0.42f, 0.52f, 0.52f, 0.05f);
            return new[]
            {
                S("mode_switch_acquire", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Acquire, 40, pinch, pinchCurls, pinchCurls),
                S("mode_power_reference", GraspGeometryTarget.SurfaceShape.Sphere,
                    StageAction.Reference, 3, power, powerCurls, powerCurls),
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
                case GraspGeometryTarget.SurfaceShape.Cylinder: return 80;
                case GraspGeometryTarget.SurfaceShape.Box: return 60;
                default: return 40;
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
