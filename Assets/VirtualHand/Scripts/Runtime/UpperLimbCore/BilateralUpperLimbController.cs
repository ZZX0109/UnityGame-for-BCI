using System;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Bilateral source adapter for joint-space and wrist-target control. The
    /// FullBodyPoseController remains the sole skeleton writer; hand controls
    /// and wrist provenance enter through the existing Host and Router grant.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Bilateral Controller")]
    [DisallowMultipleComponent]
    public sealed class BilateralUpperLimbController : MonoBehaviour
    {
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
        [Min(0f)] public float collisionPenetrationToleranceM = 0.005f;
        [Tooltip("Stops a commanded path before the first sampled capsule-proxy penetration; this is not a physics collision response.")]
        public bool preventProxyPenetration = true;
        [Min(0.25f)] public float collisionPathAngularSampleDeg = 1f;
        [Range(1, 16)] public int collisionPathRefinementIterations = 8;

        [Header("Control profile")]
        public UpperLimbRomProfile romProfile = UpperLimbRomProfile.LabDefault;
        public UpperLimbIkOptions ikOptions = UpperLimbIkOptions.Default;
        [Min(0f)] public float maximumJointSpeedDegPerSecond = 240f;
        [Min(0f)] public float maximumJointAccelerationDegPerSecondSquared = 720f;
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
        UpperLimbJointAngles _leftVelocity;
        UpperLimbJointAngles _rightVelocity;
        UpperLimbJointAngles _leftAcceleration;
        UpperLimbJointAngles _rightAcceleration;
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
        Func<float, bool> _collisionPathSafetyPredicate;
        UpperLimbJointAngles _collisionPathStartLeft;
        UpperLimbJointAngles _collisionPathStartRight;
        UpperLimbJointAngles _collisionPathGoalLeft;
        UpperLimbJointAngles _collisionPathGoalRight;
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

        void Start()
        {
            ResolveReferences();
            if (applyNaturalSeatedPoseOnStart && bodyController)
                bodyController.ApplyPose(FullBodyPoseController.PoseNaturalSeated);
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
            _collisionPathSafetyPredicate = IsCollisionPathSampleSafe;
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

            float dt = Time.deltaTime;
            if (!(dt > 0f) || float.IsNaN(dt) || float.IsInfinity(dt))
                return;

            if (_leftHasIkTarget)
                RefreshActiveIkTarget(SeatedHandSide.Left);
            if (_rightHasIkTarget)
                RefreshActiveIkTarget(SeatedHandSide.Right);

            if (_motionPaused)
            {
                _leftVelocity = _rightVelocity = default;
                _leftAcceleration = _rightAcceleration = default;
            }
            else
            {
                float maxSpeed = Mathf.Max(0f, maximumJointSpeedDegPerSecond);
                float maxAcceleration = Mathf.Max(0f, maximumJointAccelerationDegPerSecondSquared);
                UpperLimbJointAngles leftMotionTarget = romProfile.Clamp(leftTarget, out _);
                UpperLimbJointAngles rightMotionTarget = romProfile.Clamp(rightTarget, out _);
                ResolveCollisionConstrainedTargets(
                    leftMotionTarget, rightMotionTarget,
                    out UpperLimbJointAngles safeLeftTarget,
                    out UpperLimbJointAngles safeRightTarget);
                UpperLimbJointAngles stepStartLeft = _leftCurrent;
                UpperLimbJointAngles stepStartRight = _rightCurrent;
                if (_leftReady)
                    _leftCurrent = StepMotion(_leftCurrent, safeLeftTarget,
                        ref _leftVelocity, out _leftAcceleration, maxSpeed, maxAcceleration, dt);
                if (_rightReady)
                    _rightCurrent = StepMotion(_rightCurrent, safeRightTarget,
                        ref _rightVelocity, out _rightAcceleration, maxSpeed, maxAcceleration, dt);
                if (_leftReady && _rightReady)
                    ConstrainPlannedMotionStep(stepStartLeft, stepStartRight,
                        _leftCurrent, _rightCurrent, dt);
            }

            ApplySide(SeatedHandSide.Left, _leftCurrent, ref _leftRevision,
                ref _leftTimestamp, ref _leftAdmission, out _leftFrame);
            ApplySide(SeatedHandSide.Right, _rightCurrent, ref _rightRevision,
                ref _rightTimestamp, ref _rightAdmission, out _rightFrame);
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
            accepted = transition.acceptedTarget;
            wasClamped = transition.wasClamped;
            return admitted;
        }

        bool TryAdmitJointInputFrameTarget(
            SeatedHandSide side, UpperLimbJointAngles requested,
            out UpperLimbJointAngles accepted, out bool wasClamped,
            out string rejectionReason)
        {
            bool admitted = TrySetJointAnglesWithAssistanceCore(
                side, requested, default, 0f, string.Empty,
                out accepted, out wasClamped);
            rejectionReason = admitted ? string.Empty :
                string.IsNullOrEmpty(_lastAdmissionError)
                    ? "The source frame could not be admitted by the Game04 rig and ROM constraints."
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
            EndInputFrameStream(SeatedHandSide.Left,
                "A bilateral joint command replaced the left source-frame stream.");
            EndInputFrameStream(SeatedHandSide.Right,
                "A bilateral joint command replaced the right source-frame stream.");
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
            EndInputFrameStream(side, "A wrist-target IK command replaced the source-frame stream.");
            result = default;
            if (!TryResolveWristTarget(side, targetBodyM, targetRotationBody,
                    out Vector3 targetCurrentBodyM, out Quaternion targetCurrentBodyRotation,
                    out result))
                return false;
            bool assistanceChanged = StoreWristTarget(side, targetBodyM, targetRotationBody.normalized,
                targetCurrentBodyM, targetCurrentBodyRotation, result);
            if (assistanceChanged) EmitAssistanceChanged(side);
            RecoverInputIfNeeded(side);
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
            EndInputFrameStream(SeatedHandSide.Left,
                "A bilateral wrist-target command replaced the left source-frame stream.");
            EndInputFrameStream(SeatedHandSide.Right,
                "A bilateral wrist-target command replaced the right source-frame stream.");
            leftResult = rightResult = default;
            if (!TryResolveWristTarget(SeatedHandSide.Left,
                    leftTargetReferenceM, leftTargetReferenceRotation,
                    out Vector3 leftTargetBodyM, out Quaternion leftTargetBodyRotation,
                    out leftResult))
                return false;
            if (!TryResolveWristTarget(SeatedHandSide.Right,
                    rightTargetReferenceM, rightTargetReferenceRotation,
                    out Vector3 rightTargetBodyM, out Quaternion rightTargetBodyRotation,
                    out rightResult))
                return false;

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
            targetCurrentBodyM = default;
            targetCurrentBodyRotation = Quaternion.identity;
            result = default;
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
            {
                RejectInput(side, "Wrist target requires an explicit left or right side.");
                return false;
            }
            if (!targetReferenceRotation.IsFinite())
            {
                RejectInput(side, "Wrist target rotation must be a finite, nonzero quaternion.");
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
            UpperLimbWristOrientationMapResult mappedOrientation =
                UpperLimbKinematics.DecomposeWristOrientation(
                    geometry, romProfile, initial, targetCurrentBodyRotation);
            if (mappedOrientation.IsValid)
                initial = mappedOrientation.jointAngles;
            result = UpperLimbKinematics.SolveInverse(
                geometry, romProfile, initial, targetCurrentBodyM,
                targetCurrentBodyRotation, ikOptions);
            if (result.IsValid)
                return true;
            RejectInput(side, "Wrist target could not be solved from the current rig geometry.");
            return false;
        }

        bool StoreWristTarget(
            SeatedHandSide side, Vector3 targetReferenceM,
            Quaternion targetReferenceRotation, Vector3 targetCurrentBodyM,
            Quaternion targetCurrentBodyRotation, UpperLimbIkResult result)
        {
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
            var copy = new float[20];
            for (int i = 0; i < copy.Length; i++)
                copy[i] = controls20[i];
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
            float[] controls = (float[])(side == SeatedHandSide.Left ? leftControls20 : rightControls20).Clone();
            controls[channel] = value;
            return TrySetHandControls(side, controls);
        }

        public bool PauseMotion()
        {
            if (_motionPaused) return true;
            _motionPaused = true;
            _leftVelocity = _rightVelocity = default;
            _leftAcceleration = _rightAcceleration = default;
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
            leftTarget = _leftCurrent;
            rightTarget = _rightCurrent;
            bool leftAssistanceChanged = StoreJointInputMetadata(
                SeatedHandSide.Left, _leftCurrent, default, string.Empty);
            bool rightAssistanceChanged = StoreJointInputMetadata(
                SeatedHandSide.Right, _rightCurrent, default, string.Empty);
            _leftVelocity = _rightVelocity = default;
            _leftAcceleration = _rightAcceleration = default;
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
            UpperLimbIkResult result = UpperLimbKinematics.SolveInverse(
                geometry, romProfile, current, targetBody, targetRotationBody, ikOptions);
            if (!result.IsValid)
            {
                RejectInput(side, "The active wrist target could not be re-solved after a trunk-reference change.");
                return false;
            }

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
            UpperLimbInputProvenance laneProvenance = hasSourceInputFrame
                ? sourceInputFrame.provenance : inputProvenance;
            string laneSourceId = hasSourceInputFrame
                ? sourceInputFrame.sourceId.Trim() : sourceId.Trim();
            string handGrantSourceId = sourceId.Trim();
            AuthorizedHandInputSource source = inputProvenance == UpperLimbInputProvenance.Replay
                ? AuthorizedHandInputSource.Replay : AuthorizedHandInputSource.Manual;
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
            UpperLimbJointAngles velocity = side == SeatedHandSide.Left ? _leftVelocity : _rightVelocity;
            UpperLimbJointAngles acceleration = side == SeatedHandSide.Left ? _leftAcceleration : _rightAcceleration;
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
            bool hasOriginalInputMetadata = hasSourceInputFrame
                ? (isReplay ? sourceInputFrame.hasOriginalInputMetadata :
                    laneProvenance != UpperLimbInputProvenance.Unknown)
                : isReplay
                    ? (side == SeatedHandSide.Left
                        ? _leftReplayHasOriginalInputMetadata : _rightReplayHasOriginalInputMetadata)
                    : laneProvenance != UpperLimbInputProvenance.Unknown;
            UpperLimbInputProvenance originalInputProvenance = hasSourceInputFrame
                ? (isReplay ? sourceInputFrame.originalProvenance : laneProvenance)
                : !isReplay
                    ? laneProvenance
                    : side == SeatedHandSide.Left
                        ? _leftReplayOriginalProvenance : _rightReplayOriginalProvenance;
            string originalInputSourceId = hasSourceInputFrame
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
            bool hasFreshSourceInput = hasSourceInputFrame && !inputState.stale;
            bool hasMeasuredInput = hasFreshSourceInput &&
                (laneProvenance == UpperLimbInputProvenance.SensorMeasured ||
                 (isReplay && originalInputProvenance == UpperLimbInputProvenance.SensorMeasured));

            frame = new UpperLimbMotionFrame
            {
                recordType = "upper_limb_motion_frame",
                schemaVersion = hasSourceInputFrame ? 5 : 4,
                bodyFrame = "pelvis_bodySpace(+Y-up,+X-wearer-right,+Z-forward)",
                spatialFrame = "UnityWorld(+Y-up,+Z-forward)",
                positionUnit = "m",
                angleUnit = hasSourceInputFrame ? "rad" : "deg",
                canonicalAngleUnit = hasSourceInputFrame ? "rad" : string.Empty,
                legacyAngleUnit = hasSourceInputFrame ? "deg" : string.Empty,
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
                    : UpperLimbInputFrameStatus.None,
                hasSourceInputFrame = hasSourceInputFrame,
                hasFreshSourceInput = hasFreshSourceInput,
                sourceEpoch = hasSourceInputFrame ? sourceInputFrame.epoch : 0L,
                sourceRevision = hasSourceInputFrame ? sourceInputFrame.revision : 0L,
                sourceTimestampS = hasSourceInputFrame ? sourceInputFrame.timestampS : 0d,
                sourceClockId = hasSourceInputFrame ? sourceInputFrame.clockId : string.Empty,
                sourceArrivalAgeS = hasSourceInputFrame
                    ? Math.Max(0d, timestamp - inputState.lastArrivalS) : 0d,
                hasConfidence = hasConfidence,
                confidence = confidence,
                hasPose = true,
                isValid = true,
                isJointLimited = limited || limitMask != UpperLimbJointLimitMask.None,
                hasMeasuredInput = hasSourceInputFrame
                    ? hasMeasuredInput
                    : hasOriginalInputMetadata &&
                        (laneProvenance == UpperLimbInputProvenance.SensorMeasured ||
                         (isReplay && originalInputProvenance == UpperLimbInputProvenance.SensorMeasured)),
                hasEndEffectorTarget = side == SeatedHandSide.Left ? _leftHasIkTarget : _rightHasIkTarget,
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
                jointVelocityRadS = UpperLimbJointAnglesRadians.FromDegrees(velocity),
                jointAccelerationRadS2 = UpperLimbJointAnglesRadians.FromDegrees(acceleration),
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

            _collisionPathStartLeft = _leftCurrent;
            _collisionPathStartRight = _rightCurrent;
            _collisionPathGoalLeft = requestedLeft;
            _collisionPathGoalRight = requestedRight;
            int sampleCount = GetCollisionPathSampleCount(
                _collisionPathStartLeft, _collisionPathStartRight,
                _collisionPathGoalLeft, _collisionPathGoalRight);
            float safeFraction = UpperLimbCollisionMotionGuard.FindMaximumSafeFraction(
                _collisionPathSafetyPredicate, sampleCount,
                collisionPathRefinementIterations);

            safeLeft = InterpolateAngles(
                _collisionPathStartLeft, _collisionPathGoalLeft, safeFraction);
            safeRight = InterpolateAngles(
                _collisionPathStartRight, _collisionPathGoalRight, safeFraction);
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
            _collisionPathStartLeft = startLeft;
            _collisionPathStartRight = startRight;
            _collisionPathGoalLeft = plannedLeft;
            _collisionPathGoalRight = plannedRight;
            int sampleCount = GetCollisionPathSampleCount(
                startLeft, startRight, plannedLeft, plannedRight);
            float safeFraction = UpperLimbCollisionMotionGuard.FindMaximumSafeFraction(
                _collisionPathSafetyPredicate, sampleCount,
                collisionPathRefinementIterations);
            if (safeFraction >= 0.999999f)
                return;

            UpperLimbJointAngles previousLeftVelocity = _leftVelocity;
            UpperLimbJointAngles previousRightVelocity = _rightVelocity;
            _leftCurrent = InterpolateAngles(startLeft, plannedLeft, safeFraction);
            _rightCurrent = InterpolateAngles(startRight, plannedRight, safeFraction);
            _leftVelocity = _rightVelocity = default;
            _leftAcceleration = ScaleAngles(previousLeftVelocity, -1f / deltaTimeSeconds);
            _rightAcceleration = ScaleAngles(previousRightVelocity, -1f / deltaTimeSeconds);
            SetCollisionMotionLimited(
                _leftCollisionMotionLimited ||
                    !_leftCurrent.ApproximatelyEquals(plannedLeft, 0.01f),
                _rightCollisionMotionLimited ||
                    !_rightCurrent.ApproximatelyEquals(plannedRight, 0.01f));
        }

        void HoldAtCollisionPathStart(
            UpperLimbJointAngles startLeft, UpperLimbJointAngles startRight,
            UpperLimbJointAngles plannedLeft, UpperLimbJointAngles plannedRight,
            float deltaTimeSeconds)
        {
            UpperLimbJointAngles previousLeftVelocity = _leftVelocity;
            UpperLimbJointAngles previousRightVelocity = _rightVelocity;
            _leftCurrent = startLeft;
            _rightCurrent = startRight;
            _leftVelocity = _rightVelocity = default;
            _leftAcceleration = ScaleAngles(previousLeftVelocity, -1f / deltaTimeSeconds);
            _rightAcceleration = ScaleAngles(previousRightVelocity, -1f / deltaTimeSeconds);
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

        int GetCollisionPathSampleCount(
            UpperLimbJointAngles startLeft, UpperLimbJointAngles startRight,
            UpperLimbJointAngles goalLeft, UpperLimbJointAngles goalRight)
        {
            float maximumJointDelta = Mathf.Max(
                MaximumAbsoluteDifference(startLeft, goalLeft),
                MaximumAbsoluteDifference(startRight, goalRight));
            return Mathf.Max(1, Mathf.CeilToInt(
                maximumJointDelta / collisionPathAngularSampleDeg));
        }

        static UpperLimbJointAngles ScaleAngles(UpperLimbJointAngles angles, float scale)
        {
            UpperLimbJointAngles result = default;
            for (int dof = 0; dof < 10; dof++)
                result = result.With(dof, angles.Get(dof) * scale);
            return result;
        }

        bool IsCollisionPathSampleSafe(float fraction)
        {
            UpperLimbJointAngles leftAngles = InterpolateAngles(
                _collisionPathStartLeft, _collisionPathGoalLeft, fraction);
            UpperLimbJointAngles rightAngles = InterpolateAngles(
                _collisionPathStartRight, _collisionPathGoalRight, fraction);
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
        {
            if (!IsEvaluatedCollision(candidate))
                return false;
            if (start.status == UpperLimbCollisionStatus.Penetration)
                return candidate.minimumClearanceM >= start.minimumClearanceM - 0.0001f;
            return candidate.status != UpperLimbCollisionStatus.Penetration;
        }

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

        static UpperLimbJointAngles InterpolateAngles(
            UpperLimbJointAngles start, UpperLimbJointAngles end, float fraction)
        {
            UpperLimbJointAngles result = default;
            for (int dof = 0; dof < 10; dof++)
                result = result.With(dof, Mathf.LerpUnclamped(
                    start.Get(dof), end.Get(dof), fraction));
            return result;
        }

        static float MaximumAbsoluteDifference(
            UpperLimbJointAngles first, UpperLimbJointAngles second)
        {
            float maximum = 0f;
            for (int dof = 0; dof < 10; dof++)
                maximum = Mathf.Max(maximum, Mathf.Abs(second.Get(dof) - first.Get(dof)));
            return maximum;
        }

        static UpperLimbJointAngles StepMotion(
            UpperLimbJointAngles current, UpperLimbJointAngles target,
            ref UpperLimbJointAngles velocity, out UpperLimbJointAngles acceleration,
            float maximumSpeed, float maximumAcceleration, float dt)
        {
            return UpperLimbMotionPlanner.Step(current, target, ref velocity,
                out acceleration, maximumSpeed, maximumAcceleration, dt);
        }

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
                _leftVelocity = _leftAcceleration = default;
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
                _rightVelocity = _rightAcceleration = default;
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

        static float[] CreateNeutralHandControls20()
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
