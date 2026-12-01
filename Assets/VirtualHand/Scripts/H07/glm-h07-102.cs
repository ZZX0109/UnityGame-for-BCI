using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// What the supervisor decided to do with one submitted producer event.
    /// Forwarded events reach the output stream; every refusal is typed so a
    /// dropped event is observable, never silently lost.
    /// </summary>
    public enum SupervisedRelay
    {
        Forwarded = 0,
        RefusedInLoss = 1,
        RefusedInRecoveryGate = 2,
        RefusedNotNewerTime = 3,
        RefusedDuplicateDown = 4,
        RefusedTerminalWithoutEpisode = 5,
        RefusedSideMismatch = 6,
    }

    /// <summary>Why the supervisor injected an event of its own.</summary>
    public enum SupervisorInjectedKind
    {
        /// <summary>Exactly-once cancellation of one active episode after tracking loss.</summary>
        LossCancel = 0,
        /// <summary>Episode bookkeeping cleared after the recovery gate passed.</summary>
        ResetMarker = 1,
    }

    /// <summary>
    /// One typed supervisor output: either a producer event relayed verbatim
    /// (provenance preserved, sequence renumbered into this runtime's own
    /// monotonic order) or a supervisor-injected Cancel/reset record.
    /// </summary>
    public readonly struct SupervisedOutput
    {
        public SupervisorInjectedKind InjectedKind { get; }
        public bool Injected { get; }
        public FingerContactEvent Event { get; }

        SupervisedOutput(bool injected, SupervisorInjectedKind kind, FingerContactEvent e)
        {
            Injected = injected;
            InjectedKind = kind;
            Event = e;
        }

        public static SupervisedOutput Relay(FingerContactEvent e) => new SupervisedOutput(false, default, e);
        public static SupervisedOutput InjectedCancel(FingerContactEvent e) => new SupervisedOutput(true, SupervisorInjectedKind.LossCancel, e);
        public static SupervisedOutput Reset(FingerContactEvent e) => new SupervisedOutput(true, SupervisorInjectedKind.ResetMarker, e);
    }

    /// <summary>Typed result of one tracking report.</summary>
    public readonly struct SupervisedReport
    {
        public bool Accepted { get; }
        /// <summary>False for a non-finite/non-newer timestamp (counted as an invalid/stale report).</summary>
        public bool TimestampValid { get; }
        public string Code { get; }

        SupervisedReport(bool accepted, bool timestampValid, string code)
        {
            Accepted = accepted;
            TimestampValid = timestampValid;
            Code = code;
        }

        public static SupervisedReport Ok(string code) => new SupervisedReport(true, true, code);
        public static SupervisedReport Bad(string code) => new SupervisedReport(false, false, code);
    }

    /// <summary>
    /// H07-102 tracking-loss event supervisor for exactly one hand.
    ///
    /// Capability slice over the accepted H08 event surface (read-only
    /// consumption; no shared production owner is modified):
    /// - 失追取消: the loss transition injects exactly one Cancel per active
    ///   (finger, object) episode, at the frozen clock, with no synthetic
    ///   Down/Held/Up anywhere — repeated lost reports are idempotent.
    /// - 恢复门控: after loss, producer events are suppressed until the hand
    ///   reports
    ///   measured for N consecutive reports; any lost report restarts the gate.
    /// - 冻结时间: the clock freezes at the last accepted measured timestamp
    ///   and never advances during loss or gating; injected events carry it.
    /// - 事件重置: when the gate passes, episode bookkeeping is cleared (typed
    ///   reset marker emitted once), so post-recovery contacts open fresh
    ///   episodes.
    ///
    /// Instance state only — one runtime per hand side; sides are explicit and
    /// a submitted event whose hand field disagrees is typed-refused. The
    /// supervisor never upgrades provenance: relayed events keep the
    /// producer's truth source, so assistance never becomes measurement.
    /// </summary>
    public sealed class GLMH07102Runtime
    {
        private readonly FingerContactHand _side;
        private readonly int _recoveryGateFrames;

        private readonly List<SupervisedOutput> _output = new List<SupervisedOutput>();
        private readonly Dictionary<FingerContactFinger, int> _activeEpisodes = new Dictionary<FingerContactFinger, int>();
        private readonly List<FingerContactFinger> _activeScratch = new List<FingerContactFinger>();

        private ulong _sequence;
        private double _frozenTimeSeconds;
        /// <summary>Event-plane ordering watermark: strictly-older producer events are refused.</summary>
        private double _lastRelayedEventTime = double.NegativeInfinity;
        /// <summary>Explicit upstream epoch at the entry (review r3): admitted on first sight; a different later epoch is refused.</summary>
        private long _currentEpoch;
        private bool _epochSeen;
        /// <summary>Starts true: before the first measured report nothing may relay (initial admission gate, review r1).</summary>
        private bool _inLoss = true;
        private bool _everMeasured;
        private int _gateProgress;
        private bool _gatePending = true;

        private long _cancelledEpisodes;
        private long _gatedEvents;
        private long _lostReports;
        private long _resetMarkers;

        public GLMH07102Runtime(FingerContactHand side, int recoveryGateFrames = 3)
        {
            if (side != FingerContactHand.Left && side != FingerContactHand.Right)
                throw new ArgumentOutOfRangeException(nameof(side), "side must be Left or Right");
            if (recoveryGateFrames < 1)
                throw new ArgumentOutOfRangeException(nameof(recoveryGateFrames),
                    "recovery gate must require at least one measured report");
            _side = side;
            _recoveryGateFrames = recoveryGateFrames;
        }

        public FingerContactHand Side => _side;
        public bool InLoss => _inLoss;
        public bool RecoveryGatePending => _gatePending;
        public int GateProgress => _gateProgress;
        public int RecoveryGateFrames => _recoveryGateFrames;
        /// <summary>Last accepted measured timestamp; frozen during loss and gating.</summary>
        public double FrozenTimeSeconds => _frozenTimeSeconds;
        public long CancelledEpisodes => _cancelledEpisodes;
        public long GatedEvents => _gatedEvents;
        public long LostReports => _lostReports;
        public long ResetMarkers => _resetMarkers;
        public int ActiveEpisodes => _activeEpisodes.Count;

        /// <summary>
        /// Tracking report for this hand. measured=false, a non-finite
        /// timestamp and a strictly-older timestamp are all loss-class
        /// reports: the first one after a measured stretch cancels active
        /// episodes exactly once and freezes the clock; further ones are
        /// idempotent. A measured report at the same timestamp as the frozen
        /// clock is accepted (multiple reports inside one zero-dt frame must
        /// still count toward the recovery gate); the frozen clock only
        /// advances when the timestamp strictly moves forward.
        /// </summary>
        public SupervisedReport Report(bool measured, double timestampSeconds)
        {
            if (!IsFinite(timestampSeconds))
            {
                HandleLoss("non_finite_timestamp");
                return SupervisedReport.Bad("NON_FINITE_TIMESTAMP");
            }
            bool sameOrNewer = !_everMeasured || timestampSeconds >= _frozenTimeSeconds;
            if (measured && sameOrNewer)
            {
                if (_everMeasured && timestampSeconds > _frozenTimeSeconds)
                    _frozenTimeSeconds = timestampSeconds;
                else if (!_everMeasured)
                    _frozenTimeSeconds = timestampSeconds;
                _everMeasured = true;

                if (_gatePending)
                {
                    _gateProgress++;
                    if (_gateProgress >= _recoveryGateFrames)
                    {
                        _gatePending = false;
                        _gateProgress = 0;
                        EmitResetMarker();
                    }
                }
                _inLoss = false;
                return SupervisedReport.Ok("MEASURED");
            }
            if (!measured)
            {
                HandleLoss("lost_report");
                return SupervisedReport.Ok("LOST");
            }
            // Measured flag but a strictly-older timestamp.
            HandleLoss("stale_timestamp");
            return SupervisedReport.Bad("STALE_TIMESTAMP");
        }

        private void HandleLoss(string _)
        {
            _lostReports++;
            if (!_inLoss)
            {
                _inLoss = true;
                CancelActiveEpisodes();
                // The ledger epoch ends with the loss: the next Submit re-learns
                // the (possibly restarted) upstream epoch (review r3).
                _epochSeen = false;
            }
            if (!_gatePending)
            {
                _gatePending = true;
                _gateProgress = 0;
            }
            else
            {
                _gateProgress = 0; // any loss restarts the recovery gate
            }
            // FrozenTimeSeconds is deliberately not advanced here.
        }

        /// <summary>
        /// Relays one producer event. Only events from the measured, ungated
        /// state reach the output; refusals are typed and counted.
        ///
        /// Review r3: the epoch is an EXPLICIT upstream value supplied at the
        /// entry — the runtime tracks the epoch it first sees and refuses any
        /// event declaring a different (older) epoch, so a producer that
        /// restarts its sequence at 1 after a reset is admitted with its new
        /// epoch, while a delayed event from a prior epoch is refused even if
        /// its sequence number is numerically high. Producer sequencing and
        /// the supervisor's own output sequencing are fully independent.
        ///
        /// Rework r4 (epoch binding authority): only an event that actually
        /// passes the loss/gate and chronology checks may teach the epoch.
        /// Events arriving while in loss or in the recovery gate are not from
        /// a measured, admitted producer, so they must neither bind nor pin
        /// the epoch — otherwise a delayed pre-loss event arriving during the
        /// gate re-binds the old epoch and the recovered producer is rejected
        /// after the gate opens. Non-finite and stale timestamps also never
        /// change the binding.
        /// </summary>
        public SupervisedRelay Submit(in FingerContactEvent e, long upstreamEpoch)
        {
            if (e.Hand != _side)
            {
                _gatedEvents++;
                return SupervisedRelay.RefusedSideMismatch;
            }
            if (_inLoss || _gatePending)
            {
                _gatedEvents++;
                // Rework r4: loss/gate events leave the epoch learning
                // untouched; HandleLoss already armed re-learning.
                return _inLoss ? SupervisedRelay.RefusedInLoss : SupervisedRelay.RefusedInRecoveryGate;
            }
            if (!IsFinite(e.Time) || e.Time < _lastRelayedEventTime)
            {
                _gatedEvents++;
                // Rework r4: an invalid/stale first arrival must not bind.
                return SupervisedRelay.RefusedNotNewerTime;
            }
            if (!_epochSeen)
            {
                _epochSeen = true;
                _currentEpoch = upstreamEpoch;
            }
            else if (upstreamEpoch != _currentEpoch)
            {
                _gatedEvents++;
                return SupervisedRelay.RefusedNotNewerTime;
            }

            switch (e.Type)
            {
                case FingerContactEventType.Down:
                    if (_activeEpisodes.ContainsKey(e.Finger))
                    {
                        _gatedEvents++;
                        return SupervisedRelay.RefusedDuplicateDown;
                    }
                    _activeEpisodes[e.Finger] = e.ObjectId;
                    break;
                case FingerContactEventType.Held:
                case FingerContactEventType.Up:
                case FingerContactEventType.Cancel:
                    // Episode continuity is keyed by (finger, object): a Held,
                    // Up or Cancel naming a different object than the live
                    // episode on the same finger is a pre-loss/foreign entry
                    // and must NOT update the ledger or stream (review r2:
                    // a pre-loss Held must not pass right after recovery).
                    if (!_activeEpisodes.TryGetValue(e.Finger, out int activeObject) ||
                        activeObject != e.ObjectId)
                    {
                        _gatedEvents++;
                        // Same typed refusal for a foreign Held: it names an
                        // episode that does not exist in the current ledger.
                        return SupervisedRelay.RefusedTerminalWithoutEpisode;
                    }
                    if (e.Type != FingerContactEventType.Held)
                        _activeEpisodes.Remove(e.Finger);
                    break;
            }

            _frozenTimeSeconds = Math.Max(_frozenTimeSeconds, e.Time);
            _lastRelayedEventTime = e.Time;
            Relay(e);
            return SupervisedRelay.Forwarded;
        }

        /// <summary>Explicit out-of-band cancellation; typed-refuses when there is nothing to cancel.</summary>
        public bool CancelAll()
        {
            if (_activeEpisodes.Count == 0) return false;
            CancelActiveEpisodes();
            return true;
        }

        private void CancelActiveEpisodes()
        {
            if (_activeEpisodes.Count == 0) return;
            _activeScratch.Clear();
            foreach (var pair in _activeEpisodes) _activeScratch.Add(pair.Key);
            // Deterministic order: enum declaration order (thumb..little).
            _activeScratch.Sort((a, b) => ((int)a).CompareTo((int)b));
            foreach (FingerContactFinger finger in _activeScratch)
            {
                var cancel = new FingerContactEvent
                {
                    Type = FingerContactEventType.Cancel,
                    Hand = _side,
                    Finger = finger,
                    ObjectId = _activeEpisodes[finger],
                    Time = _frozenTimeSeconds,
                    Sequence = NextSequence(),
                    // Supervisor-injected: provenance is the supervisor itself,
                    // never relabelled as engine or external truth.
                    TruthSource = FingerContactTruthSource.InferredContact,
                    CancelReason = FingerContactCancelReason.None,
                };
                _output.Add(SupervisedOutput.InjectedCancel(cancel));
                _cancelledEpisodes++;
            }
            _activeEpisodes.Clear();
        }

        private void EmitResetMarker()
        {
            var marker = new FingerContactEvent
            {
                Type = FingerContactEventType.Contact, // marker piggybacks the raw kind
                Hand = _side,
                Finger = FingerContactFinger.Thumb,
                ObjectId = -1,
                Time = _frozenTimeSeconds,
                Sequence = NextSequence(),
                TruthSource = FingerContactTruthSource.InferredContact,
                CancelReason = (FingerContactCancelReason)int.MinValue, // reserved: reset marker
            };
            _output.Add(SupervisedOutput.Reset(marker));
            _resetMarkers++;
            // The reset marker closes the previous ledger epoch; producer
            // admission for the NEW epoch is governed by the explicit upstream
            // epoch value supplied to Submit (review r3).
            // Rework r4: binding authority is the measured tracking
            // acceptance — the gate just opened on N consecutive measured
            // reports, so epoch learning re-arms HERE, at the measured
            // acceptance boundary, not on gate events.
            _epochSeen = false;
        }

        private void Relay(in FingerContactEvent e)
        {
            var copy = e;
            copy.Sequence = NextSequence();
            _output.Add(SupervisedOutput.Relay(copy));
        }

        private ulong NextSequence() => ++_sequence;

        /// <summary>Drains the output stream in emission order.</summary>
        public List<SupervisedOutput> Drain()
        {
            var drained = new List<SupervisedOutput>(_output);
            _output.Clear();
            return drained;
        }

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
