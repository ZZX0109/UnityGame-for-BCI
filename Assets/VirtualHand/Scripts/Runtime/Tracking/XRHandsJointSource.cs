using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H03-020 r2: REAL XR Hands adapter behind the neutral
    /// <see cref="ITrackedJointSource"/> seam (GLM-H03-011), reviewed
    /// (MSG-GLM-H03-020-REWORK-R1) and corrected:
    ///
    ///  1. CONDITIONAL REAL WRAPPER — <see cref="XRHandJointIdMapper"/> holds
    ///     the explicit XRHandJointID->official-26 table (no install, no
    ///     sentinel aliasing) and the real XRHandSubsystem wrapper compiles
    ///     ONLY under HAS_XR_HANDS; the dormant build references no package
    ///     type and never fabricates an observation.
    ///  2. TWO CLOCKS — the OBSERVATION timestamp (when the sample was taken,
    ///     stamped by the subsystem/driver) is separate from the EVALUATION
    ///     time (when the consumer asks). A sample older than
    ///     <c>evaluationTime - freshnessWindow</c> is REFUSED — genuinely,
    ///     with fail-then-passing tests.
    ///  3. ORIGIN VALIDATION — Start validates the subsystem's own origin id
    ///     against the caller-declared one; a mismatch refuses Start (dormant)
    ///     instead of latching a wrong lineage.
    ///  4. CONFIG GATES — Infinity/NaN freshness windows are refused at
    ///     construction (a NaN/Inf window would silently disable the gate).
    /// </summary>
    public sealed class XRHandsJointSource : ITrackedJointSource
    {
        /// <summary>Replay-fake subsystem contract: the real XRHandSubsystem shape, package-free.</summary>
        public interface IReplaySubsystem
        {
            bool IsRunning { get; }
            /// <summary>Snapshot in official id order (1..26), or null when the hand is not tracked this frame.</summary>
            IReadOnlyList<TrackedJointSample> ReadHand(SeatedHandSide side);
            /// <summary>Declared tracking origin for this frame.</summary>
            string TrackingOriginId { get; }
            /// <summary>The subsystem's own observation timestamp for the latest snapshot (seconds).</summary>
            double LatestObservationTimeSeconds { get; }
        }

        readonly IReplaySubsystem _subsystem;
        readonly double _freshnessWindowSeconds;

        bool _started;
        bool _running;
        string _latchedOriginId = string.Empty;
        TrackedJointSample[] _left = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
        TrackedJointSample[] _right = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
        double _leftObservation = double.NegativeInfinity;
        double _rightObservation = double.NegativeInfinity;
        double _observationTime; // the latest OBSERVATION timestamp (subsystem clock)
        double _lastEvaluationTime = double.NegativeInfinity; // r3: monotonic consumer clock

        public XRHandsJointSource(IReplaySubsystem subsystem, double freshnessWindowSeconds = 0.25)
            : this(subsystem, freshnessWindowSeconds,
                // r12: the DEFAULT production consumer clock — Unity's
                // monotonic since-start seconds. Real elapsed time, never a
                // synthetic per-call tick.
                () => UnityEngine.Time.realtimeSinceStartupAsDouble)
        {
        }

        /// <summary>Observation timestamp (subsystem clock) of the newest accepted snapshot.</summary>
        public double Timestamp { get { return _observationTime; } }

        /// <summary>True while Start() ran with a validated subsystem and Stop() has not ended it.</summary>
        public bool IsRunning { get { return _running && _started; } }

        /// <summary>The origin latched at Start() — origin CHANGES after Start are refused, never silently relabelled.</summary>
        public string TrackingOriginId { get { return _latchedOriginId; } }

        /// <summary>Device provenance only while actually running; empty while dormant.</summary>
        public string InputSource { get { return IsRunning ? "device:xr-hands" : string.Empty; } }

        /// <summary>
        /// Latches the session. The caller-declared origin id must MATCH the
        /// subsystem's own declared origin (r2: validated, not trusted); a
        /// mismatch or a not-running subsystem refuses Start WITHOUT
        /// consuming the session slot (retry stays legal).
        /// </summary>
        public bool Start(string trackingOriginId, double evaluationTimeSeconds)
        {
            if (_started)
                throw new InvalidOperationException("Start called twice without Stop — restart must go through Stop first");
            if (string.IsNullOrEmpty(trackingOriginId))
                throw new ArgumentException("a tracking origin id is required", nameof(trackingOriginId));
            if (double.IsNaN(evaluationTimeSeconds) || double.IsInfinity(evaluationTimeSeconds))
                throw new ArgumentOutOfRangeException(nameof(evaluationTimeSeconds));

            if (_subsystem == null || !_subsystem.IsRunning)
                return false; // deterministic dormancy: nothing latched, retry legal

            // r2 (review): the SUBSYSTEM's own origin is validated — a caller
            // declaring an origin the subsystem does not declare is refused.
            string subsystemOrigin = _subsystem.TrackingOriginId;
            if (string.IsNullOrEmpty(subsystemOrigin) ||
                !string.Equals(subsystemOrigin, trackingOriginId, StringComparison.Ordinal))
            {
                return false; // initial origin mismatch: dormant, retry legal
            }

            _started = true;
            _running = true;
            _latchedOriginId = trackingOriginId;
            _observationTime = _subsystem.LatestObservationTimeSeconds;
            return true;
        }

        /// <summary>Ends the session deterministically. Idempotent.</summary>
        public void Stop()
        {
            _started = false;
            _running = false;
            _latchedOriginId = string.Empty;
            _leftObservation = _rightObservation = double.NegativeInfinity;
            _lastEvaluationTime = double.NegativeInfinity; // r3: the consumer clock resets with the session
        }

        /// <summary>
        /// Takes the newest snapshot for one hand. The sample's OWN
        /// observation time must be within <c>freshnessWindowSeconds</c> of
        /// the caller-supplied evaluation time — stale samples are refused
        /// (r2: the two clocks are separate, the gate is executable).
        /// </summary>
        public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples, double evaluationTimeSeconds)
        {
            samples = null;
            if (!IsRunning)
                return false;
            if (double.IsNaN(evaluationTimeSeconds) || double.IsInfinity(evaluationTimeSeconds))
                return false;

            // r2: the subsystem can STOP mid-session — the typed refusal is
            // required (never a stale repeat of old evidence).
            if (!_subsystem.IsRunning)
                return false;

            // origin change AFTER Start: refused — restart is the explicit path
            if (!string.Equals(_subsystem.TrackingOriginId, _latchedOriginId, StringComparison.Ordinal))
                return false;

            var snapshot = _subsystem.ReadHand(side);
            if (snapshot == null || snapshot.Count == 0)
                return false; // hand not tracked this frame: typed loss

            // r2 (review): OBSERVATION time vs EVALUATION time are different
            // clocks. The sample is stale when the observation is older than
            // (evaluation - window). This is now genuinely executable.
            double observation = _subsystem.LatestObservationTimeSeconds;
            if (double.IsNaN(observation) || double.IsInfinity(observation))
                return false;
            if (evaluationTimeSeconds - observation > _freshnessWindowSeconds)
                return false; // STALE: genuinely refused
            // r3 (review): the consumer clock is MONOTONIC — an evaluation
            // time that rewinds below the last evaluation cannot revive old
            // evidence.
            if (evaluationTimeSeconds < _lastEvaluationTime)
                return false;
            _lastEvaluationTime = evaluationTimeSeconds;

            var slots = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i] = new TrackedJointSample
                {
                    JointId = i + 1,
                    Pose = Pose.identity,
                    IsValid = false, // missing joints stay invalid, never fabricated
                };
            }

            bool anyValid = false;
            for (int i = 0; i < snapshot.Count; i++)
            {
                var s = snapshot[i];
                // sentinels/BeginMarker aliases/out-of-range: never mapped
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

            if (!anyValid)
                return false; // an all-invalid frame is a loss, not evidence

            _observationTime = observation;
            if (side == SeatedHandSide.Left) _left = slots;
            else _right = slots;
            samples = slots;
            return true;
        }

        /// <summary>Seam-satisfaction overload: freshness evaluated against a REAL monotonic consumer clock (r12 review — the hard-coded +1/60 synthetic tick is retired). The clock is injected at construction and must be monotonic; the production seam reads it, it never synthesizes time.</summary>
        public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
        {
            samples = null;
            // r12 (hb-20261203 review): the production boundary evaluates
            // against the INJECTED consumer clock — a real monotonic time
            // source. Elapsed idle time now counts: after an observation
            // the next evaluation admits only while the observation is
            // within the window of the ACTUAL current consumer time,
            // whatever the poll rate.
            double consumerClock = _consumerClock();
            if (double.IsNaN(consumerClock) || double.IsInfinity(consumerClock))
                return false; // a non-finite consumer clock is refused outright
            return TryGetJoints(side, out samples, consumerClock);
        }

        /// <summary>
        /// r12 (hb-20261203 review): the injected monotonic consumer clock
        /// (Func&lt;double&gt; returning seconds in the SAME declared domain
        /// as the subsystem's observation timestamps). Required for the
        /// production seam; tests inject a controllable virtual clock.
        /// </summary>
        readonly Func<double> _consumerClock;

        /// <summary>
        /// r12: constructs the source with an explicit consumer clock. The
        /// clock and the provider timestamps must live in ONE DECLARED
        /// domain (seconds since the session's chosen epoch); the freshness
        /// gate is only meaningful inside that domain.
        /// </summary>
        public XRHandsJointSource(IReplaySubsystem subsystem,
            double freshnessWindowSeconds, Func<double> consumerClock)
        {
            _subsystem = subsystem ?? throw new ArgumentNullException(nameof(subsystem));
            if (double.IsNaN(freshnessWindowSeconds) || double.IsInfinity(freshnessWindowSeconds) || freshnessWindowSeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(freshnessWindowSeconds),
                    "the freshness window must be finite and non-negative");
            _freshnessWindowSeconds = freshnessWindowSeconds;
            _consumerClock = consumerClock ?? throw new ArgumentNullException(nameof(consumerClock));
        }

        /// <summary>
        /// ReadHand per the frozen spec verbs: validates freshness against the
        /// supplied evaluation time and returns the official-id snapshot.
        /// </summary>
        public bool ReadHand(SeatedHandSide side, double evaluationTimeSeconds, out TrackedJointSample[] samples)
        {
            return TryGetJoints(side, out samples, evaluationTimeSeconds);
        }
    }
}
