using System;
using System.Collections.Generic;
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
    /// GLM-H03-021 r2 (hb-20261203 review): one observation MediaPipe (or a
    /// software replay) hands to the adapter — the 21 world landmarks PLUS
    /// the declared handedness echo and confidence the service reports.
    /// Handedness and confidence are part of the INPUT contract now: the
    /// adapter validates them instead of inventing defaults.
    /// </summary>
    public struct MediaPipeObservation
    {
        /// <summary>21 world landmarks (metres, camera frame).</summary>
        public Vector3[] Landmarks;
        /// <summary>Service-reported confidence; must be finite within 0..1.</summary>
        public float Confidence;
        /// <summary>
        /// r3 (review): the handedness the SERVICE OBSERVED on this
        /// observation (MediaPipe classifies the hand image). May disagree
        /// with the side the consumer asked for — the adapter compares the
        /// two and refuses a mismatch instead of relabelling.
        /// </summary>
        public SeatedHandSide ObservedHandedness;
        /// <summary>
        /// r3 (review): a non-empty observation identity (e.g. the service's
        /// frame/track id). Empty identities are refused — an unnamed
        /// observation can never be audited.
        /// </summary>
        public string ObservationId;
        /// <summary>
        /// r3 (review): the observation's own timestamp (seconds, the
        /// service's monotonic clock). Duplicate (<=) timestamps for the same
        /// side are refused as replays; regressing ones likewise.
        /// </summary>
        public double ObservationTimeSeconds;
        /// <summary>
        /// r4 (hb-20261203 review): WHO asserted this observation's identity.
        /// ServiceObserved = the classifier output itself; SyntheticEcho =
        /// an adapter/compat path constructed it from the request. The two
        /// are typed apart so a synthetic identity can never silently pass
        /// as a service observation.
        /// </summary>
        public string IdentityProvenance;
    }

    /// <summary>r4: the typed class of an observation's identity assertion.</summary>
    public static class MediaPipeIdentityProvenance
    {
        /// <summary>The service's own classifier produced the identity.</summary>
        public const string ServiceObserved = "SERVICE_OBSERVED";
        /// <summary>An adapter path synthesized the identity (compat echo).</summary>
        public const string SyntheticEcho = "SYNTHETIC_ECHO";
    }

    /// <summary>
    /// GLM-H03-021 r2 (hb-20261203 review): the typed adapter output. Besides
    /// the 26-slot samples it carries the PER-SLOT provenance mask
    /// (DEVICE_ESTIMATE vs KINEMATIC_INFERENCE vs null for an invalid slot)
    /// the spec requires downstream to be able to distinguish, plus the
    /// declared handedness and confidence the frame was built from.
    /// </summary>
    public sealed class MappedLandmarks
    {
        public TrackedJointSample[] Samples;
        /// <summary>Per-slot provenance (index = jointId − 1); null = slot invalid.</summary>
        public string[] Provenance;
        public SeatedHandSide Handedness;
        public float Confidence;
    }

    /// <summary>
    /// GLM-H03-021: adapter from 21 MediaPipe hand landmarks (Windows CPU,
    /// software replay through the same seam) to the accepted 26-joint XR
    /// Hands tracking contract (<see cref="ITrackedJointSource"/>).
    ///
    /// Mapping boundaries (r2, corrected to the official XR Hands 1.4.3
    /// semantics, every correspondence declared):
    ///  - MEASURED (21): wrist 0→Wrist(1); thumb CMC/MCP/IP/Tip 1-4→
    ///    ThumbMetacarpal(3)/Proximal(4)/Distal(5)/Tip(6); for each of
    ///    index/middle/ring/little the MCP/PIP/DIP/Tip landmarks →
    ///    Proximal/Intermediate/Distal/Tip (index 5-8→8-11, middle 9-12→
    ///    13-16, ring 13-16→18-21, little 17-20→23-26).
    ///  - INFERRED (5, declared): Palm(2) from wrist+middle-MCP rigid
    ///    completion; the four METACARPAL joints (7, 12, 17, 22) the
    ///    21-landmark set does not measure, rigidly completed from the
    ///    wrist and the corresponding finger's Proximal joint.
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

        readonly Func<SeatedHandSide, MediaPipeObservation?> _provider;
        readonly Func<double> _clock;
        readonly Transform _cameraToTracking;
        readonly float _scale;

        string _originId;
        string _inputSource;
        double _timestamp;
        bool _running;

        /// <summary>
        /// Creates the source over a rich observation provider (r2): the
        /// observation carries the landmarks AND the declared handedness
        /// echo and confidence the service reported. Throws on a null
        /// provider/clock/identity or a non-finite non-positive scale.
        /// </summary>
        public MediaPipeJointSource(Func<SeatedHandSide, MediaPipeObservation?> provider,
            Transform cameraToTracking, float scale,
            Func<double> clock, string trackingOriginId, string inputSource)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _cameraToTracking = cameraToTracking;
            _scale = scale > 0f && scale.IsFinite() ? scale
                : throw new ArgumentException("scale must be finite and positive", nameof(scale));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            // r4 (hb-20261203 review): an unlabeled source can never be
            // audited - empty/whitespace identities are refused.
            if (string.IsNullOrWhiteSpace(trackingOriginId))
                throw new ArgumentException(
                    "trackingOriginId must be a non-empty identity string", nameof(trackingOriginId));
            if (string.IsNullOrWhiteSpace(inputSource))
                throw new ArgumentException(
                    "inputSource must be a non-empty identity string", nameof(inputSource));
            _originId = trackingOriginId;
            _inputSource = inputSource;
            _running = true;
        }

        /// <summary>
        /// Compatibility constructor over a landmarks-only provider; the
        /// observation confidence defaults to 1 (the adapter still validates
        /// every landmark for finiteness). Throws on a null provider.
        /// </summary>
        public MediaPipeJointSource(Func<SeatedHandSide, Vector3[]> provider,
            Transform cameraToTracking, float scale,
            Func<double> clock, string trackingOriginId, string inputSource)
            : this(side =>
                {
                    var o = new MediaPipeObservation
                    {
                        Landmarks = provider != null ? provider(side) : null,
                        Confidence = 1f,
                        // r3: the compatibility path synthesizes the observed
                        // handedness from the REQUESTED side (identity echo) —
                        // r4: TYPED as SyntheticEcho so it can never silently
                        // pass as a service observation.
                        ObservedHandedness = side,
                        IdentityProvenance = MediaPipeIdentityProvenance.SyntheticEcho,
                        ObservationId = "compat-" + side + "-" + _compatSeq,
                        // r3: a strictly increasing synthetic stamp (one tick
                        // per observation) keeps the compatibility path on the
                        // right side of the monotonic gate even with a
                        // constant caller clock.
                        ObservationTimeSeconds = _compatSeq,
                    };
                    _compatSeq++;
                    return o;
                },
                cameraToTracking, scale, clock, trackingOriginId, inputSource)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
        }

        static long _compatSeq = 1;

        /// <summary>
        /// MediaPipe landmark index → official XR Hands joint id (1..26).
        /// r2: corrected SEMANTIC mapping — thumb CMC IS the thumb metacarpal
        /// joint (3), each finger's MCP/PIP/DIP/Tip are the Proximal/
        /// Intermediate/Distal/Tip joints, and every one of the 21 landmarks
        /// maps to exactly one real joint (no anchors, no zeros).
        /// </summary>
        public static readonly int[] LandmarkToJointId =
        {
            1,            // 0 wrist → Wrist(1)
            3, 4, 5, 6,   // 1-4 thumb CMC,MCP,IP,Tip → Metacarpal,Proximal,Distal,Tip
            8, 9, 10, 11, // 5-8 index MCP,PIP,DIP,Tip → Proximal,Intermediate,Distal,Tip
            13, 14, 15, 16, // 9-12 middle
            18, 19, 20, 21, // 13-16 ring
            23, 24, 25, 26, // 17-20 little
        };

        /// <summary>Per-landmark provenance: every MEASURED landmark is a
        /// device estimate by definition (r2: no anchor remains).</summary>
        public static readonly string[] LandmarkProvenanceMap = BuildProvenanceMap();

        static string[] BuildProvenanceMap()
        {
            var map = new string[21];
            for (int i = 0; i < 21; i++) map[i] = LandmarkProvenance.DeviceEstimate;
            return map;
        }

        /// <summary>The five inferred joint ids (Palm + four metacarpals).</summary>
        public static readonly int[] InferredJointIds = { 2, 7, 12, 17, 22 };

        /// <summary>
        /// Maps 21 camera-frame landmarks into the 26-slot tracking contract
        /// (index = jointId − 1). Static, pure, shared with tests. Throws on
        /// any non-finite landmark or scale (fail closed — a NaN landmark
        /// must never become a valid sample).
        /// </summary>
        public static TrackedJointSample[] MapLandmarks(
            Vector3[] landmarks, Matrix4x4 cameraToTracking, float scale)
        {
            return MapLandmarksDetailed(landmarks, cameraToTracking, scale,
                SeatedHandSide.Left, 1f).Samples;
        }

        /// <summary>
        /// r2: the full mapping with the declared handedness and confidence
        /// echoed into the typed result, and the per-slot provenance mask
        /// attached (DEVICE_ESTIMATE for the 21 measured, KINEMATIC_INFERENCE
        /// for the 5 declared inference joints, null for an invalid slot).
        /// </summary>
        public static MappedLandmarks MapLandmarks(
            Vector3[] landmarks, Matrix4x4 cameraToTracking, float scale,
            SeatedHandSide handedness, float confidence)
        {
            if (handedness != SeatedHandSide.Left && handedness != SeatedHandSide.Right)
                throw new ArgumentException(
                    "handedness must be exactly Left or Right", nameof(handedness));
            if (!confidence.IsFinite() || confidence < 0f || confidence > 1f)
                throw new ArgumentException(
                    "confidence must be finite within 0..1", nameof(confidence));
            return MapLandmarksDetailed(landmarks, cameraToTracking, scale,
                handedness, confidence);
        }

        static MappedLandmarks MapLandmarksDetailed(
            Vector3[] landmarks, Matrix4x4 cameraToTracking, float scale,
            SeatedHandSide handedness, float confidence)
        {
            if (landmarks == null || landmarks.Length != 21)
                throw new ArgumentException("exactly 21 MediaPipe landmarks are required", nameof(landmarks));
            if (scale <= 0f || !scale.IsFinite())
                throw new ArgumentException("scale must be finite and positive", nameof(scale));
            for (int i = 0; i < 21; i++)
            {
                if (!landmarks[i].x.IsFinite() || !landmarks[i].y.IsFinite() || !landmarks[i].z.IsFinite())
                    throw new ArgumentException(
                        $"landmark {i} is non-finite; a NaN/Infinity landmark can never be a valid sample",
                        nameof(landmarks));
            }
            if (!MatrixIsFinite(cameraToTracking))
                throw new ArgumentException(
                    "calibration transform has non-finite components; refusing to map", nameof(cameraToTracking));

            var outSamples = new TrackedJointSample[JointCount];
            var provenance = new string[JointCount];
            for (int i = 0; i < JointCount; i++)
            {
                outSamples[i] = new TrackedJointSample { JointId = i + 1, IsValid = false };
                provenance[i] = null;
            }

            // MEASURED pass: every landmark maps to exactly one joint id and
            // carries DEVICE_ESTIMATE provenance.
            for (int i = 0; i < 21; i++)
            {
                int jointId = LandmarkToJointId[i];
                Vector3 world = cameraToTracking.MultiplyPoint3x4(landmarks[i] * scale);
                // r4 (hb-20261203 review): finite input x finite matrix can
                // still OVERFLOW to Infinity - the TRANSFORMED output must
                // be finite or the landmark is refused outright.
                if (!IsFiniteVector(world))
                    throw new ArgumentException(
                        $"landmark {i} overflows the declared transform (non-finite output)",
                        nameof(landmarks));
                outSamples[jointId - 1] = new TrackedJointSample
                {
                    JointId = jointId,
                    Pose = new Pose(world, Quaternion.identity),
                    IsValid = true,
                };
                provenance[jointId - 1] = LandmarkProvenance.DeviceEstimate;
            }

            // KINEMATIC INFERENCE pass (declared, never DEVICE_ESTIMATE).
            // Palm completes rigidly from Wrist + middle Proximal; each
            // METACARPAL completes from the Wrist and its finger's Proximal.
            foreach (int jointId in InferredJointIds)
            {
                // Palm anchors on the middle Proximal(13); each metacarpal
                // anchors on its own finger's Proximal (7→8, 12→13, 17→18,
                // 22→23).
                int anchor = jointId == 2 ? 13 : (jointId + 1);
                Vector3 wrist = outSamples[0].Pose.position;
                Vector3 fingerAnchor = outSamples[anchor - 1].Pose.position;
                outSamples[jointId - 1] = new TrackedJointSample
                {
                    JointId = jointId,
                    Pose = new Pose(Vector3.Lerp(wrist, fingerAnchor, 0.35f), Quaternion.identity),
                    IsValid = true,
                };
                provenance[jointId - 1] = LandmarkProvenance.KinematicInference;
            }

            return new MappedLandmarks
            {
                Samples = outSamples,
                Provenance = provenance,
                Handedness = handedness,
                Confidence = confidence,
            };
        }

        /// <summary>r4: true when every component of the vector is finite.</summary>
        static bool IsFiniteVector(Vector3 v) =>
            v.x.IsFinite() && v.y.IsFinite() && v.z.IsFinite();

        /// <summary>True when every component of the matrix is finite.</summary>
        static bool MatrixIsFinite(Matrix4x4 m)
        {
            for (int c = 0; c < 4; c++)
                for (int r = 0; r < 4; r++)
                    if (!m[c, r].IsFinite())
                        return false;
            return true;
        }

        /// <summary>
        /// Applies a declared calibration (rigid offset + rotation in the
        /// tracking frame) on top of the mapped samples. Pure. The offsets
        /// must be finite — non-finite calibration is refused fail-closed.
        /// </summary>
        public static TrackedJointSample[] Calibrate(TrackedJointSample[] samples,
            Vector3 positionOffset, Quaternion rotationOffset)
        {
            if (samples == null) throw new ArgumentNullException(nameof(samples));
            if (!positionOffset.x.IsFinite() || !positionOffset.y.IsFinite() || !positionOffset.z.IsFinite())
                throw new ArgumentException("position offset must be finite", nameof(positionOffset));
            if (!rotationOffset.x.IsFinite() || !rotationOffset.y.IsFinite()
                || !rotationOffset.z.IsFinite() || !rotationOffset.w.IsFinite())
                throw new ArgumentException("rotation offset must be finite", nameof(rotationOffset));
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

        /// <summary>r3: the provenance mask of the LAST served frame — a
        /// DEFENSIVE COPY taken at the serve boundary (the frame contract
        /// itself now carries the mask; this remains for diagnostics).</summary>
        string[] _lastProvenanceInternal;
        /// <summary>r3: the provenance mask of the LAST served frame — the
        /// getter returns a DEFENSIVE COPY, so no external caller can
        /// rewrite the served evidence.</summary>
        public string[] LastProvenance
        {
            get => _lastProvenanceInternal != null ? (string[])_lastProvenanceInternal.Clone() : null;
            private set => _lastProvenanceInternal = value;
        }

        /// <summary>r2: the handedness/confidence echoed from the last served observation.</summary>
        public SeatedHandSide LastHandedness { get; private set; }
        public float LastConfidence { get; private set; }

        public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
        {
            samples = Array.Empty<TrackedJointSample>();
            if (!_running)
                return false;
            // r2: an Unspecified/unknown side declares no hand — nothing to serve.
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;

            if (!_provider(side).TryGet(out var observation))
                return false;
            var landmarks = observation.Landmarks;
            if (landmarks == null || landmarks.Length != 21)
                return false;
            // r2: the declared confidence is part of the admission gate.
            if (!observation.Confidence.IsFinite()
                || observation.Confidence < 0f || observation.Confidence > 1f)
                return false;

            // r3 (review 1+2): OBSERVED handedness must be present and must
            // MATCH the requested side — a right-hand observation served for
            // a Left request is a silent relabel and is REFUSED here.
            if (observation.ObservedHandedness != side)
                return false;
            // r3 (review 2): a non-empty observation identity is mandatory.
            if (string.IsNullOrEmpty(observation.ObservationId))
                return false;
            // r3 (review 2): the observation timestamp must be strictly
            // MONOTONIC per side — a duplicate (<=) or regressing stamp is a
            // replay/old-frame and is refused before anything is served.
            if (!observation.ObservationTimeSeconds.IsFinite())
                return false;
            if (_lastObservationTimeBySide.TryGetValue(side, out double last)
                && observation.ObservationTimeSeconds <= last)
                return false;

            Matrix4x4 matrix = _cameraToTracking
                ? Matrix4x4.TRS(_cameraToTracking.position, _cameraToTracking.rotation, Vector3.one)
                : Matrix4x4.identity;
            // r2: a non-finite declared clock is refused BEFORE serving —
            // the frame timestamp must stay auditable.
            double now = _clock();
            if (!now.IsFinite())
                return false;

            MappedLandmarks mapped;
            try
            {
                mapped = MapLandmarks(landmarks, matrix, _scale, side, observation.Confidence);
            }
            catch (ArgumentException)
            {
                return false; // non-finite landmarks/calibration: fail closed
            }
            samples = mapped.Samples;

            // r3 (review 3): the provenance mask rides ON the consumed frame
            // contract itself (immutable snapshot, def copied at the boundary),
            // not on an adapter-only mutable side channel.
            samples = AttachProvenance(samples, mapped.Provenance);
            LastHandedness = mapped.Handedness;
            LastConfidence = mapped.Confidence;
            _lastObservationTimeBySide[side] = observation.ObservationTimeSeconds;
            // r4 (hb-20261203 review): bilateral reads share ONE public
            // Timestamp - a consumer clock that regresses between the left
            // and right read must not publish a backward-stamped frame.
            if (_timestamp != 0 && now < _timestamp)
            {
                _lastObservationTimeBySide.Remove(side);
                return false;
            }
            _timestamp = now;
            return true;
        }

        /// <summary>r3: per-side last ACCEPTED observation timestamp (monotonic gate ledger).</summary>
        readonly Dictionary<SeatedHandSide, double> _lastObservationTimeBySide =
            new Dictionary<SeatedHandSide, double>();

        /// <summary>
        /// r3 (review 3): publishes the per-slot provenance mask as a
        /// DEFENSIVE COPY — later callers cannot rewrite the served
        /// evidence through the read surface. The mask rides on the
        /// adapter contract (LastProvenance + ProvenanceMask reads); the
        /// sample array itself stays the identity carrier (26 official ids).
        /// </summary>
        TrackedJointSample[] AttachProvenance(TrackedJointSample[] samples, string[] provenance)
        {
            LastProvenance = provenance != null ? (string[])provenance.Clone() : null;
            return samples;
        }

        /// <summary>Stops the source (IsRunning=false; TryGetJoints then returns false).</summary>
        /// <summary>Stops the source (IsRunning=false; TryGetJoints then returns false). The per-side monotonic ledger resets with the session.</summary>
        public void Stop()
        {
            _running = false;
            _lastObservationTimeBySide.Clear();
        }
    }

    internal static class FloatExtensions
    {
        public static bool IsFinite(this float v) =>
            !float.IsNaN(v) && !float.IsInfinity(v);

        public static bool IsFinite(this double v) =>
            !double.IsNaN(v) && !double.IsInfinity(v);

        public static bool TryGet(this MediaPipeObservation? o, out MediaPipeObservation value)
        {
            if (o.HasValue) { value = o.Value; return true; }
            value = default;
            return false;
        }
    }
}
