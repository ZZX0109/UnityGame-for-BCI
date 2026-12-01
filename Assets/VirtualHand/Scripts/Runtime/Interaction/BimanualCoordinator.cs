using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>
    /// Validates ordering and termination of H08 per-finger episodes. The
    /// side summary describes live trace episodes. Production ownership is
    /// maintained by BimanualGraspCoordinator.
    ///
    /// Real events retain their H08 sequence, including events on the same
    /// tick. Synthetic terminals receive distinct action identities in
    /// finger order while preserving the H08 sequence watermark.
    /// </summary>
    public sealed class BimanualCoordinator
    {
        /// <summary>What the coordinator decided for one processed event.</summary>
        public enum ActionKind
        {
            /// <summary>The event was ignored (duplicate, stale, or unowned state).</summary>
            Ignored = 0,

            /// <summary>Down opened a finger episode.</summary>
            Acquired = 1,

            /// <summary>Held continued an open finger episode.</summary>
            Continued = 2,

            /// <summary>Up ended an open finger episode.</summary>
            Released = 3,

            /// <summary>The episode was cancelled (Cancel event or CancelHand).</summary>
            Cancelled = 4,

            /// <summary>The Down was rejected because the object is owned by the other hand and no release happened.</summary>
            RejectedOtherHandOwns = 5,
        }

        /// <summary>One ordered bimanual decision with full provenance.</summary>
        public readonly struct BimanualAction : IEquatable<BimanualAction>
        {
            public ActionKind Kind { get; }
            public FingerContactEvent Event { get; }
            /// <summary>Unique 1-based position in this validator's action trace.</summary>
            public ulong ActionSequence { get; }
            /// <summary>Live-episode side summary after this action, using CurrentAuthority's encoding.</summary>
            public byte AuthorityAfter { get; }

            internal BimanualAction(ActionKind kind, in FingerContactEvent evt, byte authorityAfter,
                ulong actionSequence)
            {
                Kind = kind;
                Event = evt;
                AuthorityAfter = authorityAfter;
                ActionSequence = actionSequence;
            }

            public bool Equals(BimanualAction other) =>
                Kind == other.Kind && ActionSequence == other.ActionSequence &&
                Event.Sequence == other.Event.Sequence && Event.Hand == other.Event.Hand &&
                Event.Finger == other.Event.Finger && Event.ObjectId == other.Event.ObjectId &&
                AuthorityAfter == other.AuthorityAfter;
            public override bool Equals(object obj) => obj is BimanualAction other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(
                Kind, ActionSequence, Event.Sequence, Event.Hand, Event.Finger, Event.ObjectId, AuthorityAfter);
            public override string ToString() =>
                $"[{ActionSequence}/H08:{Event.Sequence}] {Kind} {Event.Hand}/{Event.Finger} obj={Event.ObjectId}";
        }

        /// <summary>
        /// One live per-(hand, finger, object) episode: confirmed Down seen,
        /// not yet terminated. Terminal events (Up/Cancel) are matched
        /// against the episode's object so a late Up for an old object
        /// cannot terminate a newer episode.
        /// </summary>
        struct Episode
        {
            public int ObjectId;
            public double DownTime;
        }

        // live episodes per side: (finger -> episode)
        readonly Dictionary<FingerContactFinger, Episode>[] _live =
        {
            new Dictionary<FingerContactFinger, Episode>(),
            new Dictionary<FingerContactFinger, Episode>(),
        };

        ulong _lastSequence;

        /// <summary>Processed actions so far (monotonic; the ordering ledger).</summary>
        public IReadOnlyList<BimanualAction> Actions => _actionsList;
        readonly List<BimanualAction> _actionsList = new List<BimanualAction>();

        /// <summary>0 for neither or both sides live, 1 for left only, 2 for right only.</summary>
        public byte CurrentAuthority
        {
            get
            {
                bool left = _live[0].Count > 0;
                bool right = _live[1].Count > 0;
                return left == right ? (byte)0 : left ? (byte)1 : (byte)2;
            }
        }

        /// <summary>
        /// Process one H08 event. Events MUST arrive in H08 sequence order
        /// (the state machine emits them so); an out-of-order or duplicate
        /// sequence is refused as Ignored and logged once — the ordering
        /// ledger stays deterministic.
        /// </summary>
        public BimanualAction Process(in FingerContactEvent evt)
        {
            if ((uint)evt.Hand >= _live.Length || (uint)evt.Finger > (uint)FingerContactFinger.Little ||
                double.IsNaN(evt.Time) || double.IsInfinity(evt.Time))
                return Record(ActionKind.Ignored, evt, "invalid hand, finger, or timestamp");
            if (evt.Sequence <= _lastSequence)
                return Record(ActionKind.Ignored, evt, "stale/duplicate sequence");
            _lastSequence = evt.Sequence;

            switch (evt.Type)
            {
                case FingerContactEventType.Down:
                    return ProcessDown(evt);
                case FingerContactEventType.Held:
                    return ProcessLiveEpisode(evt, ActionKind.Continued);
                case FingerContactEventType.Up:
                    return ProcessLiveEpisode(evt, ActionKind.Released);
                case FingerContactEventType.Cancel:
                    return ProcessLiveEpisode(evt, ActionKind.Cancelled);
                default:
                    return Record(ActionKind.Ignored, evt, "no confirmed episode event");
            }
        }

        BimanualAction ProcessDown(in FingerContactEvent evt)
        {
            int side = (int)evt.Hand;
            if (_live[side].ContainsKey(evt.Finger))
                return Record(ActionKind.Ignored, evt, "duplicate Down inside one episode");

            _live[side][evt.Finger] = new Episode
            {
                ObjectId = evt.ObjectId,
                DownTime = evt.Time,
            };
            return Record(ActionKind.Acquired, evt, null);
        }

        BimanualAction ProcessLiveEpisode(in FingerContactEvent evt, ActionKind kind)
        {
            var live = _live[(int)evt.Hand];
            if (!live.TryGetValue(evt.Finger, out var episode) || episode.ObjectId != evt.ObjectId ||
                evt.Time < episode.DownTime)
                return Record(ActionKind.Ignored, evt, "event does not match the live episode");
            if (kind != ActionKind.Continued)
                live.Remove(evt.Finger);
            return Record(kind, evt, null);
        }

        /// <summary>
        /// Tracking loss / out-of-band cancellation for ONE hand: every live
        /// episode of that hand is cancelled; the OTHER hand's episodes,
        /// authority and identity are untouched (r11 "one hand lost").
        /// </summary>
        public List<BimanualAction> CancelHand(FingerContactHand hand, double time)
        {
            int side = (int)hand;
            var cancelled = new List<BimanualAction>();
            if ((uint)side >= _live.Length || double.IsNaN(time) || double.IsInfinity(time))
                return cancelled;
            var live = _live[side];
            for (int i = 0; i <= (int)FingerContactFinger.Little; i++)
            {
                var finger = (FingerContactFinger)i;
                if (!live.TryGetValue(finger, out var episode) || time < episode.DownTime)
                    continue;
                var evt = new FingerContactEvent
                {
                    Type = FingerContactEventType.Cancel,
                    Hand = hand,
                    Finger = finger,
                    ObjectId = episode.ObjectId,
                    Time = time,
                    Sequence = _lastSequence,   // H08 anchor: the last real event
                    CancelReason = FingerContactCancelReason.None,
                };
                live.Remove(finger);
                cancelled.Add(Record(ActionKind.Cancelled, evt, null));
            }
            return cancelled;
        }

        BimanualAction Record(ActionKind kind, in FingerContactEvent evt, string note)
        {
            if (note != null)
                Debug.Log($"[BimanualCoordinator] {kind}: seq={evt.Sequence} {evt.Hand}/{evt.Finger} obj={evt.ObjectId} — {note}");
            var action = new BimanualAction(kind, evt, CurrentAuthority, (ulong)_actionsList.Count + 1);
            _actionsList.Add(action);
            return action;
        }
    }
}
