using System;
using System.Collections.Generic;
using System.Text;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp.Preview;
using Neuralife.VirtualHand.Interaction.Manipulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Interaction.Grasp.Physics
{
    /// <summary>Why an already-authorized preview command was not executed physically.</summary>
    public enum PhysicalGraspRefusal
    {
        None = 0,
        NotInitialized = 1,
        InvalidObjectId = 2,
        DuplicateObjectId = 3,
        MissingRigidbody = 4,
        MissingCollider = 5,
        InvalidProfile = 6,
        InvalidCommand = 7,
        DuplicateOrOutOfOrderCommand = 8,
        DuplicateOrOutOfOrderTransition = 9,
        UnknownObject = 10,
        AlreadyBound = 11,
        MissingBinding = 12,
        OwnerMismatch = 13,
        PreviousOwnerMismatch = 14,
        InvalidObservation = 15,
        StaleObservation = 16,
        InvalidPose = 17,
        ObjectPoseMismatch = 18,
        AnchorUnavailable = 19,
        ExistingConstraint = 20,
        PhysicsStateInvalid = 21,
        JointCreationFailed = 22,
        SlipExceeded = 23,
        /// <summary>The same observation identity was reused with a different target payload.</summary>
        ConflictingObservation = 24,
    }

    /// <summary>Terminal physical outcome. This is telemetry, not a coordinator transition.</summary>
    public enum PhysicalGraspTerminal
    {
        None = 0,
        Released = 1,
        Cancelled = 2,
        SlipDropped = 3,
        Reset = 4,
        InvalidPhysicsDropped = 5,
    }

    [Serializable]
    public struct PhysicalGraspExecutionResult
    {
        public bool Accepted;
        public PhysicalGraspRefusal Refusal;
        public int ObjectId;
        public GraspPreviewCommandType CommandType;
        public bool HasBinding;
        public ulong RecordSequence;

        internal static PhysicalGraspExecutionResult Accept(
            GraspPreviewCommand command, bool hasBinding, ulong recordSequence)
        {
            return new PhysicalGraspExecutionResult
            {
                Accepted = true,
                Refusal = PhysicalGraspRefusal.None,
                ObjectId = command.ObjectId,
                CommandType = command.Type,
                HasBinding = hasBinding,
                RecordSequence = recordSequence,
            };
        }

        internal static PhysicalGraspExecutionResult Reject(
            GraspPreviewCommand command, PhysicalGraspRefusal refusal, ulong recordSequence)
        {
            return new PhysicalGraspExecutionResult
            {
                Accepted = false,
                Refusal = refusal,
                ObjectId = command.ObjectId,
                CommandType = command.Type,
                HasBinding = false,
                RecordSequence = recordSequence,
            };
        }

        public override string ToString() => Refusal.ToString();
    }

    /// <summary>Serializable state plus direct runtime handles for focused tests and lab UI.</summary>
    [Serializable]
    public struct PhysicalGraspBindingSnapshot
    {
        public bool Valid;
        public int ObjectId;
        public FingerContactHand OwnerHand;
        public GraspMode Mode;
        public ulong LastCommandSequence;
        public ulong LastTransitionSequence;
        public ulong BindingGeneration;
        public long SourceEpoch;
        public long SourceRevision;
        public double AnchorTimestampS;
        public Vector3 PalmRelativePositionM;
        public Quaternion PalmRelativeRotationXyzw;
        public Vector3 DesiredWorldPositionM;
        public Quaternion DesiredWorldRotationXyzw;
        public Vector3 ActualWorldPositionM;
        public Quaternion ActualWorldRotationXyzw;
        public float PositionErrorM;
        public float AngularErrorDeg;
        public float SlipM;
        public float MaxObservedSlipM;
        public float AppliedForceLimitN;
        public float AppliedTorqueLimitNm;
        public bool Separated;
        public bool HasPendingRelativeTarget;
        public ulong LastRelativeTargetCommitStep;
        public ulong RelativeTargetCommitCount;
        [NonSerialized] public ConfigurableJoint Joint;
        [NonSerialized] public Rigidbody AnchorBody;
    }

    /// <summary>
    /// One deterministic NDJSON-ready record. The source and constraint model
    /// explicitly identify a Unity simulation approximation, never device truth.
    /// </summary>
    [Serializable]
    public struct PhysicalGraspRecord
    {
        public string schema_version;
        public string source;
        public string constraint_model;
        public ulong record_sequence;
        public double timestamp_s;
        public string event_type;
        public bool accepted;
        public string refusal;
        public string terminal;
        public int object_id;
        public string hand;
        public string previous_owner_hand;
        public string grasp_mode;
        public string command_type;
        public ulong command_sequence;
        public ulong transition_sequence;
        public long source_epoch;
        public long source_revision;
        public Vector3 actual_position_m;
        public Quaternion actual_rotation_xyzw;
        public Vector3 desired_position_m;
        public Quaternion desired_rotation_xyzw;
        public Vector3 palm_relative_position_m;
        public Quaternion palm_relative_rotation_xyzw;
        public float position_error_m;
        public float angular_error_deg;
        public float slip_m;
        public float max_slip_m;
        public float applied_force_limit_n;
        public float applied_torque_limit_nm;
        public float mass_kg;
        public float static_friction;
        public float dynamic_friction;
        public float linear_spring_n_per_m;
        public float linear_damper_n_s_per_m;
        public float angular_spring_nm_per_rad;
        public float angular_damper_nm_s_per_rad;
        public int solver_iterations;
        public int solver_velocity_iterations;
        public ulong binding_generation;
        public ulong host_physics_step;
        public float physics_step_dt_s;
        public bool relative_target_pending;
        public ulong relative_target_commit_count;
        public bool relative_target_clamped;
        public string note;
    }

    /// <summary>
    /// The sole runtime owner of physical grasp constraints. It consumes
    /// authorized preview commands; it does not read contacts, drain coordinator
    /// transitions, or synthesize ownership transitions on physical failure.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PhysicalGraspExecutor : MonoBehaviour, IGraspPreviewCommandSink
    {
        // v1.1 separates request queue/replacement from the one Host-step
        // physical commit. Consumers of v1 must not treat queued requests as
        // applied target motion.
        const string SchemaVersion = "neuralife.physical_grasp.v1.1.0";
        const string SimulationSource = "UNITY_SIMULATION";
        const string ConstraintApproximation = "SOFT_CONFIGURABLE_JOINT_APPROXIMATION";

        [Header("Lifecycle")]
        public bool initializeOnAwake = true;

        public bool physicsStepInFixedUpdate = true;
        public bool throwOnSubmitRefusal = true;

        [Header("Authorization checks")]
        [Min(0f)] public float objectPositionToleranceM = 0.05f;
        [Range(0f, 180f)] public float objectRotationToleranceDeg = 20f;

        [Header("Telemetry")]
        [Min(1)] public int maxRecordCount = 8192;

        [Header("Authorized in-hand target safety")]
        [Min(0.0001f)] public float maxRelativeTargetStepM = 0.003f;
        [Min(0.0001f)] public float maxRelativeTargetStepDeg = 3f;
        [Min(0.0001f)] public float maxRelativeTargetEnvelopeM = 0.03f;
        [Min(0.0001f)] public float maxRelativeTargetEnvelopeDeg = 45f;

        sealed class Binding
        {
            public PhysicalGraspBody Profile;
            public ConfigurableJoint Joint;
            public GameObject AnchorObject;
            public Rigidbody AnchorBody;
            public FingerContactHand OwnerHand;
            public GraspMode Mode;
            public ulong LastCommandSequence;
            public ulong LastTransitionSequence;
            public GraspObservationIdentity LastObservation;
            public ulong Generation;
            public bool HasRelativeTargetCursor;
            public GraspObservationIdentity LastRelativeTargetObservation;
            public double LastRelativeTargetTimestampS;
            public bool HasPendingRelativeTarget;
            public ulong PendingGeneration;
            public GraspObservationIdentity PendingObservation;
            public double PendingTimestampS;
            public Pose PendingPalmPose;
            public Pose PendingRequestedRelativePose;
            public bool PendingPreviewClamped;
            public bool HasLastCommittedPayload;
            public Pose LastCommittedPalmPose;
            public Pose LastCommittedRequestedRelativePose;
            public bool LastCommittedWasClamped;
            public ulong LastRelativeTargetCommitStep;
            public ulong RelativeTargetCommitCount;
            public Pose PalmPose;
            public double AnchorTimestampS;
            public Vector3 RelativePosition;
            public Quaternion RelativeRotation;
            public Vector3 ReferenceRelativePosition;
            public Quaternion ReferenceRelativeRotation;
            public Pose DesiredPose;
            public float PositionErrorM;
            public float AngularErrorDeg;
            public float SlipM;
            public float MaxObservedSlipM;
            public float DriveMassKg;
            public float AppliedForceLimitN;
            public float AppliedTorqueLimitNm;
            public bool Separated;
        }

        struct ObservationCursor
        {
            public bool HasValue;
            public long Epoch;
            public long Revision;
        }

        readonly Dictionary<int, PhysicalGraspBody> _objects =
            new Dictionary<int, PhysicalGraspBody>();
        readonly Dictionary<int, Binding> _bindings = new Dictionary<int, Binding>();
        readonly Dictionary<int, ulong> _lastTransitionByObject = new Dictionary<int, ulong>();
        readonly ObservationCursor[] _observationCursors = new ObservationCursor[2];
        readonly List<PhysicalGraspRecord> _records = new List<PhysicalGraspRecord>();
        readonly List<int> _dropBuffer = new List<int>();

        bool _initialized;
        bool _releasing;
        ulong _lastAcceptedCommandSequence;
        ulong _recordSequence;
        ulong _nextBindingGeneration;
        ulong _implicitPhysicsStepSequence;
        ulong _lastPhysicsStepSequence;
        ulong _activePhysicsStepSequence;
        float _activePhysicsStepDtS;
        double _simulationTimestampS;
        Binding _pendingReleaseEvidence;

        public bool IsInitialized => _initialized;
        public int RegisteredObjectCount => _objects.Count;
        public int ActiveBindingCount => _bindings.Count;
        public ulong LastAcceptedCommandSequence => _lastAcceptedCommandSequence;
        public IReadOnlyList<PhysicalGraspRecord> Records => _records;
        /// <summary>Read-only demo diagnostics: last physics step processed by the single executor.</summary>
        public ulong LastPhysicsStepSequence => _lastPhysicsStepSequence;
        /// <summary>Read-only demo diagnostics: true while any binding still carries a pending relative target.</summary>
        public bool HasPendingRelativeTarget
        {
            get
            {
                foreach (var pair in _bindings)
                    if (pair.Value.HasPendingRelativeTarget)
                        return true;
                return false;
            }
        }
        public PhysicalGraspExecutionResult LastResult { get; private set; }

        void Awake()
        {
            if (initializeOnAwake)
                Initialize();
        }

        void FixedUpdate()
        {
            if (_initialized && physicsStepInFixedUpdate)
                PhysicsStep(Time.fixedDeltaTime);
        }

        void OnDisable()
        {
            if (_initialized)
                ReleaseAll();
        }

        void OnDestroy()
        {
            if (_initialized)
                ReleaseAll();
        }

        public void Initialize()
        {
            // Additive labs, parked training props and local physics scenes
            // must not be imported into an unrelated executor on Awake.
            var scene = gameObject.scene.GetPhysicsScene();
            var local = new List<PhysicalGraspBody>();
            foreach (var body in FindObjectsOfType<PhysicalGraspBody>())
                if (body.isActiveAndEnabled && body.gameObject.scene.GetPhysicsScene() == scene)
                    local.Add(body);
            Initialize(local);
        }

        public void Initialize(IEnumerable<PhysicalGraspBody> bodies)
        {
            if (bodies == null)
                throw new ArgumentNullException(nameof(bodies));

            ReleaseAll();
            // Initialize starts a new deterministic execution session.  Do not
            // leak command/physics evidence (or sequence numbers) from the
            // previous lab scenario into the next exported NDJSON stream.
            _records.Clear();
            _recordSequence = 0;
            LastResult = default;
            _objects.Clear();
            _lastTransitionByObject.Clear();
            Array.Clear(_observationCursors, 0, _observationCursors.Length);
            _lastAcceptedCommandSequence = 0;
            _nextBindingGeneration = 0;
            _implicitPhysicsStepSequence = 0;
            _lastPhysicsStepSequence = 0;
            _activePhysicsStepSequence = 0;
            _activePhysicsStepDtS = 0f;
            _simulationTimestampS = 0d;
            _initialized = true;

            foreach (PhysicalGraspBody item in bodies)
            {
                if (!Register(item, out PhysicalGraspRefusal refusal))
                {
                    _initialized = false;
                    throw new InvalidOperationException("Physical grasp registration failed: " + refusal);
                }
            }
        }

        public bool Register(PhysicalGraspBody item, out PhysicalGraspRefusal refusal)
        {
            if (item == null)
            {
                refusal = PhysicalGraspRefusal.InvalidProfile;
                return false;
            }

            if (!item.TryValidate(out refusal, out _))
                return false;
            if (_objects.ContainsKey(item.objectId))
            {
                refusal = PhysicalGraspRefusal.DuplicateObjectId;
                return false;
            }
            foreach (PhysicalGraspBody registered in _objects.Values)
            {
                if (registered != null && registered.body == item.body)
                {
                    refusal = PhysicalGraspRefusal.DuplicateObjectId;
                    return false;
                }
            }

            item.ApplyProfile();
            _objects.Add(item.objectId, item);
            refusal = PhysicalGraspRefusal.None;
            return true;
        }

        public bool TryExecute(GraspPreviewCommand command, out PhysicalGraspExecutionResult result)
        {
            _pendingReleaseEvidence = null;
            _pendingTerminal = PhysicalGraspTerminal.None;
            PhysicalGraspRefusal refusal = ValidateCommand(command);
            if (refusal != PhysicalGraspRefusal.None)
                return Reject(command, refusal, out result);

            bool accepted;
            switch (command.Type)
            {
                case GraspPreviewCommandType.Attach:
                    accepted = TryAttach(command, out refusal);
                    break;
                case GraspPreviewCommandType.Update:
                    accepted = TryUpdate(command, out refusal);
                    break;
                case GraspPreviewCommandType.Transfer:
                    accepted = TryTransfer(command, out refusal);
                    break;
                case GraspPreviewCommandType.Release:
                    accepted = TryRelease(command, out refusal);
                    break;
                default:
                    accepted = false;
                    refusal = PhysicalGraspRefusal.InvalidCommand;
                    break;
            }

            if (!accepted)
                return Reject(command, refusal, out result);

            _lastAcceptedCommandSequence = command.CommandSequence;
            _lastTransitionByObject[command.ObjectId] = command.TransitionSequence;
            CommitObservation(command.Observation);
            ulong record = AppendCommandRecord(command, true, PhysicalGraspRefusal.None,
                PhysicalGraspTerminal.None, "authorized command applied");
            result = PhysicalGraspExecutionResult.Accept(
                command, _bindings.ContainsKey(command.ObjectId), record);
            LastResult = result;
            return true;
        }

        public void Submit(GraspPreviewCommand command)
        {
            if (TryExecute(command, out PhysicalGraspExecutionResult result))
                return;

            if (throwOnSubmitRefusal)
                throw new InvalidOperationException(
                    "Physical grasp command refused: " + result.Refusal +
                    " (object " + result.ObjectId + ", command " + result.CommandType + ")");
        }

        public bool UpdateAuthorizedAnchor(
            GraspObservationIdentity identity, Pose palmPose, double timestampS,
            out PhysicalGraspRefusal refusal)
        {
            if (!_initialized)
            {
                refusal = PhysicalGraspRefusal.NotInitialized;
                return false;
            }
            if (!identity.IsValid)
            {
                refusal = PhysicalGraspRefusal.InvalidObservation;
                return false;
            }
            if (!IsFinite(palmPose) || !Finite(timestampS) || timestampS < 0d)
            {
                refusal = PhysicalGraspRefusal.InvalidPose;
                return false;
            }
            if (IsStale(identity))
            {
                refusal = PhysicalGraspRefusal.StaleObservation;
                return false;
            }

            Pose normalizedPalm = NormalizePose(palmPose);
            bool found = false;
            foreach (Binding binding in _bindings.Values)
            {
                if (binding.OwnerHand != identity.Hand)
                    continue;
                found = true;
                if (identity.Epoch != binding.LastObservation.Epoch ||
                    Compare(identity, binding.LastObservation) < 0 ||
                    (Finite(binding.AnchorTimestampS) && timestampS < binding.AnchorTimestampS))
                {
                    refusal = PhysicalGraspRefusal.StaleObservation;
                    return false;
                }
                if (WouldExceedSlip(binding, palmPose))
                {
                    // A routed wrist may jump to an away/reset pose one frame
                    // before the coordinator emits Transfer or Release.  Keep
                    // the last safe anchor and let the authorized lifecycle
                    // command decide ownership instead of moving then dropping
                    // the joint from an unbounded anchor discontinuity.
                    refusal = PhysicalGraspRefusal.SlipExceeded;
                    return false;
                }
                if (!ValidatePendingAnchorOrder(binding, identity,
                        normalizedPalm, timestampS, out refusal))
                    return false;
            }

            if (!found)
            {
                refusal = PhysicalGraspRefusal.AnchorUnavailable;
                return false;
            }

            foreach (Binding binding in _bindings.Values)
            {
                if (binding.OwnerHand != identity.Hand)
                    continue;
                bool expiredPending = binding.HasPendingRelativeTarget &&
                    Compare(identity, binding.PendingObservation) > 0;
                if (expiredPending)
                    ClearPendingRelativeTarget(binding);
                binding.PalmPose = normalizedPalm;
                binding.AnchorTimestampS = timestampS;
                binding.LastObservation = identity;
                if (expiredPending)
                    AppendBindingRecord(binding, "relative_target_expired",
                        PhysicalGraspTerminal.None, PhysicalGraspRefusal.None,
                        "newer authorized palm observation expired an older pending target");
            }
            CommitObservation(identity);
            refusal = PhysicalGraspRefusal.None;
            return true;
        }

        public bool UpdateAuthorizedAnchor(
            FingerContactHand hand, long epoch, long revision, Pose palmPose,
            double timestampS, out PhysicalGraspRefusal refusal)
        {
            return UpdateAuthorizedAnchor(
                new GraspObservationIdentity(hand, epoch, revision), palmPose, timestampS, out refusal);
        }

        public bool UpdateAuthorizedAnchor(
            int objectId, GraspObservationIdentity identity, Pose palmPose,
            double timestampS, out PhysicalGraspRefusal refusal)
        {
            if (!_initialized)
            {
                refusal = PhysicalGraspRefusal.NotInitialized;
                return false;
            }
            if (!_bindings.TryGetValue(objectId, out Binding binding))
            {
                refusal = PhysicalGraspRefusal.MissingBinding;
                return false;
            }
            if (!identity.IsValid)
            {
                refusal = PhysicalGraspRefusal.InvalidObservation;
                return false;
            }
            if (identity.Hand != binding.OwnerHand)
            {
                refusal = PhysicalGraspRefusal.OwnerMismatch;
                return false;
            }
            if (!IsFinite(palmPose) || !Finite(timestampS) || timestampS < 0d)
            {
                refusal = PhysicalGraspRefusal.InvalidPose;
                return false;
            }
            if (IsStale(identity) || identity.Epoch != binding.LastObservation.Epoch ||
                Compare(identity, binding.LastObservation) < 0 ||
                (Finite(binding.AnchorTimestampS) && timestampS < binding.AnchorTimestampS))
            {
                refusal = PhysicalGraspRefusal.StaleObservation;
                return false;
            }
            if (WouldExceedSlip(binding, palmPose))
            {
                refusal = PhysicalGraspRefusal.SlipExceeded;
                return false;
            }
            Pose normalizedPalm = NormalizePose(palmPose);
            if (!ValidatePendingAnchorOrder(binding, identity,
                    normalizedPalm, timestampS, out refusal))
                return false;

            bool expiredPending = binding.HasPendingRelativeTarget &&
                Compare(identity, binding.PendingObservation) > 0;
            if (expiredPending)
                ClearPendingRelativeTarget(binding);
            binding.PalmPose = normalizedPalm;
            binding.AnchorTimestampS = timestampS;
            binding.LastObservation = identity;
            if (expiredPending)
                AppendBindingRecord(binding, "relative_target_expired",
                    PhysicalGraspTerminal.None, PhysicalGraspRefusal.None,
                    "newer authorized palm observation expired an older pending target");
            CommitObservation(identity);
            refusal = PhysicalGraspRefusal.None;
            return true;
        }

        /// <summary>
        /// Re-seeds the in-hand safety envelope from the current Rigidbody pose
        /// without changing owner, joint or contact state. The target is derived
        /// internally from the live body; callers cannot inject an arbitrary
        /// pose. This is used only at an authorized finger-constellation
        /// reference/rebase boundary after acquisition or finger substitution.
        /// </summary>
        public bool TryRebaseAuthorizedPalmRelativeTarget(
            int objectId, GraspObservationIdentity identity, Pose palmPose,
            double timestampS, out PhysicalGraspRefusal refusal)
        {
            if (!_initialized)
            {
                refusal = PhysicalGraspRefusal.NotInitialized;
                return false;
            }
            if (!_bindings.TryGetValue(objectId, out Binding binding))
            {
                refusal = PhysicalGraspRefusal.MissingBinding;
                return false;
            }
            if (!identity.IsValid)
            {
                refusal = PhysicalGraspRefusal.InvalidObservation;
                return false;
            }
            if (identity.Hand != binding.OwnerHand)
            {
                refusal = PhysicalGraspRefusal.OwnerMismatch;
                return false;
            }
            if (!IsFinite(palmPose) || !Finite(timestampS) || timestampS < 0d)
            {
                refusal = PhysicalGraspRefusal.InvalidPose;
                return false;
            }
            if (identity.Epoch != binding.LastObservation.Epoch ||
                IsStale(identity) || Compare(identity, binding.LastObservation) < 0 ||
                (Finite(binding.AnchorTimestampS) &&
                 timestampS < binding.AnchorTimestampS))
            {
                refusal = PhysicalGraspRefusal.StaleObservation;
                return false;
            }
            if (!ValidateLiveBinding(binding, out refusal))
                return false;

            if (!ValidateRebaseOrder(binding, identity, timestampS,
                    out refusal))
                return false;

            Rigidbody body = binding.Profile.body;
            if (!IsFinite(body.position) || !IsFinite(body.rotation))
            {
                refusal = PhysicalGraspRefusal.PhysicsStateInvalid;
                return false;
            }
            if (!IsFinite(binding.DesiredPose) ||
                Vector3.Distance(body.position, binding.DesiredPose.position) >
                    binding.Profile.maxSlipM)
            {
                refusal = PhysicalGraspRefusal.SlipExceeded;
                return false;
            }
            Pose normalizedPalm = NormalizePose(palmPose);
            Quaternion inversePalm = Quaternion.Inverse(normalizedPalm.rotation);
            Vector3 relativePosition =
                inversePalm * (body.position - normalizedPalm.position);
            Quaternion relativeRotation = Normalize(inversePalm * body.rotation);
            if (!IsFinite(relativePosition) || !IsFinite(relativeRotation))
            {
                refusal = PhysicalGraspRefusal.InvalidPose;
                return false;
            }

            // A contact-set rebase is a new logical binding generation even
            // though it deliberately keeps the one physical Joint. Any target
            // queued against the previous contact constellation must expire.
            AdvanceBindingGeneration(binding);
            binding.PalmPose = normalizedPalm;
            binding.RelativePosition = relativePosition;
            binding.RelativeRotation = relativeRotation;
            binding.ReferenceRelativePosition = relativePosition;
            binding.ReferenceRelativeRotation = relativeRotation;
            binding.DesiredPose = new Pose(body.position, Normalize(body.rotation));
            binding.PositionErrorM = 0f;
            binding.AngularErrorDeg = 0f;
            binding.SlipM = 0f;
            binding.LastObservation = identity;
            binding.AnchorTimestampS = timestampS;
            CommitRelativeTargetOrder(binding, identity, timestampS);
            CommitObservation(identity);
            AppendBindingRecord(binding, "relative_rebase",
                PhysicalGraspTerminal.None, PhysicalGraspRefusal.None,
                "authorized target envelope rebased from live Rigidbody pose");
            refusal = PhysicalGraspRefusal.None;
            return true;
        }

        /// <summary>
        /// Queues one absolute palm-local target for the existing soft
        /// constraint without creating a second constraint or changing
        /// contact/ownership state. The target is committed only by the next
        /// distinct Host physics-step identity.
        /// The caller must present the live binding owner and the same source
        /// epoch. A strictly newer identity replaces pending work; an exact
        /// identity/payload replay is idempotent and a conflicting replay is
        /// refused. Source timestamp may repeat but may never regress.
        /// Requested motion is bounded first against the pose captured at
        /// Attach/Transfer and then once against the previous committed target.
        /// </summary>
        public bool TryUpdateAuthorizedPalmRelativeTarget(
            int objectId, GraspObservationIdentity identity, Pose palmPose,
            Pose requestedPalmRelativePose, double timestampS,
            out PhysicalGraspRefusal refusal, out bool targetClamped)
        {
            targetClamped = false;
            if (!_initialized)
            {
                refusal = PhysicalGraspRefusal.NotInitialized;
                return false;
            }
            if (!_bindings.TryGetValue(objectId, out Binding binding))
            {
                refusal = PhysicalGraspRefusal.MissingBinding;
                return false;
            }
            if (!identity.IsValid)
            {
                refusal = PhysicalGraspRefusal.InvalidObservation;
                return false;
            }
            if (identity.Hand != binding.OwnerHand)
            {
                refusal = PhysicalGraspRefusal.OwnerMismatch;
                return false;
            }
            if (!IsFinite(palmPose) || !IsFinite(requestedPalmRelativePose) ||
                !Finite(timestampS) || timestampS < 0d)
            {
                refusal = PhysicalGraspRefusal.InvalidPose;
                return false;
            }
            if (!Finite(maxRelativeTargetStepM) || maxRelativeTargetStepM <= 0f ||
                !Finite(maxRelativeTargetStepDeg) || maxRelativeTargetStepDeg <= 0f ||
                !Finite(maxRelativeTargetEnvelopeM) || maxRelativeTargetEnvelopeM <= 0f ||
                !Finite(maxRelativeTargetEnvelopeDeg) || maxRelativeTargetEnvelopeDeg <= 0f)
            {
                refusal = PhysicalGraspRefusal.InvalidProfile;
                return false;
            }
            if (identity.Epoch != binding.LastObservation.Epoch ||
                IsStale(identity) || Compare(identity, binding.LastObservation) < 0 ||
                (Finite(binding.AnchorTimestampS) && timestampS < binding.AnchorTimestampS))
            {
                refusal = PhysicalGraspRefusal.StaleObservation;
                return false;
            }
            if (!ValidateLiveBinding(binding, out refusal))
                return false;

            Rigidbody body = binding.Profile.body;
            if (!IsFinite(body.position) || !IsFinite(body.rotation))
            {
                refusal = PhysicalGraspRefusal.PhysicsStateInvalid;
                return false;
            }

            Pose normalizedPalm = NormalizePose(palmPose);
            Pose requested = NormalizePose(requestedPalmRelativePose);

            // The pending cursor is object/binding scoped. An exact replay is
            // idempotent; reusing the same identity for another payload is an
            // explicit conflict rather than a second physical target update.
            if (binding.HasPendingRelativeTarget)
            {
                int pendingComparison = Compare(identity,
                    binding.PendingObservation);
                if (pendingComparison < 0 ||
                    (Finite(binding.PendingTimestampS) &&
                     timestampS < binding.PendingTimestampS))
                {
                    refusal = PhysicalGraspRefusal.StaleObservation;
                    return false;
                }
                if (pendingComparison == 0)
                {
                    if (!SameTargetPayload(binding.PendingPalmPose,
                            binding.PendingRequestedRelativePose,
                            binding.PendingTimestampS, normalizedPalm,
                            requested, timestampS))
                    {
                        refusal = PhysicalGraspRefusal.ConflictingObservation;
                        return false;
                    }

                    targetClamped = binding.PendingPreviewClamped;
                    AppendBindingRecord(binding, "relative_target_duplicate",
                        PhysicalGraspTerminal.None, PhysicalGraspRefusal.None,
                        "exact pending target replay accepted as an idempotent no-op");
                    refusal = PhysicalGraspRefusal.None;
                    return true;
                }
            }
            else if (binding.HasRelativeTargetCursor)
            {
                int committedComparison = Compare(identity,
                    binding.LastRelativeTargetObservation);
                if (committedComparison < 0 ||
                    (Finite(binding.LastRelativeTargetTimestampS) &&
                     timestampS < binding.LastRelativeTargetTimestampS))
                {
                    refusal = PhysicalGraspRefusal.StaleObservation;
                    return false;
                }
                if (committedComparison == 0)
                {
                    if (!binding.HasLastCommittedPayload ||
                        !SameTargetPayload(binding.LastCommittedPalmPose,
                            binding.LastCommittedRequestedRelativePose,
                            binding.LastRelativeTargetTimestampS,
                            normalizedPalm, requested, timestampS))
                    {
                        refusal = PhysicalGraspRefusal.ConflictingObservation;
                        return false;
                    }

                    targetClamped = binding.LastCommittedWasClamped;
                    AppendBindingRecord(binding, "relative_target_duplicate",
                        PhysicalGraspTerminal.None, PhysicalGraspRefusal.None,
                        "exact committed target replay accepted as an idempotent no-op");
                    refusal = PhysicalGraspRefusal.None;
                    return true;
                }
            }

            ComputeBoundedRelativeTarget(binding, requested,
                maxRelativeTargetStepM, maxRelativeTargetStepDeg,
                out Vector3 previewPosition, out Quaternion previewRotation,
                out targetClamped);
            Pose desired = Compose(normalizedPalm, previewPosition,
                previewRotation);
            if (!IsFinite(desired) ||
                Vector3.Distance(body.position, desired.position) > binding.Profile.maxSlipM)
            {
                targetClamped = false;
                refusal = PhysicalGraspRefusal.SlipExceeded;
                return false;
            }

            bool replaced = binding.HasPendingRelativeTarget;
            binding.HasPendingRelativeTarget = true;
            binding.PendingGeneration = binding.Generation;
            binding.PendingObservation = identity;
            binding.PendingTimestampS = timestampS;
            binding.PendingPalmPose = normalizedPalm;
            binding.PendingRequestedRelativePose = requested;
            binding.PendingPreviewClamped = targetClamped;
            binding.LastObservation = identity;
            binding.AnchorTimestampS = timestampS;
            CommitObservation(identity);
            AppendBindingRecord(binding,
                replaced ? "relative_target_replaced" : "relative_target_queued",
                PhysicalGraspTerminal.None, PhysicalGraspRefusal.None,
                replaced
                    ? "newer absolute target replaced the pending request without applying another clamp"
                    : "authorized absolute target queued for the next host physics step");
            refusal = PhysicalGraspRefusal.None;
            return true;
        }

        void TryCommitPendingRelativeTarget(Binding binding,
            ulong hostPhysicsStep, float fixedDeltaTime)
        {
            if (binding == null || !binding.HasPendingRelativeTarget)
                return;

            if (binding.PendingGeneration != binding.Generation ||
                binding.PendingObservation.Hand != binding.OwnerHand ||
                Compare(binding.PendingObservation,
                    binding.LastObservation) != 0 ||
                !Finite(binding.AnchorTimestampS) ||
                Math.Abs(binding.PendingTimestampS -
                    binding.AnchorTimestampS) > 1e-9d)
            {
                GraspObservationIdentity refusedIdentity =
                    binding.PendingObservation;
                ClearPendingRelativeTarget(binding);
                AppendBindingRecord(binding, "relative_target_commit_refused",
                    PhysicalGraspTerminal.None,
                    PhysicalGraspRefusal.StaleObservation,
                    "pending target belonged to an expired binding generation",
                    refusedIdentity);
                return;
            }

            float stepScale = fixedDeltaTime / 0.02f;
            float positionStepM = maxRelativeTargetStepM * stepScale;
            float rotationStepDeg = maxRelativeTargetStepDeg * stepScale;
            Pose requested = binding.PendingRequestedRelativePose;
            ComputeBoundedRelativeTarget(binding, requested,
                positionStepM, rotationStepDeg,
                out Vector3 nextPosition, out Quaternion nextRotation,
                out bool targetClamped);
            Pose desired = Compose(binding.PendingPalmPose,
                nextPosition, nextRotation);
            Rigidbody body = binding.Profile != null ? binding.Profile.body : null;
            if (body == null || !IsFinite(desired) ||
                !IsFinite(body.position) || !IsFinite(body.rotation) ||
                Vector3.Distance(body.position, desired.position) >
                    binding.Profile.maxSlipM)
            {
                GraspObservationIdentity refusedIdentity =
                    binding.PendingObservation;
                ClearPendingRelativeTarget(binding);
                AppendBindingRecord(binding, "relative_target_commit_refused",
                    PhysicalGraspTerminal.None,
                    body == null || !IsFinite(desired) ||
                    !IsFinite(body.position) || !IsFinite(body.rotation)
                        ? PhysicalGraspRefusal.PhysicsStateInvalid
                        : PhysicalGraspRefusal.SlipExceeded,
                    "pending target failed live physics validation at consumption",
                    refusedIdentity);
                return;
            }

            GraspObservationIdentity committedIdentity =
                binding.PendingObservation;
            double committedTimestampS = binding.PendingTimestampS;
            Pose committedPalm = binding.PendingPalmPose;
            Pose committedRequested = binding.PendingRequestedRelativePose;

            binding.PalmPose = committedPalm;
            binding.RelativePosition = nextPosition;
            binding.RelativeRotation = Normalize(nextRotation);
            binding.DesiredPose = desired;
            binding.AnchorTimestampS = committedTimestampS;
            CommitRelativeTargetOrder(binding, committedIdentity,
                committedTimestampS);
            binding.HasLastCommittedPayload = true;
            binding.LastCommittedPalmPose = committedPalm;
            binding.LastCommittedRequestedRelativePose = committedRequested;
            binding.LastCommittedWasClamped = targetClamped;
            binding.LastRelativeTargetCommitStep = hostPhysicsStep;
            binding.RelativeTargetCommitCount++;
            ClearPendingRelativeTarget(binding);

            AppendBindingRecord(binding, "relative_target_commit",
                PhysicalGraspTerminal.None, PhysicalGraspRefusal.None,
                targetClamped
                    ? "latest absolute target committed once for this host step with safety clamp"
                    : "latest absolute target committed once for this host step",
                committedIdentity, targetClamped);
        }

        void ComputeBoundedRelativeTarget(Binding binding, Pose requested,
            float positionStepM, float rotationStepDeg,
            out Vector3 nextPosition, out Quaternion nextRotation,
            out bool targetClamped)
        {
            Vector3 envelopedPosition = binding.ReferenceRelativePosition +
                Vector3.ClampMagnitude(
                    requested.position - binding.ReferenceRelativePosition,
                    maxRelativeTargetEnvelopeM);
            Quaternion envelopedRotation = Quaternion.RotateTowards(
                binding.ReferenceRelativeRotation, requested.rotation,
                maxRelativeTargetEnvelopeDeg);
            nextPosition = Vector3.MoveTowards(binding.RelativePosition,
                envelopedPosition, Mathf.Max(0f, positionStepM));
            nextRotation = Quaternion.RotateTowards(binding.RelativeRotation,
                envelopedRotation, Mathf.Max(0f, rotationStepDeg));
            targetClamped =
                Vector3.Distance(requested.position, nextPosition) > 1e-7f ||
                Quaternion.Angle(requested.rotation, nextRotation) > 1e-4f;
        }

        static bool SameTargetPayload(Pose leftPalm, Pose leftTarget,
            double leftTimestampS, Pose rightPalm, Pose rightTarget,
            double rightTimestampS)
        {
            return Math.Abs(leftTimestampS - rightTimestampS) <= 1e-9d &&
                   SamePose(leftPalm, rightPalm) &&
                   SamePose(leftTarget, rightTarget);
        }

        static bool ValidatePendingAnchorOrder(Binding binding,
            GraspObservationIdentity identity, Pose normalizedPalm,
            double timestampS, out PhysicalGraspRefusal refusal)
        {
            if (binding == null || !binding.HasPendingRelativeTarget)
            {
                refusal = PhysicalGraspRefusal.None;
                return true;
            }

            int comparison = Compare(identity, binding.PendingObservation);
            if (comparison < 0)
            {
                refusal = PhysicalGraspRefusal.StaleObservation;
                return false;
            }
            if (comparison == 0 &&
                (!SamePose(binding.PendingPalmPose, normalizedPalm) ||
                 Math.Abs(binding.PendingTimestampS - timestampS) > 1e-9d))
            {
                refusal = PhysicalGraspRefusal.ConflictingObservation;
                return false;
            }

            refusal = PhysicalGraspRefusal.None;
            return true;
        }

        static bool SamePose(Pose left, Pose right)
        {
            if (Vector3.SqrMagnitude(left.position - right.position) > 1e-12f)
                return false;
            Quaternion a = Normalize(left.rotation);
            Quaternion b = Normalize(right.rotation);
            return 1f - Mathf.Abs(Quaternion.Dot(a, b)) <= 1e-6f;
        }

        static void ClearPendingRelativeTarget(Binding binding)
        {
            if (binding == null)
                return;
            binding.HasPendingRelativeTarget = false;
            binding.PendingGeneration = 0;
            binding.PendingObservation = default;
            binding.PendingTimestampS = double.NaN;
            binding.PendingPalmPose = Pose.identity;
            binding.PendingRequestedRelativePose = Pose.identity;
            binding.PendingPreviewClamped = false;
        }

        void AdvanceBindingGeneration(Binding binding)
        {
            ClearPendingRelativeTarget(binding);
            binding.Generation = NextBindingGeneration();
            binding.HasRelativeTargetCursor = false;
            binding.LastRelativeTargetObservation = default;
            binding.LastRelativeTargetTimestampS = double.NaN;
            binding.HasLastCommittedPayload = false;
            binding.LastCommittedPalmPose = Pose.identity;
            binding.LastCommittedRequestedRelativePose = Pose.identity;
            binding.LastCommittedWasClamped = false;
        }

        ulong NextBindingGeneration()
        {
            _nextBindingGeneration++;
            if (_nextBindingGeneration == 0)
                _nextBindingGeneration++;
            return _nextBindingGeneration;
        }

        static bool WouldExceedSlip(Binding binding, Pose candidatePalmPose)
        {
            if (binding == null || binding.Profile == null || binding.Profile.body == null ||
                !Finite(binding.Profile.maxSlipM) || binding.Profile.maxSlipM <= 0f)
                return true;

            Pose normalizedPalm = NormalizePose(candidatePalmPose);
            Pose candidateDesired = Compose(normalizedPalm,
                binding.RelativePosition, binding.RelativeRotation);
            return !IsFinite(candidateDesired) ||
                   Vector3.Distance(binding.Profile.body.position,
                       candidateDesired.position) > binding.Profile.maxSlipM;
        }

#if UNITY_EDITOR
        // Only used by explicit replay studies. Authorization, slip and
        // reporting still use the original, unfiltered desired pose.
        internal Func<PhysicalGraspBindingSnapshot,Pose,float,Pose> ReplayDrive { get; set; }
#endif
        public void PhysicsStep()
        {
            PhysicsStep(Time.fixedDeltaTime);
        }

        public void PhysicsStep(float fixedDeltaTime)
        {
            ulong hostStep = ++_implicitPhysicsStepSequence;
            PhysicsStep(hostStep, fixedDeltaTime);
        }

        /// <summary>
        /// Advances the sole physical executor once for a caller-owned Host
        /// physics-step identity. Replaying the same or an older identity is a
        /// no-op: time, targets, anchors and evidence do not advance twice.
        /// </summary>
        public bool PhysicsStep(ulong hostPhysicsStep, float fixedDeltaTime)
        {
            if (!_initialized || hostPhysicsStep == 0 ||
                !Finite(fixedDeltaTime) || fixedDeltaTime <= 0f ||
                hostPhysicsStep <= _lastPhysicsStepSequence)
                return false;

            _lastPhysicsStepSequence = hostPhysicsStep;
            if (_implicitPhysicsStepSequence < hostPhysicsStep)
                _implicitPhysicsStepSequence = hostPhysicsStep;
            _activePhysicsStepSequence = hostPhysicsStep;
            _activePhysicsStepDtS = fixedDeltaTime;
            _simulationTimestampS += fixedDeltaTime;
            _dropBuffer.Clear();

            try
            {
                foreach (KeyValuePair<int, Binding> pair in _bindings)
                {
                    Binding binding = pair.Value;
                    Rigidbody body = binding.Profile != null ? binding.Profile.body : null;
                    if (!ValidateLiveBinding(binding, out _) ||
                        body == null ||
                        !IsFinite(body.position) || !IsFinite(body.rotation))
                    {
                        _dropBuffer.Add(pair.Key);
                        continue;
                    }

                    // A poured or cut load can change during a single grasp. Keep the
                    // joint's damping in sync without rewriting unchanged drives.
                    if (!binding.Separated && binding.DriveMassKg != binding.Profile.massKg)
                        ConfigureDrives(binding);
                    TryCommitPendingRelativeTarget(binding, hostPhysicsStep,
                        fixedDeltaTime);

                    Pose desired = Compose(binding.PalmPose,
                        binding.RelativePosition, binding.RelativeRotation);
                    if (!IsFinite(desired))
                    {
                        _dropBuffer.Add(pair.Key);
                        continue;
                    }

                    binding.DesiredPose = desired;
                    Pose drive = desired;
#if UNITY_EDITOR
                    if (ReplayDrive != null && TryGetBinding(pair.Key, out var snapshot))
                    {
                        drive = ReplayDrive(snapshot, binding.PalmPose, fixedDeltaTime);
                        if (!IsFinite(drive) ||
                            Vector3.Distance(body.position, drive.position) > binding.Profile.maxSlipM)
                        {
                            _dropBuffer.Add(pair.Key);
                            continue;
                        }
                    }
#endif
                    binding.AnchorBody.MovePosition(drive.position);
                    binding.AnchorBody.MoveRotation(drive.rotation);
                    binding.PositionErrorM = Vector3.Distance(body.position, desired.position);
                    // Keep small physical tracking errors visible, using the same shortest arc
                    // as the palm diagnostics even for opposite quaternion signs.
                    binding.AngularErrorDeg = PalmRelativePoseSample.GeodesicAngleRad(body.rotation, desired.rotation) * Mathf.Rad2Deg;
                    binding.SlipM = binding.PositionErrorM;
                    binding.MaxObservedSlipM = Mathf.Max(binding.MaxObservedSlipM, binding.SlipM);

                    if (!Finite(binding.PositionErrorM) || !Finite(binding.AngularErrorDeg) ||
                        binding.SlipM > binding.Profile.maxSlipM)
                    {
                        _dropBuffer.Add(pair.Key);
                        continue;
                    }

                    AppendBindingRecord(binding, "physics_step", PhysicalGraspTerminal.None,
                        PhysicalGraspRefusal.None, "soft-drive tracking sample");
                }

                for (int i = 0; i < _dropBuffer.Count; i++)
                {
                    int objectId = _dropBuffer[i];
                    if (!_bindings.TryGetValue(objectId, out Binding binding))
                        continue;

                    bool slipExceeded = binding.Profile != null &&
                        Finite(binding.SlipM) && binding.SlipM > binding.Profile.maxSlipM;
                    DropBinding(binding,
                        slipExceeded ? PhysicalGraspTerminal.SlipDropped : PhysicalGraspTerminal.InvalidPhysicsDropped,
                        slipExceeded ? PhysicalGraspRefusal.SlipExceeded : PhysicalGraspRefusal.PhysicsStateInvalid,
                        slipExceeded
                            ? "max slip exceeded; physical binding dropped without coordinator transition"
                            : "non-finite/missing physics state; physical binding dropped without coordinator transition");
                }
                _dropBuffer.Clear();
                return true;
            }
            finally
            {
                _activePhysicsStepSequence = 0;
                _activePhysicsStepDtS = 0f;
            }
        }

        public void ReleaseAll()
        {
            if (_releasing || _bindings.Count == 0)
                return;

            _releasing = true;
            _dropBuffer.Clear();
            foreach (int objectId in _bindings.Keys)
                _dropBuffer.Add(objectId);
            for (int i = 0; i < _dropBuffer.Count; i++)
            {
                if (_bindings.TryGetValue(_dropBuffer[i], out Binding binding))
                    DropBinding(binding, PhysicalGraspTerminal.Reset,
                        PhysicalGraspRefusal.None, "executor reset released physical binding");
            }
            _dropBuffer.Clear();
            _releasing = false;
        }

        // ADL samples after the solver. Check the last committed physical target
        // before a second render update can turn a real slip into a normal Up.
        // Never advance a physics step or consume a pending target here.
        internal bool CheckSettledBinding(int id)
        {
            if(!_bindings.TryGetValue(id,out var b))return false;
            if(!ValidateLiveBinding(b,out _) || !IsFinite(b.DesiredPose) ||
                !IsFinite(b.Profile.body.position) || !IsFinite(b.Profile.body.rotation) ||
                !Finite(b.Profile.maxSlipM) || b.Profile.maxSlipM<=0)
            {
                DropBinding(b,PhysicalGraspTerminal.InvalidPhysicsDropped,
                    PhysicalGraspRefusal.PhysicsStateInvalid,"invalid post-solver state");
                return false;
            }
            float distance=Vector3.Distance(b.Profile.body.position,b.DesiredPose.position);
            if(distance<=b.Profile.maxSlipM)return true;
            b.SlipM=b.PositionErrorM=distance;
            b.MaxObservedSlipM=Mathf.Max(b.MaxObservedSlipM,distance);
            b.AngularErrorDeg=PalmRelativePoseSample.GeodesicAngleRad(b.Profile.body.rotation,b.DesiredPose.rotation)*Mathf.Rad2Deg;
            DropBinding(b,Finite(distance)?PhysicalGraspTerminal.SlipDropped:PhysicalGraspTerminal.InvalidPhysicsDropped,
                Finite(distance)?PhysicalGraspRefusal.SlipExceeded:PhysicalGraspRefusal.PhysicsStateInvalid,
                "post-solver body outside last committed target");
            return false;
        }

        internal bool TryGetApprovedPalm(int id, FingerContactHand owner, out Pose pose)
        {
            pose=default;
            if(!_bindings.TryGetValue(id,out var b) || b.OwnerHand!=owner)return false;
            pose=b.PalmPose;
            return IsFinite(pose);
        }

        public bool TryGetBinding(int objectId, out PhysicalGraspBindingSnapshot snapshot)
        {
            if (!_bindings.TryGetValue(objectId, out Binding binding) || binding.Profile == null)
            {
                snapshot = default;
                return false;
            }

            Rigidbody body = binding.Profile.body;
            snapshot = new PhysicalGraspBindingSnapshot
            {
                Valid = body != null && binding.Joint != null && binding.AnchorBody != null,
                ObjectId = objectId,
                OwnerHand = binding.OwnerHand,
                Mode = binding.Mode,
                LastCommandSequence = binding.LastCommandSequence,
                LastTransitionSequence = binding.LastTransitionSequence,
                BindingGeneration = binding.Generation,
                SourceEpoch = binding.LastObservation.Epoch,
                SourceRevision = binding.LastObservation.Revision,
                AnchorTimestampS = binding.AnchorTimestampS,
                PalmRelativePositionM = binding.RelativePosition,
                PalmRelativeRotationXyzw = binding.RelativeRotation,
                DesiredWorldPositionM = binding.DesiredPose.position,
                DesiredWorldRotationXyzw = binding.DesiredPose.rotation,
                ActualWorldPositionM = body != null ? body.position : default,
                ActualWorldRotationXyzw = body != null ? body.rotation : Quaternion.identity,
                PositionErrorM = binding.PositionErrorM,
                AngularErrorDeg = binding.AngularErrorDeg,
                SlipM = binding.SlipM,
                MaxObservedSlipM = binding.MaxObservedSlipM,
                Separated = binding.Separated,
                AppliedForceLimitN = binding.AppliedForceLimitN,
                AppliedTorqueLimitNm = binding.AppliedTorqueLimitNm,
                HasPendingRelativeTarget = binding.HasPendingRelativeTarget,
                LastRelativeTargetCommitStep = binding.LastRelativeTargetCommitStep,
                RelativeTargetCommitCount = binding.RelativeTargetCommitCount,
                Joint = binding.Joint,
                AnchorBody = binding.AnchorBody,
            };
            return true;
        }

        public string BuildNdjson()
        {
            var builder = new StringBuilder(_records.Count * 512);
            for (int i = 0; i < _records.Count; i++)
            {
                if (i > 0)
                    builder.Append('\n');
                builder.Append(JsonUtility.ToJson(_records[i], false));
            }
            return builder.ToString();
        }

        PhysicalGraspRefusal ValidateCommand(GraspPreviewCommand command)
        {
            if (!_initialized)
                return PhysicalGraspRefusal.NotInitialized;
            if (command.ObjectId <= 0)
                return PhysicalGraspRefusal.InvalidObjectId;
            if ((uint)command.Type > (uint)GraspPreviewCommandType.Release ||
                (uint)command.OwnerHand > (uint)FingerContactHand.Right ||
                (uint)command.Mode > (uint)GraspMode.FingerCage)
                return PhysicalGraspRefusal.InvalidCommand;
            if (command.CommandSequence == 0 ||
                command.CommandSequence <= _lastAcceptedCommandSequence)
                return PhysicalGraspRefusal.DuplicateOrOutOfOrderCommand;
            if (command.TransitionSequence == 0 ||
                (_lastTransitionByObject.TryGetValue(command.ObjectId, out ulong lastTransition) &&
                 command.TransitionSequence <= lastTransition))
                return PhysicalGraspRefusal.DuplicateOrOutOfOrderTransition;
            if (!command.Observation.IsValid || command.Observation.Hand != command.OwnerHand)
                return PhysicalGraspRefusal.InvalidObservation;
            if (IsStale(command.Observation))
                return PhysicalGraspRefusal.StaleObservation;

            bool terminal = command.Type == GraspPreviewCommandType.Release;
            if (terminal == command.HasPoses)
                return PhysicalGraspRefusal.InvalidCommand;
            if (!terminal && command.Mode == GraspMode.None)
                return PhysicalGraspRefusal.InvalidCommand;
            if (!terminal && (!IsFinite(command.ObjectPose) || !IsFinite(command.AnchorPose)))
                return PhysicalGraspRefusal.InvalidPose;
            if (command.Type == GraspPreviewCommandType.Transfer)
            {
                if (!command.HasPreviousOwner || !command.PreviousOwnerHand.HasValue ||
                    command.PreviousOwnerHand.Value == command.OwnerHand)
                    return PhysicalGraspRefusal.PreviousOwnerMismatch;
            }
            else if (command.HasPreviousOwner || command.PreviousOwnerHand.HasValue)
            {
                return PhysicalGraspRefusal.InvalidCommand;
            }
            return PhysicalGraspRefusal.None;
        }

        bool TryAttach(GraspPreviewCommand command, out PhysicalGraspRefusal refusal)
        {
            if (!_objects.TryGetValue(command.ObjectId, out PhysicalGraspBody profile))
            {
                refusal = PhysicalGraspRefusal.UnknownObject;
                return false;
            }
            if (profile == null)
            {
                refusal = PhysicalGraspRefusal.PhysicsStateInvalid;
                return false;
            }
            if (!profile.TryValidate(out refusal, out _))
                return false;
            if (_bindings.ContainsKey(command.ObjectId))
            {
                refusal = PhysicalGraspRefusal.AlreadyBound;
                return false;
            }
            if (!PoseMatches(profile.body, command.ObjectPose))
            {
                refusal = PhysicalGraspRefusal.ObjectPoseMismatch;
                return false;
            }
            Joint[] existing = profile.body.GetComponents<Joint>();
            if (existing != null && existing.Length > 0)
            {
                refusal = PhysicalGraspRefusal.ExistingConstraint;
                return false;
            }

            Binding binding = null;
            try
            {
                Pose palmPose = NormalizePose(command.AnchorPose);
                Pose actualPose = new Pose(profile.body.position, Normalize(profile.body.rotation));
                binding = new Binding
                {
                    Profile = profile,
                    Generation = NextBindingGeneration(),
                    OwnerHand = command.OwnerHand,
                    Mode = command.Mode,
                    LastCommandSequence = command.CommandSequence,
                    LastTransitionSequence = command.TransitionSequence,
                    LastObservation = command.Observation,
                    HasRelativeTargetCursor = false,
                    LastRelativeTargetTimestampS = double.NaN,
                    PalmPose = palmPose,
                    AnchorTimestampS = double.NaN,
                    RelativePosition = Quaternion.Inverse(palmPose.rotation) *
                                       (actualPose.position - palmPose.position),
                    RelativeRotation = Normalize(Quaternion.Inverse(palmPose.rotation) * actualPose.rotation),
                    DesiredPose = actualPose,
                };
                binding.ReferenceRelativePosition = binding.RelativePosition;
                binding.ReferenceRelativeRotation = binding.RelativeRotation;

                CreateConstraint(binding, actualPose);
                ConfigureDrives(binding);
                _bindings.Add(command.ObjectId, binding);
                refusal = PhysicalGraspRefusal.None;
                return true;
            }
            catch (Exception)
            {
                if (binding != null)
                    DisableAndDestroyConstraint(binding);
                refusal = PhysicalGraspRefusal.JointCreationFailed;
                return false;
            }
        }

        bool TryUpdate(GraspPreviewCommand command, out PhysicalGraspRefusal refusal)
        {
            if (!_bindings.TryGetValue(command.ObjectId, out Binding binding))
            {
                refusal = PhysicalGraspRefusal.MissingBinding;
                return false;
            }
            if (binding.OwnerHand != command.OwnerHand)
            {
                refusal = PhysicalGraspRefusal.OwnerMismatch;
                return false;
            }
            if (command.Observation.Epoch != binding.LastObservation.Epoch)
            {
                refusal = PhysicalGraspRefusal.StaleObservation;
                return false;
            }
            if (!ValidateLiveBinding(binding, out refusal))
                return false;
            if (!PoseMatches(binding.Profile.body, command.ObjectPose))
            {
                refusal = PhysicalGraspRefusal.ObjectPoseMismatch;
                return false;
            }

            binding.Mode = command.Mode;
            // A coordinator composition update invalidates an unconsumed
            // target from the previous participating-finger set. The Stage 2
            // caller must explicitly rebase before queuing another target.
            ClearPendingRelativeTarget(binding);
            binding.LastCommandSequence = command.CommandSequence;
            binding.LastTransitionSequence = command.TransitionSequence;
            binding.LastObservation = command.Observation;
            binding.PalmPose = NormalizePose(command.AnchorPose);
            ConfigureDrives(binding);
            refusal = PhysicalGraspRefusal.None;
            return true;
        }

        bool TryTransfer(GraspPreviewCommand command, out PhysicalGraspRefusal refusal)
        {
            if (!_bindings.TryGetValue(command.ObjectId, out Binding binding))
            {
                refusal = PhysicalGraspRefusal.MissingBinding;
                return false;
            }
            if (!command.PreviousOwnerHand.HasValue ||
                binding.OwnerHand != command.PreviousOwnerHand.Value)
            {
                refusal = PhysicalGraspRefusal.PreviousOwnerMismatch;
                return false;
            }
            if (!ValidateLiveBinding(binding, out refusal))
                return false;
            if (!PoseMatches(binding.Profile.body, command.ObjectPose))
            {
                refusal = PhysicalGraspRefusal.ObjectPoseMismatch;
                return false;
            }

            Rigidbody body = binding.Profile.body;
            Pose palmPose = NormalizePose(command.AnchorPose);
            Pose actualPose = new Pose(body.position, Normalize(body.rotation));
            AdvanceBindingGeneration(binding);
            binding.OwnerHand = command.OwnerHand;
            binding.Mode = command.Mode;
            binding.LastCommandSequence = command.CommandSequence;
            binding.LastTransitionSequence = command.TransitionSequence;
            binding.LastObservation = command.Observation;
            binding.PalmPose = palmPose;
            binding.Separated = false;
            binding.AnchorTimestampS = double.NaN;
            binding.RelativePosition = Quaternion.Inverse(palmPose.rotation) *
                                       (actualPose.position - palmPose.position);
            binding.RelativeRotation = Normalize(
                Quaternion.Inverse(palmPose.rotation) * actualPose.rotation);
            binding.ReferenceRelativePosition = binding.RelativePosition;
            binding.ReferenceRelativeRotation = binding.RelativeRotation;
            binding.DesiredPose = actualPose;
            binding.AnchorBody.position = actualPose.position;
            binding.AnchorBody.rotation = actualPose.rotation;
            ConfigureDrives(binding);
            refusal = PhysicalGraspRefusal.None;
            return true;
        }

#if UNITY_EDITOR
        internal Action<string,Rigidbody,ConfigurableJoint> ReleaseObserver { get; set; }
#endif

        bool TryRelease(GraspPreviewCommand command, out PhysicalGraspRefusal refusal)
        {
            if (!_bindings.TryGetValue(command.ObjectId, out Binding binding))
            {
                refusal = PhysicalGraspRefusal.MissingBinding;
                return false;
            }
            if (binding.OwnerHand != command.OwnerHand)
            {
                refusal = PhysicalGraspRefusal.OwnerMismatch;
                return false;
            }

            binding.LastCommandSequence = command.CommandSequence;
            binding.LastTransitionSequence = command.TransitionSequence;
            binding.LastObservation = command.Observation;
            PhysicalGraspTerminal terminal = IsCancelReason(command.Reason)
                ? PhysicalGraspTerminal.Cancelled
                : PhysicalGraspTerminal.Released;
            ClearPendingRelativeTarget(binding);
            // Keep the live Rigidbody snapshot available until the accepted
            // command record is emitted. Release commands intentionally carry
            // no pose, so falling back to command.ObjectPose would fabricate
            // an identity pose as terminal evidence.
            _pendingReleaseEvidence = binding;
            DisableAndDestroyConstraint(binding,command.Reason==GraspTransitionReason.OwnerReleased);
            _bindings.Remove(command.ObjectId);
            refusal = PhysicalGraspRefusal.None;

            // The command record is appended by TryExecute after sequence and
            // observation cursors commit. No coordinator state is synthesized.
            _pendingTerminal = terminal;
            return true;
        }

        PhysicalGraspTerminal _pendingTerminal;

        bool Reject(GraspPreviewCommand command, PhysicalGraspRefusal refusal,
                    out PhysicalGraspExecutionResult result)
        {
            ulong record = AppendCommandRecord(command, false, refusal,
                PhysicalGraspTerminal.None, "command refused without changing binding state");
            result = PhysicalGraspExecutionResult.Reject(command, refusal, record);
            LastResult = result;
            return false;
        }

        void CreateConstraint(Binding binding, Pose actualPose)
        {
            var anchorObject = new GameObject("PhysicalGraspAnchor_" + binding.Profile.objectId)
            {
                hideFlags = HideFlags.DontSave,
            };
            // Register the kinematic body at its initial target. Starting it at
            // the origin gives the first drive step a spurious anchor velocity.
            anchorObject.transform.SetPositionAndRotation(actualPose.position, actualPose.rotation);
            Rigidbody anchorBody = anchorObject.AddComponent<Rigidbody>();
            anchorBody.isKinematic = true;
            anchorBody.useGravity = false;
            anchorBody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            // Assign the anchor handles before adding the joint so a partial
            // AddComponent failure still has a deterministic cleanup path.
            binding.AnchorObject = anchorObject;
            binding.AnchorBody = anchorBody;

            ConfigurableJoint joint = binding.Profile.body.gameObject.AddComponent<ConfigurableJoint>();
            joint.autoConfigureConnectedAnchor = false;
            joint.connectedBody = anchorBody;
            joint.anchor = Vector3.zero;
            joint.connectedAnchor = Vector3.zero;
            joint.xMotion = ConfigurableJointMotion.Free;
            joint.yMotion = ConfigurableJointMotion.Free;
            joint.zMotion = ConfigurableJointMotion.Free;
            joint.angularXMotion = ConfigurableJointMotion.Free;
            joint.angularYMotion = ConfigurableJointMotion.Free;
            joint.angularZMotion = ConfigurableJointMotion.Free;
            joint.rotationDriveMode = RotationDriveMode.Slerp;
            joint.configuredInWorldSpace = false;
            joint.targetPosition = Vector3.zero;
            joint.targetRotation = Quaternion.identity;
            joint.enableCollision = false;
            joint.enablePreprocessing = true;
            joint.projectionMode = JointProjectionMode.None;
            joint.breakForce = Mathf.Infinity;
            joint.breakTorque = Mathf.Infinity;

            binding.Joint = joint;
        }

        // Contact exit is debounced by the Host. A pending exit is not
        // permission to keep pulling through a measured air gap.
        internal void SetSeparated(int id, FingerContactHand owner, bool separated)
        {
            if (!_bindings.TryGetValue(id, out var binding) || binding.OwnerHand != owner ||
                !binding.Joint || binding.Separated == separated) return;
            binding.Separated = separated;
            ConfigureDrives(binding);
            if (separated) binding.Profile.body.WakeUp();
        }

        void ConfigureDrives(Binding binding)
        {
            if (binding.Separated)
            {
                binding.AppliedForceLimitN = binding.AppliedTorqueLimitNm = 0;
                ClearDrives(binding.Joint);
                return;
            }
            binding.DriveMassKg = binding.Profile.massKg;
            float modeScale = ModeScale(binding.Mode);
            float frictionScale = Mathf.Clamp(
                (binding.Profile.staticFriction + binding.Profile.dynamicFriction) * 0.5f,
                0.10f, 1f);
            float forceScale = modeScale * frictionScale;
            binding.AppliedForceLimitN = binding.Profile.maxForceN * forceScale;
            binding.AppliedTorqueLimitNm = binding.Profile.maxTorqueNm * forceScale;

            var linearDrive = new JointDrive
            {
                // Mode and friction cap force/torque, while the authored
                // spring/damper remain the profile's compliance model. Scaling
                // stiffness as well would double-attenuate Pinch and create a
                // mass-dependent gravity sag unrelated to the configured limit.
                positionSpring = binding.Profile.linearSpring,
                positionDamper = binding.Profile.linearDamper,
                maximumForce = binding.AppliedForceLimitN,
            };
            binding.Joint.xDrive = linearDrive;
            binding.Joint.yDrive = linearDrive;
            binding.Joint.zDrive = linearDrive;
            binding.Joint.slerpDrive = new JointDrive
            {
                positionSpring = binding.Profile.angularSpring,
                positionDamper = binding.Profile.angularDamper,
                maximumForce = binding.AppliedTorqueLimitNm,
            };
        }

        void DropBinding(Binding binding, PhysicalGraspTerminal terminal,
                         PhysicalGraspRefusal refusal, string note)
        {
            ClearPendingRelativeTarget(binding);
            AppendBindingRecord(binding, "physical_drop", terminal, refusal, note);
            int objectId = binding.Profile != null ? binding.Profile.objectId : 0;
            DisableAndDestroyConstraint(binding);
            if (objectId > 0)
                _bindings.Remove(objectId);
        }

        static void ClearDrives(ConfigurableJoint joint)
        {
            joint.xDrive = joint.yDrive = joint.zDrive = default;
            joint.angularXDrive = joint.angularYZDrive = joint.slerpDrive = default;
        }

        // On an interpolated body, reconnecting a joint to the world in
        // LateUpdate can copy the older rendered pose into the solver. A free
        // six-axis joint with no projection and no drives exerts no constraint.
        // Retire that joint and its own anchor together on an ordinary release.
        static bool CanRetireInPlace(Binding binding)
        {
            var joint=binding.Joint;
            return binding.Profile && binding.Profile.PreserveReleasePose &&
                binding.Profile.body && binding.Profile.body.interpolation==RigidbodyInterpolation.Interpolate &&
                binding.AnchorBody && binding.AnchorBody.isKinematic && joint.connectedBody==binding.AnchorBody &&
                joint.projectionMode==JointProjectionMode.None &&
                joint.xMotion==ConfigurableJointMotion.Free && joint.yMotion==ConfigurableJointMotion.Free &&
                joint.zMotion==ConfigurableJointMotion.Free && joint.angularXMotion==ConfigurableJointMotion.Free &&
                joint.angularYMotion==ConfigurableJointMotion.Free && joint.angularZMotion==ConfigurableJointMotion.Free;
        }

        void DisableAndDestroyConstraint(Binding binding,bool released=false)
        {
            if (binding == null)
                return;

            if (binding.Joint != null)
            {
#if UNITY_EDITOR
                if (released) ReleaseObserver?.Invoke("before",binding.Profile.body,binding.Joint);
#endif
                ClearDrives(binding.Joint);
#if UNITY_EDITOR
                if (released) ReleaseObserver?.Invoke("cleared",binding.Profile.body,binding.Joint);
#endif
                if (!released || !CanRetireInPlace(binding))
                    binding.Joint.connectedBody = null;
#if UNITY_EDITOR
                if (released) ReleaseObserver?.Invoke("disconnected",binding.Profile.body,binding.Joint);
#endif
            }
            DestroyConstraint(binding);
#if UNITY_EDITOR
            if (released) ReleaseObserver?.Invoke("retired",binding.Profile.body,null);
#endif
        }

        void DestroyConstraint(Binding binding)
        {
            if (binding.Joint != null)
                DestroyRuntimeObject(binding.Joint);
            if (binding.AnchorObject != null)
                DestroyRuntimeObject(binding.AnchorObject);
            binding.Joint = null;
            binding.AnchorBody = null;
            binding.AnchorObject = null;
        }

        ulong AppendCommandRecord(GraspPreviewCommand command, bool accepted,
                                  PhysicalGraspRefusal refusal,
                                  PhysicalGraspTerminal terminal, string note)
        {
            if (accepted && command.Type == GraspPreviewCommandType.Release &&
                _pendingTerminal != PhysicalGraspTerminal.None)
            {
                terminal = _pendingTerminal;
                _pendingTerminal = PhysicalGraspTerminal.None;
            }

            Binding binding = null;
            _bindings.TryGetValue(command.ObjectId, out binding);
            if (binding == null && command.Type == GraspPreviewCommandType.Release &&
                _pendingReleaseEvidence != null && _pendingReleaseEvidence.Profile != null &&
                _pendingReleaseEvidence.Profile.objectId == command.ObjectId)
            {
                binding = _pendingReleaseEvidence;
            }
            Rigidbody body = binding != null && binding.Profile != null ? binding.Profile.body : null;
            PhysicalGraspRecord record = BaseRecord("command", command.ObjectId);
            record.accepted = accepted;
            record.refusal = refusal.ToString();
            record.terminal = terminal.ToString();
            record.hand = command.OwnerHand.ToString();
            record.previous_owner_hand = command.PreviousOwnerHand.HasValue
                ? command.PreviousOwnerHand.Value.ToString()
                : string.Empty;
            record.grasp_mode = command.Mode.ToString();
            record.command_type = command.Type.ToString();
            record.command_sequence = command.CommandSequence;
            record.transition_sequence = command.TransitionSequence;
            record.source_epoch = command.Observation.Epoch;
            record.source_revision = command.Observation.Revision;
            record.actual_position_m = body != null ? body.position : command.ObjectPose.position;
            record.actual_rotation_xyzw = body != null ? body.rotation : command.ObjectPose.rotation;
            if (binding != null)
                FillBindingRecord(ref record, binding);
            else if (command.HasPoses)
            {
                record.desired_position_m = command.ObjectPose.position;
                record.desired_rotation_xyzw = command.ObjectPose.rotation;
            }
            record.note = note;
            ulong sequence = AppendRecord(record);
            if (command.Type == GraspPreviewCommandType.Release)
            {
                _pendingReleaseEvidence = null;
                _pendingTerminal = PhysicalGraspTerminal.None;
            }
            return sequence;
        }

        void AppendBindingRecord(Binding binding, string eventType,
                                 PhysicalGraspTerminal terminal,
                                 PhysicalGraspRefusal refusal, string note,
                                 GraspObservationIdentity? observationOverride = null,
                                 bool relativeTargetClamped = false)
        {
            PhysicalGraspRecord record = BaseRecord(
                eventType, binding.Profile != null ? binding.Profile.objectId : 0);
            record.accepted = refusal == PhysicalGraspRefusal.None;
            record.refusal = refusal.ToString();
            record.terminal = terminal.ToString();
            record.hand = binding.OwnerHand.ToString();
            record.grasp_mode = binding.Mode.ToString();
            record.command_sequence = binding.LastCommandSequence;
            record.transition_sequence = binding.LastTransitionSequence;
            GraspObservationIdentity observation =
                observationOverride ?? binding.LastObservation;
            record.source_epoch = observation.Epoch;
            record.source_revision = observation.Revision;
            record.relative_target_clamped = relativeTargetClamped;
            FillBindingRecord(ref record, binding);
            record.note = note;
            AppendRecord(record);
        }

        PhysicalGraspRecord BaseRecord(string eventType, int objectId)
        {
            return new PhysicalGraspRecord
            {
                schema_version = SchemaVersion,
                source = SimulationSource,
                constraint_model = ConstraintApproximation,
                timestamp_s = _simulationTimestampS,
                event_type = eventType,
                object_id = objectId,
                host_physics_step = _activePhysicsStepSequence,
                physics_step_dt_s = _activePhysicsStepDtS,
                refusal = PhysicalGraspRefusal.None.ToString(),
                terminal = PhysicalGraspTerminal.None.ToString(),
                hand = string.Empty,
                previous_owner_hand = string.Empty,
                grasp_mode = GraspMode.None.ToString(),
                command_type = string.Empty,
                actual_rotation_xyzw = Quaternion.identity,
                desired_rotation_xyzw = Quaternion.identity,
                palm_relative_rotation_xyzw = Quaternion.identity,
                note = string.Empty,
            };
        }

        void FillBindingRecord(ref PhysicalGraspRecord record, Binding binding)
        {
            Rigidbody body = binding.Profile != null ? binding.Profile.body : null;
            record.actual_position_m = body != null ? body.position : default;
            record.actual_rotation_xyzw = body != null ? body.rotation : Quaternion.identity;
            record.desired_position_m = binding.DesiredPose.position;
            record.desired_rotation_xyzw = binding.DesiredPose.rotation;
            record.palm_relative_position_m = binding.RelativePosition;
            record.palm_relative_rotation_xyzw = binding.RelativeRotation;
            record.position_error_m = binding.PositionErrorM;
            record.angular_error_deg = binding.AngularErrorDeg;
            record.slip_m = binding.SlipM;
            record.max_slip_m = binding.Profile != null ? binding.Profile.maxSlipM : 0f;
            record.applied_force_limit_n = binding.AppliedForceLimitN;
            record.applied_torque_limit_nm = binding.AppliedTorqueLimitNm;
            record.binding_generation = binding.Generation;
            record.relative_target_pending = binding.HasPendingRelativeTarget;
            record.relative_target_commit_count = binding.RelativeTargetCommitCount;
            if (binding.Profile != null)
            {
                record.mass_kg = binding.Profile.massKg;
                record.static_friction = binding.Profile.staticFriction;
                record.dynamic_friction = binding.Profile.dynamicFriction;
                record.linear_spring_n_per_m = binding.Profile.linearSpring;
                record.linear_damper_n_s_per_m = binding.Profile.linearDamper;
                record.angular_spring_nm_per_rad = binding.Profile.angularSpring;
                record.angular_damper_nm_s_per_rad = binding.Profile.angularDamper;
                record.solver_iterations = binding.Profile.solverIterations;
                record.solver_velocity_iterations = binding.Profile.solverVelocityIterations;
            }
        }

        static bool ValidateLiveBinding(Binding binding, out PhysicalGraspRefusal refusal)
        {
            if (binding == null || binding.Profile == null || binding.Profile.body == null ||
                binding.Joint == null || binding.AnchorBody == null || binding.AnchorObject == null)
            {
                refusal = PhysicalGraspRefusal.PhysicsStateInvalid;
                return false;
            }
            if (!binding.Profile.TryValidate(out refusal, out _))
                return false;
            refusal = PhysicalGraspRefusal.None;
            return true;
        }

        ulong AppendRecord(PhysicalGraspRecord record)
        {
            record.record_sequence = ++_recordSequence;
            int limit = Mathf.Max(1, maxRecordCount);
            if (_records.Count >= limit)
                _records.RemoveAt(0);
            _records.Add(record);
            return record.record_sequence;
        }

        bool PoseMatches(Rigidbody body, Pose declaredPose)
        {
            if (body == null || !IsFinite(body.position) || !IsFinite(body.rotation))
                return false;
            float positionError = Vector3.Distance(body.position, declaredPose.position);
            float rotationError = Quaternion.Angle(body.rotation, declaredPose.rotation);
            return Finite(positionError) && Finite(rotationError) &&
                   positionError <= Mathf.Max(0f, objectPositionToleranceM) &&
                   rotationError <= Mathf.Clamp(objectRotationToleranceDeg, 0f, 180f);
        }

        bool IsStale(GraspObservationIdentity identity)
        {
            ObservationCursor cursor = _observationCursors[(int)identity.Hand];
            return cursor.HasValue &&
                   (identity.Epoch < cursor.Epoch ||
                    (identity.Epoch == cursor.Epoch && identity.Revision < cursor.Revision));
        }

        void CommitObservation(GraspObservationIdentity identity)
        {
            _observationCursors[(int)identity.Hand] = new ObservationCursor
            {
                HasValue = true,
                Epoch = identity.Epoch,
                Revision = identity.Revision,
            };
        }

        static int Compare(GraspObservationIdentity left, GraspObservationIdentity right)
        {
            if (left.Hand != right.Hand)
                return left.Hand < right.Hand ? -1 : 1;
            if (left.Epoch != right.Epoch)
                return left.Epoch < right.Epoch ? -1 : 1;
            if (left.Revision == right.Revision)
                return 0;
            return left.Revision < right.Revision ? -1 : 1;
        }

        static bool ValidateRebaseOrder(Binding binding,
            GraspObservationIdentity identity, double timestampS,
            out PhysicalGraspRefusal refusal)
        {
            if (binding.HasPendingRelativeTarget)
            {
                int pendingComparison = Compare(identity,
                    binding.PendingObservation);
                if (pendingComparison < 0 ||
                    (Finite(binding.PendingTimestampS) &&
                     timestampS < binding.PendingTimestampS))
                {
                    refusal = PhysicalGraspRefusal.StaleObservation;
                    return false;
                }
                if (pendingComparison == 0)
                {
                    refusal = PhysicalGraspRefusal.DuplicateOrOutOfOrderCommand;
                    return false;
                }
            }
            return ValidateRelativeTargetOrder(binding, identity,
                timestampS, out refusal);
        }

        static bool ValidateRelativeTargetOrder(Binding binding,
            GraspObservationIdentity identity, double timestampS,
            out PhysicalGraspRefusal refusal)
        {
            if (!binding.HasRelativeTargetCursor)
            {
                refusal = PhysicalGraspRefusal.None;
                return true;
            }

            int comparison = Compare(identity,
                binding.LastRelativeTargetObservation);
            if (comparison < 0 ||
                (Finite(binding.LastRelativeTargetTimestampS) &&
                 timestampS < binding.LastRelativeTargetTimestampS))
            {
                refusal = PhysicalGraspRefusal.StaleObservation;
                return false;
            }
            if (comparison == 0)
            {
                refusal = PhysicalGraspRefusal.DuplicateOrOutOfOrderCommand;
                return false;
            }

            refusal = PhysicalGraspRefusal.None;
            return true;
        }

        static void CommitRelativeTargetOrder(Binding binding,
            GraspObservationIdentity identity, double timestampS)
        {
            binding.HasRelativeTargetCursor = true;
            binding.LastRelativeTargetObservation = identity;
            binding.LastRelativeTargetTimestampS = timestampS;
        }

        static Pose Compose(Pose palmPose, Vector3 relativePosition, Quaternion relativeRotation)
        {
            Quaternion palmRotation = Normalize(palmPose.rotation);
            return new Pose(
                palmPose.position + palmRotation * relativePosition,
                Normalize(palmRotation * relativeRotation));
        }

        static Pose NormalizePose(Pose value)
        {
            return new Pose(value.position, Normalize(value.rotation));
        }

        static Quaternion Normalize(Quaternion value)
        {
            float norm = Mathf.Sqrt(Quaternion.Dot(value, value));
            if (!Finite(norm) || norm <= 1e-6f)
                return Quaternion.identity;
            float inverse = 1f / norm;
            return new Quaternion(value.x * inverse, value.y * inverse,
                                  value.z * inverse, value.w * inverse);
        }

        static bool IsFinite(Pose value) => IsFinite(value.position) && IsFinite(value.rotation);
        static bool IsFinite(Vector3 value) =>
            Finite(value.x) && Finite(value.y) && Finite(value.z);
        static bool IsFinite(Quaternion value)
        {
            float normSquared = Quaternion.Dot(value, value);
            return Finite(value.x) && Finite(value.y) && Finite(value.z) && Finite(value.w) &&
                   Finite(normSquared) && normSquared > 1e-10f;
        }
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        static float ModeScale(GraspMode mode)
        {
            switch (mode)
            {
                case GraspMode.Pinch: return 0.55f;
                case GraspMode.Tripod: return 0.80f;
                case GraspMode.Power: return 1.00f;
                case GraspMode.FingerCage: return 0.90f;
                default: return 0f;
            }
        }

        static bool IsCancelReason(GraspTransitionReason reason)
        {
            return reason == GraspTransitionReason.OwnerCancelled ||
                   reason == GraspTransitionReason.ObjectIdChanged ||
                   reason == GraspTransitionReason.BothHandsLostContact ||
                   reason == GraspTransitionReason.HandReset ||
                   reason == GraspTransitionReason.ReceiverLostGrasp ||
                   reason == GraspTransitionReason.ReceiverNotStable;
        }

        static void DestroyRuntimeObject(UnityEngine.Object value)
        {
            if (value == null)
                return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(value);
            else
                UnityEngine.Object.DestroyImmediate(value);
        }
    }
}
