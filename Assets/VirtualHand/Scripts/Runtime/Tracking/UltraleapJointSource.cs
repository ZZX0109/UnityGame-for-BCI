using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H03-022: Ultraleap (Leap) hand adapter over the accepted
    /// <see cref="ITrackedJointSource"/> seam. ONE authoritative input route:
    /// the caller binds exactly one provider delegate (the selected Leap
    /// API's frame callback); a duplicate subsystem binding is refused
    /// (typed) so parallel Leap/XR Hands authorities can never both feed
    /// the same pipeline.
    ///
    /// Unit contract: Ultraleap reports millimetres in the Leap frame; this
    /// adapter converts mm→m (×0.001) and applies the DECLARED Leap-frame
    /// transform. Provenance is uniformly DEVICE_ESTIMATE — everything the
    /// Leap service reports is a device estimate.
    ///
    /// Lifecycle (spec edge cases): Start/Stop are idempotent; a missing
    /// service (null frame provider) keeps the source alive but
    /// TryGetJoints returns false; a lost hand yields false; an absent arm
    /// leaves the wrist/palm samples valid and the arm-dependent joints
    /// unbound (invalid) without touching the fingers.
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

        /// <summary>Typed lifecycle/authority note for the last refused operation.</summary>
        public string LastNote { get; private set; } = string.Empty;

        /// <summary>
        /// Creates the adapter. <paramref name="provider"/> is the ONE
        /// authoritative frame delegate (the selected Leap API's callback);
        /// <paramref name="leapFrameToTracking"/> is the DECLARED Leap-frame
        /// transform (rotation + translation, applied after mm→m).
        /// </summary>
        public UltraleapJointSource(Func<SeatedHandSide, LeapHand?> provider,
            Matrix4x4 leapFrameToTracking, Func<double> clock,
            string trackingOriginId, string inputSource)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _leapFrameToTracking = leapFrameToTracking;
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _originId = trackingOriginId ?? throw new ArgumentNullException(nameof(trackingOriginId));
            _inputSource = inputSource ?? throw new ArgumentNullException(nameof(inputSource));
        }

        /// <summary>
        /// Binds this adapter as the hand authority. Idempotent; a second
        /// binding while one is active is refused (typed note, false return)
        /// — parallel Leap/XR Hands authorities are a duplicate subsystem.
        /// </summary>
        public bool Start()
        {
            if (_bound && _running)
            {
                LastNote = "duplicate-subsystem";
                return false;
            }
            _bound = true;
            _running = true;
            LastNote = "started";
            return true;
        }

        /// <summary>Stops the stream. Idempotent; a reconnect needs Start().</summary>
        public void Stop()
        {
            _running = false;
            _bound = false;
            LastNote = "stopped";
        }

        /// <summary>
        /// Maps one Leap hand snapshot into the 26-slot contract (pure).
        /// mm→m conversion (×0.001) then the declared Leap-frame transform.
        /// Positions not provided by the service stay invalid slots; nothing
        /// is kinematically invented.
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

            var samples = new TrackedJointSample[JointCount];
            for (int i = 0; i < JointCount; i++)
                samples[i] = new TrackedJointSample { JointId = i + 1, IsValid = false };

            // Leap's 25-array layout in service order: [0]=wrist, [1]=palm
            // center, [2..4]=thumb MCP/IP/Tip, [5..8]=index, [9..12]=middle,
            // [13..16]=ring, [17..20]=little, [21..24]=elbow/extras.
            // Canonical joint ids: wrist(1); palm center → Palm(2); thumb
            // MCP/IP/Tip(3,4,5); index(8..11); middle(12..15); ring(16..19);
            // little(20..23). The thumb CMC slot of the 26-contract has no
            // Leap measurement (declared absence — never invented).
            int[] leapOrderToJointId =
            {
                1,                              // 0 wrist
                2,                              // 1 palm center → Palm
                3, 4, 5,                        // 2-4 thumb MCP,IP,Tip
                8, 9, 10, 11,                   // 5-8 index
                12, 13, 14, 15,                 // 9-12 middle
                16, 17, 18, 19,                 // 13-16 ring
                20, 21, 22, 23,                 // 17-20 little
                0, 0, 0, 0,                     // 21-24 elbow/extras: not joints
            };

            for (int i = 0; i < leapOrderToJointId.Length; i++)
            {
                int jointId = leapOrderToJointId[i];
                if (jointId == 0) continue;
                Vector3 metres = leapFrameToTracking.MultiplyPoint3x4(
                    hand.JointPositionsMm[i] * MillimetreScale);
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
            var hand = _provider(side);
            if (hand == null)
            {
                LastNote = "service-missing-or-hand-lost";
                return false;
            }
            try
            {
                samples = MapHand(hand.Value, _leapFrameToTracking);
            }
            catch (ArgumentException)
            {
                // Handedness or shape invalid: typed refusal, stream stays up.
                LastNote = "invalid-frame";
                return false;
            }
            _timestamp = _clock();
            return true;
        }
    }
}
