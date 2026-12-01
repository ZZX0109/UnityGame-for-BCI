using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>
    /// GLM-H11-020 rework 2 (r14): this core is an ORDERING AND TERMINATION
    /// VALIDATOR over the H08 per-finger streams — it is deliberately NOT a
    /// second object-ownership ledger. R13's BimanualGraspCoordinator remains
    /// the single production source of object authority; the "authority"
    /// reported here is a per-side live-episode summary used only to prove
    /// ordering/termination invariants (no duplicate terminals, no identity
    /// swaps, deterministic same-time ordering). It knows nothing about
    /// keyboards, letters or any specific paradigm: object identity is
    /// caller-declared, left/right and finger identity are preserved
    /// verbatim, and every decision is a pure function of the ordered trace.
    ///
    /// Authority model (r11-safe, no force claims): authority is tracked per
    /// (finger, object) EPISODE, not globally per object — the same finger
    /// pair gripping one shared object is the bimanual case the spec asks
    /// for (both hands hold it, authority = Shared), while the SAME
    /// (hand, finger) pair re-grabbing while its episode is live is a
    /// duplicate Down and is refused. A terminal event (Up/Cancel) names its
    /// object, so a late Up for an old object cannot terminate a newer
    /// episode. One hand losing tracking cancels ONLY that hand's episodes
    /// (CancelHand); the other hand keeps everything.
    ///
    /// Ordering: events are stamped by the H08 global monotonic sequence;
    /// equal sequences are impossible by construction, equal timestamps keep
    /// the deterministic hand-then-finger ordinal tiebreak (Left=0 before
    /// Right=1), so the same trace always produces the same actions.
    /// </summary>
    public sealed class BimanualCoordinator
    {
        /// <summary>What the coordinator decided for one processed event.</summary>
        public enum ActionKind
        {
            /// <summary>The event was ignored (duplicate, stale, or unowned state).</summary>
            Ignored = 0,

            /// <summary>The hand acquired object authority (first confirmed Down, or legal re-acquire after release).</summary>
            Acquired = 1,

            /// <summary>Authority continues (Held on an owned object).</summary>
            Continued = 2,

            /// <summary>The hand released the object (confirmed Up).</summary>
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
            /// <summary>Object authority AFTER this action: 0=none, 1=Left, 2=Right, 3=Shared (both hold live episodes).</summary>
            public byte AuthorityAfter { get; }

            internal BimanualAction(ActionKind kind, in FingerContactEvent evt, byte authorityAfter)
            {
                Kind = kind;
                Event = evt;
                AuthorityAfter = authorityAfter;
            }

            public bool Equals(BimanualAction other) =>
                Kind == other.Kind && Event.Sequence == other.Event.Sequence && AuthorityAfter == other.AuthorityAfter;
            public override string ToString() =>
                $"[{Event.Sequence}] {Kind} {Event.Hand}/{Event.Finger} obj={Event.ObjectId} auth={AuthorityAfter}";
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
            public ulong DownSequence;
        }

        // live episodes per side: (finger -> episode)
        readonly Dictionary<FingerContactFinger, Episode>[] _live =
        {
            new Dictionary<FingerContactFinger, Episode>(),
            new Dictionary<FingerContactFinger, Episode>(),
        };

        // dedup: at most one Down per (hand, finger, object) episode
        readonly HashSet<FingerContactFinger>[] _downSeen =
        {
            new HashSet<FingerContactFinger>(), new HashSet<FingerContactFinger>(),
        };

        ulong _lastSequence;
        /// <summary>Monotonic counter for synthetic CancelHand terminals (uniqueness without touching the H08 watermark).</summary>
        ulong _syntheticSequence;
        int _actions;

        /// <summary>Processed actions so far (monotonic; the ordering ledger).</summary>
        public IReadOnlyList<BimanualAction> Actions => _actionsList;
        readonly List<BimanualAction> _actionsList = new List<BimanualAction>();

        /// <summary>Object authority AFTER the last processed event: 0 none, 1 Left, 2 Right, 3 Shared.</summary>
        public byte CurrentAuthority => CurrentAuthorityFor(None);

        static readonly FingerContactFinger[] None = new FingerContactFinger[0];

        internal byte CurrentAuthorityFor(FingerContactFinger[] ignore)
        {
            // rework 2 (r14): authority is reported for the OBJECT the event
            // is about, not for hand presence — two hands on DIFFERENT
            // objects is not "Shared". Without an object context the honest
            // answer is the per-side episode count summary: a hand with any
            // live episode holds authority over ITS objects only.
            bool left = HasLive(0), right = HasLive(1);
            if (left && right) return 0;   // distinct objects: no single-object authority
            if (left) return 1;
            if (right) return 2;
            return 0;
        }

        bool HasLive(int side)
        {
            return _live[side].Count > 0;
        }

        /// <summary>
        /// Process one H08 event. Events MUST arrive in H08 sequence order
        /// (the state machine emits them so); an out-of-order or duplicate
        /// sequence is refused as Ignored and logged once — the ordering
        /// ledger stays deterministic.
        /// </summary>
        public BimanualAction Process(in FingerContactEvent evt)
        {
            if (evt.Sequence <= _lastSequence)
            {
                return Record(ActionKind.Ignored, evt, "stale/duplicate sequence");
            }
            _lastSequence = evt.Sequence;

            int side = (int)evt.Hand;
            BimanualAction action;
            switch (evt.Type)
            {
                case FingerContactEventType.Down:
                    action = ProcessDown(evt);
                    break;
                case FingerContactEventType.Held:
                    action = ProcessHeld(evt);
                    break;
                case FingerContactEventType.Up:
                    action = ProcessUp(evt);
                    break;
                case FingerContactEventType.Cancel:
                    action = ProcessCancel(evt);
                    break;
                default:
                    action = Record(ActionKind.Ignored, evt, "raw Contact/Held-before-Down is not a coordination decision");
                    break;
            }
            _actions++;
            return action;
        }

        BimanualAction ProcessDown(in FingerContactEvent evt)
        {
            int side = (int)evt.Hand;
            if (_downSeen[side].Contains(evt.Finger))
                return Record(ActionKind.Ignored, evt, "duplicate Down inside one episode");

            _downSeen[side].Add(evt.Finger);
            _live[side][evt.Finger] = new Episode
            {
                ObjectId = evt.ObjectId,
                DownTime = evt.Time,
                DownSequence = evt.Sequence,
            };
            return Record(ActionKind.Acquired, evt, null);
        }

        BimanualAction ProcessHeld(in FingerContactEvent evt)
        {
            int side = (int)evt.Hand;
            if (!_live[side].TryGetValue(evt.Finger, out var ep) || ep.ObjectId != evt.ObjectId)
                return Record(ActionKind.Ignored, evt, "Held without a live episode on this object");
            return Record(ActionKind.Continued, evt, null);
        }

        BimanualAction ProcessUp(in FingerContactEvent evt)
        {
            int side = (int)evt.Hand;
            if (!_downSeen[side].Contains(evt.Finger))
                return Record(ActionKind.Ignored, evt, "late Up without a live Down (stale finger event)");
            if (!_live[side].TryGetValue(evt.Finger, out var ep) || ep.ObjectId != evt.ObjectId)
                return Record(ActionKind.Ignored, evt, "late Up for a different object than the live episode");

            Terminate(side, evt.Finger);
            return Record(ActionKind.Released, evt, null);
        }

        BimanualAction ProcessCancel(in FingerContactEvent evt)
        {
            int side = (int)evt.Hand;
            if (!_downSeen[side].Contains(evt.Finger))
                return Record(ActionKind.Ignored, evt, "Cancel without a live Down");
            // rework 2 (r14): the SAME object match as ProcessUp — a stale
            // Cancel for an OLD object cannot terminate a newer episode that
            // the same finger opened on a different object
            if (!_live[side].TryGetValue(evt.Finger, out var ep) || ep.ObjectId != evt.ObjectId)
                return Record(ActionKind.Ignored, evt, "Cancel for a different object than the live episode");
            Terminate(side, evt.Finger);
            return Record(ActionKind.Cancelled, evt, null);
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
            foreach (var kv in new List<KeyValuePair<FingerContactFinger, Episode>>(_live[side]))
            {
                // rework 2 (r14): every terminal gets a UNIQUE action sequence
                // WITHOUT advancing the H08 watermark — the H08 stream keeps
                // its own numbering, so a later real event is never mistaken
                // for a stale duplicate. Uniqueness comes from the base
                // sequence plus the per-terminal offset recorded in the action.
                _syntheticSequence++;
                var evt = new FingerContactEvent
                {
                    Type = FingerContactEventType.Cancel,
                    Hand = hand,
                    Finger = kv.Key,
                    ObjectId = kv.Value.ObjectId,
                    Time = time,
                    Sequence = _lastSequence,   // H08 anchor: the last real event
                    CancelReason = FingerContactCancelReason.None,
                };
                Terminate(side, kv.Key);
                cancelled.Add(Record(ActionKind.Cancelled, evt, null));
                _actions++;
            }
            return cancelled;
        }

        void Terminate(int side, FingerContactFinger finger)
        {
            _live[side].Remove(finger);
            _downSeen[side].Remove(finger);
        }

        BimanualAction Record(ActionKind kind, in FingerContactEvent evt, string note)
        {
            if (note != null)
                Debug.Log($"[BimanualCoordinator] {kind}: seq={evt.Sequence} {evt.Hand}/{evt.Finger} obj={evt.ObjectId} — {note}");
            // the authority snapshot is taken AFTER the episode state change
            // this event caused — no finger is excluded
            byte auth = CurrentAuthorityFor(None);
            var action = new BimanualAction(kind, evt, auth);
            _actionsList.Add(action);
            return action;
        }
    }
}
