using System;
using Neuralife.VirtualHand.StreamTime;
using System.Collections.Generic;
using Neuralife.VirtualHand.Tracking;
using UnityEngine;

// Unity XR Hands 1.4.2 was NOT found in the Unity China Package Manager registry
// (packages.unity.cn) as of 2026-11-24.  The XR Management (4.4.1) and OpenXR
// (1.11.0) packages resolved correctly, so OpenXR-dependent controller tracking
// is available via ControllerGripPoseProvider.  Optical hand tracking through
// XRHandSubsystem remains blocked until the XR Hands package is available from
// a compatible registry.
//
// When the package becomes available, uncomment the using and the #if block
// below, then populate HandJointRetargeter.JointToElenaName with the calibrated
// mapping from XRHandJointID to Elena-native bone names.

// #define HAS_XR_HANDS  // uncomment when com.unity.xr.hands is installed
// using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Optional source-owned per-hand sequence identity consumed by the XR
    /// provider. Values must be non-negative and strictly increase inside the
    /// declared source epoch. This provider adjunct leaves the shared H03
    /// source seam unchanged.
    /// </summary>
    public interface ITrackedJointSequenceSource : Tracking.ITrackedJointSource
    {
        bool TryGetSourceSequence(SeatedHandSide side, out long sequence);
    }

    /// <summary>
    /// Accepted source identity kept alongside a provider frame. Revision is
    /// provider-local and never substitutes for SourceSequence.
    /// </summary>
    public struct TrackedSourceFrameIdentity
    {
        public SeatedHandSide hand;
        public string source;
        public string trackingOriginId;
        public long? sourceEpoch;
        public long? sourceSequence;
        public double timestamp;
        public bool isValid;
        public string provenance;
        public long revision;
    }

    /// <summary>Result of validating a normalized 20-channel calibrated pose write.</summary>
    public enum CalibratedPoseWriteStatus
    {
        Accepted = 0,
        InvalidHandSide = 1,
        InvalidLength = 2,
        NonFiniteValue = 3,
        OutOfNormalizedRange = 4
    }

    /// <summary>Progress for the opt-in per-side independent retargeting neutral capture.</summary>
    public enum IndependentRetargetingCalibrationState
    {
        NotCaptured = 0,
        CapturePending = 1,
        WaitingForCompleteChannels = 2,
        WaitingForNeutralPose = 3,
        Captured = 4
    }

    /// <summary>
    /// Optical hand-tracking provider that reads
    /// <c>XRHandSubsystem.updatedHands</c> and maps XRHandJoint poses
    /// to the Elena-native rig bones via a calibrated retargeter.
    ///
    /// When the XR Hands package is not installed, IsActive always returns
    /// false and the provider is inert 鈥?the hand system falls back to
    /// the next lower-priority provider (controller or keyboard).
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/XR Hands Pose Provider")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-20)]
    public sealed class XRHandsPoseProvider : MonoBehaviour, IHandPoseProvider
    {
        public string ProviderName => "XR Hands";
        public bool IsActive => isActiveAndEnabled && (_source != null
            ? _source.IsRunning && (HasAuthority(_leftStream) || HasAuthority(_rightStream))
            : _subsystemRunning);
        public string SourceCategory => _source == null ? "device" : _source.InputSource;

        [Header("Tracking")]
        [Tooltip("In IndependentJointAngles mode, how many accepted frames a missing channel holds before fading to neutral.")]
        [Range(1, 30)]
        public int maxMissingFrames = 5;

        [Range(0.016f, 0.5f)]
        public float smoothing = 0.08f;

        [Header("Retargeting")]
        [Tooltip("Selects the single 26-joint to 20-control mapping used by this provider. " +
                 "IndependentJointAngles is an evaluation candidate; existing scenes default to legacy.")]
        public HandJointRetargetingMode retargetingMode =
            HandJointRetargetingMode.LegacyPerFingerCurl;

        [Header("Calibration")]
        [Tooltip("Offset added to the tracked wrist position (local to the wrist).")]
        public Vector3 wristPositionOffset = Vector3.zero;

        [Tooltip("Euler offset applied to the tracked wrist rotation.")]
        public Vector3 wristRotationOffsetEuler = Vector3.zero;

        bool _subsystemRunning;
        int _leftMissing, _rightMissing;

        Vector3 _lastLeftWrist, _lastRightWrist;
        Quaternion _lastLeftRot = Quaternion.identity, _lastRightRot = Quaternion.identity;
        float[] _leftPose = new float[20], _rightPose = new float[20];
        float[] _leftTarget = new float[20], _rightTarget = new float[20];

        // A lease authorizes the previously retargeted pose without creating a new sample.
        // TryGetRetargetedControls remains a fresh-only diagnostic for the latest poll.
        public float[] GetPose(SeatedHandSide side)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return null;
            if (_source == null)
                return side == SeatedHandSide.Left ? _leftPose : _rightPose;
            if (!TryGetAcceptedFrame(side, out _, out _, out _))
                return null;
            return side == SeatedHandSide.Left ? _leftLastControls : _rightLastControls;
        }

        public bool TryGetWrist(SeatedHandSide side,
                                out Vector3 worldPosition,
                                out Quaternion worldRotation)
        {
            worldPosition = side == SeatedHandSide.Left ? _lastLeftWrist : _lastRightWrist;
            worldRotation = side == SeatedHandSide.Left ? _lastLeftRot : _lastRightRot;
            return _subsystemRunning;
        }

        void Start()
        {
#if HAS_XR_HANDS
            var subsystem = XRHandSubsystem.GetSubsystemsInManager();
            // On first valid subsystem we latch and poll.
            // (full implementation polls updatedHands)
#endif
            // When the package is absent we stay dormant.
        }

        void Update()
        {
#if HAS_XR_HANDS
            // Poll XRHandSubsystem.updatedHands, extract XRHandJoint poses,
            // retarget to Elena bones, and produce 20-control arrays.
            //
            // Stub: the real implementation requires the XR Hands package
            // and a concrete device.  Until then this provider is inert.
#endif
            // GLM-H02-021 rework 7: the production consumer of the injectable
            // source seam. Every real Unity tick polls the attached H03
            // source once and routes fresh-per-side frames through the checked
            // typed adapter -> layout bridge -> live retargeter sink. Without
            // an attached source this is a no-op and the provider stays inert.
            if (_source != null)
            {
                PollFromSource();
                return; // injected samples already went through the joint filter
            }

            float dt = Time.deltaTime;
            float k = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / Mathf.Max(0.016f, smoothing));
            if (float.IsNaN(k) || float.IsInfinity(k)) k = 1f;

            for (int i = 0; i < 20; i++)
            {
                _leftPose[i]  = Mathf.Lerp(_leftPose[i],  _leftTarget[i],  k);
                _rightPose[i] = Mathf.Lerp(_rightPose[i], _rightTarget[i], k);
            }
        }

        // ------------------------------------------------------------------
        // GLM-H02-021 rework 4: the production public-payload ingress.
        //
        // An XR/source integration submits an EXPLICIT 26-object typed
        // payload HERE: every PublicJointSample carries its own declared
        // official ID, validity and provenance, and the bridge refuses any
        // payload whose declared IDs contradict the canonical sequence
        // (including the legacy Palm=1/Wrist=2 mislabel) instead of
        // manufacturing IDs from array indices. Null per-joint validity can
        // not occur by construction — Valid is a typed field on the sample.
        //
        // On acceptance the bridged legacy table (enum-indexed, slot 0 empty)
        // is consumed by the LIVE retargeter: HandJointRetargeter.FillControls
        // produces the 20-control array that is pushed into the validated
        // calibrated pose sink (TrySetCalibratedPose) and exposed via
        // TryGetRetargetedControls. A refused payload invalidates the side
        // and leaves the previously retargeted controls untouched (fail
        // closed).
        // ------------------------------------------------------------------
        private readonly PublicJointSample[] _leftLegacySlots = new PublicJointSample[27];
        private readonly PublicJointSample[] _rightLegacySlots = new PublicJointSample[27];
        private bool _leftPayloadValid, _rightPayloadValid;
        private readonly float[] _leftLastControls = new float[20];
        private readonly float[] _rightLastControls = new float[20];
        private readonly bool[] _leftChannelValidity = new bool[20];
        private readonly bool[] _rightChannelValidity = new bool[20];
        private readonly int[] _leftChannelMissingFrames = new int[20];
        private readonly int[] _rightChannelMissingFrames = new int[20];
        private readonly float[] _leftChannelRecoveryOrigins = new float[20];
        private readonly float[] _rightChannelRecoveryOrigins = new float[20];
        private readonly bool[] _leftChannelRecoveryActive = new bool[20];
        private readonly bool[] _rightChannelRecoveryActive = new bool[20];
        private readonly float[] _leftNeutralReferenceControls = new float[20];
        private readonly float[] _rightNeutralReferenceControls = new float[20];
        private bool _leftNeutralReferenceValid, _rightNeutralReferenceValid;
        private IndependentRetargetingCalibrationState _leftNeutralCalibrationState;
        private IndependentRetargetingCalibrationState _rightNeutralCalibrationState;
        private bool _leftControlsValid, _rightControlsValid;
        private HandJointRetargetingMode _leftLastRetargetingMode;
        private HandJointRetargetingMode _rightLastRetargetingMode;

        /// <summary>Whether the latest submitted public payload for the side passed the bridge.</summary>
        public bool IsPayloadValid(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _leftPayloadValid : _rightPayloadValid;

        /// <summary>The bridged legacy slots for the side (read-only view).</summary>
        public PublicJointSample[] GetLegacySlots(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _leftLegacySlots : _rightLegacySlots;

        /// <summary>
        /// The 20-control retargeter output computed from the latest accepted
        /// payload for the side. Returns false (and leaves
        /// <paramref name="destination"/> untouched) when no payload has been
        /// accepted since the last refusal — fail closed.
        /// </summary>
        public bool TryGetRetargetedControls(SeatedHandSide side, float[] destination)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;
            bool valid = side == SeatedHandSide.Left ? _leftControlsValid : _rightControlsValid;
            var last = side == SeatedHandSide.Left ? _leftLastControls : _rightLastControls;
            if (!valid || destination == null || destination.Length != 20)
                return false;
            Array.Copy(last, destination, 20);
            return true;
        }

        /// <summary>
        /// Gets per-channel geometric computability for the latest accepted
        /// IndependentJointAngles frame. False entries may still have held
        /// fallback control values; this mask does not assert device or human
        /// measurement provenance.
        /// </summary>
        public bool TryGetRetargetedChannelValidity(SeatedHandSide side, bool[] destination)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;
            bool valid = side == SeatedHandSide.Left ? _leftControlsValid : _rightControlsValid;
            var lastMode = side == SeatedHandSide.Left
                ? _leftLastRetargetingMode : _rightLastRetargetingMode;
            var channelValidity = side == SeatedHandSide.Left
                ? _leftChannelValidity : _rightChannelValidity;
            if (!valid || lastMode != HandJointRetargetingMode.IndependentJointAngles ||
                destination == null || destination.Length != 20)
                return false;
            Array.Copy(channelValidity, destination, 20);
            return true;
        }

        /// <summary>
        /// Requests a per-side neutral-pose capture from the next frame where all
        /// 20 channels are computable in IndependentJointAngles mode. Hold the
        /// hand relaxed and open until the state becomes Captured. Flexion must
        /// be below 75% of the input range so the pose leaves usable closing range.
        /// A previous reference remains active while a replacement is pending;
        /// query HasIndependentRetargetingNeutralCapture to inspect that state.
        /// </summary>
        public bool RequestIndependentRetargetingNeutralCapture(SeatedHandSide side)
        {
            if ((side != SeatedHandSide.Left && side != SeatedHandSide.Right) ||
                retargetingMode != HandJointRetargetingMode.IndependentJointAngles)
                return false;

            SetNeutralCalibrationState(side,
                IndependentRetargetingCalibrationState.CapturePending);
            return true;
        }

        /// <summary>Returns the latest neutral-capture state for one side.</summary>
        public IndependentRetargetingCalibrationState GetIndependentRetargetingCalibrationState(
            SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left) return _leftNeutralCalibrationState;
            if (side == SeatedHandSide.Right) return _rightNeutralCalibrationState;
            return IndependentRetargetingCalibrationState.NotCaptured;
        }

        /// <summary>Whether one side currently has an active neutral reference.</summary>
        public bool HasIndependentRetargetingNeutralCapture(SeatedHandSide side)
            => side == SeatedHandSide.Left
                ? _leftNeutralReferenceValid
                : side == SeatedHandSide.Right && _rightNeutralReferenceValid;

        /// <summary>
        /// Clears one side's captured neutral reference. Subsequent independent
        /// frames use the uncalibrated candidate mapping until another capture.
        /// </summary>
        public bool ClearIndependentRetargetingNeutralCapture(SeatedHandSide side)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;

            var reference = side == SeatedHandSide.Left
                ? _leftNeutralReferenceControls : _rightNeutralReferenceControls;
            Array.Clear(reference, 0, reference.Length);
            if (side == SeatedHandSide.Left) _leftNeutralReferenceValid = false;
            else _rightNeutralReferenceValid = false;
            SetNeutralCalibrationState(side,
                IndependentRetargetingCalibrationState.NotCaptured);
            ResetChannelRecovery(side);
            return true;
        }

        bool HasNeutralReference(SeatedHandSide side)
            => side == SeatedHandSide.Left
                ? _leftNeutralReferenceValid : _rightNeutralReferenceValid;

        float[] NeutralReference(SeatedHandSide side)
            => side == SeatedHandSide.Left
                ? _leftNeutralReferenceControls : _rightNeutralReferenceControls;

        void SetNeutralReferenceValid(SeatedHandSide side, bool valid)
        {
            if (side == SeatedHandSide.Left) _leftNeutralReferenceValid = valid;
            else _rightNeutralReferenceValid = valid;
        }

        void SetNeutralCalibrationState(SeatedHandSide side,
            IndependentRetargetingCalibrationState state)
        {
            if (side == SeatedHandSide.Left) _leftNeutralCalibrationState = state;
            else _rightNeutralCalibrationState = state;
        }

        static bool IsNeutralCapturePending(IndependentRetargetingCalibrationState state)
            => state == IndependentRetargetingCalibrationState.CapturePending ||
               state == IndependentRetargetingCalibrationState.WaitingForCompleteChannels ||
               state == IndependentRetargetingCalibrationState.WaitingForNeutralPose;

        void ResetNeutralCalibrationForInputChange(SeatedHandSide side)
        {
            bool preserveRequest = IsNeutralCapturePending(
                GetIndependentRetargetingCalibrationState(side));
            var reference = NeutralReference(side);
            Array.Clear(reference, 0, reference.Length);
            SetNeutralReferenceValid(side, false);
            SetNeutralCalibrationState(side, preserveRequest
                ? IndependentRetargetingCalibrationState.CapturePending
                : IndependentRetargetingCalibrationState.NotCaptured);
            ResetChannelRecovery(side);
        }

        void ApplyIndependentNeutralCalibration(SeatedHandSide side,
            float[] controls, bool[] channelValidity)
        {
            var state = GetIndependentRetargetingCalibrationState(side);
            if (IsNeutralCapturePending(state))
            {
                bool complete = channelValidity != null && channelValidity.Length == 20;
                if (complete)
                    for (int channel = 0; channel < 20; channel++)
                        if (!channelValidity[channel])
                        {
                            complete = false;
                            break;
                        }

                if (!complete)
                {
                    SetNeutralCalibrationState(side,
                        IndependentRetargetingCalibrationState.WaitingForCompleteChannels);
                }
                else if (!IsNeutralCapturePose(controls))
                {
                    SetNeutralCalibrationState(side,
                        IndependentRetargetingCalibrationState.WaitingForNeutralPose);
                }
                else
                {
                    Array.Copy(controls, NeutralReference(side), 20);
                    SetNeutralReferenceValid(side, true);
                    SetNeutralCalibrationState(side,
                        IndependentRetargetingCalibrationState.Captured);
                    ApplyNeutralReference(controls, channelValidity, NeutralReference(side));
                    return;
                }
            }

            if (HasNeutralReference(side))
                ApplyNeutralReference(controls, channelValidity, NeutralReference(side));
        }

        static bool IsNeutralCapturePose(float[] controls)
        {
            if (controls == null || controls.Length != 20) return false;
            for (int channel = 0; channel < 20; channel++)
            {
                float value = controls[channel];
                if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f || value > 1f)
                    return false;
                if (channel % 4 != 3 && value > 0.75f)
                    return false;
            }
            return true;
        }

        static void ApplyNeutralReference(float[] controls, bool[] channelValidity,
            float[] neutralReference)
        {
            if (controls == null || controls.Length != 20 ||
                channelValidity == null || channelValidity.Length != 20 ||
                neutralReference == null || neutralReference.Length != 20)
                return;

            for (int channel = 0; channel < 20; channel++)
            {
                // Missing channels already contain the last accepted output pose.
                // Leave those output values alone; only newly measured values are
                // transformed from input-relative to neutral-relative controls.
                if (!channelValidity[channel]) continue;

                float measured = controls[channel];
                float reference = neutralReference[channel];
                if (channel % 4 == 3)
                {
                    // Spread and opposition are centered controls. Preserve the
                    // candidate's angular sensitivity while zeroing the neutral
                    // input offset instead of exaggerating the remaining range.
                    controls[channel] = Mathf.Clamp01(0.5f + measured - reference);
                }
                else
                {
                    // Flexion closes from neutral to the input's full-flexion
                    // endpoint. Normalize only the remaining measured range.
                    float availableRange = Mathf.Max(1e-4f, 1f - reference);
                    controls[channel] = Mathf.Clamp01((measured - reference) / availableRange);
                }
            }
        }

        /// <summary>
        /// Ingest an explicit 26-object typed payload (object i declares its
        /// own official ID, validity and provenance) through the joint layout
        /// bridge, then feed the bridged legacy table to the live
        /// <see cref="HandJointRetargeter.FillControls"/> production path.
        /// A refused payload (wrong length, sentinel ID, mislabelled
        /// sequence) invalidates the side and does not touch the retargeted
        /// controls of the previous acceptance.
        /// </summary>
        public bool SubmitTypedJointPayload(SeatedHandSide side, PublicJointSample[] typedPayload)
            => _source == null && RetargetTypedPayload(side, typedPayload);

        bool RetargetTypedPayload(SeatedHandSide side, PublicJointSample[] typedPayload)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;

            var target = side == SeatedHandSide.Left ? _leftLegacySlots : _rightLegacySlots;

            var check = JointLayoutBridge.ToLegacySlots(typedPayload, target);
            if (side == SeatedHandSide.Left) _leftPayloadValid = check.Ok;
            else _rightPayloadValid = check.Ok;
            if (!check.Ok)
            {
                if (side == SeatedHandSide.Left)
                {
                    _leftControlsValid = false;
                    Array.Clear(_leftChannelValidity, 0, 20);
                }
                else
                {
                    _rightControlsValid = false;
                    Array.Clear(_rightChannelValidity, 0, 20);
                }
                ResetChannelRecovery(side);
                return false;
            }

            // production wiring: enum-indexed consumption of the bridged table
            var poses = new Pose[(int)TrackedJointLayout.JointCount];
            var validity = new bool[(int)TrackedJointLayout.JointCount];
            for (int slot = 1; slot <= JointLayoutBridge.PublicCount; slot++)
            {
                poses[slot] = target[slot].Value;
                validity[slot] = target[slot].Valid;
            }

            var controls = new float[20];
            bool havePrevious;
            if (_source == null)
                havePrevious = side == SeatedHandSide.Left
                    ? _leftControlsValid : _rightControlsValid;
            else
                havePrevious = Finite(Stream(side).LastAccepted);
            var last = side == SeatedHandSide.Left ? _leftLastControls : _rightLastControls;
            var lastMode = side == SeatedHandSide.Left
                ? _leftLastRetargetingMode : _rightLastRetargetingMode;
            if (!havePrevious || lastMode != retargetingMode)
                ResetChannelRecovery(side);
            var fallback = havePrevious && lastMode == retargetingMode ? last : null;
            var channelValidity = side == SeatedHandSide.Left
                ? _leftChannelValidity : _rightChannelValidity;
            Array.Clear(channelValidity, 0, channelValidity.Length);
            if (retargetingMode == HandJointRetargetingMode.IndependentJointAngles)
            {
                HandJointRetargeter.FillIndependentControlsWithValidity(
                    controls, poses, validity, fallback, channelValidity);
                ApplyIndependentNeutralCalibration(side, controls, channelValidity);
                ApplyMissingChannelRecovery(side, controls, channelValidity);
            }
            else
                HandJointRetargeter.FillControls(controls, poses, validity, fallback);
            if (!TrySetCalibratedPose(side, controls, out _))
            {
                if (side == SeatedHandSide.Left)
                    _leftPayloadValid = _leftControlsValid = false;
                else
                    _rightPayloadValid = _rightControlsValid = false;
                Array.Clear(channelValidity, 0, channelValidity.Length);
                ResetChannelRecovery(side);
                return false;
            }

            Array.Copy(controls, last, 20);
            if (side == SeatedHandSide.Left)
            {
                _leftControlsValid = true;
                _leftLastRetargetingMode = retargetingMode;
            }
            else
            {
                _rightControlsValid = true;
                _rightLastRetargetingMode = retargetingMode;
            }
            return true;
        }

        void ResetChannelRecovery(SeatedHandSide side)
        {
            var missing = side == SeatedHandSide.Left
                ? _leftChannelMissingFrames : _rightChannelMissingFrames;
            var origins = side == SeatedHandSide.Left
                ? _leftChannelRecoveryOrigins : _rightChannelRecoveryOrigins;
            var active = side == SeatedHandSide.Left
                ? _leftChannelRecoveryActive : _rightChannelRecoveryActive;
            Array.Clear(missing, 0, missing.Length);
            Array.Clear(origins, 0, origins.Length);
            Array.Clear(active, 0, active.Length);
        }

        void ApplyMissingChannelRecovery(SeatedHandSide side, float[] controls,
                                         bool[] channelValidity)
        {
            var missing = side == SeatedHandSide.Left
                ? _leftChannelMissingFrames : _rightChannelMissingFrames;
            var origins = side == SeatedHandSide.Left
                ? _leftChannelRecoveryOrigins : _rightChannelRecoveryOrigins;
            var active = side == SeatedHandSide.Left
                ? _leftChannelRecoveryActive : _rightChannelRecoveryActive;
            int holdFrames = Mathf.Clamp(maxMissingFrames, 1, 30);

            for (int channel = 0; channel < 20; channel++)
            {
                if (channelValidity[channel])
                {
                    missing[channel] = 0;
                    active[channel] = false;
                    continue;
                }

                if (!active[channel])
                {
                    origins[channel] = controls[channel];
                    active[channel] = true;
                    missing[channel] = 0;
                }
                if (missing[channel] < int.MaxValue)
                    missing[channel]++;
                if (missing[channel] <= holdFrames)
                    continue;

                float release = Mathf.Clamp01((missing[channel] - holdFrames) /
                                              (float)holdFrames);
                float neutral = channel % 4 == 3 ? 0.5f : 0f;
                controls[channel] = Mathf.Lerp(origins[channel], neutral, release);
            }
        }

        /// <summary>
        /// Typed-payload builder requiring EXPLICIT source IDs (rework 5):
        /// the caller declares the official joint ID for every object — the
        /// builder never derives an ID from the array index. A null/mismatched
        /// validity array marks every joint INVALID (fail closed); validity
        /// never defaults to true.
        /// </summary>
        public static PublicJointSample[] BuildTypedPayload(
            Pose[] jointPoses, TrackedJoint[] declaredIds, bool[] validity, string provenance)
        {
            if (jointPoses == null || jointPoses.Length != JointLayoutBridge.PublicCount)
                throw new ArgumentException("jointPoses must hold exactly 26 poses");
            if (declaredIds == null || declaredIds.Length != JointLayoutBridge.PublicCount)
                throw new ArgumentException("declaredIds must hold exactly 26 official joint IDs");
            var payload = new PublicJointSample[JointLayoutBridge.PublicCount];
            for (int i = 0; i < payload.Length; i++)
            {
                bool valid = validity != null && validity.Length == jointPoses.Length && validity[i];
                payload[i] = new PublicJointSample(declaredIds[i], jointPoses[i], valid, provenance);
            }
            return payload;
        }

        /// <summary>
        /// The canonical declared-ID list (Wrist=1 .. LittleTip=26) for sources
        /// that genuinely emit the official sequence — passed explicitly, so
        /// the call site still states where the IDs come from.
        /// </summary>
        public static TrackedJoint[] CanonicalDeclaredIds()
        {
            var ids = new TrackedJoint[JointLayoutBridge.PublicCount];
            for (int i = 0; i < ids.Length; i++) ids[i] = (TrackedJoint)(i + 1);
            return ids;
        }

        /// <summary>
        /// Compatibility wrapper that updates the internal target from a
        /// calibrated array when the normalized 20-channel contract is valid.
        /// Use <see cref="TrySetCalibratedPose"/> to inspect a refusal reason.
        /// </summary>
        public void SetCalibratedPose(SeatedHandSide side, float[] jointValues20)
        {
            TrySetCalibratedPose(side, jointValues20, out _);
        }

        /// <summary>
        /// Atomically validates and writes a normalized 20-channel control pose.
        /// On refusal, the existing target is left unchanged and the returned
        /// status identifies the invalid input condition.
        /// </summary>
        public bool TrySetCalibratedPose(SeatedHandSide side, float[] jointValues20,
                                         out CalibratedPoseWriteStatus status)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
            {
                status = CalibratedPoseWriteStatus.InvalidHandSide;
                return false;
            }
            if (jointValues20 == null || jointValues20.Length != 20)
            {
                status = CalibratedPoseWriteStatus.InvalidLength;
                return false;
            }
            for (int i = 0; i < jointValues20.Length; i++)
            {
                float value = jointValues20[i];
                if (float.IsNaN(value) || float.IsInfinity(value))
                {
                    status = CalibratedPoseWriteStatus.NonFiniteValue;
                    return false;
                }
                if (value < 0f || value > 1f)
                {
                    status = CalibratedPoseWriteStatus.OutOfNormalizedRange;
                    return false;
                }
            }

            float[] target = side == SeatedHandSide.Left ? _leftTarget : _rightTarget;
            System.Array.Copy(jointValues20, target, 20);
            status = CalibratedPoseWriteStatus.Accepted;
            return true;
        }

        public void SetWrist(SeatedHandSide side, Vector3 worldPos, Quaternion worldRot)
        {
            if (side == SeatedHandSide.Left)
            {
                _lastLeftWrist = worldPos;
                _lastLeftRot = worldRot * Quaternion.Euler(wristRotationOffsetEuler);
            }
            else
            {
                _lastRightWrist = worldPos;
                _lastRightRot = worldRot * Quaternion.Euler(wristRotationOffsetEuler);
            }
        }

        // ---- GLM-H03-011: injectable source seam (package-free) ----

        private Tracking.ITrackedJointSource _source;
        bool _measuredSource;
        IHandStreamClock _clock = new SystemHandStreamClock();
        readonly StreamSide _leftStream = new StreamSide();
        readonly StreamSide _rightStream = new StreamSide();

        sealed class StreamSide
        {
            internal SegmentController Segment;
            internal TrackingStabilityFilter Filter;
            internal double LatestSeen = double.NegativeInfinity;
            internal double LastAccepted = double.NegativeInfinity;
            internal string Source, Origin;
            internal long Accepted, Epoch;
            internal long LatestSourceSequence;
            internal bool HasLatestSourceSequence;
            internal long DeclaredEpoch = -1;
            internal HandTrackingFrame AcceptedFrame;
            internal TrackedSourceFrameIdentity AcceptedSourceIdentity;
        }

        StreamSide Stream(SeatedHandSide side) => side == SeatedHandSide.Left ? _leftStream : _rightStream;

        static bool HasAuthority(StreamSide stream) => stream.Segment?.CheckTimeout() == SegmentState.Open;

        /// <summary>Number of distinct input samples accepted on the given side.</summary>
        public long AcceptedSamples(SeatedHandSide side) => Stream(side).Accepted;

        internal bool TryGetAcceptedFrame(SeatedHandSide side, out HandTrackingFrame frame,
                                          out long epoch, out long revision)
        {
            frame = default;
            epoch = revision = 0;
            if ((side != SeatedHandSide.Left && side != SeatedHandSide.Right) ||
                !isActiveAndEnabled || _source == null || !_source.IsRunning)
                return false;

            var stream = Stream(side);
            if (!HasAuthority(stream))
                return false;

            frame = stream.AcceptedFrame;
            epoch = stream.Epoch;
            revision = stream.Accepted;
            return true;
        }

        internal bool IsMeasuredFrame(in HandTrackingFrame frame) =>
            _measuredSource && !frame.isMirrored &&
            HasMeasuredSourceIdentity(frame);

        bool HasMeasuredSourceIdentity(in HandTrackingFrame frame)
        {
            if ((frame.side != SeatedHandSide.Left && frame.side != SeatedHandSide.Right) ||
                !string.Equals(frame.inputSource, "device", StringComparison.Ordinal))
                return false;

            TrackedSourceFrameIdentity identity = Stream(frame.side).AcceptedSourceIdentity;
            return identity.isValid && identity.hand == frame.side &&
                identity.timestamp == frame.timestamp &&
                identity.sourceEpoch.HasValue && identity.sourceEpoch.Value >= 0 &&
                identity.sourceSequence.HasValue && identity.sourceSequence.Value >= 0 &&
                string.Equals(identity.source, frame.inputSource, StringComparison.Ordinal);
        }

        /// <summary>
        /// Read the accepted source identity for a hand. The provider-local
        /// Revision is distinct from the source-owned sequence.
        /// </summary>
        public bool TryGetAcceptedSourceFrameIdentity(SeatedHandSide side,
            out TrackedSourceFrameIdentity identity)
        {
            identity = default;
            if ((side != SeatedHandSide.Left && side != SeatedHandSide.Right) ||
                !isActiveAndEnabled || _source == null || !_source.IsRunning)
                return false;

            var stream = Stream(side);
            if (!HasAuthority(stream) || !stream.AcceptedSourceIdentity.isValid)
                return false;
            identity = stream.AcceptedSourceIdentity;
            return true;
        }

        /// <summary>Use the replay clock before attaching the first source.</summary>
        public void SetStreamClock(IHandStreamClock clock)
        {
            if (_source != null)
                throw new InvalidOperationException("Set the clock before attaching a tracked source.");
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        static void ResetStream(StreamSide stream)
        {
            stream.Segment?.ResetSegment();
            stream.Filter = null;
            stream.LastAccepted = double.NegativeInfinity;
            stream.AcceptedFrame = default;
            stream.AcceptedSourceIdentity = default;
        }

        static void ResetSourceSequence(StreamSide stream)
        {
            stream.LatestSourceSequence = 0;
            stream.HasLatestSourceSequence = false;
        }

        /// <summary>Attach a display/replay source. Its label alone cannot grant contact authority.</summary>
        public void SetSource(ITrackedJointSource source) => AttachSource(source, false);

        /// <summary>Called by the host's trusted device integration after it verifies source provenance.</summary>
        internal void SetMeasuredSource(ITrackedJointSource source) => AttachSource(source, true);

        /// <summary>
        /// The source currently attached, or null. Read-only identity so a
        /// caller can prove it owns the route before detaching it, instead of
        /// blind-clearing a route that may belong to a live device.
        /// </summary>
        internal ITrackedJointSource AttachedSource => _source;

        /// <summary>True when the attached source came through the trusted device path.</summary>
        internal bool AttachedSourceIsMeasured => _measuredSource;

        void AttachSource(ITrackedJointSource source, bool measured)
        {
            if (ReferenceEquals(_source, source) && _measuredSource == measured) return;
            _source = source;
            _measuredSource = measured;
            ResetNeutralCalibrationForInputChange(SeatedHandSide.Left);
            ResetNeutralCalibrationForInputChange(SeatedHandSide.Right);
            ResetStream(_leftStream);
            ResetStream(_rightStream);
            _leftStream.Segment = new SegmentController(_clock, 0.25);
            _rightStream.Segment = new SegmentController(_clock, 0.25);
            _leftStream.LatestSeen = _rightStream.LatestSeen = double.NegativeInfinity;
            _leftStream.DeclaredEpoch = _rightStream.DeclaredEpoch = -1;
            _leftStream.Source = _rightStream.Source = null;
            ResetSourceSequence(_leftStream);
            ResetSourceSequence(_rightStream);
            _leftTypedValid = _rightTypedValid = _leftControlsValid = _rightControlsValid = false;
        }

        void OnDisable()
        {
            ResetStream(_leftStream);
            ResetStream(_rightStream);
            _leftTypedValid = _rightTypedValid = _leftControlsValid = _rightControlsValid = false;
        }

        /// <summary>
        /// Pull the latest data from the attached source once and store the
        /// resulting HandTrackingFrame snapshot. Returns false (and leaves the
        /// previous state untouched) when no source is attached, the source has
        /// stopped, or it has no newer data. The per-hand TryGetJoints boolean
        /// is authoritative: false with non-null samples is treated as "no
        /// newer data" and never ingested. Frame provenance (tracking origin,
        /// input source) is passed through verbatim from what the source
        /// declares — never hardcoded, and a device label appears only when
        /// the source itself declares one. Does not claim device capability.
        /// </summary>
        public bool UpdateFromSource()
        {
            if (_source == null || !_source.IsRunning)
            {
                // rework 7: a stopped source produces nothing fresh on either
                // side — the previously accepted payloads/controls are no
                // longer backed by live data and must not survive as fresh
                _leftFreshThisPoll = false;
                _rightFreshThisPoll = false;
                _leftPayloadValid = false;
                _rightPayloadValid = false;
                _leftControlsValid = false;
                _rightControlsValid = false;
                return false;
            }

            _leftFreshThisPoll = ReadSide(SeatedHandSide.Left, ref _lastLeftFrame,
                out _leftPolledEpoch, out _leftPolledSequence);
            _rightFreshThisPoll = ReadSide(SeatedHandSide.Right, ref _lastRightFrame,
                out _rightPolledEpoch, out _rightPolledSequence);
            return _leftFreshThisPoll || _rightFreshThisPoll;
        }

        bool ReadSide(SeatedHandSide side, ref HandTrackingFrame frame,
            out long? epoch, out long? sequence)
        {
            bool fresh = _source.TryGetJoints(side, out var samples);
            epoch = (_source as ITrackedJointEpochSource)?.GetSourceEpoch(side);
            sequence = null;
            if (fresh)
            {
                if (_source is ITrackedJointSequenceSource sequenceSource &&
                    sequenceSource.TryGetSourceSequence(side, out long declaredSequence))
                    sequence = declaredSequence;
                frame = TrackedJointSourceSeam.BuildFrame(side, samples, _source.Timestamp,
                    _source.TrackingOriginId, _source.InputSource);
            }
            return fresh;
        }

        // rework 7: per-side freshness from the source's OWN TryGetJoints
        // boolean — the authoritative "new data this poll" signal. A cached
        // frame without this flag is a stale snapshot, never recycled.
        private bool _leftFreshThisPoll, _rightFreshThisPoll;
        private long? _leftPolledEpoch, _rightPolledEpoch;
        private long? _leftPolledSequence, _rightPolledSequence;

        private HandTrackingFrame _lastLeftFrame;
        private HandTrackingFrame _lastRightFrame;

        /// <summary>Latest assembled snapshot for one hand (invalid frame when none yet).</summary>
        public HandTrackingFrame GetFrame(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _lastLeftFrame : _lastRightFrame;

        // ---- GLM-H02-021 rework 6: the real Poll path consumes the typed adapter ----

        private bool _leftTypedValid, _rightTypedValid;

        /// <summary>Whether the latest poll produced a checked typed payload for the side.</summary>
        public bool IsTypedPayloadValid(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _leftTypedValid : _rightTypedValid;

        /// <summary>
        /// Poll the injectable source AND consume it through the checked typed
        /// adapter (rework 7): UpdateFromSource pulls fresh-per-side data
        /// through the H03 seam, and ONLY a side that actually produced a new
        /// frame is consumed — a stale side is never recycled into the
        /// bridge. The consumed payload is the frame's DECLARED typed payload
        /// (the source's own official IDs, captured by BuildFrame) — no
        /// positional i+1 reconstruction, and a null validity is impossible
        /// by construction (Valid is a typed field). When the source has no
        /// new data for a side or has stopped, that side's FRESH CONTROLS are
        /// invalidated (not just the typed-validity flag): the previous
        /// acceptance must never survive as fresh output.
        /// Returns true when at least one side produced a new accepted frame.
        /// </summary>
        public bool PollFromSource()
        {
            UpdateFromSource();

            bool leftConsumed = ConsumeTypedSide(SeatedHandSide.Left, _lastLeftFrame,
                _leftFreshThisPoll, _leftPolledEpoch, _leftPolledSequence);
            bool rightConsumed = ConsumeTypedSide(SeatedHandSide.Right, _lastRightFrame,
                _rightFreshThisPoll, _rightPolledEpoch, _rightPolledSequence);
            return leftConsumed || rightConsumed;
        }

        bool ConsumeTypedSide(SeatedHandSide side, HandTrackingFrame frame,
            bool freshThisPoll, long? polledEpoch, long? polledSequence)
        {
            bool isLeft = side == SeatedHandSide.Left;
            if (isLeft) _leftPayloadValid = _leftTypedValid = _leftControlsValid = false;
            else _rightPayloadValid = _rightTypedValid = _rightControlsValid = false;
            var stream = Stream(side);

            if (_source == null || !_source.IsRunning)
            {
                ResetStream(stream);
                stream.LatestSeen = double.NegativeInfinity;
                return false;
            }

            if (polledEpoch.HasValue)
            {
                long declaredEpoch = polledEpoch.Value;
                if (declaredEpoch < 0 || declaredEpoch < stream.DeclaredEpoch)
                {
                    ResetStream(stream);
                    return false;
                }
                if (declaredEpoch != stream.DeclaredEpoch)
                {
                    ResetStream(stream);
                    ResetSourceSequence(stream);
                    stream.DeclaredEpoch = declaredEpoch;
                    stream.LatestSeen = double.NegativeInfinity;
                }
            }

            // Poll the monotonic deadline even if the source produces no callback.
            if (stream.Segment.CheckTimeout() == SegmentState.TimedOut)
                ResetStream(stream);
            if (!freshThisPoll)
                return false;

            if (!Finite(frame.timestamp) || frame.timestamp < 0 ||
                string.IsNullOrWhiteSpace(frame.trackingOriginId) ||
                string.IsNullOrWhiteSpace(frame.inputSource))
            {
                ResetStream(stream);
                return false;
            }

            if (frame.trackingOriginId != stream.Origin || frame.inputSource != stream.Source)
            {
                bool inputSpaceChanged = !string.IsNullOrEmpty(stream.Source) &&
                    (frame.inputSource != stream.Source ||
                     frame.trackingOriginId != stream.Origin);
                ResetStream(stream);
                ResetSourceSequence(stream);
                if (inputSpaceChanged)
                    ResetNeutralCalibrationForInputChange(side);
                stream.Origin = frame.trackingOriginId;
                stream.Source = frame.inputSource;
                stream.LatestSeen = double.NegativeInfinity;
            }
            if (frame.timestamp <= stream.LatestSeen)
                return false;
            stream.LatestSeen = frame.timestamp;

            if (_source is ITrackedJointSequenceSource && !polledSequence.HasValue)
            {
                ResetStream(stream);
                return false;
            }
            if (polledSequence.HasValue)
            {
                long sequence = polledSequence.Value;
                if (sequence < 0)
                {
                    ResetStream(stream);
                    return false;
                }
                if (stream.HasLatestSourceSequence && sequence <= stream.LatestSourceSequence)
                    return false;
                stream.LatestSourceSequence = sequence;
                stream.HasLatestSourceSequence = true;
            }

            var declared = frame.declaredTypedPayload;
            if (!JointLayoutBridge.ValidatePayload(declared).Ok || !frame.AnyJointValid)
            {
                ResetStream(stream);
                return false;
            }

            var positions = new Vector3[JointLayoutBridge.PublicCount];
            var rotations = new Quaternion[JointLayoutBridge.PublicCount];
            for (int i = 0; i < declared.Length; i++)
            {
                var joint = declared[i];
                if (!joint.Valid)
                {
                    rotations[i] = Quaternion.identity;
                    continue;
                }
                var rotation = joint.Value.rotation;
                var position = joint.Value.position;
                var normSquared = Quaternion.Dot(rotation, rotation);
                if (!Finite(position.x) || !Finite(position.y) || !Finite(position.z) ||
                    !Finite(normSquared) || normSquared < 1e-10f)
                {
                    ResetStream(stream);
                    return false;
                }
                positions[i] = position;
                rotations[i] = Quaternion.Normalize(rotation);
            }

            // The first frame is a pass-through in the existing filter. Only
            // subsequent frames use elapsed source time, never host arrival time.
            double dt = stream.Filter == null ? 1.0 / 60.0 : frame.timestamp - stream.LastAccepted;
            stream.Filter ??= new TrackingStabilityFilter(JointLayoutBridge.PublicCount);
            stream.Filter.ProcessWithRotations(positions, rotations, frame.jointValidity, dt);

            var filtered = new PublicJointSample[declared.Length];
            for (int i = 0; i < declared.Length; i++)
            {
                var joint = declared[i];
                var pose = joint.Valid
                    ? new Pose(stream.Filter.FilteredPosition(i), stream.Filter.FilteredRotation(i))
                    : joint.Value;
                filtered[i] = new PublicJointSample(joint.Id, pose, joint.Valid, joint.Provenance);
            }
            if (!RetargetTypedPayload(side, filtered))
            {
                ResetStream(stream);
                return false;
            }

            stream.LastAccepted = frame.timestamp;
            stream.AcceptedFrame = frame;
            stream.Accepted++;
            stream.AcceptedSourceIdentity = new TrackedSourceFrameIdentity
            {
                hand = side,
                source = frame.inputSource,
                trackingOriginId = frame.trackingOriginId,
                sourceEpoch = polledEpoch,
                sourceSequence = polledSequence,
                timestamp = frame.timestamp,
                isValid = true,
                provenance = frame.inputSource,
                revision = stream.Accepted,
            };
            if (stream.Segment.State != SegmentState.Open)
            {
                stream.Epoch++;
                stream.Segment.TryOpen(side + "-" + stream.Epoch, stream.Source + ":" + stream.Origin);
            }
            stream.Segment.Touch();
            if (isLeft) _leftTypedValid = true;
            else _rightTypedValid = true;
            return true;
        }

        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
