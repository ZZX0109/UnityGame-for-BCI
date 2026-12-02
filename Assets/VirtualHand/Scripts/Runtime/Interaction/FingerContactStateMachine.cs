using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>
    /// Keyboard-agnostic bimanual ten-finger contact state machine.
    ///
    /// Pure software core: callers push <see cref="FingerContactSample"/> values
    /// (from engine collisions, external truth feeds or inferred contact) and
    /// receive generic Contact/Down/Held/Up/Cancel events. Per (hand, finger)
    /// pair the machine implements:
    ///  - Schmitt enter/exit hysteresis (EnterThreshold deeper than ExitThreshold);
    ///  - debounce on enter (N consecutive in-zone timestamps) and on exit
    ///    (M consecutive out-of-zone timestamps), so single-sample jitter cannot
    ///    fabricate Down/Up edges;
    ///  - same-frame idempotence: samples whose timestamp was already processed
    ///    for that finger are ignored — one timestamp, one decision;
    ///  - explicit object-switch ordering: Cancel(reason=OBJECT_SWITCH) for the
    ///    old object precedes Contact (and later Down) for the new object;
    ///  - tracking-loss cancellation: an invalid sample on any active or pending
    ///    episode emits Cancel, never a fabricated Up.
    ///
    /// No letter, key or fixed-text logic exists anywhere in this core; test
    /// fixtures are a plane and a sphere identified only by integer ids.
    /// Engine collisions are provenance only — never force, grip strength or
    /// any external ground truth.
    /// </summary>
    public class FingerContactStateMachine
    {
        /// <summary>Signed distance must be &lt;= this to count as inside the contact zone (metres).</summary>
        public float EnterThreshold;

        /// <summary>Once down, contact remains until distance is &gt; this (Schmitt hysteresis gap).</summary>
        public float ExitThreshold;

        /// <summary>Consecutive in-zone timestamps required before Down is confirmed.</summary>
        public int EnterDebounceSamples;

        /// <summary>Consecutive out-of-zone timestamps required before Up is confirmed.</summary>
        public int ExitDebounceSamples;

        private enum Phase
        {
            /// <summary>No confirmed contact; waiting for enter.</summary>
            Free,
            /// <summary>Enter threshold crossed; counting in-zone timestamps toward Down.</summary>
            PendingDown,
            /// <summary>Confirmed contact; Held continues while inside the hysteresis band.</summary>
            Down,
            /// <summary>Outside contact zone; counting out-of-zone timestamps toward Up.</summary>
            PendingUp,
        }

        private sealed class FingerState
        {
            public Phase Phase;
            public int ObjectId;
            public Vector3 Point;
            public Vector3 Normal;
            public double Time;
            public bool HasTime;
            public FingerContactTruthSource TruthSource;
            public int DebounceCount;
        }

        private readonly Dictionary<FingerContactHand, Dictionary<FingerContactFinger, FingerState>> _states =
            new Dictionary<FingerContactHand, Dictionary<FingerContactFinger, FingerState>>();

        private ulong _sequence;
        private readonly List<FingerContactEvent> _events = new List<FingerContactEvent>();

        /// <summary>
        /// Events accumulated since the last drain. Cumulative by design so episode-level
        /// invariants (one Down, at most one terminal event) can be checked across Steps.
        /// Call <see cref="DrainEvents"/> to consume; <see cref="Reset"/> also clears.
        /// </summary>
        public IReadOnlyList<FingerContactEvent> Events => _events;

        /// <summary>
        /// r4 (GLM-H08-022): read-only open-episode probe. A channel is
        /// LIVE when its state machine holds a contact episode (confirmed
        /// Down, or PendingUp while the debounce counts toward the Up).
        /// The frame adapter uses this to route an eligibility refusal to
        /// a TERMINAL instead of silently continuing the episode.
        /// </summary>
        public bool IsChannelLive(FingerContactHand hand, FingerContactFinger finger)
        {
            if (!_states.TryGetValue(hand, out var perFinger) ||
                !perFinger.TryGetValue(finger, out var st))
                return false;
            return st.Phase == Phase.Down || st.Phase == Phase.PendingUp;
        }

        /// <summary>Return accumulated events and clear the buffer.</summary>
        public FingerContactEvent[] DrainEvents()
        {
            var copy = _events.ToArray();
            _events.Clear();
            return copy;
        }

        public FingerContactStateMachine(
            float enterThreshold = -0.005f,
            float exitThreshold = +0.005f,
            int enterDebounceSamples = 2,
            int exitDebounceSamples = 2)
        {
            if (enterThreshold > exitThreshold)
                throw new ArgumentException("enterThreshold must be <= exitThreshold for a valid Schmitt band");
            if (enterDebounceSamples < 1 || exitDebounceSamples < 1)
                throw new ArgumentException("debounce sample counts must be >= 1");
            EnterThreshold = enterThreshold;
            ExitThreshold = exitThreshold;
            EnterDebounceSamples = enterDebounceSamples;
            ExitDebounceSamples = exitDebounceSamples;
        }

        private FingerState GetState(FingerContactHand hand, FingerContactFinger finger)
        {
            if (!_states.TryGetValue(hand, out var perHand))
            {
                perHand = new Dictionary<FingerContactFinger, FingerState>();
                _states[hand] = perHand;
            }
            if (!perHand.TryGetValue(finger, out var st))
            {
                st = new FingerState { Phase = Phase.Free, ObjectId = 0, Time = -1 };
                perHand[finger] = st;
            }
            return st;
        }

        /// <summary>
        /// r3: read-only peek at a finger's last-seen timestamp, used by the
        /// FrameContactAdapter to schedule revocations strictly AFTER the
        /// data stream (the Step() stale guard refuses &lt;= before validity).
        /// Returns false when the finger has never been stepped.
        /// </summary>
        public bool TryPeekLastTime(FingerContactHand hand, FingerContactFinger finger, out double time)
        {
            time = -1;
            if (_states.TryGetValue(hand, out var perHand) &&
                perHand.TryGetValue(finger, out var st) && st.HasTime)
            {
                time = st.Time;
                return true;
            }
            return false;
        }

        private void Emit(FingerState st, FingerContactEventType type, FingerContactHand hand,
            FingerContactFinger finger, int objectId, double time,
            FingerContactCancelReason reason = FingerContactCancelReason.None)
        {
            _sequence++;
            _events.Add(new FingerContactEvent
            {
                Type = type,
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                Point = st.Point,
                Normal = st.Normal,
                Time = time,
                Sequence = _sequence,
                TruthSource = st.TruthSource,
                CancelReason = reason,
            });
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);

        /// <summary>
        /// Feed one sample. Non-finite distance/point/normal values are ignored
        /// defensively; out-of-order timestamps are rejected; a timestamp already
        /// processed for that finger is ignored (same-frame idempotence).
        /// </summary>
        public void Step(in FingerContactSample s)
        {
            if (!Finite(s.SignedDistance) || !Finite(s.Point) || !Finite(s.Normal))
                return;

            var st = GetState(s.Hand, s.Finger);
            if (st.HasTime && s.Time <= st.Time)
                return; // same-frame duplicate or out-of-order: one timestamp, one decision
            st.Time = s.Time;
            st.HasTime = true;
            st.Point = s.Point;
            st.Normal = s.Normal;
            st.TruthSource = s.TruthSource;

            bool inZone = s.SignedDistance <= EnterThreshold;
            bool outOfZone = s.SignedDistance >= ExitThreshold;

            switch (st.Phase)
            {
                case Phase.Free:
                    EnterOrPend(st, s, inZone);
                    break;

                case Phase.PendingDown:
                    if (!s.Valid)
                    {
                        // Lost before confirmation: Cancel the pending episode, back to free.
                        Emit(st, FingerContactEventType.Cancel, s.Hand, s.Finger, st.ObjectId, s.Time);
                        st.Phase = Phase.Free;
                        st.DebounceCount = 0;
                        break;
                    }
                    if (s.ObjectId != st.ObjectId)
                    {
                        // Object switched before Down confirmed: Cancel(OBJECT_SWITCH), fresh episode on new object.
                        Emit(st, FingerContactEventType.Cancel, s.Hand, s.Finger, st.ObjectId, s.Time,
                            FingerContactCancelReason.ObjectSwitch);
                        st.ObjectId = s.ObjectId;
                        st.DebounceCount = 0;
                        EnterOrPend(st, s, inZone);
                        break;
                    }
                    if (inZone)
                    {
                        st.DebounceCount++;
                        if (st.DebounceCount >= EnterDebounceSamples)
                        {
                            st.Phase = Phase.Down;
                            // Differential contract: the Contact mirror belongs to the
                            // confirmed state, emitted with (not before) its Down.
                            Emit(st, FingerContactEventType.Down, s.Hand, s.Finger, s.ObjectId, s.Time);
                            Emit(st, FingerContactEventType.Contact, s.Hand, s.Finger, s.ObjectId, s.Time);
                        }
                    }
                    else if (outOfZone)
                    {
                        st.Phase = Phase.Free;
                        st.DebounceCount = 0;
                    }
                    // between thresholds: stay pending (hysteresis band)
                    break;

                case Phase.Down:
                    if (!s.Valid)
                    {
                        // Tracking lost on a confirmed contact: Cancel, never a fabricated Up.
                        Emit(st, FingerContactEventType.Cancel, s.Hand, s.Finger, st.ObjectId, s.Time);
                        st.Phase = Phase.Free;
                        st.DebounceCount = 0;
                        break;
                    }
                    if (s.ObjectId != st.ObjectId)
                    {
                        // Differential contract: an object switch CANCELS the old
                        // episode (reason=OBJECT_SWITCH); the hand never reports the
                        // old object as released by the finger. The new object starts
                        // a fresh episode with its own enter debounce.
                        Emit(st, FingerContactEventType.Cancel, s.Hand, s.Finger, st.ObjectId, s.Time,
                            FingerContactCancelReason.ObjectSwitch);
                        st.ObjectId = s.ObjectId;
                        st.Phase = Phase.Free;
                        st.DebounceCount = 0;
                        EnterOrPend(st, s, inZone);
                        break;
                    }
                    if (outOfZone)
                    {
                        st.DebounceCount = 1;
                        st.Phase = Phase.PendingUp;
                        if (ExitDebounceSamples <= 1)
                        {
                            Emit(st, FingerContactEventType.Up, s.Hand, s.Finger, st.ObjectId, s.Time);
                            st.Phase = Phase.Free;
                            st.DebounceCount = 0;
                        }
                        else
                        {
                            // DS canonical: latched from the first out-of-zone frame.
                            Emit(st, FingerContactEventType.Held, s.Hand, s.Finger, st.ObjectId, s.Time);
                            Emit(st, FingerContactEventType.Contact, s.Hand, s.Finger, st.ObjectId, s.Time);
                        }
                    }
                    else if (inZone)
                    {
                        st.DebounceCount = 0;
                        // DS canonical: every confirmed-contact frame (in-zone
                        // included) carries Held plus its Contact mirror
                        Emit(st, FingerContactEventType.Held, s.Hand, s.Finger, s.ObjectId, s.Time);
                        Emit(st, FingerContactEventType.Contact, s.Hand, s.Finger, s.ObjectId, s.Time);
                    }
                    // between thresholds (hysteresis band): remain Down without event
                    break;

                case Phase.PendingUp:
                    if (!s.Valid)
                    {
                        // Lost while exit pending: Cancel (we cannot claim a clean release).
                        Emit(st, FingerContactEventType.Cancel, s.Hand, s.Finger, st.ObjectId, s.Time);
                        st.Phase = Phase.Free;
                        st.DebounceCount = 0;
                        break;
                    }
                    if (s.ObjectId != st.ObjectId)
                    {
                        // Differential contract: object switch during pending exit is a
                        // Cancel(OBJECT_SWITCH), not a release — the contact was never
                        // cleanly confirmed released.
                        Emit(st, FingerContactEventType.Cancel, s.Hand, s.Finger, st.ObjectId, s.Time,
                            FingerContactCancelReason.ObjectSwitch);
                        st.ObjectId = s.ObjectId;
                        st.Phase = Phase.Free;
                        st.DebounceCount = 0;
                        EnterOrPend(st, s, inZone);
                        break;
                    }
                    if (outOfZone)
                    {
                        st.DebounceCount++;
                        if (st.DebounceCount >= ExitDebounceSamples)
                        {
                            Emit(st, FingerContactEventType.Up, s.Hand, s.Finger, st.ObjectId, s.Time);
                            st.Phase = Phase.Free;
                            st.DebounceCount = 0;
                        }
                        else
                        {
                            // DS canonical: every latched frame carries Held plus its
                            // Contact mirror — the consumer sees an unbroken contact
                            // until Up actually fires.
                            Emit(st, FingerContactEventType.Held, s.Hand, s.Finger, st.ObjectId, s.Time);
                            Emit(st, FingerContactEventType.Contact, s.Hand, s.Finger, st.ObjectId, s.Time);
                        }
                    }
                    else if (inZone)
                    {
                        // Re-entered before exit debounce completed: back to confirmed Down.
                        st.Phase = Phase.Down;
                        st.DebounceCount = 0;
                        Emit(st, FingerContactEventType.Held, s.Hand, s.Finger, s.ObjectId, s.Time);
                    }
                    break;
            }
        }

        private void EnterOrPend(FingerState st, in FingerContactSample s, bool inZone)
        {
            if (inZone)
            {
                st.ObjectId = s.ObjectId;
                st.DebounceCount = 1;
                st.Phase = Phase.PendingDown;
                // No Contact emission here: the differential contract emits the
                // Contact mirror with the confirmed Down, never during pending.
            }
        }

        /// <summary>
        /// Explicitly cancel one finger. Used when tracking loss is known out-of-band.
        /// Emits Cancel if there is an active or pending episode; otherwise silent.
        /// </summary>
        public void CancelHand(FingerContactHand hand, FingerContactFinger finger, double time)
        {
            var st = GetState(hand, finger);
            bool active = st.Phase != Phase.Free;
            if (active)
            {
                Emit(st, FingerContactEventType.Cancel, hand, finger, st.ObjectId, time);
            }
            st.Phase = Phase.Free;
            st.DebounceCount = 0;
            st.Time = time;
            st.HasTime = true;
        }

        /// <summary>
        /// Cancel every finger of one hand (e.g. full-hand tracking loss).
        /// Events are emitted finger-by-finger in finger identity order.
        /// </summary>
        public void CancelHand(FingerContactHand hand, double time)
        {
            for (var f = FingerContactFinger.Thumb; f <= FingerContactFinger.Little; f++)
            {
                var st = GetState(hand, f);
                if (st.Phase != Phase.Free)
                {
                    Emit(st, FingerContactEventType.Cancel, hand, f, st.ObjectId, time);
                }
                st.Phase = Phase.Free;
                st.DebounceCount = 0;
                st.Time = time;
                st.HasTime = true;
            }
        }

        /// <summary>Clear all per-finger state and sequence; returns the machine to factory condition.</summary>
        public void Reset()
        {
            _events.Clear();
            _states.Clear();
            _sequence = 0;
        }
    }
}
