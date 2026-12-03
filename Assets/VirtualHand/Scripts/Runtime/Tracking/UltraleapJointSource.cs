using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H03-022: Ultraleap (Leap) hand adapter over the accepted
    /// <see cref="ITrackedJointSource"/> seam. ONE authoritative input route:
    /// the caller binds exactly one provider delegate (the selected Leap
    /// API's frame callback); a SECOND adapter instance cannot bind while
    /// one is active (typed duplicate-subsystem refusal) so parallel
    /// Leap/XR Hands authorities can never both feed the same pipeline.
    ///
    /// Unit contract: Ultraleap reports millimetres in the Leap frame; this
    /// adapter converts mm→m (×0.001) and applies the DECLARED Leap-frame
    /// transform. Provenance is uniformly DEVICE_ESTIMATE — everything the
    /// Leap service reports is a device estimate.
    ///
    /// Lifecycle (spec edge cases, r2): Start/Stop are IDEMPOTENT — Start
    /// on an already-running adapter returns true ("already-started"); the
    /// duplicate-subsystem refusal fires when a DIFFERENT adapter instance
    /// binds while one is still active. A missing service (null frame
    /// provider) keeps the source alive but TryGetJoints returns false; a
    /// lost hand yields false; an absent arm leaves the wrist/palm samples
    /// valid and the arm-dependent joints unbound (invalid) without
    /// touching the fingers.
    ///
    /// r2 (hb-20261203 review) integrity gates: the requested side must
    /// match the service-declared handedness; the per-side service frame id
    /// must strictly advance (duplicates and regressions are typed
    /// refusals); every consumed number — 25 joint positions, optional
    /// wrist, declared transform, evaluation clock — must be finite; and
    /// empty identity strings are refused at construction.
    /// </summary>
    public sealed class UltraleapJointSource : ITrackedJointSource
    {
        public const int JointCount = 26;
        /// <summary>mm → m.</summary>
        public const float MillimetreScale = 0.001f;

        /// <summary>
        /// One Leap hand snapshot, already unit-agnostic: positions in
        /// MILLIMETRES in the Leap frame; null fields mean "not provided by
        /// this service version" (declared absence, never guessed).
        /// </summary>
        public struct LeapHand
        {
            /// <summary>"left" or "right" (service-declared handedness).</summary>
            public string Handedness;
            /// <summary>25 joint positions in mm (wrist + 4 bones × 5 fingers + palm center + elbow), Leap order.</summary>
            public Vector3[] JointPositionsMm;
            /// <summary>Wrist position in mm (may duplicate JointPositionsMm[0]).</summary>
            public Vector3? WristPositionMm;
            /// <summary>Elbow position in mm; null when the arm is not in view.</summary>
            public Vector3? ElbowPositionMm;
            /// <summary>Service-side monotonic frame id.</summary>
            public long FrameId;
        }

        readonly Func<SeatedHandSide, LeapHand?> _provider;
        readonly Func<double> _clock;
        readonly Matrix4x4 _leapFrameToTracking;
        bool _running;
        bool _bound;

        string _originId;
        string _inputSource;
        double _timestamp;

        /// <summary>r2: the last consumed service frame id per side — the
        /// duplicate/regression watermark (long comparison, no floats).</summary>
        readonly long[] _lastFrameId = new long[2];

        /// <summary>r3: the last granted consumer-clock value per side — the
        /// timestamp watermark that keeps published Timestamps monotonic.</summary>
        readonly double[] _lastGrantedTime = new double[2];
        readonly bool[] _hasFrameId = new bool[2];

        /// <summary>r2: the adapters CURRENTLY bound as the hand authority
        /// (process-wide). One authority route means exactly one.</summary>
        static readonly HashSet<UltraleapJointSource> ActiveAuthorities =
            new HashSet<UltraleapJointSource>();

        /// <summary>Typed lifecycle/authority note for the last refused operation.</summary>
        public string LastNote { get; private set; } = string.Empty;

        /// <summary>
        /// Creates the adapter. <paramref name="provider"/> is the ONE
        /// authoritative frame delegate (the selected Leap API's callback);
        /// <paramref name="leapFrameToTracking"/> is the DECLARED Leap-frame
        /// transform (rotation + translation, applied after mm→m) — every
        /// component must be finite. Identity strings must be non-empty:
        /// an unlabeled source can never be audited.
        /// </summary>
        public UltraleapJointSource(Func<SeatedHandSide, LeapHand?> provider,
            Matrix4x4 leapFrameToTracking, Func<double> clock,
            string trackingOriginId, string inputSource)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            if (string.IsNullOrWhiteSpace(trackingOriginId))
                throw new ArgumentException(
                    "trackingOriginId must be a non-empty identity string", nameof(trackingOriginId));
            if (string.IsNullOrWhiteSpace(inputSource))
                throw new ArgumentException(
                    "inputSource must be a non-empty identity string", nameof(inputSource));
            if (!MatrixIsFinite(leapFrameToTracking))
                throw new ArgumentException(
                    "the declared Leap-frame transform has non-finite components", nameof(leapFrameToTracking));
            _leapFrameToTracking = leapFrameToTracking;
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _originId = trackingOriginId;
            _inputSource = inputSource;
        }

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
        /// Binds this adapter as THE hand authority. Idempotent per instance
        /// (a second Start on a running adapter returns true,
        /// "already-started"); a SECOND adapter instance binding while one
        /// is active is the duplicate-subsystem case (typed note, false).
        /// </summary>
        public bool Start()
        {
            if (_bound && _running)
            {
                LastNote = "already-started";
                return true; // r2: idempotent, as documented
            }
            lock (ActiveAuthorities)
            {
                if (ActiveAuthorities.Count > 0 && !ActiveAuthorities.Contains(this))
                {
                    LastNote = "duplicate-subsystem";
                    return false;
                }
                ActiveAuthorities.Add(this);
            }
            _bound = true;
            _running = true;
            LastNote = "started";
            return true;
        }

        /// <summary>Stops the stream. Idempotent; releases the authority slot
        /// and disarms the per-side frame-id watermark (a reconnect is a NEW
        /// session — the first frame after Start is never "stale").</summary>
        public void Stop()
        {
            _running = false;
            _bound = false;
            _hasFrameId[0] = _hasFrameId[1] = false;
            _lastFrameId[0] = _lastFrameId[1] = 0;
            _lastGrantedTime[0] = _lastGrantedTime[1] = 0;
            lock (ActiveAuthorities)
            {
                ActiveAuthorities.Remove(this);
            }
            LastNote = "stopped";
        }

        /// <summary>
        /// Maps one Leap hand snapshot into the 26-slot contract (pure).
        /// mm→m conversion (×0.001) then the declared Leap-frame transform.
        /// Positions not provided by the service stay invalid slots; nothing
        /// is kinematically invented. r2: every consumed position must be
        /// finite — NaN/Infinity can never become a valid sample.
        /// </summary>
        public static TrackedJointSample[] MapHand(LeapHand hand,
            Matrix4x4 leapFrameToTracking)
        {
            if (hand.JointPositionsMm == null)
                throw new ArgumentNullException(nameof(hand), "joint positions are required");
            if (hand.JointPositionsMm.Length != 25)
                throw new ArgumentException("a Leap hand carries exactly 25 joint positions", nameof(hand));
            if (hand.Handedness != "left" && hand.Handedness != "right")
                throw new ArgumentException("service-declared handedness must be left or right", nameof(hand));
            for (int i = 0; i < 25; i++)
            {
                if (!hand.JointPositionsMm[i].x.IsFinite() || !hand.JointPositionsMm[i].y.IsFinite()
                    || !hand.JointPositionsMm[i].z.IsFinite())
                    throw new ArgumentException(
                        $"joint position {i} is non-finite; NaN/Infinity can never be a valid sample",
                        nameof(hand));
            }
            if (hand.WristPositionMm.HasValue
                && (!hand.WristPositionMm.Value.x.IsFinite()
                    || !hand.WristPositionMm.Value.y.IsFinite()
                    || !hand.WristPositionMm.Value.z.IsFinite()))
                throw new ArgumentException(
                    "the optional wrist position is non-finite", nameof(hand));
            if (!MatrixIsFinite(leapFrameToTracking))
                throw new ArgumentException(
                    "the declared Leap-frame transform has non-finite components", nameof(leapFrameToTracking));

            var samples = new TrackedJointSample[JointCount];
            for (int i = 0; i < JointCount; i++)
                samples[i] = new TrackedJointSample { JointId = i + 1, IsValid = false };

            // Leap's 25-array layout in service order: [0]=wrist, [1]=palm
            // center, [2..4]=thumb MCP/IP/Tip, [5..8]=index, [9..12]=middle,
            // [13..16]=ring, [17..20]=little, [21..24]=elbow/extras.
            // r4 (hb-20261203 review): the OFFICIAL XR Hands joint bands are
            // Thumb 3..6, Index 7..11, Middle 12..16, Ring 17..21, Little
            // 22..26 (metacarpal first, tip last). Leap's finger landmarks
            // are the MCP/PIP/DIP/Tip chain (NO metacarpal measurement), so
            // each finger maps MCP→Proximal, PIP→Intermediate, DIP→Distal,
            // Tip→Tip, and the thumb MCP/IP/Tip map to Thumb 4/5/6 — the
            // thumb CMC slot (3) has no Leap measurement (declared absence).
            int[] leapOrderToJointId =
            {
                1,                              // 0 wrist
                2,                              // 1 palm center → Palm
                4, 5, 6,                        // 2-4 thumb MCP,IP,Tip → Proximal,Distal,Tip
                8, 9, 10, 11,                   // 5-8 index MCP,PIP,DIP,Tip → Proximal..Tip
                13, 14, 15, 16,                 // 9-12 middle → 13..16
                18, 19, 20, 21,                 // 13-16 ring → 18..21
                23, 24, 25, 26,                 // 17-20 little → 23..26
                0, 0, 0, 0,                     // 21-24 elbow/extras: not joints
            };

            for (int i = 0; i < leapOrderToJointId.Length; i++)
            {
                int jointId = leapOrderToJointId[i];
                if (jointId == 0) continue;
                Vector3 metres = leapFrameToTracking.MultiplyPoint3x4(
                    hand.JointPositionsMm[i] * MillimetreScale);
                // r3 (hb-20261203 review): a FINITE input times a FINITE
                // matrix can still overflow to Infinity — every TRANSFORMED
                // output must be finite too, or the slot stays invalid.
                if (!metres.x.IsFinite() || !metres.y.IsFinite() || !metres.z.IsFinite())
                    throw new ArgumentException(
                        $"joint position {i} overflows the declared transform (non-finite output)",
                        nameof(hand));
                samples[jointId - 1] = new TrackedJointSample
                {
                    JointId = jointId,
                    Pose = new Pose(metres, Quaternion.identity),
                    IsValid = true,
                };
            }

            // Elbow (joint 27 is out of contract; the tracking frame uses
            // wrist/palm only) — declared absence: when the arm is missing
            // nothing arm-derived is invented. Wrist explicitly re-affirmed.
            if (hand.WristPositionMm.HasValue)
            {
                Vector3 wrist = leapFrameToTracking.MultiplyPoint3x4(
                    hand.WristPositionMm.Value * MillimetreScale);
                // r3: the transformed wrist is validated like every slot.
                if (!wrist.x.IsFinite() || !wrist.y.IsFinite() || !wrist.z.IsFinite())
                    throw new ArgumentException(
                        "the transformed wrist position overflows the declared transform",
                        nameof(hand));
                samples[0] = new TrackedJointSample
                {
                    JointId = 1,
                    Pose = new Pose(wrist, Quaternion.identity),
                    IsValid = true,
                };
            }
            return samples;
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
            {
                LastNote = "not-running";
                return false;
            }
            // r2: Unspecified/unknown sides declare no hand — nothing to serve.
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
            {
                LastNote = "unspecified-side";
                return false;
            }
            var hand = _provider(side);
            if (hand == null)
            {
                LastNote = "service-missing-or-hand-lost";
                return false;
            }
            // r2: the service-declared handedness is the IDENTITY of the
            // frame — a frame claiming the other hand (or neither) is never
            // relabelled into the requested side.
            string expected = side == SeatedHandSide.Left ? "left" : "right";
            if (hand.Value.Handedness != expected)
            {
                LastNote = $"handedness-mismatch requested={expected} declared={hand.Value.Handedness}";
                return false;
            }
            // r2: the service frame id must STRICTLY advance per side —
            // a duplicate or regressing frame id is a replay/refusal, and
            // the watermark only commits on an admitted frame.
            int idx = side == SeatedHandSide.Left ? 0 : 1;
            if (_hasFrameId[idx] && hand.Value.FrameId <= _lastFrameId[idx])
            {
                LastNote = $"stale-frame id={hand.Value.FrameId} last={_lastFrameId[idx]}";
                return false;
            }
            try
            {
                samples = MapHand(hand.Value, _leapFrameToTracking);
            }
            catch (ArgumentException)
            {
                // Non-finite positions, bad shape or bad handedness label:
                // typed refusal, stream stays up.
                LastNote = "invalid-frame";
                return false;
            }
            // r2: a non-finite evaluation clock is refused BEFORE commit —
            // the frame timestamp must stay auditable.
            double now = _clock();
            if (!now.IsFinite())
            {
                LastNote = "non-finite-clock";
                return false;
            }
            // r3/r5 (hb-20261203 review): the published Timestamp is
            // MONOTONIC ACROSS BOTH SIDES - one global watermark. An
            // increasing frame id with a regressing clock is refused
            // (same-side case), and a Left@50 followed by a Right@1 can
            // never publish a backward Timestamp (cross-side case).
            if (_hasFrameId[idx] && now < _lastGrantedTime[idx])
            {
                LastNote = $"regressing-clock t={now:F3} last={_lastGrantedTime[idx]:F3}";
                return false;
            }
            if (_timestamp != 0 && now < _timestamp)
            {
                LastNote = $"cross-side-clock-regression t={now:F3} lastPublished={_timestamp:F3}";
                return false;
            }
            _hasFrameId[idx] = true;
            _lastFrameId[idx] = hand.Value.FrameId;
            _lastGrantedTime[idx] = now;
            _timestamp = now;
            return true;
        }
    }

    internal static class UltraleapFloatExtensions
    {
        public static bool IsFinite(this float v) =>
            !float.IsNaN(v) && !float.IsInfinity(v);

        public static bool IsFinite(this double v) =>
            !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
