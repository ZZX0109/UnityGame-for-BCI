using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// Sample-level hysteresis verdict (rework r3: NON-EMITTING filter). The
    /// supervisor no longer generates Down/Held/Up/Cancel events — the
    /// canonical <see cref="FingerContactStateMachine"/> is the single source
    /// of confirmed transitions. This layer only decides whether a raw sample
    /// may enter the state machine's debounce/confirmation path and whether
    /// an active episode should see the sample at all.
    /// </summary>
    public enum HysteresisDecision
    {
        /// <summary>Sample passes into the state machine (debounce continues).</summary>
        Admit = 0,
        /// <summary>Sample passes and completes the enter-debounce window.</summary>
        AdmitConfirming = 1,
        /// <summary>Sample is inside the hysteresis band of a live episode.</summary>
        HoldInBand = 2,
        /// <summary>Sample rejected (typed refusal; state machine not fed).</summary>
        Refused = 3,
    }

    /// <summary>Outcome of one supervised sample (no event is produced).</summary>
    public readonly struct HysteresisOutput
    {
        public HysteresisDecision Decision { get; }
        /// <summary>True when the refusal came from the neighbour guard.</summary>
        public bool NeighbourGuarded { get; }

        public HysteresisOutput(HysteresisDecision d, bool neighbourGuarded)
        {
            Decision = d;
            NeighbourGuarded = neighbourGuarded;
        }

        public static HysteresisOutput Of(HysteresisDecision d) => new HysteresisOutput(d, false);
        public static HysteresisOutput Refuse(bool neighbourGuarded) =>
            new HysteresisOutput(HysteresisDecision.Refused, neighbourGuarded);
    }

    /// <summary>
    /// H08-102 (rework r4): ten-finger hysteresis + neighbour mis-touch guard
    /// as a NON-EMITTING admission filter over a HOST-OWNED canonical
    /// <see cref="FingerContactStateMachine"/>.
    ///
    /// Division of labour (one source of confirmed transitions):
    ///  - THIS filter: per-finger frame-identity (chronology, validity,
    ///    finiteness), enter/exit hysteresis bands, enter-debounce counting,
    ///    neighbour mis-touch guard. It returns a verdict per sample.
    ///  - Host-owned FingerContactStateMachine: the ONLY generator of
    ///    Contact/Down/Held/Up/Cancel transitions, fed with admitted samples.
    ///
    /// Single submission path (r4): the Host passes its state machine once at
    /// construction — the filter never constructs one and never exposes a
    /// second feed path. Host pipeline:
    ///   sample -> filter.Supervise(sample) -> [filter feeds admitted samples
    ///   into the Host machine] -> Host reads machine.Events / DrainEvents().
    /// There is exactly ONE submission path: Supervise steps the machine
    /// internally; the Host never steps it for filtered samples.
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
            public bool EpisodeOpen;
            public int ObjectId;
            public int CandidateObjectId = -1;
            public int DebounceProgress;
            public double LastSampleTime = double.NegativeInfinity;
        }

        private readonly FingerState[] _fingers;
        private readonly FingerContactStateMachine _stateMachine;
        private long _neighbourRefusals;
        private long _invalidRefusals;

        /// <summary>
        /// Creates the filter over a HOST-OWNED canonical state machine
        /// (required, never null — the filter does not construct one).
        /// </summary>
        public GLMH08102Runtime(FingerContactHand side,
            float enterDistanceMeters,
            float exitDistanceMeters,
            int debounceFrames,
            float neighbourWindowMeters,
            FingerContactStateMachine hostStateMachine)
        {
            if (enterDistanceMeters > exitDistanceMeters)
                throw new ArgumentException("enter threshold must be <= exit threshold (Schmitt band)");
            if (debounceFrames < 1)
                throw new ArgumentException("debounce frames must be >= 1");
            if (hostStateMachine == null)
                throw new ArgumentNullException(nameof(hostStateMachine),
                    "the canonical state machine is Host-owned and required (rework r4)");
            _side = side;
            _enterDistanceMeters = enterDistanceMeters;
            _exitDistanceMeters = exitDistanceMeters;
            _debounceFrames = debounceFrames;
            _neighbourWindowMeters = neighbourWindowMeters;
            _stateMachine = hostStateMachine;
            _fingers = new FingerState[10];
            for (int i = 0; i < _fingers.Length; i++) _fingers[i] = new FingerState();
        }

        public FingerContactHand Side => _side;
        public FingerContactStateMachine StateMachine => _stateMachine;
        public long NeighbourRefusals => _neighbourRefusals;
        public long InvalidRefusals => _invalidRefusals;

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        private FingerState State(FingerContactFinger finger)
        {
            int index = (int)finger;
            if (index < 0 || index >= _fingers.Length)
                throw new ArgumentOutOfRangeException(nameof(finger));
            return _fingers[index];
        }

        /// <summary>
        /// Supervises one raw sample and, when admitted, feeds the canonical
        /// state machine (the sole transition source). Returns the verdict;
        /// confirmed events accumulate in <see cref="StateMachine"/>.Events.
        /// Frame identity first (r2 discipline): an old invalid sample can
        /// never disturb a newer episode.
        /// </summary>
        public HysteresisOutput Supervise(in FingerContactSample s)
        {
            if (s.Hand != _side)
            {
                _invalidRefusals++;
                return HysteresisOutput.Refuse(false);
            }
            var state = State(s.Finger);

            // Chronological frame identity FIRST: an old (or same-timestamp)
            // sample is refused before anything else — an old invalid sample
            // can never cancel a newer episode.
            if (!IsFinite(s.Time) || s.Time <= state.LastSampleTime)
            {
                _invalidRefusals++;
                _stateMachine.Step(Invalidated(s));
                return HysteresisOutput.Refuse(false);
            }
            state.LastSampleTime = s.Time;

            bool episodeOpen = state.EpisodeOpen;
            if (!s.Valid || !IsFinite(s.SignedDistance) ||
                !IsFinite(s.Point.x) || !IsFinite(s.Point.y) || !IsFinite(s.Point.z))
            {
                // Invalid sample: forward ONCE so the state machine's own
                // tracking-loss path (typed Cancel, never a ghost Up) runs,
                // but only if a real state change can happen; duplicate
                // invalid samples after that are plain refusals.
                _stateMachine.Step(s);
                _invalidRefusals++;
                return HysteresisOutput.Refuse(false);
            }

            bool inEnterZone = s.SignedDistance <= _enterDistanceMeters;
            bool inExitBand = s.SignedDistance <= _exitDistanceMeters;

            if (episodeOpen)
            {
                if (s.ObjectId == state.ObjectId && inExitBand)
                {
                    // Inside the band of the open episode: the state machine
                    // keeps its episode; nothing new to confirm.
                    _stateMachine.Step(s);
                    return HysteresisOutput.Of(HysteresisDecision.HoldInBand);
                }
                if (s.ObjectId != state.ObjectId)
                {
                    // Different object while an episode is open: close our
                    // bookkeeping and let the state machine produce the
                    // canonical Cancel(ObjectSwitch) via its invalid-sample
                    // path is NOT possible (sample is valid), so the filter
                    // declares the episode closed and forwards the sample as
                    // a fresh candidate — the machine sees a new object id
                    // and emits Cancel(ObjectSwitch) itself.
                    state.EpisodeOpen = false;
                    state.DebounceProgress = 0;
                    state.CandidateObjectId = -1;
                    _stateMachine.Step(s);
                    return HysteresisOutput.Of(HysteresisDecision.Admit);
                }
                // Same object beyond the exit threshold: episode closes in the
                // machine's own Up path; mirror the bookkeeping.
                state.EpisodeOpen = false;
                state.DebounceProgress = 0;
                state.CandidateObjectId = -1;
                _stateMachine.Step(s);
                return HysteresisOutput.Of(HysteresisDecision.Admit);
            }

            // No open episode: debounce the enter candidate.
            if (!inEnterZone)
            {
                state.DebounceProgress = 0;
                state.CandidateObjectId = -1;
                _stateMachine.Step(s);
                return HysteresisOutput.Of(HysteresisDecision.Admit);
            }

            if (state.CandidateObjectId != s.ObjectId)
            {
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
                    state.DebounceProgress = 0;
                    state.CandidateObjectId = -1;
                    return HysteresisOutput.Refuse(true);
                }
                state.EpisodeOpen = true;
                state.ObjectId = s.ObjectId;
                state.DebounceProgress = 0;
                state.CandidateObjectId = -1;
                _stateMachine.Step(s);
                return HysteresisOutput.Of(HysteresisDecision.AdmitConfirming);
            }

            _stateMachine.Step(s);
            return HysteresisOutput.Of(HysteresisDecision.Admit);
        }

        private static FingerContactSample Invalidated(in FingerContactSample s)
        {
            var copy = s;
            copy.Valid = false;
            return copy;
        }

        private bool NeighbourGuardAllows(in FingerContactSample s, FingerState self)
        {
            if (_neighbourWindowMeters <= 0f) return true;
            foreach (var other in _fingers)
            {
                if (other == self || !other.EpisodeOpen) continue;
                // Neighbour episode on a nearby object id within the window is
                // a probable mis-touch: this finger's new Down is refused.
                int delta = Math.Abs(other.ObjectId - s.ObjectId);
                if (delta != 0 && delta <= (int)Mathf.Ceil(_neighbourWindowMeters * 1000f))
                    return false;
            }
            return true;
        }
    }
}
