using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction.Grasp;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>Role of a hand in the current bimanual scenario.</summary>
    public enum HandRole
    {
        /// <summary>No active role.</summary>
        Idle = 0,
        /// <summary>Holds the object steady while the other hand operates.</summary>
        Stable = 1,
        /// <summary>Currently manipulating the object (fingers active).</summary>
        Operating = 2,
        /// <summary>Handing the object over to the other hand.</summary>
        HandoverSource = 3,
        /// <summary>Receiving the object in a handover.</summary>
        HandoverReceiver = 4,
    }

    /// <summary>One accounting line for the bimanual scenario.</summary>
    public struct HandAccountingEntry
    {
        public double Time;
        public FingerContactHand Hand;
        public HandRole Role;
        public int ObjectId;
        /// <summary>Finger contacts confirmed on this hand's object at log time.</summary>
        public int ContactFingers;
        /// <summary>"stable_hold", "operating", "handover_started", "handover_completed", "released".</summary>
        public string Reason;
    }

    /// <summary>
    /// H11-101: bimanual handover and stable/operating hand accounting layer.
    ///
    /// Consumes the accepted <see cref="BimanualGraspCoordinator"/> transitions
    /// (which own handover authority) and turns them into per-hand role
    /// accounting: the hand that acquired the object becomes Operating until
    /// a handover begins, after which source/receiver roles are tracked and
    /// the receiver becomes Operating on completion. Stable vs operating is
    /// bookkeeping only — this layer never decides grasp authority, never
    /// emits contact events and never touches shared state.
    /// </summary>
    public sealed class GLMH11101Runtime
    {
        private readonly HandRole[] _roles = { HandRole.Idle, HandRole.Idle };
        private readonly int[] _contacts = { 0, 0 };
        private readonly int[] _object = { -1, -1 };
        private readonly List<HandAccountingEntry> _log = new List<HandAccountingEntry>();

        /// <summary>Per-hand accounting log.</summary>
        public IReadOnlyList<HandAccountingEntry> Log => _log;

        /// <summary>Current role of the given hand.</summary>
        public HandRole RoleOf(FingerContactHand hand) => _roles[(int)hand];

        /// <summary>Object id currently associated with the hand, or -1.</summary>
        public int ObjectOf(FingerContactHand hand) => _object[(int)hand];

        /// <summary>
        /// Consumes a batch of coordinator transitions (from
        /// <see cref="BimanualGraspCoordinator.ConsumeAuthorizedEvents"/> or
        /// ResetHand). Transition order inside a batch is authoritative.
        /// </summary>
        public void Consume(IReadOnlyList<GraspTransition> transitions, double time)
        {
            if (transitions == null) throw new ArgumentNullException(nameof(transitions));
            foreach (var t in transitions)
            {
                switch (t.Type)
                {
                    case GraspTransitionType.GraspAcquired:
                        OnAcquired(t, time);
                        break;
                    case GraspTransitionType.HandoverPending:
                        OnHandoverPending(t, time);
                        break;
                    case GraspTransitionType.HandoverCompleted:
                        OnHandoverCompleted(t, time);
                        break;
                    case GraspTransitionType.HandoverAborted:
                        OnHandoverAborted(t, time);
                        break;
                    case GraspTransitionType.GraspReleased:
                    case GraspTransitionType.GraspCancelled:
                        OnReleased(t, time);
                        break;
                }
            }
        }

        private void SetContacts(GraspTransition t)
        {
            int owner = t.HasOwner ? (int)t.OwnerHand : (t.ReceiverHand.HasValue ? (int)t.ReceiverHand.Value : 0);
            _contacts[owner] = t.ParticipatingFingers != null ? t.ParticipatingFingers.Length : 0;
            _object[owner] = t.ObjectId;
        }

        private void OnAcquired(in GraspTransition t, double time)
        {
            if (!t.HasOwner) return;
            SetContacts(t);
            _roles[(int)t.OwnerHand] = HandRole.Operating;
            _log.Add(new HandAccountingEntry
            {
                Time = time, Hand = t.OwnerHand, Role = HandRole.Operating,
                ObjectId = t.ObjectId, ContactFingers = _contacts[(int)t.OwnerHand],
                Reason = "operating",
            });
        }

        private void OnHandoverPending(in GraspTransition t, double time)
        {
            if (!t.ReceiverHand.HasValue || !t.HasOwner) return;
            // Rework r2: the receiver's contact contribution is tracked on the
            // receiver slot; the previous owner's remembered contacts are NOT
            // overwritten by the pending transition's finger set.
            _contacts[(int)t.ReceiverHand.Value] = t.ParticipatingFingers?.Length ?? 0;
            _object[(int)t.ReceiverHand.Value] = t.ObjectId;
            _roles[(int)t.OwnerHand] = HandRole.HandoverSource;
            _roles[(int)t.ReceiverHand.Value] = HandRole.HandoverReceiver;
            _log.Add(new HandAccountingEntry
            {
                Time = time, Hand = t.OwnerHand, Role = HandRole.HandoverSource,
                ObjectId = t.ObjectId, ContactFingers = _contacts[(int)t.OwnerHand],
                Reason = "handover_started",
            });
            _log.Add(new HandAccountingEntry
            {
                Time = time, Hand = t.ReceiverHand.Value, Role = HandRole.HandoverReceiver,
                ObjectId = t.ObjectId, ContactFingers = _contacts[(int)t.ReceiverHand.Value],
                Reason = "handover_started",
            });
        }

        private void OnHandoverCompleted(in GraspTransition t, double time)
        {
            if (!t.HasOwner || !t.ReceiverHand.HasValue) return;
            // Coordinator semantics on completion: OwnerHand is the NEW owner
            // (the receiver); the previous owner is the other hand.
            var newOwner = t.OwnerHand;
            var previousOwner = newOwner == FingerContactHand.Left
                ? FingerContactHand.Right
                : FingerContactHand.Left;
            SetContacts(t);
            _roles[(int)previousOwner] = HandRole.Stable;
            _roles[(int)newOwner] = HandRole.Operating;
            _object[(int)previousOwner] = t.ObjectId;
            _log.Add(new HandAccountingEntry
            {
                // Rework r2: the previous hand is credited from ITS OWN
                // remembered contribution, not the new owner's contacts.
                Time = time, Hand = previousOwner, Role = HandRole.Stable,
                ObjectId = t.ObjectId, ContactFingers = _contacts[(int)previousOwner],
                Reason = "stable_hold",
            });
            _log.Add(new HandAccountingEntry
            {
                Time = time, Hand = newOwner, Role = HandRole.Operating,
                ObjectId = t.ObjectId, ContactFingers = _contacts[(int)newOwner],
                Reason = "handover_completed",
            });
        }

        private void OnHandoverAborted(in GraspTransition t, double time)
        {
            if (!t.HasOwner) return;
            _roles[(int)t.OwnerHand] = HandRole.Operating;
            if (t.ReceiverHand.HasValue)
            {
                int receiver = (int)t.ReceiverHand.Value;
                _roles[receiver] = HandRole.Idle;
                _contacts[receiver] = 0;
                _object[receiver] = -1;
            }
            _log.Add(new HandAccountingEntry
            {
                Time = time, Hand = t.OwnerHand, Role = HandRole.Operating,
                ObjectId = t.ObjectId, ContactFingers = _contacts[(int)t.OwnerHand],
                Reason = "handover_aborted",
            });
        }

        private void OnReleased(in GraspTransition t, double time)
        {
            // Rework r2: a terminal invalidates EVERY hand whose accounting
            // still references this object (past owners included), using the
            // exact object id - no stale role/object survives.
            for (int i = 0; i < 2; i++)
            {
                if (_object[i] != t.ObjectId) continue;
                _roles[i] = HandRole.Idle;
                _contacts[i] = 0;
                _object[i] = -1;
                _log.Add(new HandAccountingEntry
                {
                    Time = time, Hand = (FingerContactHand)i, Role = HandRole.Idle,
                    ObjectId = t.ObjectId, ContactFingers = 0,
                    Reason = "released",
                });
            }
        }

        /// <summary>Clears all accounting state (evidence log kept).</summary>
        public void Reset()
        {
            for (int i = 0; i < 2; i++)
            {
                _roles[i] = HandRole.Idle;
                _contacts[i] = 0;
                _object[i] = -1;
            }
        }
    }
}
