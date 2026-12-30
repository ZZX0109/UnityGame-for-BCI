using System;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Bilateral source adapter for joint-space and wrist-target control. The
    /// FullBodyPoseController remains the sole skeleton writer; hand controls
    /// use the existing Host grant and wrist samples retain explicit provenance.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Bilateral Controller")]
    [DisallowMultipleComponent]
    public sealed class BilateralUpperLimbController : MonoBehaviour
    {
        const string WristIkInferenceSourceId = "Neuralife.BilateralUpperLimbController.XRWristIK";
        const string WristPredictionClockId = "Unity.realtimeSinceStartupAsDouble";
        const double MaximumWristInputAgeS = 0.2d;
        const float HeldPropTrackingToleranceM = 0.0009f;
        ElenaSkinContactSampler[] _graspSkin;
        GraspGeometryTarget[] _graspProps;
        PhysicalGraspExecutor _graspExecutor;
        float[] _graspClearanceLimits;
        readonly ElenaSkinContactSampler.SkinSweep _wristSweep = new ElenaSkinContactSampler.SkinSweep();
        readonly ElenaSkinContactSampler.SkinSweep _vesselSweep = new ElenaSkinContactSampler.SkinSweep();
        Bounds _graspTable;
        internal bool ProtectCarriedVessels { get; set; }
        internal System.Func<int,Matrix4x4,bool,bool> CarriedToolClear;
        internal GraspGeometryTarget DeskCylinder { get; set; }
        bool _guardLooseLoads;

        // Support function of the oriented solid in the table-normal direction.
        public static float LoadBottom(GraspGeometryTarget.SurfaceShape shape,
            Vector3 size, float centerY, Vector3 localUp)
        {
            switch (shape)
            {
                case GraspGeometryTarget.SurfaceShape.Sphere: return centerY - .5f * size.x;
                case GraspGeometryTarget.SurfaceShape.Box:
                    return centerY - .5f * (Mathf.Abs(localUp.x) * size.x +
                        Mathf.Abs(localUp.y) * size.y + Mathf.Abs(localUp.z) * size.z);
                case GraspGeometryTarget.SurfaceShape.Cylinder:
                    return RimClearance(centerY, size.x * .5f, size.y, localUp.y);
                default: return float.PositiveInfinity;
            }
        }

        internal static float RimClearance(float centerY,float radius,float height,float upY)
        {
            float c=Mathf.Clamp01(Mathf.Abs(upY));
            return centerY-.5f*height*c-radius*Mathf.Sqrt(Mathf.Max(0,1-c*c));
        }
        readonly bool[] _carryLimited = new bool[2];
        public bool CarryLimited => _carryLimited[0] || _carryLimited[1];
        internal bool IsCarryLimited(SeatedHandSide side) => _carryLimited[side==SeatedHandSide.Left ? 0 : 1];
        readonly bool[] _graspTableLimited = new bool[2];
        readonly GraspArmCheck?[] _graspArmChecks = new GraspArmCheck?[2];
        readonly GraspGeometryTarget[] _guidedRim = new GraspGeometryTarget[2];

        bool CoordinateApproach(int index)
        {
            var rim = _guidedRim[index];
            if (!rim) return false;
            if (_graspExecutor && _graspSkin != null && _graspSkin[index] &&
                _graspSkin[index].UnloadedDeskHand() && !_graspExecutor.TryGetBinding(rim.objectId, out _))
                return true;
            _guidedRim[index] = null;
            return false;
        }

        struct GraspArmCheck
        {
            public (int Pose, int Surfaces) Geometry;
            public UpperLimbJointAngles Start;
            public UpperLimbJointAngles Requested;
            public UpperLimbJointAngles Accepted;
            public int OwnedProps;
            public Vector3 LoadCenter;
            public Quaternion LoadRotation;
            public bool TableLimited, CarryLimited;
            public bool Stopped;
            public GraspGeometryTarget Rim;
        }

        // A previous rejection may only guide another command in the very
        // same free-hand pose and scene. Never reuse a loaded or stale limit.
        internal bool TryGetStoppedRim(SeatedHandSide side,out GraspGeometryTarget rim)
        {
            rim=null;
            int i=side==SeatedHandSide.Left ? 0 : 1;
            if(!IsReady || _motionPaused || !_graspExecutor ||
               !(_graspArmChecks[i] is GraspArmCheck stop) || !stop.Stopped || !stop.Rim ||
               stop.TableLimited || stop.CarryLimited || stop.OwnedProps!=0 ||
               !stop.Start.ApproximatelyEquals(i==0?_leftCurrent:_rightCurrent,.0001f) ||
               _graspSkin==null || !_graspSkin[i] || !_graspSkin[i].UnloadedDeskHand() ||
               _graspSkin[i].ReadDeskState()!=stop.Geometry ||
               _graspExecutor.TryGetBinding(stop.Rim.objectId,out _))return false;
            rim=stop.Rim;
            return true;
        }


        [Header("Existing rig and hand system")]
        public FullBodyPoseController bodyController;
        public VirtualHandHost handHost;
        [Tooltip("Coordinate frame used by HandInputRouter wrist samples. Leave at unit scale.")]
        public Transform trackingOrigin;
        [Tooltip("The same pelvis/body reference used by FullBodyPoseController.")]
        public Transform bodySpace;
        [Header("Optional non-grasp spatial targets")]
        public Transform leftSpatialTarget;
        public Transform rightSpatialTarget;
        public UpperLimbJointAngles leftSpatialGoalPose = new UpperLimbJointAngles
        {
            shoulderFlexionDeg = 28f, shoulderAbductionDeg = 14f,
            shoulderRotationDeg = -8f, elbowFlexionDeg = 62f,
            forearmPronationDeg = 8f, wristFlexionDeg = 8f, wristDeviationDeg = -5f
        };
        public UpperLimbJointAngles rightSpatialGoalPose = new UpperLimbJointAngles
        {
            shoulderFlexionDeg = 38f, shoulderAbductionDeg = 8f,
            shoulderRotationDeg = 10f, elbowFlexionDeg = 52f,
            forearmPronationDeg = -12f, wristFlexionDeg = 5f, wristDeviationDeg = 6f
        };
        [Min(0f)] public float spatialTargetContactRadiusM = 0.05f;

        [Header("Geometric collision monitor (not a physics authority)")]
        [Tooltip("Lower and upper torso landmarks used by the metric capsule proxy.")]
        public Transform trunkCollisionLower;
        public Transform trunkCollisionUpper;
        [Min(0.001f)] public float upperArmCollisionRadiusM = 0.04f;
        [Min(0.001f)] public float forearmCollisionRadiusM = 0.032f;
        [Min(0.001f)] public float trunkCollisionRadiusM = 0.14f;
        [Min(0f)] public float collisionContactMarginM = 0.005f;
        [Tooltip("Status threshold: clearance below negative tolerance is Penetration; negative clearance inside tolerance remains Contact.")]
        [Min(0f)] public float collisionPenetrationToleranceM = 0.005f;
        [Tooltip("Limits sampled motion before the evaluator reports Penetration. A pre-existing Penetration may only recover without worsening. This geometric proxy is not physics.")]
        public bool preventProxyPenetration = true;
        [Min(0.25f)] public float collisionPathAngularSampleDeg = 1f;
        [Range(1, 16)] public int collisionPathRefinementIterations = 8;

        [Header("Control profile")]
        public UpperLimbRomProfile romProfile = UpperLimbRomProfile.LabDefault;
        public UpperLimbIkOptions ikOptions = UpperLimbIkOptions.Default;
        [Min(0f)] public float maximumJointSpeedDegPerSecond = 240f;
        [Min(0f)] public float maximumJointAccelerationDegPerSecondSquared = 720f;
        [Header("Wrist target prediction")]
        [Tooltip("Predict measured wrist endpoints by a bounded lead using the shared runtime. Predicted targets remain kinematic inference.")]
        public bool enableWristPosePrediction = true;
        public UpperLimbWristPosePredictionOptions wristPosePredictionOptions =
            UpperLimbWristPosePredictionOptions.Default;
        public UpperLimbInputProvenance inputProvenance = UpperLimbInputProvenance.Simulated;
        public UpperLimbTrunkMode trunkMode = UpperLimbTrunkMode.FixedReference;
        public string sourceId = "Neuralife.UpperLimbCore.Lab";
        public bool applyNaturalSeatedPoseOnStart = true;

        [Header("Joint state")]
        public UpperLimbJointAngles leftTarget;
        public UpperLimbJointAngles rightTarget;

        [Header("Independent finger control")]
        [SerializeField] float[] leftControls20 = CreateNeutralHandControls20();
        [SerializeField] float[] rightControls20 = CreateNeutralHandControls20();

        AuthorizedHandInputGrant _grant;
        UpperLimbJointAngles _leftCurrent;
        UpperLimbJointAngles _rightCurrent;
        UpperLimbJointAngles _leftUserInputTarget;
        UpperLimbJointAngles _rightUserInputTarget;
        UpperLimbJointAngles _leftAssistanceAngles;
        UpperLimbJointAngles _rightAssistanceAngles;
        UpperLimbJointLimitMask _leftLimitMask;
        UpperLimbJointLimitMask _rightLimitMask;
        UpperLimbMotionFrame _leftFrame;
        UpperLimbMotionFrame _rightFrame;
        readonly UpperLimbRuntime _upperLimbRuntime = new UpperLimbRuntime();
        long _leftEpoch;
        long _rightEpoch;
        long _leftRevision;
        long _rightRevision;
        double _leftTimestamp;
        double _rightTimestamp;
        bool _started;
        bool _leftReady;
        bool _rightReady;
        bool _leftAdmission;
        bool _rightAdmission;
        bool _leftHasIkTarget;
        bool _rightHasIkTarget;
        bool _motionPaused;
        bool _leftInputFaulted;
        bool _rightInputFaulted;
        bool _unspecifiedInputFaulted;
        bool _leftHasAssistance;
        bool _rightHasAssistance;
        string _leftAssistanceSourceId = string.Empty;
        string _rightAssistanceSourceId = string.Empty;
        Vector3 _leftIkTarget;
        Vector3 _rightIkTarget;
        Vector3 _leftReachableIkTarget;
        Vector3 _rightReachableIkTarget;
        Vector3 _leftIkReferenceTarget;
        Vector3 _rightIkReferenceTarget;
        Quaternion _leftIkRotation = Quaternion.identity;
        Quaternion _rightIkRotation = Quaternion.identity;
        UpperLimbIkResult _leftIkResult;
        UpperLimbIkResult _rightIkResult;
        Quaternion _leftIkReferenceRotation = Quaternion.identity;
        Quaternion _rightIkReferenceRotation = Quaternion.identity;
        UpperLimbIkStatus _leftIkStatus;
        UpperLimbIkStatus _rightIkStatus;
        UpperLimbInputProvenance _leftReplayOriginalProvenance = UpperLimbInputProvenance.Unknown;
        UpperLimbInputProvenance _rightReplayOriginalProvenance = UpperLimbInputProvenance.Unknown;
        string _leftReplayOriginalSourceId = string.Empty;
        string _rightReplayOriginalSourceId = string.Empty;
        bool _leftReplayHasOriginalInputMetadata;
        bool _rightReplayHasOriginalInputMetadata;
        bool _leftReplayHasConfidence;
        bool _rightReplayHasConfidence;
        float _leftReplayConfidence;
        float _rightReplayConfidence;
        bool _leftHasWristInputMetadata;
        bool _rightHasWristInputMetadata;
        UpperLimbWristPosePrediction _leftWristPosePrediction;
        UpperLimbWristPosePrediction _rightWristPosePrediction;
        UpperLimbInputProvenance _leftWristInputProvenance = UpperLimbInputProvenance.Unknown;
        UpperLimbInputProvenance _rightWristInputProvenance = UpperLimbInputProvenance.Unknown;
        string _leftWristInputSourceId = string.Empty;
        string _rightWristInputSourceId = string.Empty;
        double _leftWristInputArrivalS;
        double _rightWristInputArrivalS;
        string _lastAdmissionError = string.Empty;
        Vector3 _trunkReferencePositionWorld;
        Quaternion _trunkReferenceRotationWorld = Quaternion.identity;
        UpperLimbTargetReferenceFrame _trunkReferenceFrame;
        bool _hasTrunkReferenceFrame;
        Transform _leftHandRoot;
        Transform _rightHandRoot;
        bool _leftCollisionMotionLimited;
        bool _rightCollisionMotionLimited;
        bool _collisionGuardUnavailable;
        UpperLimbArmGeometry _collisionPathLeftGeometry;
        UpperLimbArmGeometry _collisionPathRightGeometry;
        UpperLimbCollisionEvaluation _collisionPathStartLeftEvaluation;
        UpperLimbCollisionEvaluation _collisionPathStartRightEvaluation;

        public bool IsReady => _grant != null && bodyController && handHost &&
            bodySpace && trackingOrigin && romProfile.IsValid && ikOptions.IsValid &&
            (!preventProxyPenetration || IsCollisionGuardConfigurationValid);
        public bool MotionPaused => _motionPaused;
        public bool CollisionMotionLimited =>
            _leftCollisionMotionLimited || _rightCollisionMotionLimited;
        public bool CollisionGuardUnavailable => _collisionGuardUnavailable;
        public UpperLimbTrunkMode TrunkMode => trunkMode;
        public bool LeftHandInputAccepted => _leftAdmission;
        public bool RightHandInputAccepted => _rightAdmission;
        public string LastAdmissionError => _lastAdmissionError;
        public UpperLimbJointAngles LeftCurrent => _leftCurrent;
        public UpperLimbJointAngles RightCurrent => _rightCurrent;
        public UpperLimbMotionFrame LeftFrame => _leftFrame;
        public UpperLimbMotionFrame RightFrame => _rightFrame;
        public event Action<UpperLimbMotionFrame> MotionFrameProduced;
        public event Action<UpperLimbControlEvent> ControlEventProduced;
        public event Action<UpperLimbInputFrameReceipt> InputFrameReceiptProduced;

        public bool HasActiveJointControlSource(SeatedHandSide side) =>
            _upperLimbRuntime.HasActiveJointControlSource(side);

        public bool TryGetJointInputStreamState(
            SeatedHandSide side, out UpperLimbInputStreamSnapshot snapshot) =>
            _upperLimbRuntime.TryGetInputStreamState(side, out snapshot);

        void Awake()
        {
            romProfile = romProfile.UpgradeLegacy();
        }

        void OnValidate()
        {
            romProfile = romProfile.UpgradeLegacy();
        }

        // A desk may be rebuilt in the middle of a frame. Seed the same
        // seated pose once, after Awake has cached the authored rest bones
        // and before the new skin is rendered. No grant or input is advanced.
        bool initialPoseApplied;
        internal void PrepareInitialPose()
        {
            if (!initialPoseApplied && applyNaturalSeatedPoseOnStart && bodyController)
                initialPoseApplied = bodyController.ApplyPose(FullBodyPoseController.PoseNaturalSeated);
        }

        void Start()
        {
            ResolveReferences();
            PrepareInitialPose();
            EnsureHandControlArrays();
            ResolveHandRoots();
            if (bodySpace)
            {
                _trunkReferencePositionWorld = bodySpace.position;
                _trunkReferenceRotationWorld = bodySpace.rotation;
                _trunkReferenceFrame = UpperLimbTargetReferenceFrame.FromTransform(bodySpace);
                _hasTrunkReferenceFrame = _trunkReferenceFrame.IsFinite;
            }
            RefreshSpatialTargets();
            if (applyNaturalSeatedPoseOnStart)
            {
                // Preserve the captured seated pose while the public elbow angle now uses 0 = extension.
                if (bodyController.TryGetUpperLimbGeometry(
                        SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry))
                    leftTarget.elbowFlexionDeg = leftGeometry.restElbowFlexionDeg;
                if (bodyController.TryGetUpperLimbGeometry(
                        SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry))
                    rightTarget.elbowFlexionDeg = rightGeometry.restElbowFlexionDeg;
            }
            _leftCurrent = romProfile.Clamp(leftTarget, out _);
            _rightCurrent = romProfile.Clamp(rightTarget, out _);
            _leftUserInputTarget = _leftCurrent;
            _rightUserInputTarget = _rightCurrent;
            _leftReady = _rightReady = true;
            _started = true;
            TryAcquireGrant();
        }

        void OnDisable()
        {
            EndInputFrameStream(SeatedHandSide.Left, "The Game04 controller was disabled.");
            EndInputFrameStream(SeatedHandSide.Right, "The Game04 controller was disabled.");
            ReleaseGrant();
        }

        void OnDestroy()
        {
            EndInputFrameStream(SeatedHandSide.Left, "The Game04 controller was destroyed.");
            EndInputFrameStream(SeatedHandSide.Right, "The Game04 controller was destroyed.");
            ReleaseGrant();
        }

        void Update()
        {
            if (_graspSkin == null)
                AdvanceControl(Time.deltaTime);
        }

        internal double DeskControlTime { get; private set; } = double.NaN;
        internal double DeskControlMs { get; private set; }

        void FixedUpdate()
        {
            // The desk samples contact and moves its Rigidbody anchor in the
            // same physics step. Publish the applied arm and fingers first.
            if (_graspSkin != null)
            {
                long begin = System.Diagnostics.Stopwatch.GetTimestamp();
                AdvanceControl(Time.fixedDeltaTime);
                DeskControlMs = (System.Diagnostics.Stopwatch.GetTimestamp()-begin)*1000.0/System.Diagnostics.Stopwatch.Frequency;
                DeskControlTime = Time.fixedTimeAsDouble;
            }
        }

        void AdvanceControl(float dt)
        {
            if (!_started)
                return;
            TickInputFrameSilence(Time.realtimeSinceStartupAsDouble);
            if (!ResolveReferences() || !EnsureGrant())
                return;
            if (!bodyController || !bodySpace || !trackingOrigin ||
                !romProfile.IsValid || !ikOptions.IsValid ||
                !IsUnitScale(trackingOrigin.lossyScale))
            {
                _lastAdmissionError = "Controller references, ROM/IK settings, or unit-scale tracking coordinates are invalid.";
                return;
            }

            if (!(dt > 0f) || float.IsNaN(dt) || float.IsInfinity(dt))
                return;

            double wristPredictionNowS = Time.realtimeSinceStartupAsDouble;
            if (_leftHasIkTarget)
            {
                UpdatePredictedWristTarget(SeatedHandSide.Left, wristPredictionNowS);
                RefreshActiveIkTarget(SeatedHandSide.Left);
            }
            if (_rightHasIkTarget)
            {
                UpdatePredictedWristTarget(SeatedHandSide.Right, wristPredictionNowS);
                RefreshActiveIkTarget(SeatedHandSide.Right);
            }

            float maxSpeed = Mathf.Max(0f, maximumJointSpeedDegPerSecond);
            float maxAcceleration = Mathf.Max(0f, maximumJointAccelerationDegPerSecondSquared);
            float maxSpeedRadPerSecond = maxSpeed * Mathf.Deg2Rad;
            float maxAccelerationRadPerSecondSquared = maxAcceleration * Mathf.Deg2Rad;
            UpperLimbJointAngles leftMotionTarget = leftTarget;
            UpperLimbJointAngles rightMotionTarget = rightTarget;
            if (!_motionPaused)
            {
                leftMotionTarget = romProfile.Clamp(leftTarget, out _);
                rightMotionTarget = romProfile.Clamp(rightTarget, out _);
                ResolveCollisionConstrainedTargets(
                    leftMotionTarget, rightMotionTarget,
                    out leftMotionTarget, out rightMotionTarget);
            }
            if (!_motionPaused && ProtectCarriedVessels && _graspProps != null && _graspExecutor)
            {
                // A requested vertical wrist translation needs coordinated shoulder,
                // elbow and wrist increments. Independent axis saturation can tip the
                // lower rim into the desk or close the wall against a supported digit.
                if (_leftHasIkTarget && IsLiftingVessel(0, _leftReachableIkTarget))
                    leftMotionTarget = CoordinateLift(_leftCurrent,leftMotionTarget,maxAcceleration,dt);
                if (_rightHasIkTarget && IsLiftingVessel(1, _rightReachableIkTarget))
                    rightMotionTarget = CoordinateLift(_rightCurrent,rightMotionTarget,maxAcceleration,dt);
            }
            // Keep the forearm turn in phase with shoulder and elbow descent.
            // Independent saturation used to lower the hand into the rim before
            // the wrist could rotate away. Leave all sweeps and joint limits on.
            if (!_motionPaused)
            {
                if (_leftHasIkTarget && CoordinateApproach(0))
                    leftMotionTarget = CoordinateLift(_leftCurrent, leftMotionTarget, maxAcceleration, dt);
                if (_rightHasIkTarget && CoordinateApproach(1))
                    rightMotionTarget = CoordinateLift(_rightCurrent, rightMotionTarget, maxAcceleration, dt);
            }
            UpperLimbJointAngles stepStartLeft = _leftCurrent;
            UpperLimbJointAngles stepStartRight = _rightCurrent;
            if (!_upperLimbRuntime.TryAdvanceBilateralMotion(
                    UpperLimbJointAnglesRadians.FromDegrees(_leftCurrent),
                    UpperLimbJointAnglesRadians.FromDegrees(leftMotionTarget), _leftReady,
                    UpperLimbJointAnglesRadians.FromDegrees(_rightCurrent),
                    UpperLimbJointAnglesRadians.FromDegrees(rightMotionTarget), _rightReady,
                    _motionPaused, maxSpeedRadPerSecond,
                    maxAccelerationRadPerSecondSquared, dt,
                    out UpperLimbBilateralMotionStep motionStep))
                return;
            _leftCurrent = motionStep.leftPosition.ToDegrees();
            _rightCurrent = motionStep.rightPosition.ToDegrees();
            if (!_motionPaused && _leftReady && _rightReady)
                ConstrainPlannedMotionStep(stepStartLeft, stepStartRight,
                    _leftCurrent, _rightCurrent, dt);
            if (_graspSkin != null)
            {
                LimitGraspArmAgainstSurfaces(SeatedHandSide.Left, stepStartLeft, ref _leftCurrent, dt);
                LimitGraspArmAgainstSurfaces(SeatedHandSide.Right, stepStartRight, ref _rightCurrent, dt);
            }

            ApplySide(SeatedHandSide.Left, _leftCurrent, ref _leftRevision,
                ref _leftTimestamp, ref _leftAdmission, out _leftFrame);
            ApplySide(SeatedHandSide.Right, _rightCurrent, ref _rightRevision,
                ref _rightTimestamp, ref _rightAdmission, out _rightFrame);
            // Complete the hand route before returning from this arm update.
            // A queued revision invalidates the router output until its
            // controls have been applied and would otherwise cancel contact.
            handHost.inputRouter.RouteArticulatedPinchInput(_grant, dt);
        }

        bool IsLiftingVessel(int index,Vector3 targetBody)
        {
            Transform wrist = index==0 ? bodyController.leftWrist : bodyController.rightWrist;
            if (!wrist || UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace,targetBody).y<=wrist.position.y)
                return false;
            foreach(var prop in _graspProps)
                if(prop && prop.wallM>0f && prop.cylinderHeightM>.18f &&
                    _graspExecutor.TryGetBinding(prop.objectId,out var hold) && hold.Valid &&
                    hold.OwnerHand==_graspSkin[index].hand && !hold.Separated)
                    return true;
            return false;
        }

        // Invert the planner's stopping-distance expression for a shared progress
        // fraction, bounded by one acceleration increment from rest. The original
        // motion planner, bilateral sweep and hand/object guards still run.
        internal static UpperLimbJointAngles CoordinateLift(UpperLimbJointAngles start,
            UpperLimbJointAngles goal,float acceleration,float dt)
        {
            float largest=0f;
            for(int j=0;j<10;j++)largest=Mathf.Max(largest,Mathf.Abs(goal.Get(j)-start.Get(j)));
            float step=acceleration*dt*dt;
            if(!(step>0f && largest>0f))return goal;
            float travel=Mathf.Min(step,Mathf.Sqrt(step*step+2f*step*largest)-step);
            float fraction=travel/largest;
            for(int j=0;j<10;j++)
            {
                float d=goal.Get(j)-start.Get(j);
                float move=Mathf.Abs(d)*fraction;
                float target=Mathf.Min(Mathf.Abs(d),move+move*move/(2f*step));
                goal=goal.With(j,start.Get(j)+Mathf.Sign(d)*target);
            }
            return goal;
        }

        internal void ConfigureGraspSurfaces(ElenaSkinContactSampler[] skin,
            GraspGeometryTarget[] props, PhysicalGraspExecutor executor, Bounds table, bool guardLooseLoads=false)
        {
            _guardLooseLoads = guardLooseLoads;
            _graspSkin = skin;
            skin[0].OppositeDeskHand = skin[1];
            skin[1].OppositeDeskHand = skin[0];
            RelativeGripSide = null;
            Array.Clear(_gripStart, 0, _gripStart.Length);
            DeskCylinder = default;
            _graspProps = props;
            _graspExecutor = executor;
            _graspClearanceLimits = new float[props.Length];
            _graspTable = table;
            Array.Clear(_graspArmChecks, 0, _graspArmChecks.Length);
        }

        internal bool IsGraspTableLimited(SeatedHandSide side) =>
            _graspTableLimited[side == SeatedHandSide.Left ? 0 : 1];

        void LimitGraspArmAgainstSurfaces(SeatedHandSide side, UpperLimbJointAngles start,
                                         ref UpperLimbJointAngles next, float dt)
        {
            int index = side == SeatedHandSide.Left ? 0 : 1;
            _carryLimited[index] = false;
            _graspTableLimited[index] = false;
            if (next.ApproximatelyEquals(start, 0.0001f))
                return;

            ElenaSkinContactSampler sampler = _graspSkin[index];
            var desk = sampler.ReadDeskState();
            int ownedProps = 0;
            GraspGeometryTarget vessel = null;
            GraspGeometryTarget load = null;
            Vector3 center=default;
            Quaternion loadRotation=Quaternion.identity;
            Matrix4x4 anchorInverse = Matrix4x4.identity;
            for (int i = 0; i < _graspProps.Length; i++)
                if (_graspExecutor.TryGetBinding(_graspProps[i].objectId, out var binding) &&
                    binding.Valid && binding.OwnerHand == sampler.hand)
                {
                    ownedProps |= 1 << i;
                    if (_guardLooseLoads || (DeskCylinder && _graspProps[i] == DeskCylinder))
                    {
                        load = _graspProps[i];
                        center = binding.DesiredWorldPositionM;
                        loadRotation = binding.DesiredWorldRotationXyzw;
                    }
                    if (ProtectCarriedVessels && _graspProps[i].wallM > 0)
                    {
                        vessel = _graspProps[i];
                        anchorInverse = Matrix4x4.TRS(binding.DesiredWorldPositionM,
                            binding.DesiredWorldRotationXyzw, Vector3.one).inverse;
                    }
                }
            // A soft joint's requested pose may differ even with an unchanged
            // baked surface. Never reuse a stopped pose across that change.
            if (!vessel && CarriedToolClear==null && sampler.ExtraClearance==null && _graspArmChecks[index] is GraspArmCheck previous && previous.Geometry == desk &&
                previous.LoadCenter.Equals(center) && previous.LoadRotation.Equals(loadRotation) &&
                previous.OwnedProps == ownedProps && previous.Start.ApproximatelyEquals(start, 0f) &&
                previous.Requested.ApproximatelyEquals(next, 0f))
            {
                next = previous.Accepted;
                _carryLimited[index] = previous.CarryLimited;
                _graspTableLimited[index] = previous.TableLimited;
                if (previous.Stopped)
                    _upperLimbRuntime.StopMotionForSide(side, dt);
                return;
            }
            _graspArmChecks[index] = null;

            if (!sampler.TryReadBakedSkin(out var vertices, out _) ||
                !bodyController.TryGetUpperLimbGeometry(side, out var geometry) ||
                !UpperLimbKinematics.TryForward(geometry, start, romProfile, out var startPose, out _))
            {
                next = start;
                return;
            }

            _wristSweep.Prepare(vertices);
            float extraLimit=sampler.ExtraClearance?.Invoke(_wristSweep,Matrix4x4.identity)??0f;
            // A failed first query is not a penetration budget. In particular,
            // comparing two negative infinities would permit arbitrary travel.
            if(!float.IsFinite(extraLimit))
            {
                next=start; _carryLimited[index]=true; return;
            }
            // The opposite hand is stationary during this single bounded search.
            if (vessel)
            {
                if (!_graspSkin[1-index].TryReadSweepSkin(out var otherSkin))
                {
                    next=start; _carryLimited[index]=true; return;
                }
                _vesselSweep.Prepare(otherSkin);
            }
            for (int i = 0; i < _graspProps.Length; i++)
            {
                GraspGeometryTarget prop = _graspProps[i];
                bool held = (ownedProps & (1 << i)) != 0;
                // A live soft joint follows the next wrist pose over a physics step.
                // A loaded thin wall sweeps across the gripping skin before
                // PhysX advances the vessel. Bound that lag to 0.15 mm
                // while permitting retreat from any existing penetration.
                float tolerance = !held ? HandRigDriver.DesktopGraspPenetrationToleranceM :
                    prop == vessel ? .00015f : HeldPropTrackingToleranceM;
                // Keep the same margin when an empty hand approaches a thin
                // rim as when its fingers close. Existing overlap can only recede.
                float floor = ownedProps==0 && sampler.handDriver && sampler.handDriver.SideGripWrap &&
                    prop.shape==GraspGeometryTarget.SurfaceShape.Cylinder && prop.wallM>0f
                    ? Mathf.Max(0f,prop.FingerStopOffsetM) : -tolerance;
                float initialClearance = _wristSweep.Prop(prop, Matrix4x4.identity, Mathf.Max(0f,floor));
                _graspClearanceLimits[i] = Mathf.Min(initialClearance, floor);
            }
            Transform wrist = index == 0 ? bodyController.leftWrist : bodyController.rightWrist;
            Matrix4x4 fromWorld = Matrix4x4.TRS(wrist.position, wrist.rotation, Vector3.one).inverse;
            float tableSkinLimit = _wristSweep.Table(_graspTable, Matrix4x4.identity);
            float tableArmLimit = Mathf.Min(0f, ArmTableClearance(startPose));
            // Sweep the lower rim of the held load as well as the hand.
            // Reject further descent through the desk, allowing withdrawal.
            // The joint and the free body remain under the original executor.
            float Bottom(Vector3 p,Quaternion rotation)
            {
                var inverse=Quaternion.Inverse(rotation);
                var size=load.DimensionsM;
                var offset=p-_graspTable.center;
                if (LoadBottom(load.shape,size,Mathf.Abs(offset.x)-_graspTable.extents.x,inverse*Vector3.right)>0 ||
                    LoadBottom(load.shape,size,Mathf.Abs(offset.z)-_graspTable.extents.z,inverse*Vector3.forward)>0)
                    return float.PositiveInfinity;
                return LoadBottom(load.shape,size,p.y-_graspTable.max.y,inverse*Vector3.up);
            }
            // Unity can report its default contact offset even during setup.
            // Use the authored placement gap independently of contact generation.
            float rimLimit = load ? Mathf.Min(load.PlacementGapM ?? load.sceneCollider.contactOffset,
                Bottom(center,loadRotation)) : 0f;
            float otherLimit = Mathf.Min(0f, sampler.OppositeClearance(Matrix4x4.identity));
            UpperLimbJointAngles originalStep = next;
            UpperLimbJointAngles requested = next;
            float maxAngle = 0f;
            for (int i = 0; i < 10; i++)
                maxAngle = Mathf.Max(maxAngle, Mathf.Abs(requested.Get(i) - start.Get(i)));
            int samples = Mathf.Max(1, Mathf.CeilToInt(maxAngle / 0.75f));
            bool firstToolProbe=true;
            bool loadBlocked = false;
            GraspGeometryTarget stoppedRim=null;
            bool SafeStep(float amount)
            {
                if (amount <= 0f) return true;
                stoppedRim=null;
                UpperLimbJointAngles probe = InterpolateGraspArmStep(start, requested, amount);
                if (!UpperLimbKinematics.TryForward(geometry, probe, romProfile, out var pose, out _))
                    return false;
                Vector3 position = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, pose.wristPositionBodyM);
                Quaternion rotation = UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace, pose.wristRotationBody);
                var delta = Matrix4x4.TRS(position, rotation, Vector3.one) * fromWorld;
                bool blocked=ownedProps!=0 && CarriedToolClear!=null && !CarriedToolClear(index,delta,firstToolProbe);
                firstToolProbe=false;
                if (!blocked && vessel) blocked=!_vesselSweep.VesselClear(vessel,anchorInverse*delta.inverse);
                if (!blocked && sampler.ExtraClearance!=null)
                {
                    // Infinity is missing surface evidence, not free travel.
                    float gap=sampler.ExtraClearance(_wristSweep,delta);
                    blocked=!float.IsFinite(gap) || gap<extraLimit;
                }
                if (blocked)
                {
                    _carryLimited[index] = true;
                    return false;
                }
                if (sampler.OppositeClearance(delta) < otherLimit) return false;
                bool belowRim = load && Bottom(delta.MultiplyPoint3x4(center), delta.rotation*loadRotation)<rimLimit;
                loadBlocked |= belowRim;
                if (belowRim || ArmTableClearance(pose) < tableArmLimit ||
                    _wristSweep.Table(_graspTable, delta) < tableSkinLimit)
                {
                    _graspTableLimited[index] = true;
                    return false;
                }
                for (int i = 0; i < _graspProps.Length; i++)
                {
                    float limit = _graspClearanceLimits[i];
                    if (_wristSweep.Prop(_graspProps[i], delta, Mathf.Max(0f,limit)) < limit)
                    {
                        var prop=_graspProps[i];
                        stoppedRim=ownedProps==0 && sampler.handDriver && sampler.handDriver.SideGripWrap &&
                            prop.wallM>0 && prop.shape==GraspGeometryTarget.SurfaceShape.Cylinder ? prop : null;
                        return false;
                    }
                }
                return true;
            }
            float fraction = UpperLimbCollisionMotionGuard.FindMaximumSafeFraction(SafeStep, samples, 6);
            // A rotating load can lower a corner during the first step of a lift.
            // If blocked, retain only joint increments that increase clearance,
            // then run the same complete sweep on that candidate.
            if (loadBlocked && _guardLooseLoads && fraction <= .0001f &&
                (index == 0 ? _leftHasIkTarget : _rightHasIkTarget) &&
                UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace,
                    index == 0 ? _leftReachableIkTarget : _rightReachableIkTarget).y > wrist.position.y)
            {
                var retreat = start;
                float initialBottom = Bottom(center, loadRotation);
                for (int joint = 0; joint < 10; joint++)
                {
                    if (requested.Get(joint) == start.Get(joint)) continue;
                    var isolated = start.With(joint, requested.Get(joint));
                    if (!UpperLimbKinematics.TryForward(geometry, isolated, romProfile, out var single, out _))
                        continue;
                    var point = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, single.wristPositionBodyM);
                    var turn = UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace, single.wristRotationBody);
                    var step = Matrix4x4.TRS(point, turn, Vector3.one) * fromWorld;
                    if (Bottom(step.MultiplyPoint3x4(center), step.rotation * loadRotation) > initialBottom)
                        retreat = retreat.With(joint, requested.Get(joint));
                }
                if (!retreat.ApproximatelyEquals(start, 0f))
                {
                    // Retain as much of the original rotation as the support
                    // plane allows. Validate all other surfaces after fitting.
                    float lo = 0f, hi = 1f;
                    for (int pass = 0; pass < 6; pass++)
                    {
                        float t = (lo + hi) * .5f;
                        var fit = InterpolateGraspArmStep(retreat, originalStep, t);
                        if (!UpperLimbKinematics.TryForward(geometry, fit, romProfile, out var candidate, out _))
                        {
                            hi = t;
                            continue;
                        }
                        var point = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, candidate.wristPositionBodyM);
                        var turn = UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace, candidate.wristRotationBody);
                        var step = Matrix4x4.TRS(point, turn, Vector3.one) * fromWorld;
                        if (Bottom(step.MultiplyPoint3x4(center), step.rotation * loadRotation) >= rimLimit)
                            lo = t;
                        else hi = t;
                    }
                    requested = InterpolateGraspArmStep(retreat, originalStep, lo);
                    fraction = UpperLimbCollisionMotionGuard.FindMaximumSafeFraction(SafeStep, samples, 6);
                    next = requested;
                }
            }
            if (fraction < 1f)
            {
                next = InterpolateGraspArmStep(start, requested, fraction);
                bool stopped = fraction <= 0.0001f;
                if (stopped)
                    _upperLimbRuntime.StopMotionForSide(side, dt);
                _graspArmChecks[index] = new GraspArmCheck
                {
                    Geometry = desk,
                    Start = start,
                    Requested = originalStep,
                    Accepted = next,
                    OwnedProps = ownedProps,
                    LoadCenter = center, LoadRotation = loadRotation,
                    CarryLimited = _carryLimited[index],
                    TableLimited = _graspTableLimited[index],
                    Stopped = stopped,
                    Rim = stopped ? stoppedRim : null,
                };
            }
        }

        float ArmTableClearance(UpperLimbKinematicPose pose)
        {
            Vector3 shoulder = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, pose.shoulderPositionBodyM);
            Vector3 elbow = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, pose.elbowPositionBodyM);
            Vector3 wrist = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, pose.wristPositionBodyM);
            return Mathf.Min(SegmentTableClearance(shoulder, elbow, upperArmCollisionRadiusM),
                SegmentTableClearance(elbow, wrist, forearmCollisionRadiusM));
        }

        float SegmentTableClearance(Vector3 start, Vector3 end, float radius)
        {
            const int slices = 24;
            float minimum = float.PositiveInfinity;
            Vector3 center = _graspTable.center;
            Vector3 extents = _graspTable.extents;
            for (int i = 0; i <= slices; i++)
            {
                Vector3 point = Vector3.Lerp(start, end, i / (float)slices);
                minimum = Mathf.Min(minimum, ElenaSkinContactSampler.TableClearance(point - center, extents));
            }
            // Include the maximum distance to a sample along the segment.
            return minimum - radius - Vector3.Distance(start, end) / (2f * slices);
        }

        static UpperLimbJointAngles InterpolateGraspArmStep(UpperLimbJointAngles start,
                                                            UpperLimbJointAngles end, float fraction)
        {
            UpperLimbJointAngles result = start;
            for (int i = 0; i < 10; i++)
                result = result.With(i, Mathf.Lerp(start.Get(i), end.Get(i), fraction));
            return result;
        }

        /// <summary>Sets one side's target joint values; the other side is untouched.</summary>
        public bool TrySetJointAngles(SeatedHandSide side, UpperLimbJointAngles requested,
                                      out UpperLimbJointAngles accepted, out bool wasClamped)
        {
            return TrySetJointAnglesWithAssistance(side, requested, default, 0f, string.Empty,
                out accepted, out wasClamped);
        }

        /// <summary>
        /// Submits a user joint target with an optional caller-generated degree
        /// offset. The offset is weighted, ROM-clamped, speed-limited, collision
        /// guarded, and recorded with its source by this same controller path.
        /// </summary>
        public bool TrySetJointAnglesWithAssistance(
            SeatedHandSide side, UpperLimbJointAngles userTarget,
            UpperLimbJointAngles assistanceDelta, float assistanceStrength,
            string assistanceSourceId,
            out UpperLimbJointAngles accepted, out bool wasClamped)
        {
            EndInputFrameStream(side, "A direct joint command replaced the source-frame stream.");
            return TrySetJointAnglesWithAssistanceCore(side, userTarget,
                assistanceDelta, assistanceStrength, assistanceSourceId,
                out accepted, out wasClamped);
        }

        bool TrySetJointAnglesWithAssistanceCore(
            SeatedHandSide side, UpperLimbJointAngles userTarget,
            UpperLimbJointAngles assistanceDelta, float assistanceStrength,
            string assistanceSourceId,
            out UpperLimbJointAngles accepted, out bool wasClamped)
        {
            accepted = default;
            wasClamped = false;
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
            {
                RejectInput(side, "Joint input with assistance requires an explicit left or right side.");
                return false;
            }
            if (!IsReady)
            {
                RejectInput(side, "Upper-limb controller is not ready to accept joint input.");
                return false;
            }
            if ((HasClavicleInput(userTarget) || HasClavicleInput(assistanceDelta)) &&
                !SupportsClavicleArticulation(side))
            {
                RejectInput(side, "Clavicle input was rejected because this avatar has no bound clavicle bone.");
                return false;
            }
            if (!UpperLimbAssistanceMixer.TryCompose(
                    romProfile, userTarget, assistanceDelta, assistanceStrength,
                    out UpperLimbJointAngles acceptedUserTarget,
                    out accepted, out UpperLimbJointAngles appliedAssistance,
                    out UpperLimbJointLimitMask limitMask, out wasClamped,
                    out bool hasAssistance))
            {
                RejectInput(side, "Joint target or assistance offset is invalid; assistance strength must be finite and within 0..1.");
                return false;
            }
            string normalizedAssistanceSource = hasAssistance
                ? (assistanceSourceId ?? string.Empty).Trim() : string.Empty;
            if (hasAssistance && string.IsNullOrEmpty(normalizedAssistanceSource))
            {
                RejectInput(side, "Applied assistance requires a non-empty assistance source ID.");
                accepted = default;
                wasClamped = false;
                return false;
            }
            if (StoreJointControlTarget(side, acceptedUserTarget, appliedAssistance,
                    normalizedAssistanceSource, accepted, limitMask))
                EmitAssistanceChanged(side);
            RecoverInputIfNeeded(side);
            return true;
        }

        /// <summary>
        /// Submits one versioned anatomical joint frame in radians. The shared
        /// runtime owns source-frame lifecycle; the existing Game04 controller
        /// still admits targets and applies the saved rig through its current path.
        /// </summary>
        public bool TrySetJointInputFrame(
            UpperLimbJointInputFrame frame, double maximumSilenceS,
            out UpperLimbJointAngles accepted, out bool wasClamped)
        {
            accepted = default;
            wasClamped = false;
            double receivedAtS = Time.realtimeSinceStartupAsDouble;
            TickInputFrameSilence(receivedAtS);
            bool admitted = _upperLimbRuntime.TrySubmitJointInputFrame(
                frame, maximumSilenceS, receivedAtS, IsReady, false,
                TryAdmitJointInputFrameTarget, out UpperLimbRuntimeTransition transition);
            DispatchInputFrameTransition(transition);
            accepted = transition.acceptedTarget.ToDegrees();
            wasClamped = transition.wasClamped;
            return admitted;
        }

        /// <summary>Submits the left and right joint input frames as one atomic pair.</summary>
        public bool TrySetBilateralJointInputFrames(
            UpperLimbJointInputFrame leftFrame,
            UpperLimbJointInputFrame rightFrame,
            double leftMaximumSilenceS,
            double rightMaximumSilenceS,
            out UpperLimbJointAngles acceptedLeft,
            out UpperLimbJointAngles acceptedRight,
            out bool leftWasClamped,
            out bool rightWasClamped)
        {
            acceptedLeft = acceptedRight = default;
            leftWasClamped = rightWasClamped = false;
            double receivedAtS = Time.realtimeSinceStartupAsDouble;
            TickInputFrameSilence(receivedAtS);
            bool admitted = _upperLimbRuntime.TrySubmitBilateralJointInputFrames(
                leftFrame, rightFrame,
                leftMaximumSilenceS, rightMaximumSilenceS, receivedAtS,
                IsReady, false, false,
                TryAdmitBilateralJointInputFrameTargets,
                out UpperLimbRuntimeTransition leftTransition,
                out UpperLimbRuntimeTransition rightTransition);
            DispatchInputFrameTransition(leftTransition);
            DispatchInputFrameTransition(rightTransition);
            acceptedLeft = leftTransition.acceptedTarget.ToDegrees();
            acceptedRight = rightTransition.acceptedTarget.ToDegrees();
            leftWasClamped = leftTransition.wasClamped;
            rightWasClamped = rightTransition.wasClamped;
            return admitted;
        }

        bool TryAdmitJointInputFrameTarget(
            SeatedHandSide side, UpperLimbJointAnglesRadians requested,
            out UpperLimbJointAnglesRadians accepted, out bool wasClamped,
            out string rejectionReason)
        {
            bool admitted = TrySetJointAnglesWithAssistanceCore(
                side, requested.ToDegrees(), default, 0f, string.Empty,
                out UpperLimbJointAngles acceptedDegrees, out wasClamped);
            accepted = admitted
                ? UpperLimbJointAnglesRadians.FromDegrees(acceptedDegrees)
                : default;
            rejectionReason = admitted ? string.Empty :
                string.IsNullOrEmpty(_lastAdmissionError)
                    ? "The source frame could not be admitted by the Game04 rig and ROM constraints."
                    : _lastAdmissionError;
            return admitted;
        }

        bool TryAdmitBilateralJointInputFrameTargets(
            UpperLimbJointAnglesRadians leftRequested,
            UpperLimbJointAnglesRadians rightRequested,
            out UpperLimbJointAnglesRadians leftAccepted,
            out bool leftWasClamped,
            out UpperLimbJointAnglesRadians rightAccepted,
            out bool rightWasClamped,
            out string rejectionReason)
        {
            bool admitted = TrySetBilateralJointAnglesWithAssistanceCore(
                leftRequested.ToDegrees(), default, 0f, string.Empty,
                rightRequested.ToDegrees(), default, 0f, string.Empty,
                true, out leftWasClamped, out rightWasClamped);
            leftAccepted = admitted
                ? UpperLimbJointAnglesRadians.FromDegrees(leftTarget)
                : default;
            rightAccepted = admitted
                ? UpperLimbJointAnglesRadians.FromDegrees(rightTarget)
                : default;
            rejectionReason = admitted ? string.Empty :
                string.IsNullOrEmpty(_lastAdmissionError)
                    ? "The source-frame pair could not be admitted atomically by the Game04 rig and ROM constraints."
                    : _lastAdmissionError;
            return admitted;
        }

        public bool EndJointInputFrameStream(SeatedHandSide side, string reason) =>
            EndInputFrameStream(side, reason);

        /// <summary>Sets both sides independently in the same update interval.</summary>
        public bool TrySetBilateralJointAngles(
            UpperLimbJointAngles left, UpperLimbJointAngles right,
            out bool leftWasClamped, out bool rightWasClamped)
        {
            return TrySetBilateralJointAnglesWithAssistance(
                left, default, 0f, string.Empty,
                right, default, 0f, string.Empty,
                out leftWasClamped, out rightWasClamped);
        }

        /// <summary>
        /// Atomically submits both user targets and optional per-side assistance
        /// offsets. Neither side changes unless both commands pass validation.
        /// </summary>
        public bool TrySetBilateralJointAnglesWithAssistance(
            UpperLimbJointAngles leftUserTarget, UpperLimbJointAngles leftAssistanceDelta,
            float leftAssistanceStrength, string leftAssistanceSourceId,
            UpperLimbJointAngles rightUserTarget, UpperLimbJointAngles rightAssistanceDelta,
            float rightAssistanceStrength, string rightAssistanceSourceId,
            out bool leftWasClamped, out bool rightWasClamped)
        {
            return TrySetBilateralJointAnglesWithAssistanceCore(
                leftUserTarget, leftAssistanceDelta, leftAssistanceStrength, leftAssistanceSourceId,
                rightUserTarget, rightAssistanceDelta, rightAssistanceStrength, rightAssistanceSourceId,
                false, out leftWasClamped, out rightWasClamped);
        }

        bool TrySetBilateralJointAnglesWithAssistanceCore(
            UpperLimbJointAngles leftUserTarget, UpperLimbJointAngles leftAssistanceDelta,
            float leftAssistanceStrength, string leftAssistanceSourceId,
            UpperLimbJointAngles rightUserTarget, UpperLimbJointAngles rightAssistanceDelta,
            float rightAssistanceStrength, string rightAssistanceSourceId,
            bool preserveInputFrameStreams,
            out bool leftWasClamped, out bool rightWasClamped)
        {
            leftWasClamped = rightWasClamped = false;
            if (!IsReady)
            {
                const string reason = "Bilateral joint input was rejected because the controller is not ready.";
                RejectInput(SeatedHandSide.Left, reason);
                RejectInput(SeatedHandSide.Right, reason);
                return false;
            }
            bool leftClavicleUnsupported =
                (HasClavicleInput(leftUserTarget) || HasClavicleInput(leftAssistanceDelta)) &&
                !SupportsClavicleArticulation(SeatedHandSide.Left);
            bool rightClavicleUnsupported =
                (HasClavicleInput(rightUserTarget) || HasClavicleInput(rightAssistanceDelta)) &&
                !SupportsClavicleArticulation(SeatedHandSide.Right);
            if (leftClavicleUnsupported || rightClavicleUnsupported)
            {
                if (leftClavicleUnsupported)
                    RejectInput(SeatedHandSide.Left, "Clavicle input was rejected because this avatar has no bound clavicle bone.");
                if (rightClavicleUnsupported)
                    RejectInput(SeatedHandSide.Right, "Clavicle input was rejected because this avatar has no bound clavicle bone.");
                return false;
            }

            bool leftValid = UpperLimbAssistanceMixer.TryCompose(
                romProfile, leftUserTarget, leftAssistanceDelta, leftAssistanceStrength,
                out UpperLimbJointAngles acceptedLeftUser,
                out UpperLimbJointAngles acceptedLeft,
                out UpperLimbJointAngles appliedLeftAssistance,
                out UpperLimbJointLimitMask leftLimitMask,
                out leftWasClamped, out bool leftHasAssistance);
            bool rightValid = UpperLimbAssistanceMixer.TryCompose(
                romProfile, rightUserTarget, rightAssistanceDelta, rightAssistanceStrength,
                out UpperLimbJointAngles acceptedRightUser,
                out UpperLimbJointAngles acceptedRight,
                out UpperLimbJointAngles appliedRightAssistance,
                out UpperLimbJointLimitMask rightLimitMask,
                out rightWasClamped, out bool rightHasAssistance);
            if (!leftValid)
                RejectInput(SeatedHandSide.Left,
                    "Left joint target or assistance offset is invalid; assistance strength must be finite and within 0..1.");
            if (!rightValid)
                RejectInput(SeatedHandSide.Right,
                    "Right joint target or assistance offset is invalid; assistance strength must be finite and within 0..1.");
            if (!leftValid || !rightValid)
            {
                leftWasClamped = rightWasClamped = false;
                return false;
            }

            string normalizedLeftAssistanceSource = leftHasAssistance
                ? (leftAssistanceSourceId ?? string.Empty).Trim() : string.Empty;
            string normalizedRightAssistanceSource = rightHasAssistance
                ? (rightAssistanceSourceId ?? string.Empty).Trim() : string.Empty;
            if (leftHasAssistance && string.IsNullOrEmpty(normalizedLeftAssistanceSource))
                RejectInput(SeatedHandSide.Left, "Applied assistance requires a non-empty assistance source ID.");
            if (rightHasAssistance && string.IsNullOrEmpty(normalizedRightAssistanceSource))
                RejectInput(SeatedHandSide.Right, "Applied assistance requires a non-empty assistance source ID.");
            if ((leftHasAssistance && string.IsNullOrEmpty(normalizedLeftAssistanceSource)) ||
                (rightHasAssistance && string.IsNullOrEmpty(normalizedRightAssistanceSource)))
            {
                leftWasClamped = rightWasClamped = false;
                return false;
            }

            if (!preserveInputFrameStreams)
            {
                EndInputFrameStream(SeatedHandSide.Left,
                    "A bilateral joint command replaced the left source-frame stream.");
                EndInputFrameStream(SeatedHandSide.Right,
                    "A bilateral joint command replaced the right source-frame stream.");
            }

            bool leftAssistanceChanged = StoreJointControlTarget(SeatedHandSide.Left, acceptedLeftUser,
                appliedLeftAssistance, normalizedLeftAssistanceSource, acceptedLeft, leftLimitMask);
            bool rightAssistanceChanged = StoreJointControlTarget(SeatedHandSide.Right, acceptedRightUser,
                appliedRightAssistance, normalizedRightAssistanceSource, acceptedRight, rightLimitMask);
            if (leftAssistanceChanged) EmitAssistanceChanged(SeatedHandSide.Left);
            if (rightAssistanceChanged) EmitAssistanceChanged(SeatedHandSide.Right);
            RecoverInputIfNeeded(SeatedHandSide.Left);
            RecoverInputIfNeeded(SeatedHandSide.Right);
            return true;
        }

        bool StoreJointControlTarget(
            SeatedHandSide side, UpperLimbJointAngles userTarget,
            UpperLimbJointAngles assistance, string assistanceSource,
            UpperLimbJointAngles acceptedTarget, UpperLimbJointLimitMask limitMask)
        {
            ClearWristInputMetadata(side);
            if (side == SeatedHandSide.Left)
            {
                leftTarget = acceptedTarget;
                _leftLimitMask = limitMask;
                _leftReady = true;
                _leftHasIkTarget = false;
                _leftIkResult = default;
                _leftIkStatus = UpperLimbIkStatus.InvalidInput;
            }
            else
            {
                rightTarget = acceptedTarget;
                _rightLimitMask = limitMask;
                _rightReady = true;
                _rightHasIkTarget = false;
                _rightIkResult = default;
                _rightIkStatus = UpperLimbIkStatus.InvalidInput;
            }
            return StoreJointInputMetadata(side, userTarget, assistance, assistanceSource);
        }

        bool StoreJointInputMetadata(
            SeatedHandSide side, UpperLimbJointAngles userTarget,
            UpperLimbJointAngles assistance, string assistanceSource)
        {
            bool hasAssistance = !assistance.ApproximatelyEquals(default, 0.000001f);
            string normalizedSource = hasAssistance ? (assistanceSource ?? string.Empty).Trim() : string.Empty;
            bool previousHasAssistance = side == SeatedHandSide.Left
                ? _leftHasAssistance : _rightHasAssistance;
            string previousSource = side == SeatedHandSide.Left
                ? _leftAssistanceSourceId : _rightAssistanceSourceId;
            bool stateChanged = previousHasAssistance != hasAssistance ||
                (hasAssistance && !string.Equals(previousSource, normalizedSource, StringComparison.Ordinal));

            if (side == SeatedHandSide.Left)
            {
                _leftUserInputTarget = userTarget;
                _leftAssistanceAngles = assistance;
                _leftHasAssistance = hasAssistance;
                _leftAssistanceSourceId = normalizedSource;
            }
            else
            {
                _rightUserInputTarget = userTarget;
                _rightAssistanceAngles = assistance;
                _rightHasAssistance = hasAssistance;
                _rightAssistanceSourceId = normalizedSource;
            }

            return stateChanged;
        }

        void SetWristInputMetadata(
            SeatedHandSide side, UpperLimbInputProvenance provenance,
            string inputSourceId, double arrivalTimeS)
        {
            if (side == SeatedHandSide.Left)
            {
                _leftHasWristInputMetadata = true;
                _leftWristInputProvenance = provenance;
                _leftWristInputSourceId = inputSourceId;
                _leftWristInputArrivalS = arrivalTimeS;
            }
            else if (side == SeatedHandSide.Right)
            {
                _rightHasWristInputMetadata = true;
                _rightWristInputProvenance = provenance;
                _rightWristInputSourceId = inputSourceId;
                _rightWristInputArrivalS = arrivalTimeS;
            }
        }

        void ClearWristInputMetadata(SeatedHandSide side, bool resetPrediction = true)
        {
            if (resetPrediction)
                _upperLimbRuntime.WristPosePredictor.Reset(side);
            if (side == SeatedHandSide.Left)
            {
                _guidedRim[0] = null;
                _leftHasWristInputMetadata = false;
                _leftWristInputProvenance = UpperLimbInputProvenance.Unknown;
                _leftWristInputSourceId = string.Empty;
                _leftWristInputArrivalS = 0d;
                _leftWristPosePrediction = default;
            }
            else if (side == SeatedHandSide.Right)
            {
                _guidedRim[1] = null;
                _rightHasWristInputMetadata = false;
                _rightWristInputProvenance = UpperLimbInputProvenance.Unknown;
                _rightWristInputSourceId = string.Empty;
                _rightWristInputArrivalS = 0d;
                _rightWristPosePrediction = default;
            }
        }

        void EmitAssistanceChanged(SeatedHandSide side)
        {
            bool hasAssistance = side == SeatedHandSide.Left
                ? _leftHasAssistance : _rightHasAssistance;
            string assistanceSource = side == SeatedHandSide.Left
                ? _leftAssistanceSourceId : _rightAssistanceSourceId;
            EmitControlEvent(UpperLimbControlEventKind.AssistanceChanged, side, true,
                hasAssistance
                    ? "Joint assistance activated from " + assistanceSource + "."
                    : "Joint assistance cleared.");
        }

        /// <summary>
        /// Solves a target in the selected trunk-reference frame, in metres.
        /// FixedReference anchors that frame at startup; other modes use the
        /// current bodySpace. The returned values distinguish requested and
        /// reachable targets in the current body frame.
        /// </summary>
        public bool TrySetWristTarget(
            SeatedHandSide side, Vector3 targetBodyM, Quaternion targetRotationBody,
            out UpperLimbIkResult result)
        {
            result = default;
            if (!TryResolveWristTarget(side, targetBodyM, targetRotationBody,
                    out Vector3 targetCurrentBodyM, out Quaternion targetCurrentBodyRotation,
                    out result))
                return false;
            EndInputFrameStream(side, "A wrist-target IK command replaced the source-frame stream.");
            bool assistanceChanged = StoreWristTarget(side, targetBodyM, targetRotationBody.normalized,
                targetCurrentBodyM, targetCurrentBodyRotation, result);
            if (assistanceChanged) EmitAssistanceChanged(side);
            RecoverInputIfNeeded(side);
            return true;
        }

        /// <summary>
        /// Submits a world-space wrist pose with explicit source provenance.
        /// The arm angles solved from this endpoint are recorded as inferred,
        /// while the original wrist source is preserved separately.
        /// </summary>
        public bool TrySetWristTargetWorld(
            SeatedHandSide side, Vector3 targetWorldM, Quaternion targetWorldRotation,
            UpperLimbInputProvenance provenance, string inputSourceId,
            out UpperLimbIkResult result)
        {
            return TrySetWorldWristWithinTurn(side,targetWorldM,targetWorldRotation,provenance,
                inputSourceId,out result,null,0f);
        }

        // Reject before committing either a wrist target or an input sample.
        // Reuse the production solve, including the selected trunk frame.
        internal bool TrySetWorldWristWithinTurn(
            SeatedHandSide side, Vector3 targetWorldM, Quaternion targetWorldRotation,
            UpperLimbInputProvenance provenance, string inputSourceId, out UpperLimbIkResult result,
            Quaternion? origin,float maxTurnDeg)
        {
            result = default;
            bool validProvenance = provenance == UpperLimbInputProvenance.SensorMeasured ||
                                   provenance == UpperLimbInputProvenance.DeviceEstimate ||
                                   provenance == UpperLimbInputProvenance.KinematicInference;
            if (!IsReady || !bodySpace ||
                (side != SeatedHandSide.Left && side != SeatedHandSide.Right) ||
                !IsFinite(targetWorldM) || !targetWorldRotation.IsFinite() ||
                !validProvenance || string.IsNullOrWhiteSpace(inputSourceId))
            {
                RejectInput(side, "World wrist input requires a ready runtime, finite pose, explicit side, supported provenance, and source ID.");
                return false;
            }

            UpperLimbTargetReferenceFrame referenceFrame = GetTargetReferenceFrame();
            if (!referenceFrame.IsFinite)
            {
                RejectInput(side, "World wrist input could not resolve the selected trunk-reference frame.");
                return false;
            }

            Vector3 targetReferenceM = referenceFrame.ToReferencePosition(targetWorldM);
            Quaternion targetReferenceRotation = referenceFrame.ToReferenceRotation(targetWorldRotation.normalized);
            if (!IsFinite(targetReferenceM) || !targetReferenceRotation.IsFinite())
                return false;

            if(!TryPrepareWristTarget(side,targetReferenceM,targetReferenceRotation,
                   out var targetCurrentBodyM,out var targetCurrentBodyRotation,out var request))return false;
            GraspGeometryTarget rim = null;
            if(origin.HasValue)
            {
                TryGetStoppedRim(side, out rim);
                // A rejected optional approach must not publish a failed wrist input.
                if(!origin.Value.IsFinite() || !(maxTurnDeg>0f) ||
                   !_upperLimbRuntime.TrySolveWristTarget(request,romProfile,ikOptions,out var solution,out _))return false;
                result=solution.ToLegacyResult();
                var accepted=romProfile.Clamp(result.jointAngles,out _);
                if(!UpperLimbKinematics.TryForward(request.geometry,accepted,romProfile,out var fk,out _))return false;
                var actual=UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace,fk.wristRotationBody);
                if(!(Quaternion.Angle(origin.Value,actual)<=maxTurnDeg))return false;
            }
            else if(!TrySolveSharedWristTarget(side,request,out result))return false;
            EndInputFrameStream(side, "A wrist-target IK command replaced the source-frame stream.");
            bool assistanceChanged = StoreWristTarget(side, targetReferenceM,
                targetReferenceRotation.normalized, targetCurrentBodyM,
                targetCurrentBodyRotation, result, true);
            _guidedRim[side == SeatedHandSide.Left ? 0 : 1] = rim;
            if (assistanceChanged) EmitAssistanceChanged(side);
            RecoverInputIfNeeded(side);
            double arrivalTimeS = Time.realtimeSinceStartupAsDouble;
            SetWristInputMetadata(side, provenance, inputSourceId.Trim(),
                arrivalTimeS);
            if (!enableWristPosePrediction || !wristPosePredictionOptions.IsValid ||
                !_upperLimbRuntime.WristPosePredictor.TryAddSample(side,
                    targetReferenceM, targetReferenceRotation, arrivalTimeS,
                    WristPredictionClockId,
                    provenance, inputSourceId.Trim(), wristPosePredictionOptions))
                _upperLimbRuntime.WristPosePredictor.Reset(side);
            return true;
        }

        /// <summary>
        /// Solves both wrist targets before changing either side. If either
        /// target is invalid, both previously accepted targets remain intact.
        /// </summary>
        public bool TrySetBilateralWristTargets(
            Vector3 leftTargetReferenceM, Quaternion leftTargetReferenceRotation,
            Vector3 rightTargetReferenceM, Quaternion rightTargetReferenceRotation,
            out UpperLimbIkResult leftResult, out UpperLimbIkResult rightResult)
        {
            leftResult = rightResult = default;
            if (!TryPrepareWristTarget(SeatedHandSide.Left,
                    leftTargetReferenceM, leftTargetReferenceRotation,
                    out Vector3 leftTargetBodyM, out Quaternion leftTargetBodyRotation,
                    out UpperLimbRuntimeIkRequest leftRequest))
                return false;
            if (!TryPrepareWristTarget(SeatedHandSide.Right,
                    rightTargetReferenceM, rightTargetReferenceRotation,
                    out Vector3 rightTargetBodyM, out Quaternion rightTargetBodyRotation,
                    out UpperLimbRuntimeIkRequest rightRequest))
                return false;
            if (!_upperLimbRuntime.TrySolveBilateralWristTargets(
                    leftRequest, rightRequest, romProfile, ikOptions,
                    out UpperLimbRuntimeBilateralIkSolution pair,
                    out SeatedHandSide failedSide, out string rejectionReason))
            {
                leftResult = pair.left.ToLegacyResult();
                rightResult = pair.right.ToLegacyResult();
                RejectInput(failedSide, rejectionReason);
                return false;
            }

            leftResult = pair.left.ToLegacyResult();
            rightResult = pair.right.ToLegacyResult();

            EndInputFrameStream(SeatedHandSide.Left,
                "A bilateral wrist-target command replaced the left source-frame stream.");
            EndInputFrameStream(SeatedHandSide.Right,
                "A bilateral wrist-target command replaced the right source-frame stream.");
            bool leftAssistanceChanged = StoreWristTarget(SeatedHandSide.Left, leftTargetReferenceM,
                leftTargetReferenceRotation.normalized, leftTargetBodyM,
                leftTargetBodyRotation, leftResult);
            bool rightAssistanceChanged = StoreWristTarget(SeatedHandSide.Right, rightTargetReferenceM,
                rightTargetReferenceRotation.normalized, rightTargetBodyM,
                rightTargetBodyRotation, rightResult);
            if (leftAssistanceChanged) EmitAssistanceChanged(SeatedHandSide.Left);
            if (rightAssistanceChanged) EmitAssistanceChanged(SeatedHandSide.Right);
            RecoverInputIfNeeded(SeatedHandSide.Left);
            RecoverInputIfNeeded(SeatedHandSide.Right);
            return true;
        }

        bool TryResolveWristTarget(
            SeatedHandSide side, Vector3 targetReferenceM,
            Quaternion targetReferenceRotation, out Vector3 targetCurrentBodyM,
            out Quaternion targetCurrentBodyRotation, out UpperLimbIkResult result)
        {
            result = default;
            if (!TryPrepareWristTarget(side, targetReferenceM, targetReferenceRotation,
                    out targetCurrentBodyM, out targetCurrentBodyRotation,
                    out UpperLimbRuntimeIkRequest request))
                return false;
            return TrySolveSharedWristTarget(side, request, out result);
        }

        bool TryPrepareWristTarget(
            SeatedHandSide side, Vector3 targetReferenceM,
            Quaternion targetReferenceRotation, out Vector3 targetCurrentBodyM,
            out Quaternion targetCurrentBodyRotation, out UpperLimbRuntimeIkRequest request)
        {
            targetCurrentBodyM = default;
            targetCurrentBodyRotation = Quaternion.identity;
            request = default;
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
            {
                RejectInput(side, "Wrist target requires an explicit left or right side.");
                return false;
            }
            if (!IsFinite(targetReferenceM) || !targetReferenceRotation.IsFinite())
            {
                RejectInput(side, "Wrist target position and rotation must be finite, with a nonzero quaternion.");
                return false;
            }
            if (!IsReady)
            {
                RejectInput(side, "Upper-limb controller, rig, or collision guard is not ready to accept wrist targets.");
                return false;
            }
            if (!bodyController.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry))
            {
                RejectInput(side, "The selected side has no valid upper-limb rig geometry.");
                return false;
            }
            UpperLimbTargetReferenceFrame referenceFrame = GetTargetReferenceFrame();
            if (!referenceFrame.IsFinite)
            {
                RejectInput(side, "The selected trunk target-reference frame is invalid.");
                return false;
            }
            Vector3 targetWorld = referenceFrame.ToWorldPosition(targetReferenceM);
            Quaternion targetWorldRotation = referenceFrame.ToWorldRotation(
                targetReferenceRotation.normalized);
            targetCurrentBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, targetWorld);
            targetCurrentBodyRotation = UpperLimbCoordinateFrames.WorldToBodyRotation(
                bodySpace, targetWorldRotation);
            UpperLimbJointAngles initial = side == SeatedHandSide.Left
                ? _leftCurrent : _rightCurrent;
            request = new UpperLimbRuntimeIkRequest
            {
                geometry = geometry,
                currentJointAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(initial),
                wristTargetBodyM = targetCurrentBodyM,
                wristTargetRotationBody = targetCurrentBodyRotation
            };
            return true;
        }

        bool TrySolveSharedWristTarget(
            SeatedHandSide side, UpperLimbRuntimeIkRequest request,
            out UpperLimbIkResult result)
        {
            if (!_upperLimbRuntime.TrySolveWristTarget(request, romProfile, ikOptions,
                    out UpperLimbRuntimeIkSolution solution, out string rejectionReason))
            {
                result = solution.ToLegacyResult();
                RejectInput(side, rejectionReason);
                return false;
            }
            result = solution.ToLegacyResult();
            return true;
        }

        bool StoreWristTarget(
            SeatedHandSide side, Vector3 targetReferenceM,
            Quaternion targetReferenceRotation, Vector3 targetCurrentBodyM,
            Quaternion targetCurrentBodyRotation, UpperLimbIkResult result,
            bool preserveWristPrediction = false)
        {
            ClearWristInputMetadata(side, !preserveWristPrediction);
            UpperLimbJointAngles accepted = romProfile.Clamp(result.jointAngles, out _);
            UpperLimbJointLimitMask limitMask = romProfile.GetLimitMask(result.jointAngles) |
                romProfile.GetActiveLimitMask(accepted);
            if (side == SeatedHandSide.Left)
            {
                leftTarget = accepted;
                _leftLimitMask = limitMask;
                _leftReady = true;
                _leftHasIkTarget = true;
                _leftIkReferenceTarget = targetReferenceM;
                _leftIkReferenceRotation = targetReferenceRotation;
                _leftIkTarget = targetCurrentBodyM;
                _leftReachableIkTarget = result.reachableWristBodyM;
                _leftIkResult = result;
                _leftIkRotation = targetCurrentBodyRotation;
                _leftIkStatus = result.status;
                return StoreJointInputMetadata(side, accepted, default, string.Empty);
            }

            rightTarget = accepted;
            _rightLimitMask = limitMask;
            _rightReady = true;
            _rightHasIkTarget = true;
            _rightIkReferenceTarget = targetReferenceM;
            _rightIkReferenceRotation = targetReferenceRotation;
            _rightIkTarget = targetCurrentBodyM;
            _rightReachableIkTarget = result.reachableWristBodyM;
            _rightIkResult = result;
            _rightIkRotation = targetCurrentBodyRotation;
            _rightIkStatus = result.status;
            return StoreJointInputMetadata(side, accepted, default, string.Empty);
        }

        public bool TryReachSpatialTarget(SeatedHandSide side, out UpperLimbIkResult result)
        {
            result = default;
            Transform target = side == SeatedHandSide.Left ? leftSpatialTarget :
                side == SeatedHandSide.Right ? rightSpatialTarget : null;
            if (!target || !bodySpace)
            {
                RejectInput(side, "No spatial target is configured for this side.");
                return false;
            }
            UpperLimbTargetReferenceFrame referenceFrame = GetTargetReferenceFrame();
            if (!referenceFrame.IsFinite)
            {
                RejectInput(side, "The selected trunk target-reference frame is invalid.");
                return false;
            }
            Vector3 targetBody = referenceFrame.ToReferencePosition(target.position);
            Transform wrist = side == SeatedHandSide.Left ? bodyController.leftWrist :
                side == SeatedHandSide.Right ? bodyController.rightWrist : null;
            if (!wrist)
            {
                RejectInput(side, "The selected side has no bound wrist transform.");
                return false;
            }
            Quaternion targetRotationBody = referenceFrame.ToReferenceRotation(wrist.rotation);
            return TrySetWristTarget(side, targetBody, targetRotationBody, out result);
        }

        /// <summary>
        /// Repositions the demo's non-grasp target markers from the bound rig's
        /// current seated geometry. This keeps editor-built markers aligned after
        /// ApplyPose recalibrates the avatar at runtime.
        /// </summary>
        public bool RefreshSpatialTargets()
        {
            bool left = RefreshSpatialTarget(SeatedHandSide.Left, leftSpatialTarget, leftSpatialGoalPose);
            bool right = RefreshSpatialTarget(SeatedHandSide.Right, rightSpatialTarget, rightSpatialGoalPose);
            return left && right;
        }

        bool RefreshSpatialTarget(SeatedHandSide side, Transform target, UpperLimbJointAngles goal)
        {
            if (!target || !bodyController || !bodySpace ||
                !bodyController.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry) ||
                !UpperLimbKinematics.TryForward(geometry, goal, romProfile,
                    out UpperLimbKinematicPose pose, out _))
                return false;
            UpperLimbTargetReferenceFrame referenceFrame = GetTargetReferenceFrame();
            if (!referenceFrame.IsFinite)
                return false;
            target.position = referenceFrame.ToWorldPosition(pose.wristPositionBodyM);
            target.rotation = referenceFrame.ToWorldRotation(pose.wristRotationBody);
            return true;
        }

        /// <summary>
        /// Sets the existing 20 normalized hand channels without writing a hand
        /// transform. The next Host/Router tick remains their sole production writer.
        /// </summary>
        // The operator establishes each joint's initial posture. Further voluntary
        // flexion has a fixed input gain. Neither the prop nor contact is sampled.
        internal SeatedHandSide? RelativeGripSide;
        readonly float[] _gripStart = new float[20];

        internal static float DeskFlexion(float x, float start)
        {
            float extra = Mathf.Clamp((x - start) * 2f, 0f, 0.1f);
            return x + Mathf.Min(extra, 0.75f * (1f - x));
        }

        public bool TrySetHandControls(SeatedHandSide side, float[] controls20)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
            {
                RejectInput(side, "Hand input requires an explicit left or right side.");
                return false;
            }
            if (!IsValidControls(controls20))
            {
                RejectInput(side, "Hand input requires 20 finite values in the normalized 0..1 range.");
                return false;
            }
            // This buffer stays private. Snapshots and input admission make
            // their own copies, so successive writes cannot alter history.
            var copy = side == SeatedHandSide.Left ? leftControls20 : rightControls20;
            if (copy == null || copy.Length != 20) copy = new float[20];
            if (!ReferenceEquals(controls20, copy)) Array.Copy(controls20, copy, 20);
            if (RelativeGripSide == side)
                for (int i = 0; i < copy.Length; i++)
                    if (copy[i] == 0f || _gripStart[i] == 0f) _gripStart[i] = copy[i];
            if (side == SeatedHandSide.Left) leftControls20 = copy;
            else rightControls20 = copy;
            RecoverInputIfNeeded(side);
            return true;
        }

        public float GetHandControlValue(SeatedHandSide side, int channel)
        {
            if (channel < 0 || channel >= 20)
                throw new ArgumentOutOfRangeException(nameof(channel));
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                throw new ArgumentOutOfRangeException(nameof(side));
            float[] controls = side == SeatedHandSide.Left ? leftControls20 : rightControls20;
            return controls != null && controls.Length == 20 ? controls[channel] : 0f;
        }

        public bool TrySetHandControl(SeatedHandSide side, int channel, float value)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
            {
                RejectInput(side, "Hand channel requires an explicit left or right side.");
                return false;
            }
            if (channel < 0 || channel >= 20 ||
                float.IsNaN(value) || float.IsInfinity(value) || value < 0f || value > 1f)
            {
                RejectInput(side, "Hand channel requires an index in 0..19 and a finite normalized value.");
                return false;
            }
            EnsureHandControlArrays();
            float[] controls = side == SeatedHandSide.Left ? leftControls20 : rightControls20;
            controls[channel] = value;
            return TrySetHandControls(side, controls);
        }

        public bool PauseMotion()
        {
            if (_motionPaused) return true;
            _motionPaused = true;
            _upperLimbRuntime.ResetBilateralMotionDynamics();
            EmitControlEvent(UpperLimbControlEventKind.MotionPaused, SeatedHandSide.Unspecified,
                true, "Motion held at the current bilateral joint outputs.");
            return true;
        }

        public bool ResumeMotion()
        {
            if (!_motionPaused) return true;
            _motionPaused = false;
            EmitControlEvent(UpperLimbControlEventKind.MotionResumed, SeatedHandSide.Unspecified,
                true, "Motion resumed under configured speed and acceleration limits.");
            return true;
        }

        /// <summary>Stops the current trajectory at the present pose and drops both pending targets.</summary>
        public void CancelMotion()
        {
            EndInputFrameStream(SeatedHandSide.Left, "Motion cancellation ended the left source-frame stream.");
            EndInputFrameStream(SeatedHandSide.Right, "Motion cancellation ended the right source-frame stream.");
            ClearWristInputMetadata(SeatedHandSide.Left);
            ClearWristInputMetadata(SeatedHandSide.Right);
            leftTarget = _leftCurrent;
            rightTarget = _rightCurrent;
            bool leftAssistanceChanged = StoreJointInputMetadata(
                SeatedHandSide.Left, _leftCurrent, default, string.Empty);
            bool rightAssistanceChanged = StoreJointInputMetadata(
                SeatedHandSide.Right, _rightCurrent, default, string.Empty);
            _upperLimbRuntime.ResetBilateralMotionDynamics();
            _leftHasIkTarget = _rightHasIkTarget = false;
            _leftIkResult = _rightIkResult = default;
            _leftReady = _rightReady = true;
            if (leftAssistanceChanged) EmitAssistanceChanged(SeatedHandSide.Left);
            if (rightAssistanceChanged) EmitAssistanceChanged(SeatedHandSide.Right);
            EmitControlEvent(UpperLimbControlEventKind.MotionCancelled, SeatedHandSide.Unspecified,
                true, "Pending bilateral trajectories were cancelled; the current pose is held.");
        }

        /// <summary>Requests a smooth return to the calibrated neutral joint pose.</summary>
        public bool RecoverToNeutral()
        {
            ResumeMotion();
            UpperLimbJointAngles leftNeutral = UpperLimbJointAngles.Neutral;
            UpperLimbJointAngles rightNeutral = UpperLimbJointAngles.Neutral;
            if (bodyController && bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry))
                leftNeutral.elbowFlexionDeg = leftGeometry.restElbowFlexionDeg;
            if (bodyController && bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry))
                rightNeutral.elbowFlexionDeg = rightGeometry.restElbowFlexionDeg;
            bool accepted = TrySetBilateralJointAngles(
                leftNeutral, rightNeutral, out _, out _);
            if (accepted)
                EmitControlEvent(UpperLimbControlEventKind.SafeRecoveryRequested, SeatedHandSide.Unspecified,
                    true, "Safe recovery trajectory to the calibrated neutral joint pose was requested.");
            return accepted;
        }

        /// <summary>Resets both arm targets and hand controls to the neutral open-hand pose.</summary>
        public bool ResetToNeutral()
        {
            if (!RecoverToNeutral()) return false;
            float[] neutral = CreateNeutralHandControls20();
            TrySetHandControls(SeatedHandSide.Left, neutral);
            TrySetHandControls(SeatedHandSide.Right, neutral);
            EmitControlEvent(UpperLimbControlEventKind.PoseReset, SeatedHandSide.Unspecified,
                true, "Bilateral arm targets and normalized hand controls were reset.");
            return true;
        }

        public UpperLimbPoseSnapshot CapturePoseSnapshot()
        {
            EnsureHandControlArrays();
            return new UpperLimbPoseSnapshot
            {
                elbowFlexionConventionVersion = 1,
                savedAtUtc = DateTime.UtcNow.ToString("o"),
                leftTarget = _leftCurrent,
                rightTarget = _rightCurrent,
                leftHandControls20 = (float[])leftControls20.Clone(),
                rightHandControls20 = (float[])rightControls20.Clone(),
                trunkMode = trunkMode
            };
        }

        /// <summary>Validates the full snapshot before changing any target or hand channel.</summary>
        public bool TryRestorePoseSnapshot(UpperLimbPoseSnapshot snapshot, out string error)
        {
            error = string.Empty;
            if (!IsReady)
            {
                error = "Upper-limb controller is not ready.";
                return false;
            }
            if (snapshot == null || (snapshot.schemaVersion != 1 && snapshot.schemaVersion != 2) ||
                snapshot.elbowFlexionConventionVersion < 0 || snapshot.elbowFlexionConventionVersion > 1 ||
                (snapshot.schemaVersion == 1 &&
                 (HasClavicleInput(snapshot.leftTarget) || HasClavicleInput(snapshot.rightTarget))) ||
                !snapshot.leftTarget.IsFinite || !snapshot.rightTarget.IsFinite ||
                !IsValidControls(snapshot.leftHandControls20) ||
                !IsValidControls(snapshot.rightHandControls20) ||
                !Enum.IsDefined(typeof(UpperLimbTrunkMode), snapshot.trunkMode))
            {
                error = "Pose snapshot schema or values are invalid; no state was changed.";
                return false;
            }

            if ((HasClavicleInput(snapshot.leftTarget) && !SupportsClavicleArticulation(SeatedHandSide.Left)) ||
                (HasClavicleInput(snapshot.rightTarget) && !SupportsClavicleArticulation(SeatedHandSide.Right)))
            {
                error = "Pose snapshot requests clavicle motion that is unsupported by the bound avatar; no state was changed.";
                return false;
            }

            EndInputFrameStream(SeatedHandSide.Left, "A saved pose replaced the left source-frame stream.");
            EndInputFrameStream(SeatedHandSide.Right, "A saved pose replaced the right source-frame stream.");
            UpperLimbJointAngles savedLeft = snapshot.leftTarget;
            UpperLimbJointAngles savedRight = snapshot.rightTarget;
            if (snapshot.elbowFlexionConventionVersion == 0)
            {
                if (!bodyController.TryGetUpperLimbGeometry(
                        SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry) ||
                    !bodyController.TryGetUpperLimbGeometry(
                        SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry))
                {
                    error = "Legacy pose snapshot could not resolve calibrated elbow references; no state was changed.";
                    return false;
                }
                savedLeft.elbowFlexionDeg += leftGeometry.restElbowFlexionDeg;
                savedRight.elbowFlexionDeg += rightGeometry.restElbowFlexionDeg;
                if (!savedLeft.IsFinite || !savedRight.IsFinite)
                {
                    error = "Legacy pose snapshot elbow conversion produced a non-finite target; no state was changed.";
                    return false;
                }
            }

            UpperLimbJointAngles left = romProfile.Clamp(savedLeft, out _);
            UpperLimbJointAngles right = romProfile.Clamp(savedRight, out _);
            leftTarget = left;
            rightTarget = right;
            bool leftAssistanceChanged = StoreJointInputMetadata(
                SeatedHandSide.Left, left, default, string.Empty);
            bool rightAssistanceChanged = StoreJointInputMetadata(
                SeatedHandSide.Right, right, default, string.Empty);
            _leftLimitMask = romProfile.GetLimitMask(savedLeft);
            _rightLimitMask = romProfile.GetLimitMask(savedRight);
            _leftReady = _rightReady = true;
            _leftHasIkTarget = _rightHasIkTarget = false;
            _leftIkResult = _rightIkResult = default;
            leftControls20 = (float[])snapshot.leftHandControls20.Clone();
            rightControls20 = (float[])snapshot.rightHandControls20.Clone();
            SetTrunkMode(snapshot.trunkMode);
            ResumeMotion();
            if (leftAssistanceChanged) EmitAssistanceChanged(SeatedHandSide.Left);
            if (rightAssistanceChanged) EmitAssistanceChanged(SeatedHandSide.Right);
            EmitControlEvent(UpperLimbControlEventKind.PoseRestored, SeatedHandSide.Unspecified,
                true, "Saved bilateral pose and hand channels were restored through the normal motion limiter.");
            return true;
        }

        public bool SetTrunkMode(UpperLimbTrunkMode mode)
        {
            if (!Enum.IsDefined(typeof(UpperLimbTrunkMode), mode))
                return false;
            if (trunkMode == mode) return true;

            UpperLimbTargetReferenceFrame previousReference = GetTargetReferenceFrame();
            Vector3 leftWorldTarget = _leftHasIkTarget && previousReference.IsFinite
                ? previousReference.ToWorldPosition(_leftIkReferenceTarget) : Vector3.zero;
            Quaternion leftWorldRotation = _leftHasIkTarget && previousReference.IsFinite
                ? previousReference.ToWorldRotation(_leftIkReferenceRotation) : Quaternion.identity;
            Vector3 rightWorldTarget = _rightHasIkTarget && previousReference.IsFinite
                ? previousReference.ToWorldPosition(_rightIkReferenceTarget) : Vector3.zero;
            Quaternion rightWorldRotation = _rightHasIkTarget && previousReference.IsFinite
                ? previousReference.ToWorldRotation(_rightIkReferenceRotation) : Quaternion.identity;

            trunkMode = mode;
            UpperLimbTargetReferenceFrame nextReference = GetTargetReferenceFrame();
            if (_leftHasIkTarget && nextReference.IsFinite)
            {
                _leftIkReferenceTarget = nextReference.ToReferencePosition(leftWorldTarget);
                _leftIkReferenceRotation = nextReference.ToReferenceRotation(leftWorldRotation);
                RefreshActiveIkTarget(SeatedHandSide.Left);
            }
            if (_rightHasIkTarget && nextReference.IsFinite)
            {
                _rightIkReferenceTarget = nextReference.ToReferencePosition(rightWorldTarget);
                _rightIkReferenceRotation = nextReference.ToReferenceRotation(rightWorldRotation);
                RefreshActiveIkTarget(SeatedHandSide.Right);
            }
            EmitControlEvent(UpperLimbControlEventKind.TrunkModeChanged, SeatedHandSide.Unspecified,
                true, "Trunk target-reference mode changed; torso bones remain outside this controller's write scope.");
            return true;
        }

        public bool TrySetInputProvenance(UpperLimbInputProvenance provenance)
        {
            if (provenance != UpperLimbInputProvenance.Preset &&
                provenance != UpperLimbInputProvenance.Simulated &&
                provenance != UpperLimbInputProvenance.Replay)
            {
                RejectInput(SeatedHandSide.Unspecified,
                    "The software adapter accepts PRESET, SIMULATED, or REPLAY provenance only.");
                return false;
            }
            if (inputProvenance == provenance)
            {
                RecoverInputIfNeeded(SeatedHandSide.Unspecified);
                return true;
            }
            UpperLimbInputProvenance previous = inputProvenance;
            EndInputFrameStream(SeatedHandSide.Left,
                "The control provenance changed and ended the left source-frame stream.");
            EndInputFrameStream(SeatedHandSide.Right,
                "The control provenance changed and ended the right source-frame stream.");
            bool leftAssistanceChanged = _leftHasAssistance;
            bool rightAssistanceChanged = _rightHasAssistance;
            if (leftAssistanceChanged)
            {
                leftTarget = _leftUserInputTarget;
                _leftLimitMask = romProfile.GetActiveLimitMask(leftTarget);
            }
            if (rightAssistanceChanged)
            {
                rightTarget = _rightUserInputTarget;
                _rightLimitMask = romProfile.GetActiveLimitMask(rightTarget);
            }
            StoreJointInputMetadata(SeatedHandSide.Left, _leftUserInputTarget, default, string.Empty);
            StoreJointInputMetadata(SeatedHandSide.Right, _rightUserInputTarget, default, string.Empty);
            ReleaseGrant();
            inputProvenance = provenance;
            ClearReplayMetadata(SeatedHandSide.Left);
            ClearReplayMetadata(SeatedHandSide.Right);
            TryAcquireGrant();
            if (leftAssistanceChanged) EmitAssistanceChanged(SeatedHandSide.Left);
            if (rightAssistanceChanged) EmitAssistanceChanged(SeatedHandSide.Right);
            EmitControlEvent(UpperLimbControlEventKind.ProvenanceChanged, SeatedHandSide.Unspecified,
                _grant != null, "Input provenance changed from " + previous + " to " + provenance + ".", previous);
            if (_grant != null)
                RecoverInputIfNeeded(SeatedHandSide.Unspecified);
            return _grant != null;
        }

        /// <summary>Records the provenance carried by a replay file without claiming it is live input.</summary>
        public bool TrySetReplayMetadata(
            UpperLimbInputProvenance originalProvenance, string originalSourceId) =>
            TrySetReplayMetadata(SeatedHandSide.Unspecified, true,
                originalProvenance, originalSourceId, false, 0f);

        /// <summary>Records per-side original source and optional confidence for a replay sample.</summary>
        public bool TrySetReplayMetadata(
            SeatedHandSide side, bool hasOriginalInputMetadata,
            UpperLimbInputProvenance originalProvenance, string originalSourceId,
            bool hasConfidence, float confidence)
        {
            bool sideIsValid = side == SeatedHandSide.Left || side == SeatedHandSide.Right ||
                               side == SeatedHandSide.Unspecified;
            bool originalMetadataIsValid = hasOriginalInputMetadata
                ? originalProvenance != UpperLimbInputProvenance.Unknown &&
                  Enum.IsDefined(typeof(UpperLimbInputProvenance), originalProvenance) &&
                  !string.IsNullOrWhiteSpace(originalSourceId)
                : originalProvenance == UpperLimbInputProvenance.Unknown &&
                  string.IsNullOrWhiteSpace(originalSourceId);
            bool confidenceIsValid = !hasConfidence ||
                (!float.IsNaN(confidence) && !float.IsInfinity(confidence) &&
                 confidence >= 0f && confidence <= 1f);
            if (inputProvenance != UpperLimbInputProvenance.Replay ||
                !sideIsValid || !originalMetadataIsValid || !confidenceIsValid)
            {
                RejectInput(SeatedHandSide.Unspecified,
                    "Replay metadata requires REPLAY transport and valid per-side provenance/confidence fields.");
                return false;
            }
            if (side == SeatedHandSide.Unspecified || side == SeatedHandSide.Left)
                SetReplayMetadata(SeatedHandSide.Left, hasOriginalInputMetadata,
                    originalProvenance, originalSourceId, hasConfidence, confidence);
            if (side == SeatedHandSide.Unspecified || side == SeatedHandSide.Right)
                SetReplayMetadata(SeatedHandSide.Right, hasOriginalInputMetadata,
                    originalProvenance, originalSourceId, hasConfidence, confidence);
            RecoverInputIfNeeded(SeatedHandSide.Unspecified);
            return true;
        }

        public bool ResetReplayMetadata()
        {
            if (inputProvenance != UpperLimbInputProvenance.Replay)
            {
                RejectInput(SeatedHandSide.Unspecified,
                    "Replay metadata can only be reset while REPLAY transport is active.");
                return false;
            }
            ClearReplayMetadata(SeatedHandSide.Left);
            ClearReplayMetadata(SeatedHandSide.Right);
            RecoverInputIfNeeded(SeatedHandSide.Unspecified);
            return true;
        }

        void SetReplayMetadata(
            SeatedHandSide side, bool hasOriginalInputMetadata,
            UpperLimbInputProvenance originalProvenance, string originalSourceId,
            bool hasConfidence, float confidence)
        {
            if (side == SeatedHandSide.Left)
            {
                _leftReplayHasOriginalInputMetadata = hasOriginalInputMetadata;
                _leftReplayOriginalProvenance = hasOriginalInputMetadata
                    ? originalProvenance : UpperLimbInputProvenance.Unknown;
                _leftReplayOriginalSourceId = hasOriginalInputMetadata
                    ? originalSourceId.Trim() : string.Empty;
                _leftReplayHasConfidence = hasConfidence;
                _leftReplayConfidence = hasConfidence ? confidence : 0f;
                return;
            }

            _rightReplayHasOriginalInputMetadata = hasOriginalInputMetadata;
            _rightReplayOriginalProvenance = hasOriginalInputMetadata
                ? originalProvenance : UpperLimbInputProvenance.Unknown;
            _rightReplayOriginalSourceId = hasOriginalInputMetadata
                ? originalSourceId.Trim() : string.Empty;
            _rightReplayHasConfidence = hasConfidence;
            _rightReplayConfidence = hasConfidence ? confidence : 0f;
        }

        void ClearReplayMetadata(SeatedHandSide side) =>
            SetReplayMetadata(side, false, UpperLimbInputProvenance.Unknown,
                string.Empty, false, 0f);

        /// <summary>Returns this side's latest versioned output/provenance record.</summary>
        public bool TryGetMotionFrame(SeatedHandSide side, out UpperLimbMotionFrame frame)
        {
            frame = default;
            if (side == SeatedHandSide.Left && _leftFrame.schemaVersion > 0)
            {
                frame = _leftFrame;
                return true;
            }
            if (side == SeatedHandSide.Right && _rightFrame.schemaVersion > 0)
            {
                frame = _rightFrame;
                return true;
            }
            return false;
        }

        bool ResolveReferences()
        {
            if (!bodyController) bodyController = GetComponent<FullBodyPoseController>();
            if (!handHost) handHost = GetComponent<VirtualHandHost>();
            if (!bodySpace && bodyController) bodySpace = bodyController.bodySpace;
            if (!trackingOrigin && handHost) trackingOrigin = handHost.transform;
            return bodyController && handHost && bodySpace && trackingOrigin;
        }

        internal UpperLimbTargetReferenceFrame GetTargetReferenceFrame()
        {
            if (trunkMode == UpperLimbTrunkMode.FixedReference && _hasTrunkReferenceFrame)
                return _trunkReferenceFrame;
            return UpperLimbTargetReferenceFrame.FromTransform(bodySpace);
        }

        void UpdatePredictedWristTarget(SeatedHandSide side, double nowSeconds)
        {
            bool isLeft = side == SeatedHandSide.Left;
            bool hasWristInput = isLeft ? _leftHasWristInputMetadata : _rightHasWristInputMetadata;
            UpperLimbInputProvenance inputProvenance = isLeft
                ? _leftWristInputProvenance : _rightWristInputProvenance;
            UpperLimbWristPosePrediction previous = isLeft
                ? _leftWristPosePrediction : _rightWristPosePrediction;
            bool sourceCanBePredicted = inputProvenance == UpperLimbInputProvenance.SensorMeasured ||
                inputProvenance == UpperLimbInputProvenance.DeviceEstimate;

            if (enableWristPosePrediction && hasWristInput && sourceCanBePredicted &&
                _upperLimbRuntime.WristPosePredictor.TryPredict(side, nowSeconds,
                    wristPosePredictionOptions, out UpperLimbWristPosePrediction prediction))
            {
                if (isLeft)
                {
                    _leftIkReferenceTarget = prediction.positionReferenceM;
                    _leftIkReferenceRotation = prediction.rotationReference;
                    _leftWristPosePrediction = prediction;
                }
                else
                {
                    _rightIkReferenceTarget = prediction.positionReferenceM;
                    _rightIkReferenceRotation = prediction.rotationReference;
                    _rightWristPosePrediction = prediction;
                }
                return;
            }

            if (previous.isValid && _upperLimbRuntime.WristPosePredictor.TryGetLatest(
                    side, out Vector3 latestPosition, out Quaternion latestRotation))
            {
                if (isLeft)
                {
                    _leftIkReferenceTarget = latestPosition;
                    _leftIkReferenceRotation = latestRotation;
                }
                else
                {
                    _rightIkReferenceTarget = latestPosition;
                    _rightIkReferenceRotation = latestRotation;
                }
            }
            if (isLeft) _leftWristPosePrediction = default;
            else _rightWristPosePrediction = default;
        }

        bool RefreshActiveIkTarget(SeatedHandSide side)
        {
            bool isLeft = side == SeatedHandSide.Left;
            bool isActive = isLeft ? _leftHasIkTarget : _rightHasIkTarget;
            if (!isActive || !bodyController || !bodySpace)
                return true;
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right ||
                !bodyController.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry))
            {
                RejectInput(side, "The active wrist target lost its arm geometry.");
                return false;
            }

            UpperLimbTargetReferenceFrame referenceFrame = GetTargetReferenceFrame();
            if (!referenceFrame.IsFinite)
            {
                RejectInput(side, "The active wrist target has an invalid reference frame.");
                return false;
            }
            Vector3 referenceTarget = isLeft ? _leftIkReferenceTarget : _rightIkReferenceTarget;
            Quaternion referenceRotation = isLeft ? _leftIkReferenceRotation : _rightIkReferenceRotation;
            Vector3 targetWorld = referenceFrame.ToWorldPosition(referenceTarget);
            Quaternion targetWorldRotation = referenceFrame.ToWorldRotation(referenceRotation);
            Vector3 targetBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, targetWorld);
            Quaternion targetRotationBody = UpperLimbCoordinateFrames.WorldToBodyRotation(
                bodySpace, targetWorldRotation);
            Vector3 previousTarget = isLeft ? _leftIkTarget : _rightIkTarget;
            Quaternion previousRotation = isLeft ? _leftIkRotation : _rightIkRotation;
            bool frameUnchanged = Vector3.Distance(previousTarget, targetBody) < 0.00001f &&
                Quaternion.Angle(previousRotation, targetRotationBody) < 0.01f;
            if (frameUnchanged)
                return true;

            UpperLimbJointAngles current = isLeft ? _leftCurrent : _rightCurrent;
            UpperLimbRuntimeIkRequest request = new UpperLimbRuntimeIkRequest
            {
                geometry = geometry,
                currentJointAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(current),
                wristTargetBodyM = targetBody,
                wristTargetRotationBody = targetRotationBody
            };
            if (!TrySolveSharedWristTarget(side, request, out UpperLimbIkResult result))
                return false;

            if (isLeft)
            {
                leftTarget = result.jointAngles;
                bool assistanceChanged = StoreJointInputMetadata(
                    SeatedHandSide.Left, result.jointAngles, default, string.Empty);
                _leftIkTarget = targetBody;
                _leftIkRotation = targetRotationBody;
                _leftReachableIkTarget = result.reachableWristBodyM;
                _leftIkResult = result;
                _leftLimitMask = romProfile.GetActiveLimitMask(result.jointAngles);
                _leftIkStatus = result.status;
                if (assistanceChanged) EmitAssistanceChanged(SeatedHandSide.Left);
            }
            else
            {
                rightTarget = result.jointAngles;
                bool assistanceChanged = StoreJointInputMetadata(
                    SeatedHandSide.Right, result.jointAngles, default, string.Empty);
                _rightIkTarget = targetBody;
                _rightIkRotation = targetRotationBody;
                _rightReachableIkTarget = result.reachableWristBodyM;
                _rightIkResult = result;
                _rightLimitMask = romProfile.GetActiveLimitMask(result.jointAngles);
                _rightIkStatus = result.status;
                if (assistanceChanged) EmitAssistanceChanged(SeatedHandSide.Right);
            }
            return true;
        }

        bool EnsureGrant() => _grant != null || TryAcquireGrant();

        public bool TryGetManualGraspGrant(out AuthorizedHandInputGrant grant)
        {
            grant = _grant;
            return IsReady && grant != null && grant.Source == AuthorizedHandInputSource.Manual;
        }

        bool TryAcquireGrant()
        {
            if (!handHost || !handHost.isActiveAndEnabled || _grant != null)
                return _grant != null;
            if (inputProvenance != UpperLimbInputProvenance.Preset &&
                inputProvenance != UpperLimbInputProvenance.Simulated &&
                inputProvenance != UpperLimbInputProvenance.Replay)
            {
                RejectInput(SeatedHandSide.Unspecified,
                    "This adapter accepts PRESET, SIMULATED, or REPLAY only; sensor claims require a measured device source.");
                return false;
            }
            AuthorizedHandInputSource source = inputProvenance == UpperLimbInputProvenance.Replay
                ? AuthorizedHandInputSource.Replay : AuthorizedHandInputSource.Manual;
            if (!handHost.TryAuthorizeSoftwareInput(source, sourceId,
                    out AuthorizedHandInputGrant grant, out AuthorizedHandInputDecision decision))
            {
                RejectInput(SeatedHandSide.Unspecified, decision.Detail);
                return false;
            }
            _grant = grant;
            _leftEpoch++;
            _rightEpoch++;
            _leftRevision = _rightRevision = 0;
            _leftTimestamp = _rightTimestamp = 0d;
            EmitControlEvent(UpperLimbControlEventKind.ControlGrantAcquired,
                SeatedHandSide.Unspecified, true, "Authorized software input grant acquired.");
            return true;
        }

        void ReleaseGrant()
        {
            if (_grant == null)
                return;
            AuthorizedHandInputGrant previousGrant = _grant;
            if (handHost)
            {
                handHost.EndAuthorizedInput(previousGrant, SeatedHandSide.Left);
                handHost.EndAuthorizedInput(previousGrant, SeatedHandSide.Right);
                handHost.RevokeAuthorizedInput(previousGrant);
            }
            _grant = null;
            _leftAdmission = _rightAdmission = false;
            EmitControlEvent(UpperLimbControlEventKind.ControlGrantLost,
                SeatedHandSide.Unspecified, true, "Authorized software input grant released.");
        }

        void ApplySide(SeatedHandSide side, UpperLimbJointAngles current,
                       ref long revision, ref double lastTimestamp,
                       ref bool handAdmission, out UpperLimbMotionFrame frame)
        {
            frame = default;
            if (!bodyController.TryGetUpperLimbGeometry(
                    side, out UpperLimbArmGeometry geometry) ||
                !UpperLimbKinematics.TryForward(
                    geometry, current, romProfile, out UpperLimbKinematicPose pose,
                    out bool limited))
            {
                RejectInput(side, side + " arm geometry or joint state is invalid.");
                return;
            }
            UpperLimbCollisionEvaluation collision = EvaluateCollision(side, pose);

            Transform upperBone = side == SeatedHandSide.Left
                ? bodyController.leftUpperArm : bodyController.rightUpperArm;
            Transform elbowBone = side == SeatedHandSide.Left
                ? bodyController.leftElbow : bodyController.rightElbow;
            Transform wristBone = side == SeatedHandSide.Left
                ? bodyController.leftWrist : bodyController.rightWrist;
            Transform handRoot = side == SeatedHandSide.Left ? _leftHandRoot : _rightHandRoot;
            if (!upperBone || !elbowBone || !wristBone)
            {
                RejectInput(side, side + " rig lost its bound upper-arm, elbow, or wrist transform.");
                handAdmission = false;
                return;
            }
            if (!handRoot) handRoot = wristBone;

            Vector3 worldWrist = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, pose.wristPositionBodyM);
            Quaternion worldRotation = UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace, pose.wristRotationBody);
            Vector3 inputPosition = trackingOrigin.InverseTransformPoint(worldWrist);
            Quaternion inputRotation = Quaternion.Inverse(trackingOrigin.rotation) * worldRotation;
            float[] controls = side == SeatedHandSide.Left ? leftControls20 : rightControls20;
            if (!IsValidControls(controls))
            {
                RejectInput(side, side + " hand controls must remain 20 finite normalized values.");
                handAdmission = false;
                return;
            }

            double timestamp = Time.realtimeSinceStartupAsDouble;
            if (timestamp <= lastTimestamp)
                timestamp = lastTimestamp + 0.000001d;
            lastTimestamp = timestamp;
            revision++;
            long epoch = side == SeatedHandSide.Left ? _leftEpoch : _rightEpoch;
            bool hasInputState = _upperLimbRuntime.TryGetInputStreamState(
                side, out UpperLimbInputStreamSnapshot inputState);
            bool hasSourceInputFrame = hasInputState &&
                (inputState.streamActive || inputState.stale);
            UpperLimbJointInputFrame sourceInputFrame = hasSourceInputFrame
                ? inputState.lastFrame : default;
            bool hasWristInputMetadata = !hasSourceInputFrame &&
                (side == SeatedHandSide.Left ? _leftHasWristInputMetadata : _rightHasWristInputMetadata);
            UpperLimbInputProvenance wristInputProvenance = side == SeatedHandSide.Left
                ? _leftWristInputProvenance : _rightWristInputProvenance;
            string wristInputSourceId = side == SeatedHandSide.Left
                ? _leftWristInputSourceId : _rightWristInputSourceId;
            double wristInputArrivalS = side == SeatedHandSide.Left
                ? _leftWristInputArrivalS : _rightWristInputArrivalS;
            UpperLimbInputProvenance laneProvenance = hasSourceInputFrame
                ? sourceInputFrame.provenance
                : hasWristInputMetadata ? UpperLimbInputProvenance.KinematicInference : inputProvenance;
            string laneSourceId = hasSourceInputFrame
                ? sourceInputFrame.sourceId.Trim()
                : hasWristInputMetadata ? WristIkInferenceSourceId : sourceId.Trim();
            double wristInputAgeS = hasWristInputMetadata
                ? Math.Max(0d, timestamp - wristInputArrivalS) : 0d;
            bool hasFreshWristInput = hasWristInputMetadata &&
                wristInputProvenance != UpperLimbInputProvenance.KinematicInference &&
                wristInputAgeS <= MaximumWristInputAgeS;
            string handGrantSourceId = sourceId.Trim();
            AuthorizedHandInputSource source = inputProvenance == UpperLimbInputProvenance.Replay
                ? AuthorizedHandInputSource.Replay : AuthorizedHandInputSource.Manual;
            // Desk flexion response is input-only. Keep the operator's raw channels
            // for editing and replay, and submit the mapped angles to the normal guards.
            if (RelativeGripSide == side && source == AuthorizedHandInputSource.Manual && !hasSourceInputFrame)
            {
                controls = (float[])controls.Clone();
                for (int i = 0; i < controls.Length; i++)
                    if (i % 4 != 3 && _gripStart[i] > 0f) controls[i] = DeskFlexion(controls[i], _gripStart[i]);
            }
            var input = new AuthorizedHandInputFrame(
                side, source, handGrantSourceId, epoch, revision, timestamp,
                controls, true, inputPosition, inputRotation);
            handAdmission = handHost.TrySubmitAuthorizedInput(
                _grant, input, out AuthorizedHandInputDecision decision);
            if (!handAdmission)
            {
                RejectInput(side, decision.Detail);
                return;
            }

            if (!bodyController.TryApplyUpperLimbJointAngles(
                    side, current, romProfile, out pose, out limited))
            {
                handAdmission = false;
                RejectInput(side, side + " arm rig could not accept the admitted state.");
                return;
            }
            handHost.inputRouter.ConfirmArticulatedPinchWrist(_grant, side, epoch, revision);
            _lastAdmissionError = string.Empty;
            RecoverInputIfNeeded(side);

            Vector3 shoulderWorld = upperBone.position;
            Vector3 elbowWorld = elbowBone.position;
            Vector3 solvedWristWorld = wristBone.position;
            Vector3 handWorld = handRoot.position;
            Quaternion shoulderWorldRotation = upperBone.rotation;
            Quaternion elbowWorldRotation = elbowBone.rotation;
            Quaternion wristWorldRotation = wristBone.rotation;
            Quaternion handWorldRotation = handRoot.rotation;
            Vector3 requestedWrist = side == SeatedHandSide.Left
                ? (_leftHasIkTarget ? _leftIkTarget : pose.wristPositionBodyM)
                : (_rightHasIkTarget ? _rightIkTarget : pose.wristPositionBodyM);
            Vector3 reachableWrist = side == SeatedHandSide.Left
                ? (_leftHasIkTarget ? _leftReachableIkTarget : requestedWrist)
                : (_rightHasIkTarget ? _rightReachableIkTarget : requestedWrist);
            Quaternion requestedRotation = side == SeatedHandSide.Left
                ? (_leftHasIkTarget ? _leftIkRotation : pose.wristRotationBody)
                : (_rightHasIkTarget ? _rightIkRotation : pose.wristRotationBody);
            bool hasIkSolverMetrics = side == SeatedHandSide.Left
                ? _leftHasIkTarget : _rightHasIkTarget;
            UpperLimbIkResult ikResult = side == SeatedHandSide.Left
                ? _leftIkResult : _rightIkResult;
            Quaternion reachableRotation = hasIkSolverMetrics
                ? ikResult.pose.wristRotationBody : pose.wristRotationBody;
            Vector3 ikElbowPoleReference = hasIkSolverMetrics
                ? ikResult.analyticReach.ElbowPositionMeters : Vector3.zero;
            _upperLimbRuntime.TryGetMotionDynamics(
                side, out UpperLimbJointAnglesRadians velocityRad,
                out UpperLimbJointAnglesRadians accelerationRad);
            UpperLimbJointAngles velocity = velocityRad.ToDegrees();
            UpperLimbJointAngles acceleration = accelerationRad.ToDegrees();
            UpperLimbJointAngles userAngles = side == SeatedHandSide.Left
                ? _leftUserInputTarget : _rightUserInputTarget;
            UpperLimbJointAngles appliedAssistAngles = side == SeatedHandSide.Left
                ? _leftAssistanceAngles : _rightAssistanceAngles;
            bool assistanceActive = side == SeatedHandSide.Left
                ? _leftHasAssistance : _rightHasAssistance;
            string assistSourceId = side == SeatedHandSide.Left
                ? _leftAssistanceSourceId : _rightAssistanceSourceId;
            UpperLimbJointLimitMask limitMask = side == SeatedHandSide.Left ? _leftLimitMask : _rightLimitMask;
            Transform spatialTarget = side == SeatedHandSide.Left ? leftSpatialTarget : rightSpatialTarget;
            float spatialTargetDistance = spatialTarget
                ? Vector3.Distance(handWorld, spatialTarget.position) : -1f;
            bool hasSpatialTarget = spatialTarget;
            float[] handControls = (float[])controls.Clone();
            Vector3 shoulderBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, shoulderWorld);
            Vector3 elbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, elbowWorld);
            Vector3 wristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, solvedWristWorld);
            Vector3 handBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodySpace, handWorld);
            UpperLimbKinematicPose executedPose = pose;
            executedPose.shoulderPositionBodyM = shoulderBody;
            executedPose.elbowPositionBodyM = elbowBody;
            executedPose.wristPositionBodyM = wristBody;
            float elbowPoleResidual = 0f;
            bool hasElbowPoleResidual = hasIkSolverMetrics &&
                UpperLimbKinematics.TryGetElbowPoleResidual(
                    executedPose, ikResult.analyticReach, out elbowPoleResidual);
            Quaternion shoulderBodyRotation = UpperLimbCoordinateFrames.WorldToBodyRotation(bodySpace, shoulderWorldRotation);
            Quaternion elbowBodyRotation = UpperLimbCoordinateFrames.WorldToBodyRotation(bodySpace, elbowWorldRotation);
            Quaternion wristBodyRotation = UpperLimbCoordinateFrames.WorldToBodyRotation(bodySpace, wristWorldRotation);
            Quaternion handBodyRotation = UpperLimbCoordinateFrames.WorldToBodyRotation(bodySpace, handWorldRotation);
            Vector3 trunkDisplacement = bodySpace.position - _trunkReferencePositionWorld;
            Quaternion trunkRotation = Quaternion.Inverse(_trunkReferenceRotationWorld) * bodySpace.rotation;
            Vector3 reachableWorld = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, reachableWrist);
            Vector3 requestedWorld = UpperLimbCoordinateFrames.BodyToWorldPosition(bodySpace, requestedWrist);
            Quaternion requestedWorldRotation = UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace, requestedRotation);
            Quaternion reachableWorldRotation = UpperLimbCoordinateFrames.BodyToWorldRotation(
                bodySpace, reachableRotation);
            UpperLimbTargetReferenceFrame targetReferenceFrame = GetTargetReferenceFrame();
            Vector3 requestedWristReference = targetReferenceFrame.ToReferencePosition(requestedWorld);
            UpperLimbKinematicPose bodyPose = pose;
            bool isReplay = laneProvenance == UpperLimbInputProvenance.Replay;
            bool hasOriginalInputMetadata = hasWristInputMetadata || (hasSourceInputFrame
                ? (isReplay ? sourceInputFrame.hasOriginalInputMetadata :
                    laneProvenance != UpperLimbInputProvenance.Unknown)
                : isReplay
                    ? (side == SeatedHandSide.Left
                        ? _leftReplayHasOriginalInputMetadata : _rightReplayHasOriginalInputMetadata)
                    : laneProvenance != UpperLimbInputProvenance.Unknown);
            UpperLimbInputProvenance originalInputProvenance = hasWristInputMetadata
                ? wristInputProvenance
                : hasSourceInputFrame
                ? (isReplay ? sourceInputFrame.originalProvenance : laneProvenance)
                : !isReplay
                    ? laneProvenance
                    : side == SeatedHandSide.Left
                        ? _leftReplayOriginalProvenance : _rightReplayOriginalProvenance;
            string originalInputSourceId = hasWristInputMetadata
                ? wristInputSourceId
                : hasSourceInputFrame
                ? (isReplay ? sourceInputFrame.originalSourceId : laneSourceId)
                : !isReplay
                    ? laneSourceId
                    : side == SeatedHandSide.Left
                        ? _leftReplayOriginalSourceId : _rightReplayOriginalSourceId;
            bool hasConfidence = hasSourceInputFrame
                ? sourceInputFrame.hasConfidence
                : isReplay && (side == SeatedHandSide.Left
                    ? _leftReplayHasConfidence : _rightReplayHasConfidence);
            float confidence = !hasConfidence ? 0f : hasSourceInputFrame
                ? sourceInputFrame.confidence
                : side == SeatedHandSide.Left ? _leftReplayConfidence : _rightReplayConfidence;
            bool hasFreshSourceInput =
                (hasSourceInputFrame && !inputState.stale) || hasFreshWristInput;
            bool hasMeasuredInput = hasFreshSourceInput &&
                (hasWristInputMetadata
                    ? wristInputProvenance == UpperLimbInputProvenance.SensorMeasured
                    : laneProvenance == UpperLimbInputProvenance.SensorMeasured ||
                      (isReplay && originalInputProvenance == UpperLimbInputProvenance.SensorMeasured));
            UpperLimbWristPosePrediction wristPrediction = side == SeatedHandSide.Left
                ? _leftWristPosePrediction : _rightWristPosePrediction;

            frame = new UpperLimbMotionFrame
            {
                recordType = "upper_limb_motion_frame",
                schemaVersion = wristPrediction.isValid ? 6
                    : hasSourceInputFrame || hasWristInputMetadata ? 5 : 4,
                bodyFrame = "pelvis_bodySpace(+Y-up,+X-wearer-right,+Z-forward)",
                spatialFrame = "UnityWorld(+Y-up,+Z-forward)",
                positionUnit = "m",
                angleUnit = hasSourceInputFrame || hasWristInputMetadata ? "rad" : "deg",
                canonicalAngleUnit = hasSourceInputFrame || hasWristInputMetadata ? "rad" : string.Empty,
                legacyAngleUnit = hasSourceInputFrame || hasWristInputMetadata ? "deg" : string.Empty,
                elbowFlexionConventionVersion = 1,
                jointIdentitySchema = "shoulder_flexion,shoulder_abduction,shoulder_rotation,elbow_flexion,forearm_pronation,wrist_flexion,wrist_deviation,clavicle_protraction,clavicle_elevation,clavicle_axial_rotation",
                side = side,
                epoch = epoch,
                revision = revision,
                timestampS = timestamp,
                provenance = laneProvenance,
                hasOriginalInputMetadata = hasOriginalInputMetadata,
                originalProvenance = originalInputProvenance,
                sourceId = laneSourceId,
                originalSourceId = originalInputSourceId,
                inputFrameStatus = hasSourceInputFrame
                    ? inputState.stale ? UpperLimbInputFrameStatus.StaleHeld
                        : UpperLimbInputFrameStatus.Fresh
                    : hasFreshWristInput ? UpperLimbInputFrameStatus.Fresh
                        : hasWristInputMetadata && wristInputProvenance != UpperLimbInputProvenance.KinematicInference
                            ? UpperLimbInputFrameStatus.StaleHeld
                            : UpperLimbInputFrameStatus.None,
                hasSourceInputFrame = hasSourceInputFrame,
                hasFreshSourceInput = hasFreshSourceInput,
                sourceEpoch = hasSourceInputFrame ? sourceInputFrame.epoch : 0L,
                sourceRevision = hasSourceInputFrame ? sourceInputFrame.revision : 0L,
                sourceTimestampS = hasSourceInputFrame ? sourceInputFrame.timestampS : 0d,
                sourceClockId = hasSourceInputFrame ? sourceInputFrame.clockId : string.Empty,
                sourceArrivalAgeS = hasSourceInputFrame
                    ? Math.Max(0d, timestamp - inputState.lastArrivalS)
                    : hasWristInputMetadata ? wristInputAgeS : 0d,
                hasConfidence = hasConfidence,
                confidence = confidence,
                hasPose = true,
                isValid = true,
                isJointLimited = limited || limitMask != UpperLimbJointLimitMask.None,
                hasMeasuredInput = hasSourceInputFrame
                    ? hasMeasuredInput
                    : hasFreshSourceInput && hasMeasuredInput,
                hasEndEffectorTarget = side == SeatedHandSide.Left ? _leftHasIkTarget : _rightHasIkTarget,
                hasWristPosePrediction = wristPrediction.isValid,
                wristPosePredictionClockId = wristPrediction.isValid
                    ? wristPrediction.sourceClockId : string.Empty,
                wristPosePredictionHorizonS = wristPrediction.isValid
                    ? wristPrediction.extrapolationHorizonSeconds : 0f,
                wristPosePredictionSourceAgeS = wristPrediction.isValid
                    ? wristPrediction.sourceAgeSeconds : 0f,
                hasAssistance = assistanceActive,
                ikStatus = side == SeatedHandSide.Left ? _leftIkStatus : _rightIkStatus,
                userInputAngles = userAngles,
                assistanceAngles = appliedAssistAngles,
                assistanceSourceId = assistSourceId,
                finalOutputAngles = current,
                jointAngles = current,
                userInputAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(userAngles),
                assistanceAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(appliedAssistAngles),
                finalOutputAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(current),
                jointAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(current),
                jointVelocityRadS = velocityRad,
                jointAccelerationRadS2 = accelerationRad,
                jointVelocityDegS = velocity,
                jointAccelerationDegS2 = acceleration,
                continuityRmsDegS = RootMeanSquare(velocity),
                maximumJointAccelerationDegS2 = MaximumAbsolute(acceleration),
                jointLimitMask = limitMask,
                collisionStatus = collision.status,
                hasCollisionEvaluation = collision.IsEvaluated,
                collisionEvaluationModel = collision.IsEvaluated
                    ? UpperLimbCollisionEvaluator.ModelId : string.Empty,
                collisionMinimumClearanceM = collision.minimumClearanceM,
                trunkMode = trunkMode,
                trunkDisplacementWorldM = trunkDisplacement,
                trunkRotationFromReferenceWorld = trunkRotation,
                targetReferenceFramePositionWorldM = targetReferenceFrame.positionWorldM,
                targetReferenceFrameRotationWorld = targetReferenceFrame.rotationWorld,
                shoulderPositionBodyM = shoulderBody,
                elbowPositionBodyM = elbowBody,
                wristPositionBodyM = wristBody,
                handPositionBodyM = handBody,
                hasKinematicReferencePose = geometry.IsValid,
                kinematicShoulderPositionBodyM = pose.shoulderPositionBodyM,
                kinematicElbowPositionBodyM = pose.elbowPositionBodyM,
                kinematicWristPositionBodyM = pose.wristPositionBodyM,
                kinematicUpperArmRotationBody = pose.upperArmRotationBody,
                kinematicForearmRotationBody = pose.forearmRotationBody,
                kinematicWristRotationBody = pose.wristRotationBody,
                calibratedUpperArmLengthM = geometry.upperArmLengthM,
                calibratedForearmLengthM = geometry.forearmLengthM,
                shoulderRotationBody = shoulderBodyRotation,
                elbowRotationBody = elbowBodyRotation,
                wristRotationBody = wristBodyRotation,
                handRotationBody = handBodyRotation,
                shoulderPositionWorldM = shoulderWorld,
                elbowPositionWorldM = elbowWorld,
                wristPositionWorldM = solvedWristWorld,
                handPositionWorldM = handWorld,
                shoulderRotationWorld = shoulderWorldRotation,
                elbowRotationWorld = elbowWorldRotation,
                wristRotationWorld = wristWorldRotation,
                handRotationWorld = handWorldRotation,
                requestedWristReferenceBodyM = requestedWristReference,
                requestedWristBodyM = requestedWrist,
                reachableWristBodyM = reachableWrist,
                solvedWristBodyM = bodyPose.wristPositionBodyM,
                requestedWristRotationBody = requestedRotation,
                reachableWristRotationBody = reachableRotation,
                solvedWristRotationBody = bodyPose.wristRotationBody,
                requestedWristWorldM = requestedWorld,
                reachableWristWorldM = reachableWorld,
                solvedWristWorldM = solvedWristWorld,
                requestedWristRotationWorld = requestedWorldRotation,
                reachableWristRotationWorld = reachableWorldRotation,
                solvedWristRotationWorld = wristWorldRotation,
                positionResidualM = Vector3.Distance(requestedWrist, bodyPose.wristPositionBodyM),
                orientationResidualDeg = Quaternion.Angle(requestedRotation, bodyPose.wristRotationBody),
                hasIkSolverMetrics = hasIkSolverMetrics,
                ikSolverPositionResidualM = hasIkSolverMetrics ? ikResult.positionResidualM : 0f,
                ikSolverOrientationResidualDeg = hasIkSolverMetrics
                    ? ikResult.orientationResidualDeg : 0f,
                ikSolverElbowPoleResidualM = hasIkSolverMetrics
                    ? ikResult.elbowPoleResidualM : 0f,
                ikSolverElbowPoleReferenceBodyM = ikElbowPoleReference,
                hasElbowPoleResidual = hasElbowPoleResidual,
                elbowPoleResidualM = hasElbowPoleResidual ? elbowPoleResidual : 0f,
                hasSpatialTarget = hasSpatialTarget,
                spatialTargetReached = hasSpatialTarget && spatialTargetDistance <= Mathf.Max(0f, spatialTargetContactRadiusM),
                spatialTargetId = spatialTarget ? spatialTarget.name : string.Empty,
                spatialTargetDistanceM = spatialTargetDistance,
                userHandControls20 = handControls,
                assistanceHandControls20 = CreateNeutralHandControls20(),
                finalHandControls20 = handControls
            };
            MotionFrameProduced?.Invoke(frame);
        }

        void ResolveCollisionConstrainedTargets(
            UpperLimbJointAngles requestedLeft, UpperLimbJointAngles requestedRight,
            out UpperLimbJointAngles safeLeft, out UpperLimbJointAngles safeRight)
        {
            safeLeft = requestedLeft;
            safeRight = requestedRight;
            if (!preventProxyPenetration)
            {
                _collisionGuardUnavailable = false;
                SetCollisionMotionLimited(false, false);
                return;
            }

            if (!IsCollisionGuardConfigurationValid || !bodyController || !trunkCollisionLower ||
                !trunkCollisionUpper || !bodySpace)
            {
                _collisionGuardUnavailable = true;
                safeLeft = _leftCurrent;
                safeRight = _rightCurrent;
                SetCollisionMotionLimited(
                    !safeLeft.ApproximatelyEquals(requestedLeft, 0.01f),
                    !safeRight.ApproximatelyEquals(requestedRight, 0.01f));
                return;
            }

            if (!bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Left, out _collisionPathLeftGeometry) ||
                !bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Right, out _collisionPathRightGeometry) ||
                !UpperLimbKinematics.TryForward(_collisionPathLeftGeometry, _leftCurrent,
                    romProfile, out UpperLimbKinematicPose startLeftPose, out _) ||
                !UpperLimbKinematics.TryForward(_collisionPathRightGeometry, _rightCurrent,
                    romProfile, out UpperLimbKinematicPose startRightPose, out _))
            {
                _collisionGuardUnavailable = true;
                safeLeft = _leftCurrent;
                safeRight = _rightCurrent;
                SetCollisionMotionLimited(
                    !safeLeft.ApproximatelyEquals(requestedLeft, 0.01f),
                    !safeRight.ApproximatelyEquals(requestedRight, 0.01f));
                return;
            }

            EvaluateCollisionPair(startLeftPose, startRightPose,
                out _collisionPathStartLeftEvaluation,
                out _collisionPathStartRightEvaluation);
            if (!IsEvaluatedCollision(_collisionPathStartLeftEvaluation) ||
                !IsEvaluatedCollision(_collisionPathStartRightEvaluation))
            {
                _collisionGuardUnavailable = true;
                safeLeft = _leftCurrent;
                safeRight = _rightCurrent;
                SetCollisionMotionLimited(
                    !safeLeft.ApproximatelyEquals(requestedLeft, 0.01f),
                    !safeRight.ApproximatelyEquals(requestedRight, 0.01f));
                return;
            }

            _collisionGuardUnavailable = false;

            _collisionGuardUnavailable = false;
            if (!UpperLimbBilateralMotionGuard.TryFindMaximumIndependentSafeTargets(
                    _leftCurrent, _rightCurrent, requestedLeft, requestedRight,
                    collisionPathAngularSampleDeg, collisionPathRefinementIterations,
                    IsCollisionPathSampleSafe, out _, out _, out safeLeft, out safeRight))
            {
                _collisionGuardUnavailable = true;
                safeLeft = _leftCurrent;
                safeRight = _rightCurrent;
            }
            SetCollisionMotionLimited(
                !safeLeft.ApproximatelyEquals(requestedLeft, 0.01f),
                !safeRight.ApproximatelyEquals(requestedRight, 0.01f));
        }

        void ConstrainPlannedMotionStep(
            UpperLimbJointAngles startLeft, UpperLimbJointAngles startRight,
            UpperLimbJointAngles plannedLeft, UpperLimbJointAngles plannedRight,
            float deltaTimeSeconds)
        {
            if (!preventProxyPenetration)
                return;

            if (!IsCollisionGuardConfigurationValid || !bodyController || !trunkCollisionLower ||
                !trunkCollisionUpper || !bodySpace ||
                !bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Left, out _collisionPathLeftGeometry) ||
                !bodyController.TryGetUpperLimbGeometry(
                    SeatedHandSide.Right, out _collisionPathRightGeometry) ||
                !UpperLimbKinematics.TryForward(_collisionPathLeftGeometry, startLeft,
                    romProfile, out UpperLimbKinematicPose startLeftPose, out _) ||
                !UpperLimbKinematics.TryForward(_collisionPathRightGeometry, startRight,
                    romProfile, out UpperLimbKinematicPose startRightPose, out _))
            {
                _collisionGuardUnavailable = true;
                HoldAtCollisionPathStart(startLeft, startRight,
                    plannedLeft, plannedRight, deltaTimeSeconds);
                return;
            }

            EvaluateCollisionPair(startLeftPose, startRightPose,
                out _collisionPathStartLeftEvaluation,
                out _collisionPathStartRightEvaluation);
            if (!IsEvaluatedCollision(_collisionPathStartLeftEvaluation) ||
                !IsEvaluatedCollision(_collisionPathStartRightEvaluation))
            {
                _collisionGuardUnavailable = true;
                HoldAtCollisionPathStart(startLeft, startRight,
                    plannedLeft, plannedRight, deltaTimeSeconds);
                return;
            }

            _collisionGuardUnavailable = false;
            if (!UpperLimbBilateralMotionGuard.TryFindMaximumIndependentSafeTargets(
                    startLeft, startRight, plannedLeft, plannedRight,
                    collisionPathAngularSampleDeg, collisionPathRefinementIterations,
                    IsCollisionPathSampleSafe, out _, out _,
                    out UpperLimbJointAngles safeLeft, out UpperLimbJointAngles safeRight))
            {
                _collisionGuardUnavailable = true;
                HoldAtCollisionPathStart(startLeft, startRight,
                    plannedLeft, plannedRight, deltaTimeSeconds);
                return;
            }
            bool leftLimited = !safeLeft.ApproximatelyEquals(plannedLeft, 0.01f);
            bool rightLimited = !safeRight.ApproximatelyEquals(plannedRight, 0.01f);
            if (!leftLimited && !rightLimited)
                return;

            _leftCurrent = safeLeft;
            _rightCurrent = safeRight;
            if (leftLimited)
                _upperLimbRuntime.StopMotionForSide(SeatedHandSide.Left, deltaTimeSeconds);
            if (rightLimited)
                _upperLimbRuntime.StopMotionForSide(SeatedHandSide.Right, deltaTimeSeconds);
            SetCollisionMotionLimited(
                _leftCollisionMotionLimited || leftLimited,
                _rightCollisionMotionLimited || rightLimited);
        }

        void HoldAtCollisionPathStart(
            UpperLimbJointAngles startLeft, UpperLimbJointAngles startRight,
            UpperLimbJointAngles plannedLeft, UpperLimbJointAngles plannedRight,
            float deltaTimeSeconds)
        {
            _leftCurrent = startLeft;
            _rightCurrent = startRight;
            _upperLimbRuntime.StopBilateralMotion(deltaTimeSeconds);
            SetCollisionMotionLimited(
                _leftCollisionMotionLimited ||
                    !_leftCurrent.ApproximatelyEquals(plannedLeft, 0.01f),
                _rightCollisionMotionLimited ||
                    !_rightCurrent.ApproximatelyEquals(plannedRight, 0.01f));
        }

        bool IsCollisionGuardConfigurationValid =>
            !float.IsNaN(collisionPathAngularSampleDeg) &&
            !float.IsInfinity(collisionPathAngularSampleDeg) &&
            collisionPathAngularSampleDeg >= 0.25f &&
            collisionPathRefinementIterations >= 1 &&
            collisionPathRefinementIterations <= 16;

        bool IsCollisionPathSampleSafe(
            UpperLimbJointAngles leftAngles, UpperLimbJointAngles rightAngles)
        {
            if (!UpperLimbKinematics.TryForward(_collisionPathLeftGeometry, leftAngles,
                    romProfile, out UpperLimbKinematicPose leftPose, out _) ||
                !UpperLimbKinematics.TryForward(_collisionPathRightGeometry, rightAngles,
                    romProfile, out UpperLimbKinematicPose rightPose, out _))
                return false;

            EvaluateCollisionPair(leftPose, rightPose, out UpperLimbCollisionEvaluation left,
                out UpperLimbCollisionEvaluation right);
            return IsSafeRelativeToStart(left, _collisionPathStartLeftEvaluation) &&
                   IsSafeRelativeToStart(right, _collisionPathStartRightEvaluation);
        }

        bool IsSafeRelativeToStart(
            UpperLimbCollisionEvaluation candidate, UpperLimbCollisionEvaluation start)
            => UpperLimbCollisionMotionGuard.IsSafeRelativeToStart(candidate, start);

        void SetCollisionMotionLimited(bool leftLimited, bool rightLimited)
        {
            if (leftLimited != _leftCollisionMotionLimited)
            {
                _leftCollisionMotionLimited = leftLimited;
                EmitControlEvent(leftLimited
                        ? UpperLimbControlEventKind.CollisionMotionLimited
                        : UpperLimbControlEventKind.CollisionMotionReleased,
                    SeatedHandSide.Left, true,
                    leftLimited
                        ? "The left motion target was reduced before the first sampled proxy penetration."
                        : "The left motion target no longer requires proxy collision limiting.");
            }
            if (rightLimited != _rightCollisionMotionLimited)
            {
                _rightCollisionMotionLimited = rightLimited;
                EmitControlEvent(rightLimited
                        ? UpperLimbControlEventKind.CollisionMotionLimited
                        : UpperLimbControlEventKind.CollisionMotionReleased,
                    SeatedHandSide.Right, true,
                    rightLimited
                        ? "The right motion target was reduced before the first sampled proxy penetration."
                        : "The right motion target no longer requires proxy collision limiting.");
            }
        }

        UpperLimbCollisionEvaluation EvaluateCollision(
            SeatedHandSide side, UpperLimbKinematicPose pose)
        {
            if (!bodyController.TryGetUpperLimbGeometry(
                    side == SeatedHandSide.Left ? SeatedHandSide.Right : SeatedHandSide.Left,
                    out UpperLimbArmGeometry otherGeometry))
                return UpperLimbCollisionEvaluation.NotEvaluated;
            SeatedHandSide otherSide = side == SeatedHandSide.Left
                ? SeatedHandSide.Right : SeatedHandSide.Left;
            UpperLimbJointAngles otherAngles = otherSide == SeatedHandSide.Left
                ? _leftCurrent : _rightCurrent;
            if (!UpperLimbKinematics.TryForward(otherGeometry, otherAngles,
                    romProfile, out UpperLimbKinematicPose otherPose, out _))
                return UpperLimbCollisionEvaluation.NotEvaluated;

            if (side == SeatedHandSide.Left)
            {
                EvaluateCollisionPair(pose, otherPose,
                    out UpperLimbCollisionEvaluation left, out _);
                return left;
            }
            EvaluateCollisionPair(otherPose, pose, out _,
                out UpperLimbCollisionEvaluation right);
            return right;
        }

        void EvaluateCollisionPair(
            UpperLimbKinematicPose leftPose, UpperLimbKinematicPose rightPose,
            out UpperLimbCollisionEvaluation left, out UpperLimbCollisionEvaluation right)
        {
            left = right = UpperLimbCollisionEvaluation.NotEvaluated;
            if (!trunkCollisionLower || !trunkCollisionUpper || !bodySpace)
                return;

            Vector3 trunkStartBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, trunkCollisionLower.position);
            Vector3 trunkEndBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(
                bodySpace, trunkCollisionUpper.position);
            left = UpperLimbCollisionEvaluator.Evaluate(
                leftPose, upperArmCollisionRadiusM, forearmCollisionRadiusM,
                trunkStartBodyM, trunkEndBodyM, trunkCollisionRadiusM,
                rightPose, true, collisionContactMarginM, collisionPenetrationToleranceM);
            right = UpperLimbCollisionEvaluator.Evaluate(
                rightPose, upperArmCollisionRadiusM, forearmCollisionRadiusM,
                trunkStartBodyM, trunkEndBodyM, trunkCollisionRadiusM,
                leftPose, true, collisionContactMarginM, collisionPenetrationToleranceM);
        }

        static bool IsEvaluatedCollision(UpperLimbCollisionEvaluation evaluation) =>
            evaluation.IsEvaluated && evaluation.status != UpperLimbCollisionStatus.InvalidSample;

        void ResolveHandRoots()
        {
            if (bodyController && bodyController.leftWrist)
            {
                HandRigDriver driver = bodyController.leftWrist.GetComponentInChildren<HandRigDriver>(true);
                _leftHandRoot = driver ? driver.transform : bodyController.leftWrist;
            }
            if (bodyController && bodyController.rightWrist)
            {
                HandRigDriver driver = bodyController.rightWrist.GetComponentInChildren<HandRigDriver>(true);
                _rightHandRoot = driver ? driver.transform : bodyController.rightWrist;
            }
        }

        void EnsureHandControlArrays()
        {
            if (!IsValidControls(leftControls20)) leftControls20 = CreateNeutralHandControls20();
            if (!IsValidControls(rightControls20)) rightControls20 = CreateNeutralHandControls20();
        }

        bool SupportsClavicleArticulation(SeatedHandSide side) =>
            bodyController && bodyController.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry) &&
            geometry.supportsClavicleArticulation;

        static bool HasClavicleInput(UpperLimbJointAngles angles) =>
            Mathf.Abs(angles.clavicleProtractionDeg) > 0.0001f ||
            Mathf.Abs(angles.clavicleElevationDeg) > 0.0001f ||
            Mathf.Abs(angles.clavicleAxialRotationDeg) > 0.0001f;

        void TickInputFrameSilence(double nowS)
        {
            if (_upperLimbRuntime.TryTickInputSilence(
                    SeatedHandSide.Left, nowS, out UpperLimbRuntimeTransition leftTransition))
                DispatchInputFrameTransition(leftTransition);
            if (_upperLimbRuntime.TryTickInputSilence(
                    SeatedHandSide.Right, nowS, out UpperLimbRuntimeTransition rightTransition))
                DispatchInputFrameTransition(rightTransition);
        }

        void DispatchInputFrameTransition(UpperLimbRuntimeTransition transition)
        {
            if (transition.shouldFreezePose)
                FreezeSideAtCurrentPose(transition.side);

            // Game04's authorized hand grant remains a separate input route; joint frames do not own its 20 hand channels.
            if (transition.requiresGenericInputRejection)
                RejectInput(transition.side, transition.reason);

            if (transition.hasControlEvent)
                ControlEventProduced?.Invoke(transition.controlEvent);
            if (transition.hasSecondControlEvent)
                ControlEventProduced?.Invoke(transition.secondControlEvent);
            if (transition.hasReceipt)
                InputFrameReceiptProduced?.Invoke(transition.receipt);
        }

        void FreezeSideAtCurrentPose(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left)
            {
                leftTarget = _leftCurrent;
                StoreJointInputMetadata(side, _leftCurrent, default, string.Empty);
                _leftHasIkTarget = false;
                _leftIkResult = default;
                _leftIkStatus = UpperLimbIkStatus.InvalidInput;
                _leftLimitMask = romProfile.GetActiveLimitMask(_leftCurrent);
                _upperLimbRuntime.ResetMotionDynamics(SeatedHandSide.Left);
                _leftReady = true;
            }
            else if (side == SeatedHandSide.Right)
            {
                rightTarget = _rightCurrent;
                StoreJointInputMetadata(side, _rightCurrent, default, string.Empty);
                _rightHasIkTarget = false;
                _rightIkResult = default;
                _rightIkStatus = UpperLimbIkStatus.InvalidInput;
                _rightLimitMask = romProfile.GetActiveLimitMask(_rightCurrent);
                _upperLimbRuntime.ResetMotionDynamics(SeatedHandSide.Right);
                _rightReady = true;
            }
        }

        bool EndInputFrameStream(SeatedHandSide side, string reason)
        {
            if (!_upperLimbRuntime.TryEndInputStream(side,
                    Time.realtimeSinceStartupAsDouble, reason,
                    out UpperLimbRuntimeTransition transition))
                return false;
            DispatchInputFrameTransition(transition);
            return true;
        }

        internal static float[] CreateNeutralHandControls20()
        {
            var controls = new float[20];
            controls[3] = controls[7] = controls[11] = controls[15] = controls[19] = 0.5f;
            return controls;
        }

        void RejectInput(SeatedHandSide side, string reason)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                side = SeatedHandSide.Unspecified;
            _lastAdmissionError = reason ?? "Input rejected.";
            bool alreadyFaulted = side == SeatedHandSide.Left ? _leftInputFaulted :
                side == SeatedHandSide.Right ? _rightInputFaulted : _unspecifiedInputFaulted;
            if (side == SeatedHandSide.Left) _leftInputFaulted = true;
            else if (side == SeatedHandSide.Right) _rightInputFaulted = true;
            else _unspecifiedInputFaulted = true;
            if (!alreadyFaulted)
                EmitControlEvent(UpperLimbControlEventKind.InputRejected, side, false, _lastAdmissionError);
        }

        void RecoverInputIfNeeded(SeatedHandSide side)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                side = SeatedHandSide.Unspecified;
            bool faulted = side == SeatedHandSide.Left ? _leftInputFaulted :
                side == SeatedHandSide.Right ? _rightInputFaulted : _unspecifiedInputFaulted;
            if (!faulted) return;
            if (side == SeatedHandSide.Left) _leftInputFaulted = false;
            else if (side == SeatedHandSide.Right) _rightInputFaulted = false;
            else _unspecifiedInputFaulted = false;
            if (!_leftInputFaulted && !_rightInputFaulted && !_unspecifiedInputFaulted)
                _lastAdmissionError = string.Empty;
            EmitControlEvent(UpperLimbControlEventKind.InputRecovered, side, true,
                "A valid input was accepted after the previous rejection.");
        }

        void EmitControlEvent(UpperLimbControlEventKind kind, SeatedHandSide side,
                              bool accepted, string reason,
                              UpperLimbInputProvenance previousProvenance = UpperLimbInputProvenance.Unknown)
        {
            long epoch = side == SeatedHandSide.Left ? _leftEpoch :
                side == SeatedHandSide.Right ? _rightEpoch : 0L;
            long revision = side == SeatedHandSide.Left ? _leftRevision :
                side == SeatedHandSide.Right ? _rightRevision : 0L;
            ControlEventProduced?.Invoke(new UpperLimbControlEvent
            {
                recordType = "upper_limb_control_event",
                schemaVersion = 1,
                eventKind = kind,
                side = side,
                timestampS = Time.realtimeSinceStartupAsDouble,
                previousProvenance = previousProvenance == UpperLimbInputProvenance.Unknown
                    ? inputProvenance : previousProvenance,
                currentProvenance = inputProvenance,
                epoch = epoch,
                revision = revision,
                accepted = accepted,
                controlOwner = sourceId,
                reason = reason ?? string.Empty
            });
        }

        static float RootMeanSquare(UpperLimbJointAngles value)
        {
            float sum = 0f;
            for (int i = 0; i < 10; i++) sum += value.Get(i) * value.Get(i);
            return Mathf.Sqrt(sum / 10f);
        }

        static float MaximumAbsolute(UpperLimbJointAngles value)
        {
            float maximum = 0f;
            for (int i = 0; i < 10; i++) maximum = Mathf.Max(maximum, Mathf.Abs(value.Get(i)));
            return maximum;
        }

        static bool IsFinite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);

        static bool IsValidControls(float[] controls)
        {
            if (controls == null || controls.Length != 20)
                return false;
            for (int i = 0; i < controls.Length; i++)
                if (float.IsNaN(controls[i]) || float.IsInfinity(controls[i]) ||
                    controls[i] < 0f || controls[i] > 1f)
                    return false;
            return true;
        }

        static bool IsUnitScale(Vector3 scale) =>
            Mathf.Abs(scale.x - 1f) <= 0.001f && Mathf.Abs(scale.y - 1f) <= 0.001f &&
            Mathf.Abs(scale.z - 1f) <= 0.001f;
    }

    static class UpperLimbQuaternionValidation
    {
        public static bool IsFinite(this Quaternion value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z) &&
            !float.IsNaN(value.w) && !float.IsInfinity(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;
    }
}
