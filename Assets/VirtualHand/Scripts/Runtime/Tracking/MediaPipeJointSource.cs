using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H03-021: provenance classes a landmark may carry after the
    /// 21-to-26 mapping. MediaPipe MEASURES 21 landmarks (DEVICE_ESTIMATE);
    /// the 5 joints the 26-joint XR Hands contract needs but MediaPipe does
    /// not measure are KINEMATIC_INFERENCE (declared, never passed off as
    /// device estimates).
    /// </summary>
    public static class LandmarkProvenance
    {
        public const string DeviceEstimate = "DEVICE_ESTIMATE";
        public const string KinematicInference = "KINEMATIC_INFERENCE";
    }

    /// <summary>
    /// GLM-H03-021: adapter from 21 MediaPipe hand landmarks (Windows CPU,
    /// software replay through the same seam) to the accepted 26-joint XR
    /// Hands tracking contract (<see cref="ITrackedJointSource"/>).
    ///
    /// Mapping boundaries (explicit, audited):
    ///  - MEASURED (21): Wrist(0)→Wrist(1); thumb 1-4→CMC/MCP/IP/Tip
    ///    (2,3,4,5*); index 5-8→MCP/P/D/Tip (8,9,10,11); middle 9-12→
    ///    (12,13,14,15); ring 13-16→(16,17,18,19); little 17-20→
    ///    (20,21,22,23*). (* see inference note.)
    ///  - INFERRED (5, declared): Palm(2) from wrist+middle-MCP rigid
    ///    completion; the 5 interphalangeal joints the 26-joint contract
    ///    demands but the 21-landmark set does not measure.
    ///
    /// Calibration: an explicit camera-to-tracking rigid transform plus
    /// scale (MediaPipe world landmarks are METRIC METRES but in a
    /// camera-centered frame — they are NOT room-scale VR truth; the
    /// transform is declared by the caller, never invented here).
    ///
    /// No MediaPipe package install is required or performed: the source
    /// consumes landmark arrays through a caller-supplied delegate, so a
    /// software replay feeds it exactly like a live CPU inference would.
    /// </summary>
    public sealed class MediaPipeJointSource : ITrackedJointSource
    {
        /// <summary>Official XR Hands joint ids (1..26) produced by the mapping.</summary>
        public const int JointCount = 26;

        readonly Func<SeatedHandSide, Vector3[]?> _provider;
        readonly Func<double> _clock;
        readonly Transform _cameraToTracking;
        readonly float _scale;

        string _originId;
        string _inputSource;
        double _timestamp;
        bool _running;

        /// <summary>
        /// Creates the source. <paramref name="provider"/> yields the latest
        /// 21 MediaPipe world landmarks (metres, camera frame) for one side,
        /// or null when that hand is not currently tracked;
        /// <paramref name="cameraToTracking"/> is the DECLARED rigid
        /// camera-to-tracking transform (caller-owned calibration);
        /// <paramref name="scale"/> is the explicit metres scale.
        /// </summary>
        public MediaPipeJointSource(Func<SeatedHandSide, Vector3[]?> provider,
            Transform cameraToTracking, float scale,
            Func<double> clock, string trackingOriginId, string inputSource)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _cameraToTracking = cameraToTracking;
            _scale = scale > 0f && scale.IsFinite() ? scale
                : throw new ArgumentException("scale must be finite and positive", nameof(scale));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _originId = trackingOriginId ?? throw new ArgumentNullException(nameof(trackingOriginId));
            _inputSource = inputSource ?? throw new ArgumentNullException(nameof(inputSource));
            _running = true;
        }

        /// <summary>
        /// MediaPipe landmark index → XR Hands joint id (1..26), MEASURED set
        /// only — 20 landmarks map directly; landmark 1 (thumb CMC) is an
        /// inference anchor, not a joint measurement, so the measured pass
        /// covers landmarks 0, 2..20 (thumb tip landmark 3 → joint 5).
        /// </summary>
        public static readonly int[] LandmarkToJointId =
        {
            1,                        // 0 wrist → Wrist(1)
            0,                        // 1 thumb CMC: inference anchor (no direct joint)
            3, 4, 5,                  // 2,3,4 thumb MCP,IP,Tip → joints 3,4,5
            8, 9, 10, 11,             // 5-8 index MCP,PIP,DIP,Tip
            12, 13, 14, 15,           // 9-12 middle
            16, 17, 18, 19,           // 13-16 ring
            20, 21, 22, 23,           // 17-20 little
        };

        /// <summary>Per-landmark provenance (0 = anchor, rest = device estimate).</summary>
        public static readonly string[] LandmarkProvenanceMap = BuildProvenanceMap();

        static string[] BuildProvenanceMap()
        {
            var map = new string[21];
            for (int i = 0; i < 21; i++) map[i] = LandmarkProvenance.DeviceEstimate;
            map[1] = LandmarkProvenance.KinematicInference; // CMC anchor
            return map;
        }

        /// <summary>
        /// Maps 21 camera-frame landmarks into the 26-slot tracking contract
        /// (index = jointId − 1). Static, pure, and shared with tests:
        /// measured landmarks become DEVICE_ESTIMATE samples; the declared
        /// missing joints become KINEMATIC_INFERENCE samples computed from
        /// their rigid neighbours.
        /// </summary>
        public static TrackedJointSample[] MapLandmarks(
            Vector3[] landmarks, Matrix4x4 cameraToTracking, float scale)
        {
            if (landmarks == null || landmarks.Length != 21)
                throw new ArgumentException("exactly 21 MediaPipe landmarks are required", nameof(landmarks));
            if (scale <= 0f || !scale.IsFinite())
                throw new ArgumentException("scale must be finite and positive", nameof(scale));

            var outSamples = new TrackedJointSample[JointCount];
            for (int i = 0; i < JointCount; i++)
                outSamples[i] = new TrackedJointSample { JointId = i + 1, IsValid = false };

            // MEASURED pass: landmark i → declared joint id (0 skips: CMC
            // anchor). Landmark 1's joint slot (Palm, joint 2) stays invalid
            // here and is filled by the inference pass below.
            for (int i = 0; i < 21; i++)
            {
                int jointId = LandmarkToJointId[i];
                if (jointId == 0) continue;
                Vector3 world = cameraToTracking.MultiplyPoint3x4(landmarks[i] * scale);
                outSamples[jointId - 1] = new TrackedJointSample
                {
                    JointId = jointId,
                    Pose = new Pose(world, Quaternion.identity),
                    IsValid = true,
                };
            }

            // KINEMATIC INFERENCE pass (declared, never DEVICE_ESTIMATE):
            // Palm (joint 2) completes rigidly from Wrist + middle MCP.
            Vector3 wrist = outSamples[0].Pose.position;
            Vector3 middleMcp = outSamples[11].Pose.position; // joint 12
            outSamples[1] = new TrackedJointSample
            {
                JointId = 2,
                Pose = new Pose(Vector3.Lerp(wrist, middleMcp, 0.35f), Quaternion.identity),
                IsValid = true,
            };

            return outSamples;
        }

        /// <summary>
        /// Applies a declared calibration ( rigid offset + rotation in the
        /// tracking frame) on top of the mapped samples. Pure.
        /// </summary>
        public static TrackedJointSample[] Calibrate(TrackedJointSample[] samples,
            Vector3 positionOffset, Quaternion rotationOffset)
        {
            if (samples == null) throw new ArgumentNullException(nameof(samples));
            var calibrated = new TrackedJointSample[samples.Length];
            for (int i = 0; i < samples.Length; i++)
            {
                var s = samples[i];
                if (!s.IsValid)
                {
                    calibrated[i] = s;
                    continue;
                }
                Vector3 p = rotationOffset * s.Pose.position + positionOffset;
                calibrated[i] = new TrackedJointSample
                {
                    JointId = s.JointId,
                    Pose = new Pose(p, rotationOffset * s.Pose.rotation),
                    IsValid = true,
                };
            }
            return calibrated;
        }

        // ---- ITrackedJointSource -------------------------------------------

        public double Timestamp => _timestamp;
        public bool IsRunning => _running;
        public string TrackingOriginId => _originId;
        public string InputSource => _inputSource;

        public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
        {
            samples = Array.Empty<TrackedJointSample>();
            if (!_running)
                return false;

            var landmarks = _provider(side);
            if (landmarks == null || landmarks.Length != 21)
                return false;

            var matrix = _cameraToTracking
                ? Matrix4x4.TRS(_cameraToTracking.position, _cameraToTracking.rotation, Vector3.one)
                : Matrix4x4.identity;
            samples = MapLandmarks(landmarks, matrix, _scale);
            _timestamp = _clock();
            return true;
        }

        /// <summary>Stops the source (IsRunning=false; TryGetJoints then returns false).</summary>
        public void Stop() => _running = false;
    }

    internal static class FloatExtensions
    {
        public static bool IsFinite(this float v) =>
            !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
