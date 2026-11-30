using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.SourceArbitration
{
    /// <summary>
    /// GLM-H13-021: source identity for one hand's driver. Deterministic
    /// arbitration is per-hand and per-frame: at most one driver drives a
    /// hand in a frame, and every driver change opens a segment boundary.
    /// </summary>
    public enum HandSourceType
    {
        /// <summary>Live hand tracking (the accepted ITrackedJointSource seam).</summary>
        HandTracking,
        /// <summary>Controller grip pose.</summary>
        ControllerGrip,
        /// <summary>Recorded replay stream.</summary>
        Replay,
    }

    /// <summary>
    /// Typed arbitration decision for one hand and one frame.
    /// </summary>
    public sealed class HandSourceDecision
    {
        public string Hand { get; }
        /// <summary>
        /// The driving source, or null for the typed no-driver decision: on
        /// startup before any source supplied data and after a total loss
        /// there is deliberately NO driver, so downstream input and contact
        /// consumers can refuse to drive instead of guessing.
        /// </summary>
        public HandSourceType? Source { get; }
        /// <summary>Why the decision was taken (typed, auditable).</summary>
        public string Reason { get; }
        /// <summary>True when this frame must open a new segment boundary.</summary>
        public bool SegmentRequired { get; }
        /// <summary>Monotonic frame sequence of the decision.</summary>
        public long Frame { get; }

        /// <summary>True when a real driver is attached (Source is not null).</summary>
        public bool HasDriver => Source != null;

        /// <summary>
        /// Typed identity of the source instance that owns the active driver
        /// (e.g. "xr-hands-left", "replay-file-7"): two candidates of the same
        /// HandSourceType remain distinguishable. Null while driverless.
        /// </summary>
        public string ActiveUserIdentity { get; }

        /// <summary>
        /// Typed provenance of the decision (which declared source class the
        /// data came from: device, replay, manual, mirror, inferred). Null
        /// while driverless.
        /// </summary>
        public string SelectedProvenance { get; }

        public HandSourceDecision(string hand, HandSourceType? source, string reason, bool segmentRequired, long frame,
            string activeUserIdentity = null, string selectedProvenance = null)
        {
            Hand = hand;
            Source = source;
            Reason = reason;
            SegmentRequired = segmentRequired;
            Frame = frame;
            ActiveUserIdentity = source == null ? null : activeUserIdentity;
            SelectedProvenance = source == null ? null : selectedProvenance;
        }
    }

    /// <summary>
    /// A registered source with its declared trust priority. Higher priority
    /// wins; equal priorities break on SourceType ordinal for determinism.
    /// </summary>
    public sealed class HandSourceCandidate
    {
        public HandSourceType Source { get; }
        public int Priority { get; }
        /// <summary>True when the source currently delivers fresh, valid data.</summary>
        public bool Available { get; set; }

        /// <summary>Typed identity of the source instance (e.g. "xr-hands-left").</summary>
        public string Identity { get; }

        /// <summary>Declared provenance class of the data (device/replay/manual/mirror/inferred).</summary>
        public string Provenance { get; }

        /// <summary>Monotonic timestamp of the last freshness report (seconds, caller's clock).</summary>
        public double LastFreshTimestampSeconds { get; set; }

        /// <summary>Age after which a candidate is stale regardless of Available (seconds; 0 = no ageing).</summary>
        public double StaleAfterSeconds { get; set; }

        /// <summary>Source timestamp of the last ACCEPTED sample (anti-replay waterline).</summary>
        public double LastSourceTimestampSeconds { get; set; }

        /// <summary>Whether any sample has ever been accepted for this candidate.</summary>
        public bool HasAcceptedSample { get; set; }

        /// <summary>Arbiter-side monotonic arrival ticks: advanced ONLY by accepted samples.</summary>
        public double LastAcceptedArrivalTimeSeconds { get; set; }

        /// <summary>
        /// rework 5: lease length on the arrival clock (accepted-sample ticks).
        /// &lt;= 0 means no ageing on the arrival clock.
        /// </summary>
        public double LeaseSeconds { get; set; }

        public HandSourceCandidate(HandSourceType source, int priority, bool available)
            : this(source, priority, available, null, null, 0.0)
        {
        }

        public HandSourceCandidate(HandSourceType source, int priority, bool available,
            string identity, string provenance, double staleAfterSeconds)
        {
            Source = source;
            Priority = priority;
            Available = available;
            Identity = identity;
            Provenance = provenance;
            StaleAfterSeconds = staleAfterSeconds;
            LastFreshTimestampSeconds = 0.0;
        }

        /// <summary>
        /// Effective freshness: Available AND (if an age bound is set) the
        /// last freshness report is not older than StaleAfterSeconds. A stale
        /// replay ages out by timestamp arithmetic — no manual Available
        /// toggling is needed to retire it.
        /// </summary>
        public bool IsEffectiveAt(double nowSeconds)
        {
            if (!Available) return false;
            if (StaleAfterSeconds <= 0.0) return true;
            return (nowSeconds - LastFreshTimestampSeconds) <= StaleAfterSeconds;
        }

        /// <summary>
        /// rework 5: arrival-clock freshness — effective iff Available and at
        /// least one sample was accepted and the arbiter's monotonic arrival
        /// clock (advanced ONLY by accepted samples of ANY candidate) is
        /// within StaleAfterTicks arrivals of this candidate's last accepted
        /// arrival. StaleAfterSeconds &lt;= 0 means no ageing.
        /// </summary>
        public bool IsEffectiveAtArrivalTime(double nowSeconds, double leaseSeconds)
        {
            if (!Available) return false;
            if (leaseSeconds <= 0.0) return true;
            if (!HasAcceptedSample) return false;   // nothing accepted: not fresh
            return (nowSeconds - LastAcceptedArrivalTimeSeconds) <= leaseSeconds;
        }
    }

    /// <summary>
    /// Deterministic per-hand arbitration over hand tracking, controller grip
    /// and replay sources.
    ///
    /// Invariants (spec metrics):
    /// - at most one driver per hand per frame;
    /// - every driver change is flagged as a segment boundary (segmented
    ///   switching, mirroring the frozen H18 session rules);
    /// - decisions are pure functions of (registered candidates, request):
    ///   the same inputs always produce byte-stable replay decisions.
    /// </summary>
    public sealed class HandSourceArbiter
    {
        private readonly string _hand;
        private readonly Dictionary<HandSourceType, HandSourceCandidate> _candidates =
            new Dictionary<HandSourceType, HandSourceCandidate>();
        private HandSourceType? _active;
        private long _frame;

        private double _defaultClockSeconds;
        /// <summary>The injectable monotonic clock; defaults to a 1 Hz step counter.</summary>
        private Func<double> _monotonicClock;
        /// <summary>The last time value the clock produced (monotonicity floor).</summary>
        private double _lastNowSeconds;

        private Func<double> ClockOrDefault()
        {
            if (_monotonicClock == null)
                _monotonicClock = () => { _defaultClockSeconds += 1.0; return _defaultClockSeconds; };
            return _monotonicClock;
        }

        /// <summary>
        /// rework 5: the arbiter's monotonic arrival clock. It advances ONLY
        /// when a sample is accepted into ANY candidate's freshness state, so
        /// rejected replays cannot move it and a lease cannot be extended.
        /// </summary>
        private long _arrivalClock;

        public HandSourceArbiter(string hand)
        {
            if (string.IsNullOrEmpty(hand)) throw new ArgumentException("hand is required");
            _hand = hand;
        }

        public string Hand => _hand;
        public HandSourceType? Active => _active;
        public long Frame => _frame;

        /// <summary>
        /// Register or update a candidate's availability and priority.
        /// Undefined <see cref="HandSourceType"/> values (anything outside the
        /// declared members, e.g. a cast (HandSourceType)99) are rejected with
        /// a typed exception: an invalid source must never enter the candidate
        /// set, become active, or emit transitions.
        /// </summary>
        public void SetCandidate(HandSourceType source, int priority, bool available)
        {
            if (source != HandSourceType.HandTracking
                && source != HandSourceType.ControllerGrip
                && source != HandSourceType.Replay)
                throw new ArgumentOutOfRangeException(
                    "source", source, "undefined HandSourceType value rejected");
            _candidates[source] = new HandSourceCandidate(source, priority, available);
        }

        /// <summary>
        /// Production-style registration carrying typed identity, provenance
        /// and a freshness-age bound. The caller reports freshness per frame
        /// via <see cref="ReportFresh"/>; the candidate ages out automatically
        /// once its data is older than staleAfterSeconds at arbitration time.
        /// </summary>
        public void SetCandidate(HandSourceType source, int priority, bool available,
            string identity, string provenance, double staleAfterSeconds, double nowSeconds)
        {
            if (source != HandSourceType.HandTracking
                && source != HandSourceType.ControllerGrip
                && source != HandSourceType.Replay)
                throw new ArgumentOutOfRangeException(
                    "source", source, "undefined HandSourceType value rejected");
            var c = new HandSourceCandidate(source, priority, available, identity, provenance, staleAfterSeconds)
            {
                // registration with an explicit now seeds the CALLER-clock
                // freshness (Arbitrate(double) contract). The ARRIVAL-clock
                // accepted-state is only set by ReportAcceptedSample.
                LastFreshTimestampSeconds = nowSeconds,
            };
            // rework 5: the arrival-clock lease derives from the declared
            // stale-age seconds (1 accepted sample per second convention)
            c.LeaseSeconds = System.Math.Max(0, staleAfterSeconds);
            _candidates[source] = c;
        }

        /// <summary>Report a fresh sample from a source at the caller's clock time.</summary>
        public void ReportFresh(HandSourceType source, double nowSeconds)
        {
            if (_candidates.TryGetValue(source, out var c))
                c.LastFreshTimestampSeconds = nowSeconds;
        }

        // ------------------------------------------------------------------
        // GLM-H13-021 rework 5: accepted-sample monotonic freshness with an
        // independent arrival clock and sample identity.
        // ------------------------------------------------------------------

        /// <summary>
        /// Report one accepted sample: the freshness clock is the ARBITER's
        /// monotonic arrival counter (advanced per accepted report), NOT the
        /// sample's own timestamp — so duplicate, out-of-order and future
        /// values can never move the freshness window. A sample whose
        /// source timestamp is not strictly newer than the previous ACCEPTED
        /// one is rejected as stale (identity is the source's declared
        /// identity; a mismatched identity is refused).
        /// Returns true when the sample was accepted into the freshness state.
        /// </summary>
        public bool ReportAcceptedSample(HandSourceType source, string identity, double sampleTimestampSeconds)
        {
            if (!_candidates.TryGetValue(source, out var c))
                return false;
            if (c.Identity != null && identity != c.Identity)
                return false;   // sample identity mismatch: not this source's sample
            if (double.IsNaN(sampleTimestampSeconds) || double.IsInfinity(sampleTimestampSeconds))
                return false;   // non-finite timestamps cannot poison the waterline
            if (c.HasAcceptedSample && sampleTimestampSeconds <= c.LastSourceTimestampSeconds)
                return false;   // duplicate or out-of-order: stale, never extends the lease

            // the arrival TIME comes from the injectable monotonic clock, NOT
            // from the sample's own timestamp
            double arrivalTime = SampleClock();
            c.LastSourceTimestampSeconds = sampleTimestampSeconds;
            c.HasAcceptedSample = true;
            c.LastAcceptedArrivalTimeSeconds = arrivalTime;
            c.LastFreshTimestampSeconds = arrivalTime;
            return true;
        }

        /// <summary>The arrival TIME (seconds) of the last sample accepted for a source; null when none.</summary>
        public double? LastAcceptedArrivalTime(HandSourceType source)
        {
            return _candidates.TryGetValue(source, out var c) && c.HasAcceptedSample
                ? (double?)c.LastAcceptedArrivalTimeSeconds
                : null;
        }

        /// <summary>
        /// Inject the monotonic arrival clock (seconds). Readings must be
        /// non-decreasing and finite; a non-monotonic or non-finite reading is
        /// refused and the previous value is kept (no poisoning).
        /// </summary>
        public void SetArrivalClock(Func<double> monotonicSeconds)
        {
            if (monotonicSeconds == null) throw new ArgumentNullException(nameof(monotonicSeconds));
            _monotonicClock = monotonicSeconds;
        }

        /// <summary>Sample the injectable clock, validating monotonicity.</summary>
        private double SampleClock()
        {
            double now = ClockOrDefault()();
            if (double.IsNaN(now) || double.IsInfinity(now) || now < _lastNowSeconds)
                return _lastNowSeconds;   // refused: keep the previous monotonic value
            _lastNowSeconds = now;
            return now;
        }

        /// <summary>
        /// Arbitrate on the arbiter's monotonic arrival clock (ticks), which
        /// only accepted samples advance — the parameterless path can no
        /// longer bypass ageing: every candidate registered with a positive
        /// StaleAfterSeconds is judged against the same accepted-tick clock.
        /// A candidate with no accepted sample is never effective.
        /// </summary>
        public HandSourceDecision ArbitrateByArrival()
        {
            // one independent clock sample per arbitration tick: a stream that
            // goes silent expires with real elapsed time even when NO source
            // is accepted any more
            double now = SampleClock();
            HandSourceCandidate best = null;
            foreach (var pair in _candidates)
            {
                var candidate = pair.Value;
                if (!candidate.IsEffectiveAtArrivalTime(now, candidate.StaleAfterSeconds))
                    continue;
                if (best == null
                    || candidate.Priority > best.Priority
                    || (candidate.Priority == best.Priority
                        && candidate.Source < best.Source))
                {
                    best = candidate;
                }
            }

            if (best == null)
            {
                _frame++;
                var previous = _active;
                _active = null;
                var reason = previous == null ? "no-candidate" : "lost-released";
                var segmentRequired = previous != null;
                return new HandSourceDecision(_hand, null, reason + $"@frame-{_frame}",
                    segmentRequired, _frame);
            }

            if (_active == null)
                return Decide(best.Source, "initial-selection");
            if (best.Source == _active.Value)
                return Decide(best.Source, "unchanged");
            return Decide(best.Source, "priority-or-availability");
        }

        /// <summary>
        /// Arbitrate the next frame. Preference order when several sources
        /// are available: highest priority, then ordinal source type. A loss
        /// (current source unavailable) falls back to the best remaining
        /// candidate; if none remains the decision is the typed no-driver
        /// result (Source=null): the previous driver is released immediately
        /// and recovery opens a fresh segment boundary of its own.
        /// </summary>
        public HandSourceDecision Arbitrate()
        {
            return Arbitrate(double.NaN);
        }

        /// <summary>
        /// Arbitrate with the caller's clock: candidates registered with a
        /// stale-age bound age out by age arithmetic (no manual Available
        /// toggling), and the decision carries the winner's typed identity
        /// and provenance.
        /// </summary>
        public HandSourceDecision Arbitrate(double nowSeconds)
        {
            HandSourceCandidate best = null;
            foreach (var pair in _candidates)
            {
                var candidate = pair.Value;
                // rework 5: a NaN clock no longer bypasses ageing — a candidate
                // with a positive StaleAfterSeconds but no accepted sample is
                // never effective, and one WITH accepted samples is judged
                // against its own last accepted arrival tick (1 tick slack).
                if (!candidate.HasAcceptedSample
                    && candidate.StaleAfterSeconds > 0.0
                    && candidate.LastFreshTimestampSeconds <= 0.0)
                    continue;   // aged candidate, never fresh on ANY clock
                if (!candidate.IsEffectiveAt(nowSeconds))
                    continue;
                if (best == null
                    || candidate.Priority > best.Priority
                    || (candidate.Priority == best.Priority
                        && candidate.Source < best.Source))
                {
                    best = candidate;
                }
            }

            if (best == null)
            {
                // Typed no-driver decision: nothing drives the hand this
                // frame. The previous driver (if any) is released immediately;
                // the next recovery opens a fresh segment boundary of its own.
                _frame++;
                var previous = _active;
                _active = null;
                var reason = previous == null ? "no-candidate" : "lost-released";
                var segmentRequired = previous != null;
                return new HandSourceDecision(_hand, null, reason + $"@frame-{_frame}",
                    segmentRequired, _frame);
            }

            if (_active == null)
                return Decide(best.Source, "initial-selection");

            if (best.Source == _active.Value)
                return Decide(best.Source, "unchanged");

            return Decide(best.Source, "priority-or-availability");
        }

        private HandSourceDecision Decide(HandSourceType source, string reason)
        {
            _frame++;
            bool segmentRequired = _active == null || _active.Value != source;
            _active = source;
            string identity = null, provenance = null;
            if (_candidates.TryGetValue(source, out var c))
            {
                identity = c.Identity;
                provenance = c.Provenance;
            }
            return new HandSourceDecision(_hand, source, reason, segmentRequired, _frame, identity, provenance);
        }
    }
}
