using System;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Management;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Reads the OpenXR-backed XR Hands subsystem and routes its 26 measured
    /// joints through the existing hand retargeter. Wrist targets stay in the
    /// source tracking frame until they are mapped to world space; the existing
    /// bilateral runtime remains the only upper-arm bone writer.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/XR Hands Pose Provider")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-20)]
    public sealed class XRHandsPoseProvider : MonoBehaviour, IHandPoseProvider
    {
        const int XrJointCount = 26;
        const int RetargetJointCount = (int)TrackedJoint.JointCount;
        const string OpenXrSourceId = "OpenXR.Hands";

        sealed class SideState
        {
            public readonly Pose[] sourcePoses = new Pose[XrJointCount];
            public readonly bool[] sourceValidity = new bool[XrJointCount];
            public readonly Pose[] retargetPoses = new Pose[RetargetJointCount];
            public readonly bool[] retargetValidity = new bool[RetargetJointCount];
            public readonly float[] currentControls = CreateOpenControls();
            public readonly float[] targetControls = CreateOpenControls();
            public bool hasAcceptedFrame;
            public int missingFrames;
            public double lastSourceTimestamp = double.NegativeInfinity;
            public double lastArrivalRealtime = double.NegativeInfinity;
            public Vector3 wristWorldPosition;
            public Quaternion wristWorldRotation = Quaternion.identity;
            public string trackingOriginId = string.Empty;
        }

        [Header("Tracking")]
        [Tooltip("How many consecutive Dynamic updates may miss this hand before it is released to the next provider.")]
        [Range(1, 30)] public int maxMissingFrames = 5;
        [Range(0.016f, 0.5f)] public float smoothing = 0.08f;
        [Range(0.016f, 1f)] public float maximumFrameAgeSeconds = 0.15f;

        [Tooltip("XR tracking-space transform. If empty, the ControllerHandPair origin, parent, then this transform are used.")]
        public Transform trackingOrigin;

        [Header("Calibration")]
        [Tooltip("Use only per-side wrist offsets marked as measured in this profile.")]
        public HandTrackingCalibration handTrackingCalibration;
        [Tooltip("Fallback wrist offset in metres, expressed in the corrected wrist frame.")]
        public Vector3 wristPositionOffset = Vector3.zero;
        [Tooltip("Fallback orientation offset applied after the XR origin rotation.")]
        public Vector3 wristRotationOffsetEuler = Vector3.zero;

        readonly SideState _left = new SideState();
        readonly SideState _right = new SideState();
        XRHandSubsystem _subsystem;
        HandInputRouter _router;
        bool _subsystemRunning;

        public string ProviderName => "XR Hands";
        public string SourceCategory => "device";
        public bool IsSubsystemRunning => _subsystemRunning;
        public bool IsActive => isActiveAndEnabled && (HasFreshSample(_left) || HasFreshSample(_right));

        public float[] GetPose(SeatedHandSide side)
        {
            SideState state = GetSideState(side);
            return state != null && HasFreshSample(state) ? state.currentControls : null;
        }

        public bool TryGetWrist(
            SeatedHandSide side, out Vector3 worldPosition, out Quaternion worldRotation)
        {
            SideState state = GetSideState(side);
            if (state != null && HasFreshSample(state))
            {
                worldPosition = state.wristWorldPosition;
                worldRotation = state.wristWorldRotation;
                return true;
            }
            worldPosition = Vector3.zero;
            worldRotation = Quaternion.identity;
            return false;
        }

        void OnEnable()
        {
            BindRouter();
            BindSubsystem();
        }

        void OnDisable()
        {
            UnbindSubsystem();
            if (_router)
                _router.UnregisterProvider(this);
            _router = null;
            _left.hasAcceptedFrame = false;
            _right.hasAcceptedFrame = false;
        }

        void Update()
        {
            BindRouter();
            BindSubsystem();
            Smooth(_left, Time.deltaTime);
            Smooth(_right, Time.deltaTime);
        }

        /// <summary>
        /// Accepts one canonical XR Hands frame. Joint arrays are zero-based in
        /// Unity's official XRHandJointID order (Wrist, Palm, then the fingers).
        /// This seam is also used by deterministic tests and device adapters.
        /// </summary>
        public bool TrySubmitTrackingFrame(HandTrackingFrame frame)
        {
            SideState state = GetSideState(frame.side);
            if (!isActiveAndEnabled || state == null || frame.isMirrored ||
                !string.Equals(frame.inputSource, OpenXrSourceId, StringComparison.Ordinal) ||
                !IsFinite(frame.timestamp) || frame.timestamp <= state.lastSourceTimestamp ||
                !frame.wristPositionValid || !frame.wristRotationValid ||
                !IsFinite(frame.wristPosition) || !IsValidRotation(frame.wristRotation) ||
                frame.jointPoses == null || frame.jointPoses.Length != XrJointCount ||
                frame.jointValidity == null || frame.jointValidity.Length != XrJointCount ||
                !HandJointRetargeter.TryCopyXrJointPoseArray(
                    frame.jointPoses, frame.jointValidity,
                    state.retargetPoses, state.retargetValidity))
                return false;

            bool hasJoint = false;
            for (int i = 0; i < frame.jointValidity.Length; i++)
                hasJoint |= frame.jointValidity[i];
            if (!hasJoint)
                return false;

            Transform origin = ResolveTrackingOrigin();
            if (!origin || !HasUnitScale(origin.lossyScale))
                return false;

            Quaternion rawWorldRotation = (origin.rotation * frame.wristRotation).normalized;
            Vector3 rawWorldPosition = origin.TransformPoint(frame.wristPosition);
            if (!IsFinite(rawWorldPosition) || !IsValidRotation(rawWorldRotation))
                return false;

            Vector3 correctedWorldPosition;
            Quaternion correctedWorldRotation;
            HandTrackingCalibration.SideCalibration sideCalibration =
                handTrackingCalibration ? handTrackingCalibration.For(frame.side) : null;
            if (sideCalibration != null && sideCalibration.measured)
            {
                if (!sideCalibration.IsPlausible ||
                    (!string.IsNullOrWhiteSpace(handTrackingCalibration.trackingOriginId) &&
                     !string.Equals(handTrackingCalibration.trackingOriginId,
                         frame.trackingOriginId, StringComparison.Ordinal)) ||
                    !handTrackingCalibration.TryApplyWrist(frame.side,
                        rawWorldPosition, rawWorldRotation,
                        out correctedWorldPosition, out correctedWorldRotation))
                    return false;
            }
            else
            {
                correctedWorldRotation = rawWorldRotation * Quaternion.Euler(wristRotationOffsetEuler);
                correctedWorldPosition = rawWorldPosition + correctedWorldRotation * wristPositionOffset;
            }

            if (!IsFinite(correctedWorldPosition) || !IsValidRotation(correctedWorldRotation))
                return false;

            HandJointRetargeter.FillControls(
                state.targetControls, state.retargetPoses, state.retargetValidity,
                state.currentControls);
            if (sideCalibration != null && sideCalibration.measured)
                handTrackingCalibration.ApplyThumbBias(frame.side, state.targetControls);

            state.hasAcceptedFrame = true;
            state.missingFrames = 0;
            state.lastSourceTimestamp = frame.timestamp;
            state.lastArrivalRealtime = Time.realtimeSinceStartupAsDouble;
            state.wristWorldPosition = correctedWorldPosition;
            state.wristWorldRotation = correctedWorldRotation.normalized;
            state.trackingOriginId = frame.trackingOriginId ?? string.Empty;
            return true;
        }

        void BindRouter()
        {
            HandInputRouter router = GetComponent<HandInputRouter>();
            if (!router) router = GetComponentInParent<HandInputRouter>();
            if (_router == router)
                return;
            if (_router) _router.UnregisterProvider(this);
            _router = router;
            if (_router && isActiveAndEnabled)
                _router.RegisterProvider(this, true);
        }

        void BindSubsystem()
        {
            XRHandSubsystem current = null;
            XRGeneralSettings settings = XRGeneralSettings.Instance;
            XRManagerSettings manager = settings ? settings.Manager : null;
            if (manager != null && manager.activeLoader != null)
                current = manager.activeLoader.GetLoadedSubsystem<XRHandSubsystem>();

            if (_subsystem != current)
            {
                UnbindSubsystem();
                _subsystem = current;
                if (_subsystem != null)
                    _subsystem.updatedHands += OnUpdatedHands;
            }
            _subsystemRunning = _subsystem != null && _subsystem.running;
        }

        void UnbindSubsystem()
        {
            if (_subsystem != null)
                _subsystem.updatedHands -= OnUpdatedHands;
            _subsystem = null;
            _subsystemRunning = false;
        }

        void OnUpdatedHands(
            XRHandSubsystem subsystem,
            XRHandSubsystem.UpdateSuccessFlags flags,
            XRHandSubsystem.UpdateType updateType)
        {
            if (!isActiveAndEnabled || updateType != XRHandSubsystem.UpdateType.Dynamic)
                return;
            _subsystemRunning = subsystem != null && subsystem.running;
            if (!_subsystemRunning)
            {
                ReportMissing(_left);
                ReportMissing(_right);
                return;
            }

            ProcessHand(subsystem.leftHand, SeatedHandSide.Left, flags,
                XRHandSubsystem.UpdateSuccessFlags.LeftHandRootPose,
                XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints, _left);
            ProcessHand(subsystem.rightHand, SeatedHandSide.Right, flags,
                XRHandSubsystem.UpdateSuccessFlags.RightHandRootPose,
                XRHandSubsystem.UpdateSuccessFlags.RightHandJoints, _right);
        }

        void ProcessHand(
            XRHand hand, SeatedHandSide side,
            XRHandSubsystem.UpdateSuccessFlags flags,
            XRHandSubsystem.UpdateSuccessFlags rootFlag,
            XRHandSubsystem.UpdateSuccessFlags jointsFlag,
            SideState state)
        {
            if (!hand.isTracked || (flags & rootFlag) == 0 || (flags & jointsFlag) == 0)
            {
                ReportMissing(state);
                return;
            }

            Array.Clear(state.sourcePoses, 0, state.sourcePoses.Length);
            Array.Clear(state.sourceValidity, 0, state.sourceValidity.Length);
            for (int sourceIndex = 0; sourceIndex < XrJointCount; sourceIndex++)
            {
                XRHandJointID id = XRHandJointIDUtility.FromIndex(sourceIndex);
                if (hand.GetJoint(id).TryGetPose(out Pose pose))
                {
                    state.sourcePoses[sourceIndex] = pose;
                    state.sourceValidity[sourceIndex] = true;
                }
            }

            int wristIndex = XRHandJointID.Wrist.ToIndex();
            if (!state.sourceValidity[wristIndex])
            {
                ReportMissing(state);
                return;
            }

            Pose wrist = state.sourcePoses[wristIndex];
            Transform origin = ResolveTrackingOrigin();
            var frame = new HandTrackingFrame
            {
                timestamp = Time.realtimeSinceStartupAsDouble,
                side = side,
                trackingOriginId = origin ? origin.name : string.Empty,
                wristPosition = wrist.position,
                wristRotation = wrist.rotation,
                wristPositionValid = true,
                wristRotationValid = true,
                jointPoses = state.sourcePoses,
                jointValidity = state.sourceValidity,
                inputSource = OpenXrSourceId,
                validityWindow = maximumFrameAgeSeconds
            };
            if (!TrySubmitTrackingFrame(frame))
                ReportMissing(state);
        }

        void ReportMissing(SideState state)
        {
            state.missingFrames++;
            if (state.missingFrames >= Mathf.Max(1, maxMissingFrames))
                state.hasAcceptedFrame = false;
        }

        void Smooth(SideState state, float deltaTime)
        {
            if (!state.hasAcceptedFrame || !(deltaTime > 0f))
                return;
            float k = 1f - Mathf.Exp(-deltaTime / Mathf.Max(0.016f, smoothing));
            if (float.IsNaN(k) || float.IsInfinity(k)) k = 1f;
            for (int i = 0; i < 20; i++)
                state.currentControls[i] = Mathf.Lerp(
                    state.currentControls[i], state.targetControls[i], k);
        }

        bool HasFreshSample(SideState state)
        {
            if (!state.hasAcceptedFrame)
                return false;
            double age = Time.realtimeSinceStartupAsDouble - state.lastArrivalRealtime;
            return age >= 0d && age <= Mathf.Max(0.016f, maximumFrameAgeSeconds);
        }

        Transform ResolveTrackingOrigin()
        {
            if (trackingOrigin) return trackingOrigin;
            ControllerHandPair pair = GetComponent<ControllerHandPair>();
            if (pair && pair.trackingOrigin) return pair.trackingOrigin;
            if (transform.parent) return transform.parent;
            return transform;
        }

        SideState GetSideState(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _left :
            side == SeatedHandSide.Right ? _right : null;

        static float[] CreateOpenControls()
        {
            var controls = new float[20];
            for (int i = 3; i < controls.Length; i += 4)
                controls[i] = 0.5f;
            return controls;
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        static bool IsValidRotation(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;
        static bool HasUnitScale(Vector3 scale) =>
            IsFinite(scale.x) && IsFinite(scale.y) && IsFinite(scale.z) &&
            Mathf.Abs(scale.x - 1f) <= 0.0001f &&
            Mathf.Abs(scale.y - 1f) <= 0.0001f &&
            Mathf.Abs(scale.z - 1f) <= 0.0001f;
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
