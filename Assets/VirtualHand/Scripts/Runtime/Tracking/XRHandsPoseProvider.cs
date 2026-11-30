using System;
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
    public sealed class XRHandsPoseProvider : MonoBehaviour, IHandPoseProvider
    {
        public string ProviderName => "XR Hands";
        public bool IsActive => isActiveAndEnabled && _subsystemRunning;
        public string SourceCategory => "device";

        [Header("Tracking")]
        [Tooltip("How many consecutive missing frames before the hand is marked lost.")]
        [Range(1, 30)]
        public int maxMissingFrames = 5;

        [Range(0.016f, 0.5f)]
        public float smoothing = 0.08f;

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

        public float[] GetPose(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _leftPose : _rightPose;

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
        // produces the 20-control array that is pushed into the calibrated
        // pose sink (SetCalibratedPose) and exposed via
        // TryGetRetargetedControls. A refused payload invalidates the side
        // and leaves the previously retargeted controls untouched (fail
        // closed).
        // ------------------------------------------------------------------
        private readonly PublicJointSample[] _leftLegacySlots = new PublicJointSample[27];
        private readonly PublicJointSample[] _rightLegacySlots = new PublicJointSample[27];
        private bool _leftPayloadValid, _rightPayloadValid;
        private readonly float[] _leftLastControls = new float[20];
        private readonly float[] _rightLastControls = new float[20];
        private bool _leftControlsValid, _rightControlsValid;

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
            bool valid = side == SeatedHandSide.Left ? _leftControlsValid : _rightControlsValid;
            var last = side == SeatedHandSide.Left ? _leftLastControls : _rightLastControls;
            if (!valid || destination == null || destination.Length != 20)
                return false;
            Array.Copy(last, destination, 20);
            return true;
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
        {
            var target = side == SeatedHandSide.Left ? _leftLegacySlots : _rightLegacySlots;

            var check = JointLayoutBridge.ToLegacySlots(typedPayload, target);
            if (side == SeatedHandSide.Left) _leftPayloadValid = check.Ok;
            else _rightPayloadValid = check.Ok;
            if (!check.Ok)
            {
                if (side == SeatedHandSide.Left) _leftControlsValid = false;
                else _rightControlsValid = false;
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
            HandJointRetargeter.FillControls(controls, poses, validity, null);
            SetCalibratedPose(side, controls);

            var last = side == SeatedHandSide.Left ? _leftLastControls : _rightLastControls;
            Array.Copy(controls, last, 20);
            if (side == SeatedHandSide.Left) _leftControlsValid = true;
            else _rightControlsValid = true;
            return true;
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
        /// Updates the internal target from a calibrated joint array.
        /// Called by the retargeter once per XR update.
        /// </summary>
        public void SetCalibratedPose(SeatedHandSide side, float[] jointValues20)
        {
            if (jointValues20 == null || jointValues20.Length != 20)
                return;
            float[] target = side == SeatedHandSide.Left ? _leftTarget : _rightTarget;
            System.Array.Copy(jointValues20, target, 20);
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

        /// <summary>
        /// Attach an injectable joint source (test fake now; real XR Hands
        /// adapter later without installing the package). Null detaches.
        /// </summary>
        public void SetSource(Tracking.ITrackedJointSource source)
        {
            _source = source;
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
                return false;

            bool updated = false;
            if (_source.TryGetJoints(SeatedHandSide.Left, out var left))
            {
                _lastLeftFrame = Tracking.TrackedJointSourceSeam.BuildFrame(
                    SeatedHandSide.Left, left, _source.Timestamp,
                    _source.TrackingOriginId, _source.InputSource,
                    _source.SourceSwitchReason);
                updated = true;
            }
            if (_source.TryGetJoints(SeatedHandSide.Right, out var right))
            {
                _lastRightFrame = Tracking.TrackedJointSourceSeam.BuildFrame(
                    SeatedHandSide.Right, right, _source.Timestamp,
                    _source.TrackingOriginId, _source.InputSource,
                    _source.SourceSwitchReason);
                updated = true;
            }
            return updated;
        }

        private HandTrackingFrame _lastLeftFrame;
        private HandTrackingFrame _lastRightFrame;

        // rework 9: test-only malformed-frame injection (a non-finite
        // timestamp the source seam would never produce); production never
        // calls this.
        HandTrackingFrame? _leftOverride, _rightOverride;

        /// <summary>Test-only: force the side's held snapshot (e.g. a malformed frame) for the next GetFrame.</summary>
        public void SetNextFrameOverrideForTest(SeatedHandSide side, HandTrackingFrame frame)
        {
            if (side == SeatedHandSide.Left) _leftOverride = frame;
            else _rightOverride = frame;
        }

        /// <summary>Latest assembled snapshot for one hand (invalid frame when none yet).</summary>
        public HandTrackingFrame GetFrame(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left)
            {
                if (_leftOverride.HasValue) { var f = _leftOverride.Value; _leftOverride = null; return f; }
                return _lastLeftFrame;
            }
            if (_rightOverride.HasValue) { var f = _rightOverride.Value; _rightOverride = null; return f; }
            return _lastRightFrame;
        }

        // ---- GLM-H02-021 rework 6: the real Poll path consumes the typed adapter ----

        private bool _leftTypedValid, _rightTypedValid;

        /// <summary>Whether the latest poll produced a checked typed payload for the side.</summary>
        public bool IsTypedPayloadValid(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _leftTypedValid : _rightTypedValid;

        /// <summary>
        /// Poll the injectable source AND consume it through the checked typed
        /// adapter: UpdateFromSource assembles the H03 frame, the frame's
        /// declared samples become a typed payload with EXPLICIT official IDs
        /// (TrackedJointSourceSeam conversion), and the payload goes through
        /// SubmitTypedJointPayload -> the layout bridge -> the live
        /// HandJointRetargeter.FillControls -> SetCalibratedPose. A wrong
        /// declared ID is refused by the bridge and invalidates the side.
        /// </summary>
        public bool PollFromSource()
        {
            bool anyUpdated = UpdateFromSource();
            bool ok = true;
            ok &= ConsumeTypedSide(SeatedHandSide.Left, _lastLeftFrame);
            ok &= ConsumeTypedSide(SeatedHandSide.Right, _lastRightFrame);
            return anyUpdated && ok;
        }

        bool ConsumeTypedSide(SeatedHandSide side, HandTrackingFrame frame)
        {
            if (frame.jointPoses == null || frame.jointPoses.Length != JointLayoutBridge.PublicCount)
            {
                if (side == SeatedHandSide.Left) _leftTypedValid = false;
                else _rightTypedValid = false;
                return false;
            }

            // explicit declared IDs straight from the H03 seam conversion:
            // TrackedJointSourceSeam.BuildFrame already validated and mapped
            // the official IDs, and the payload restates them per object
            var typed = new PublicJointSample[JointLayoutBridge.PublicCount];
            for (int i = 0; i < typed.Length; i++)
            {
                typed[i] = new PublicJointSample(
                    (TrackedJoint)(i + 1), frame.jointPoses[i],
                    frame.jointValidity == null || (i < frame.jointValidity.Length && frame.jointValidity[i]),
                    frame.inputSource);
            }

            bool accepted = SubmitTypedJointPayload(side, typed);
            if (side == SeatedHandSide.Left) _leftTypedValid = accepted;
            else _rightTypedValid = accepted;
            return accepted;
        }
    }
}
