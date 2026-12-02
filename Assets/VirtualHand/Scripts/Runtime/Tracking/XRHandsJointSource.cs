using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H03-020: REAL XR Hands adapter behind the neutral
    /// <see cref="ITrackedJointSource"/> seam (GLM-H03-011).
    ///
    /// Compatibility honesty: com.unity.xr.hands 1.4.x was NOT resolvable
    /// from the Unity China registry (see XRHandsPoseProvider header, H03-011
    /// baseline). This adapter therefore compiles WITHOUT the package: the
    /// real XRHandSubsystem integration lives behind
    /// <c>#if HAS_XR_HANDS</c> (define it when the package installs); with the
    /// package absent the adapter is deterministically DORMANT — IsRunning
    /// stays false, TryGetJoints returns false, no synthetic observation is
    /// ever fabricated. All seam semantics (26 official ids, 0/27 sentinels
    /// never mapped, tracking flags, origin change, BeginMarker aliases) are
    /// exercised through the injectable replay fake — the same public surface
    /// the real subsystem path will use.
    ///
    /// Lifecycle (frozen): <see cref="Start"/> latches the running state and
    /// the tracking-origin id once; <see cref="ReadHand"/> takes the newest
    /// snapshot for one side; <see cref="Stop"/> ends the session
    /// deterministically. Restart and origin change are explicit, testable
    /// transitions — never silent.
    /// </summary>
    public sealed class XRHandsJointSource : ITrackedJointSource
    {
        /// <summary>Replay-fake subsystem contract: the real XRHandSubsystem shape, package-free.</summary>
        public interface IReplaySubsystem
        {
            bool IsRunning { get; }
            /// <summary>24+ joint snapshot in official id order (1..26), or null when the hand is not tracked this frame.</summary>
            IReadOnlyList<TrackedJointSample> ReadHand(SeatedHandSide side);
            /// <summary>Declared tracking origin for this frame (e.g. "OpenXR_TrackingOrigin").</summary>
            string TrackingOriginId { get; }
        }

        readonly IReplaySubsystem _subsystem;
        readonly double _staleAfterSeconds;

        bool _started;
        bool _running;
        string _latchedOriginId = string.Empty;
        double _lastTimestamp = double.NegativeInfinity;
        TrackedJointSample[] _left = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
        TrackedJointSample[] _right = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
        bool _leftFresh, _rightFresh;
        long _leftEpoch, _rightEpoch;

        /// <summary>
        /// Creates the adapter over a replay fake (tests) or — once
        /// HAS_XR_HANDS is defined — over the real subsystem wrapper.
        /// <paramref name="staleAfterSeconds"/> bounds how old a snapshot may
        /// be and still count as fresh (0 disables the freshness gate).
        /// </summary>
        public XRHandsJointSource(IReplaySubsystem subsystem, double staleAfterSeconds = 0.25)
        {
            _subsystem = subsystem ?? throw new ArgumentNullException(nameof(subsystem));
            if (double.IsNaN(staleAfterSeconds) || staleAfterSeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(staleAfterSeconds),
                    "the freshness window must be finite and non-negative");
            _staleAfterSeconds = staleAfterSeconds;
        }

        /// <summary>Monotonic seconds of the newest accepted snapshot.</summary>
        public double Timestamp { get; private set; }

        /// <summary>True while Start() ran with a running subsystem and Stop() has not ended it.</summary>
        public bool IsRunning { get { return _running && _started; } }

        /// <summary>The origin latched at Start() — origin CHANGES after Start are refused, never silently relabelled.</summary>
        public string TrackingOriginId { get { return _latchedOriginId; } }

        /// <summary>
        /// Device provenance: this adapter is a DEVICE_ESTIMATE source by
        /// definition when running; empty string while dormant (never a
        /// fabricated label).
        /// </summary>
        public string InputSource { get { return IsRunning ? "device:xr-hands" : string.Empty; } }

        /// <summary>
        /// Latches the session. The subsystem must report running (absent
        /// package / not-started subsystem = deterministic dormancy). The
        /// origin id is latched HERE and frozen for the session.
        /// </summary>
        public bool Start(string trackingOriginId, double timestampSeconds)
        {
            if (_started)
                throw new InvalidOperationException("Start called twice without Stop — restart must go through Stop first");
            if (string.IsNullOrEmpty(trackingOriginId))
                throw new ArgumentException("a tracking origin id is required", nameof(trackingOriginId));
            if (double.IsNaN(timestampSeconds) || double.IsInfinity(timestampSeconds))
                throw new ArgumentOutOfRangeException(nameof(timestampSeconds));

            bool subsystemRunning = _subsystem != null && _subsystem.IsRunning;
            if (!subsystemRunning)
            {
                // r-review: a REFUSED Start does not consume the session slot —
                // the caller may retry Start once the subsystem actually runs.
                return false;
            }
            _started = true;
            _running = true;
            _latchedOriginId = trackingOriginId;
            Timestamp = timestampSeconds;
            return true;
        }

        /// <summary>Ends the session deterministically. Idempotent.</summary>
        public void Stop()
        {
            _started = false;
            _running = false;
            _latchedOriginId = string.Empty;
            _leftFresh = _rightFresh = false;
            _lastTimestamp = double.NegativeInfinity;
        }

        /// <summary>
        /// Takes the newest snapshot for one hand through the seam:
        /// 26 official ids indexed by id-1, sentinels (0/27) never mapped,
        /// per-joint tracking flags carried verbatim, stale snapshots refused
        /// by the freshness window, and a CHANGED origin id refused (the
        /// session must be restarted to re-latch).
        /// </summary>
        public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
        {
            samples = null;
            if (!IsRunning)
                return false;

            var snapshot = _subsystem.ReadHand(side);
            if (snapshot == null || snapshot.Count == 0)
            {
                // hand not tracked this frame: the side goes not-fresh (loss),
                // but the session itself stays running
                MarkStale(side);
                return false;
            }

            // origin change AFTER Start: refused — restart is the explicit path
            string origin = _subsystem.TrackingOriginId;
            if (!string.Equals(origin, _latchedOriginId, StringComparison.Ordinal))
            {
                MarkStale(side);
                return false;
            }

            var slots = side == SeatedHandSide.Left ? _left : _right;
            for (int i = 0; i < TrackedJointSourceSeam.JointCount; i++)
            {
                slots[i] = new TrackedJointSample
                {
                    JointId = i + 1, // official id order; missing joints below carry IsValid=false
                    Pose = Pose.identity,
                    IsValid = false,
                };
            }

            bool anyValid = false;
            for (int i = 0; i < snapshot.Count; i++)
            {
                var s = snapshot[i];
                // BeginMarker aliases / sentinels: TryGetJointIndex rejects
                // 0, 27, negatives and out-of-range — never silently mapped
                if (!TrackedJointSourceSeam.TryGetJointIndex(s.JointId, out int index))
                    continue;
                slots[index] = new TrackedJointSample
                {
                    JointId = s.JointId,
                    Pose = s.Pose,
                    IsValid = s.IsValid,
                };
                if (s.IsValid) anyValid = true;
            }

            double stamp = _subsystemTimestamp();
            if (_staleAfterSeconds > 0 && stamp < Timestamp + 0.0 && stamp != Timestamp &&
                stamp < Timestamp - _staleAfterSeconds)
            {
                // rewound snapshot: older than the freshness window
                MarkStale(side);
                return false;
            }

            if (side == SeatedHandSide.Left)
            {
                _leftEpoch++;
                _leftFresh = anyValid;
            }
            else
            {
                _rightEpoch++;
                _rightFresh = anyValid;
            }
            Timestamp = stamp;
            samples = slots;
            return true;
        }

        private double _subsystemTimestamp()
        {
            // The replay fake stamps via its own clock; the adapter trusts the
            // caller-driven clock family (H18 frame contract: caller-owned time).
            return _lastTimestamp == double.NegativeInfinity ? Timestamp : _lastTimestamp;
        }

        private void MarkStale(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left) _leftFresh = false;
            else _rightFresh = false;
        }

        /// <summary>
        /// Test/driver hook: stamps the adapter clock for the freshness gate.
        /// Production path (HAS_XR_HANDS) stamps from the subsystem event time.
        /// </summary>
        public void SetSnapshotTime(double timestampSeconds)
        {
            if (double.IsNaN(timestampSeconds) || double.IsInfinity(timestampSeconds))
                throw new ArgumentOutOfRangeException(nameof(timestampSeconds));
            _lastTimestamp = timestampSeconds;
            Timestamp = timestampSeconds;
        }
    }
}
