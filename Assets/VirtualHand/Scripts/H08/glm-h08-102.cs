using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.H08
{
    /// <summary>Typed per-finger decision for one supervised sample.</summary>
    public enum HysteresisDecision
    {
        /// <summary>No episode; sample stays outside the enter zone.</summary>
        Idle = 0,
        /// <summary>Inside the enter zone; raw Contact notice relayed once.</summary>
        EnterCandidate = 1,
        /// <summary>Debounce confirmation passed; Down relayed for this episode.</summary>
        Down = 2,
        /// <summary>Confirmed episode continues; Held relayed at most once per timestamp.</summary>
        Held = 3,
        /// <summary>Outside the exit zone; Up relayed (episode closes).</summary>
        Up = 4,
        /// <summary>Neighbour-adjacency guard rejected the raw detection (mis-touch).</summary>
        RefusedNeighbourGuard = 5,
        /// <summary>Invalid input (non-finite distance/time) — typed refusal, no state change.</summary>
        RefusedInvalid = 6,
        /// <summary>Stale timestamp (older than this finger's last sample) — typed refusal.</summary>
        RefusedStaleTime = 7,
    }

    /// <summary>One supervised output record for a finger sample.</summary>
    public readonly struct HysteresisOutput
    {
        public HysteresisDecision Decision { get; }
        public FingerContactEvent Event { get; }

        HysteresisOutput(HysteresisDecision d, FingerContactEvent e)
        {
            Decision = d;
            Event = e;
        }

        public static HysteresisOutput Of(HysteresisDecision d, FingerContactEvent e)
            => new HysteresisOutput(d, e);
        public static HysteresisOutput Refused(HysteresisDecision d) => new HysteresisOutput(d, default);
    }

    /// <summary>
    /// H08-102: ten-finger spatial/temporal hysteresis supervisor over the
    /// accepted H08 event surface (one optional
    /// <see cref="FingerContactStateMachine"/> per hand may run downstream; this
    /// runtime owns the hysteresis policy and never writes shared state).
    ///
    /// - 空间迟滞: enter distance threshold &lt; exit threshold, so a finger
    ///   resting near the boundary does not chatter.
    /// - 时间迟滞: a raw detection must persist for debounceFrames consecutive
    ///   samples before Down is relayed (temporal debounce confirmation).
    /// - 多指并发: every finger owns an independent episode ledger; simultaneous
    ///   events across all ten fingers are ordered by per-finger emission then
    ///   finger index, with one global monotonic sequence.
    /// - 相邻指误触: while a finger has an active episode, a raw detection on a
    ///   *different* object within the adjacency window of the same hand is
    ///   refused as a neighbour mis-touch (typed), unless it persists for the
    ///   full debounce window on the new object (deliberate switch, which
    ///   cancels the old episode as ObjectSwitch semantics downstream).
    ///
    /// Zero ghost terminals: Up is emitted only from a confirmed episode; a
    /// still-pending debounce candidate that leaves the enter zone simply
    /// clears silently. Anomalous (non-finite/stale) input is typed-refused
    /// with no state change. Provenance is preserved verbatim from the sample.
    /// Instance state only; one runtime per hand side.
    /// </summary>
    public sealed class GLMH08102Runtime
    {
        private readonly FingerContactHand _side;
        private readonly float _enterDistanceMeters;
        private readonly float _exitDistanceMeters;
        private readonly int _debounceFrames;
        private readonly float _neighbourWindowMeters;

        private sealed class FingerState
        {
            public bool EpisodeActive;
            public int ObjectId;
            public bool PendingCandidate;
            public int CandidateObjectId;
            public int DebounceProgress;
            /// <summary>Set when the neighbour guard refused once; a persistent candidate confirms on the next window.</summary>
            public bool PersistentCandidate;
            public double LastHeldTime = double.NegativeInfinity;
            public double LastSampleTime = double.NegativeInfinity;
        }

        private readonly FingerState[] _fingers;
        private ulong _sequence;
        private long _neighbourRefusals;
        private long _invalidRefusals;

        public GLMH08102Runtime(FingerContactHand side,
            float enterDistanceMeters = -0.002f,
            float exitDistanceMeters = 0.002f,
            int debounceFrames = 2,
            float neighbourWindowMeters = 0.004f)
        {
            if (side != FingerContactHand.Left && side != FingerContactHand.Right)
                throw new ArgumentOutOfRangeException(nameof(side), "side must be Left or Right");
            if (enterDistanceMeters >= exitDistanceMeters)
                throw new ArgumentException("enter threshold must be strictly below exit threshold (hysteresis)");
            if (debounceFrames < 1)
                throw new ArgumentOutOfRangeException(nameof(debounceFrames),
                    "debounce must require at least one confirming sample");
            if (!IsFinite(neighbourWindowMeters) || neighbourWindowMeters < 0f)
                throw new ArgumentOutOfRangeException(nameof(neighbourWindowMeters));
            _side = side;
            _enterDistanceMeters = enterDistanceMeters;
            _exitDistanceMeters = exitDistanceMeters;
            _debounceFrames = debounceFrames;
            _neighbourWindowMeters = neighbourWindowMeters;
            _fingers = new FingerState[10];
            for (int i = 0; i < _fingers.Length; i++) _fingers[i] = new FingerState();
        }

        public FingerContactHand Side => _side;
        public long NeighbourRefusals => _neighbourRefusals;
        public long InvalidRefusals => _invalidRefusals;

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        private FingerContactFinger FingerAt(int index) => (FingerContactFinger)index;

        /// <summary>
        /// Supervises one finger sample. Returns the typed decision and, for
        /// relayed events (Contact/Down/Held/Up), the fully populated event.
        /// Review r1/r2 discipline: chronological frame identity is checked
        /// BEFORE the invalid-sample branch (an old invalid sample can never
        /// cancel a newer hold); a same-timestamp duplicate never advances
        /// debounce; while an episode is active, an observation naming a
        /// different object closes the episode with the canonical
        /// Cancel(ObjectSwitch) semantics of the accepted
        /// <see cref="FingerContactStateMachine"/> — the B observation then
        /// becomes a fresh candidate; B can never produce a Held or terminal
        /// that names A.
        /// </summary>
        public HysteresisOutput Step(in FingerContactSample s)
        {
            if (s.Hand != _side)
                return HysteresisOutput.Refused(HysteresisDecision.RefusedInvalid);
            int index = (int)s.Finger;
            if (index < 0 || index > 9 || s.Finger != FingerAt(index))
                return HysteresisOutput.Refused(HysteresisDecision.RefusedInvalid);
            if (!IsFinite(s.Time))
            {
                _invalidRefusals++;
                return HysteresisOutput.Refused(HysteresisDecision.RefusedInvalid);
            }

            var state = _fingers[index];
            // Chronological frame identity FIRST (review r2): an old invalid
            // sample must never cancel a newer hold.
            if (s.Time <= state.LastSampleTime)
            {
                _invalidRefusals++;
                return HysteresisOutput.Refused(HysteresisDecision.RefusedStaleTime);
            }

            if (!s.Valid)
            {
                // Invalid sample: typed refusal, no debounce/candidate state
                // change — but a live episode must still terminate safely
                // (Cancel, not ghost Up).
                if (state.EpisodeActive)
                {
                    state.EpisodeActive = false;
                    state.PendingCandidate = false;
                    state.DebounceProgress = 0;
                    return HysteresisOutput.Of(HysteresisDecision.Up,
                        MakeTerminal(s, FingerContactEventType.Cancel, state.ObjectId));
                }
                _invalidRefusals++;
                return HysteresisOutput.Refused(HysteresisDecision.RefusedInvalid);
            }
            if (!IsFinite(s.SignedDistance) || !IsFinite(s.Point.x) ||
                !IsFinite(s.Point.y) || !IsFinite(s.Point.z))
            {
                _invalidRefusals++;
                return HysteresisOutput.Refused(HysteresisDecision.RefusedInvalid);
            }
            state.LastSampleTime = s.Time;

            bool inEnterZone = s.SignedDistance <= _enterDistanceMeters;

            // --- Active episode: exit hysteresis and Held throttling ---
            if (state.EpisodeActive)
            {
                if (s.ObjectId == state.ObjectId)
                {
                    if (s.SignedDistance <= _exitDistanceMeters)
                    {
                        // Still inside the exit zone: continue the episode.
                        return RelayHeldIfNew(s, state);
                    }
                    // Beyond the exit threshold: confirmed Up, episode closes.
                    state.EpisodeActive = false;
                    state.DebounceProgress = 0;
                    state.PendingCandidate = false;
                    state.PersistentCandidate = false;
                    return HysteresisOutput.Of(HysteresisDecision.Up,
                        Make(s, FingerContactEventType.Up, state.ObjectId));
                }

                // An observation naming a DIFFERENT object while the episode
                // is active: canonical Cancel(ObjectSwitch) semantics from the
                // accepted state machine — the episode object is gone and the
                // switch is explicit, never a fabricated Up for A. The B
                // observation relays nothing this frame; it becomes a fresh
                // debounce candidate from the next sample on.
                state.EpisodeActive = false;
                state.PendingCandidate = false;
                state.PersistentCandidate = false;
                state.DebounceProgress = 0;
                var cancel = MakeTerminal(s, FingerContactEventType.Cancel, state.ObjectId);
                cancel.CancelReason = FingerContactCancelReason.ObjectSwitch;
                return HysteresisOutput.Of(HysteresisDecision.Up, cancel);
            }

            // --- No active episode: debounce the enter candidate ---
            if (inEnterZone)
            {
                if (!state.PendingCandidate ||
                    state.CandidateObjectId != s.ObjectId)
                {
                    state.PendingCandidate = true;
                    state.CandidateObjectId = s.ObjectId;
                    state.DebounceProgress = 1;
                }
                else
                {
                    state.DebounceProgress++;
                }

                if (state.DebounceProgress >= _debounceFrames)
                {
                    if (!NeighbourGuardAllows(s, state))
                    {
                        _neighbourRefusals++;
                        state.PendingCandidate = false;
                        state.DebounceProgress = 0;
                        // PersistentCandidate stays set: a persistent press
                        // confirms on the next debounce window.
                        return HysteresisOutput.Refused(HysteresisDecision.RefusedNeighbourGuard);
                    }
                    state.EpisodeActive = true;
                    state.ObjectId = s.ObjectId;
                    state.PendingCandidate = false;
                    state.PersistentCandidate = false;
                    state.DebounceProgress = 0;
                    state.LastHeldTime = s.Time;
                    return HysteresisOutput.Of(HysteresisDecision.Down,
                        Make(s, FingerContactEventType.Down, s.ObjectId));
                }

                // Debounce not yet satisfied: relay the raw Contact notice once
                // (first sample of the candidate window only).
                if (state.DebounceProgress == 1)
                    return HysteresisOutput.Of(HysteresisDecision.EnterCandidate,
                        Make(s, FingerContactEventType.Contact, s.ObjectId));
                return HysteresisOutput.Of(HysteresisDecision.EnterCandidate, default);
            }

            // Outside the enter zone with a pending candidate: clears silently
            // (no ghost terminal — the candidate never became a Down).
            state.PendingCandidate = false;
            state.PersistentCandidate = false;
            state.DebounceProgress = 0;
            return HysteresisOutput.Of(HysteresisDecision.Idle, default);
        }

        private HysteresisOutput RelayHeldIfNew(in FingerContactSample s, FingerState state)
        {
            if (s.Time > state.LastHeldTime)
            {
                state.LastHeldTime = s.Time;
                return HysteresisOutput.Of(HysteresisDecision.Held,
                    Make(s, FingerContactEventType.Held, state.ObjectId));
            }
            return HysteresisOutput.Of(HysteresisDecision.Held, default);
        }

        /// <summary>
        /// Neighbour mis-touch guard: if another finger of this hand currently
        /// holds an episode on a *different* object, the first confirmation of
        /// this finger's new-object candidate is refused as a likely mis-touch
        /// (adjacent fingers share the contact frame and one finger's press
        /// often drags a neighbour into its zone). A candidate that persists —
        /// still inside the enter zone at a later sample — is a deliberate
        /// press and confirms on the next reaching of the debounce window.
        /// Same-object multi-finger grips are always legal.
        /// </summary>
        private bool NeighbourGuardAllows(in FingerContactSample s, FingerState self)
        {
            bool neighbourActiveOnOtherObject = false;
            for (int i = 0; i < _fingers.Length; i++)
            {
                if (FingerAt(i) == s.Finger) continue;
                var other = _fingers[i];
                if (!other.EpisodeActive) continue;
                if (other.ObjectId == s.ObjectId) return true; // same object grip is legal
                neighbourActiveOnOtherObject = true;
            }
            if (!neighbourActiveOnOtherObject) return true;

            // First confirmation attempt on a different object while a
            // neighbour is active: refuse once, flag persistence.
            if (!self.PersistentCandidate)
            {
                self.PersistentCandidate = true;
                return false;
            }
            // Persisted across the refusal: deliberate press.
            return true;
        }

        private FingerContactEvent Make(in FingerContactSample s, FingerContactEventType type, int objectId)
        {
            return new FingerContactEvent
            {
                Type = type,
                Hand = s.Hand,
                Finger = s.Finger,
                ObjectId = objectId,
                Point = s.Point,
                Normal = s.Normal,
                Time = s.Time,
                Sequence = ++_sequence,
                TruthSource = s.TruthSource,
                CancelReason = FingerContactCancelReason.None,
            };
        }

        /// <summary>
        /// Terminal event derived from an observation of a DIFFERENT object
        /// (or an invalid sample) than the episode it closes: the terminal
        /// names the episode's own object id with inference provenance — the
        /// observed object B must never appear as the terminal's identity.
        /// For an invalid sample the last good frame time is used so a
        /// non-finite timestamp can never enter the event stream.
        /// </summary>
        private FingerContactEvent MakeTerminal(in FingerContactSample s,
            FingerContactEventType type, int episodeObjectId)
        {
            var e = Make(s, type, episodeObjectId);
            if (!IsFinite(e.Time)) e.Time = _fingers[(int)s.Finger].LastSampleTime;
            e.TruthSource = FingerContactTruthSource.InferredContact;
            return e;
        }

        /// <summary>
        /// Tracking loss on this hand: cancels every active episode with
        /// exactly one typed Cancel per finger (frozen clock = sample time),
        /// clears all pending candidates silently. Idempotent while no
        /// episodes remain.
        /// </summary>
        public List<FingerContactEvent> CancelAll(double timeSeconds)
        {
            var cancelled = new List<FingerContactEvent>();
            for (int i = 0; i < _fingers.Length; i++)
            {
                var state = _fingers[i];
                if (!state.EpisodeActive) continue;
                cancelled.Add(new FingerContactEvent
                {
                    Type = FingerContactEventType.Cancel,
                    Hand = _side,
                    Finger = FingerAt(i),
                    ObjectId = state.ObjectId,
                    Time = timeSeconds,
                    Sequence = ++_sequence,
                    TruthSource = FingerContactTruthSource.InferredContact,
                    CancelReason = FingerContactCancelReason.None,
                });
                state.EpisodeActive = false;
                state.PendingCandidate = false;
                state.DebounceProgress = 0;
            }
            return cancelled;
        }

        public int ActiveEpisodeCount
        {
            get
            {
                int n = 0;
                foreach (var state in _fingers) if (state.EpisodeActive) n++;
                return n;
            }
        }
    }
}
