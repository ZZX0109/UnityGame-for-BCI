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
            // rework 9: bilateral poll observability — the composition root
            // must pull the shared provider exactly once per frame; tests
            // assert this count
            ++PollCount;
            if (_source == null || !_source.IsRunning)
                return false;

            bool updated = false;
            if (_source.TryGetJoints(SeatedHandSide.Left, out var left))
            {
                _lastLeftFrame = Tracking.TrackedJointSourceSeam.BuildFrame(
                    SeatedHandSide.Left, left, _source.Timestamp,
                    _source.TrackingOriginId, _source.InputSource);
                updated = true;
            }
            if (_source.TryGetJoints(SeatedHandSide.Right, out var right))
            {
                _lastRightFrame = Tracking.TrackedJointSourceSeam.BuildFrame(
                    SeatedHandSide.Right, right, _source.Timestamp,
                    _source.TrackingOriginId, _source.InputSource);
                updated = true;
            }
            return updated;
        }

        private HandTrackingFrame _lastLeftFrame;
        private HandTrackingFrame _lastRightFrame;

        /// <summary>rework 9: how many times the bilateral provider has been pulled (composition-root single-poll evidence).</summary>
        public long PollCount { get; private set; }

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
    }
}
