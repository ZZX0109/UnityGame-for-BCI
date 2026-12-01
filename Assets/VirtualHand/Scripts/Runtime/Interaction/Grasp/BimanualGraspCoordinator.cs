using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.Interaction.Grasp
{
    /// <summary>
    /// Grasp mode a hand can form on an object. None means "no grasp".
    /// </summary>
    public enum GraspMode
    {
        None = 0,
        /// <summary>Thumb + Index.</summary>
        Pinch = 1,
        /// <summary>Thumb + Index + Middle.</summary>
        Tripod = 2,
        /// <summary>Thumb + at least three other fingers.</summary>
        Power = 3,
    }

    /// <summary>Structured grasp/handover state change emitted by <see cref="BimanualGraspCoordinator"/>.</summary>
    public enum GraspTransitionType
    {
        GraspAcquired = 0,
        GraspMaintained = 1,
        GraspReleased = 2,
        GraspCancelled = 3,
        HandoverPending = 4,
        HandoverCompleted = 5,
        HandoverAborted = 6,
    }

    /// <summary>
    /// Why a transition happened. Distinct from FingerContactEventType on
    /// purpose: these are grasp-level reasons, not per-finger contact phases.
    /// </summary>
    public enum GraspTransitionReason
    {
        /// <summary>Configured finger combination on one object became satisfied.</summary>
        GraspSatisfied = 0,
        /// <summary>Participating finger set or mode changed while grasp held.</summary>
        GraspCompositionChanged = 1,
        /// <summary>Owner released the last required finger through the normal Up path.</summary>
        OwnerReleased = 2,
        /// <summary>Owner contact ended through Cancel (tracking loss / object switch).</summary>
        OwnerCancelled = 3,
        /// <summary>The other hand formed a valid grasp on the owned object.</summary>
        ReceiverGrasped = 4,
        /// <summary>Owner released after a pending handover; ownership transferred.</summary>
        OwnerReleasedAfterHandover = 5,
        /// <summary>Receiver lost its grasp (Up or Cancel) before the handover completed.</summary>
        ReceiverLostGrasp = 6,
        /// <summary>Receiver contacts existed but never formed a valid grasp before owner released.</summary>
        ReceiverNotStable = 7,
        /// <summary>The object id of the pending handover no longer matches the receiver's grasp.</summary>
        ObjectIdChanged = 8,
        /// <summary>Both hands lost contact simultaneously.</summary>
        BothHandsLostContact = 9,
        /// <summary>Caller invoked <see cref="BimanualGraspCoordinator.ResetHand"/>.</summary>
        HandReset = 10,
    }

    /// <summary>
    /// A structured grasp or handover state change. Carries everything a
    /// consumer needs to react without re-deriving state.
    /// </summary>
    public struct GraspTransition
    {
        public GraspTransitionType Type;
        public int ObjectId;
        /// <summary>Owning hand after the transition; meaningless when <see cref="HasOwner"/> is false.</summary>
        public FingerContactHand OwnerHand;
        /// <summary>False when no hand owns the object after the transition.</summary>
        public bool HasOwner;
        /// <summary>Fingers participating in the grasp that caused this transition.</summary>
        public FingerContactFinger[] ParticipatingFingers;
        public GraspMode Mode;
        public GraspTransitionReason Reason;
        /// <summary>Coordinator-internal monotonic transition counter (1-based).</summary>
        public ulong TransitionSequence;
        /// <summary>Sequence of the FingerContactEvent that triggered this transition, when applicable.</summary>
        public ulong TriggeringEventSequence;
        public double Time;
    }

    /// <summary>
    /// Configurable grasp-mode requirement. The coordinator owns a list of
    /// these; satisfaction is evaluated against the confirmed-contact finger
    /// set of one (hand, objectId). Default set: Pinch, Tripod, Power.
    ///
    /// Why this type exists: FingerContactStateMachine deliberately knows
    /// nothing about grasp semantics (it confirms per-finger contact only).
    /// Grasp policy is a separate concern and must stay configurable instead
    /// of being hardcoded inside contact logic.
    /// </summary>
    public sealed class GraspModePolicy
    {
        /// <summary>Mode this policy describes.</summary>
        public GraspMode Mode { get; }

        /// <summary>Fingers that must ALL have confirmed contact.</summary>
        public IReadOnlyList<FingerContactFinger> RequiredFingers { get; }

        /// <summary>When true, at least <see cref="MinimumAdditionalFingers"/> of <see cref="AdditionalFingerPool"/> must also contact (Power-grasp style).</summary>
        public bool UseAdditionalFingerPool { get; }

        public IReadOnlyList<FingerContactFinger> AdditionalFingerPool { get; }
        public int MinimumAdditionalFingers { get; }

        /// <summary>Exact requirement, e.g. Pinch (thumb+index) or Tripod (thumb+index+middle).</summary>
        public GraspModePolicy(GraspMode mode, params FingerContactFinger[] requiredFingers)
        {
            Mode = mode;
            RequiredFingers = requiredFingers ?? Array.Empty<FingerContactFinger>();
            AdditionalFingerPool = Array.Empty<FingerContactFinger>();
        }

        /// <summary>Pool requirement, e.g. Power (thumb + at least N of the other fingers).</summary>
        public GraspModePolicy(GraspMode mode, FingerContactFinger[] requiredFingers,
                               FingerContactFinger[] additionalFingerPool, int minimumAdditionalFingers)
        {
            Mode = mode;
            RequiredFingers = requiredFingers ?? Array.Empty<FingerContactFinger>();
            AdditionalFingerPool = additionalFingerPool ?? Array.Empty<FingerContactFinger>();
            MinimumAdditionalFingers = minimumAdditionalFingers;
            UseAdditionalFingerPool = true;
        }

        /// <summary>The three baseline modes in priority order (most fingers wins).</summary>
        public static GraspModePolicy[] Defaults() => new[]
        {
            new GraspModePolicy(GraspMode.Power,
                new[] { FingerContactFinger.Thumb },
                new[] { FingerContactFinger.Index, FingerContactFinger.Middle,
                        FingerContactFinger.Ring, FingerContactFinger.Little },
                minimumAdditionalFingers: 3),
            new GraspModePolicy(GraspMode.Tripod,
                FingerContactFinger.Thumb, FingerContactFinger.Index, FingerContactFinger.Middle),
            new GraspModePolicy(GraspMode.Pinch,
                FingerContactFinger.Thumb, FingerContactFinger.Index),
        };

        /// <summary>True when the confirmed-contact mask satisfies this policy.</summary>
        public bool IsSatisfied(bool[] fingerMask)
        {
            foreach (var finger in RequiredFingers)
                if (!fingerMask[(int)finger])
                    return false;
            if (UseAdditionalFingerPool)
            {
                int count = 0;
                foreach (var finger in AdditionalFingerPool)
                    if (fingerMask[(int)finger])
                        count++;
                if (count < MinimumAdditionalFingers)
                    return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Aggregates confirmed per-finger contact events into grasp state and
    /// coordinates bimanual handover of object ownership.
    ///
    /// Why this coordinator exists: FingerContactStateMachine already owns
    /// per-finger contact confirmation and must not be redeveloped; nothing in
    /// production aggregates those confirmed events into hand-level grasp
    /// intent or tracks which hand owns which object during a two-handed
    /// exchange. This coordinator is that missing decision layer only — it
    /// performs no collision detection, owns no physics, infers no grip force,
    /// and never re-interprets raw contact samples.
    ///
    /// Contract with the caller:
    ///  * Feed ONLY gate-approved events through <see cref="ConsumeAuthorizedEvents"/>
    ///    (Down/Held/Up/Cancel). Raw Contact notices are ignored here by design:
    ///    they are mirror notifications of the state machine, not grasp proof.
    ///  * Predicted / Held-Display / Mirrored poses must be filtered out by the
    ///    caller BEFORE events reach this coordinator; it never grants grasp
    ///    eligibility to unapproved sources.
    ///  * On Source Epoch change or tracking loss, call <see cref="ResetHand"/>
    ///    for the affected hand; the coordinator does not run its own tracker.
    ///  * Only contacts sharing ONE ObjectId can form a grasp; contacts on
    ///    different objects are never merged into a single grasp.
    /// </summary>
    public sealed class BimanualGraspCoordinator
    {
        /// <summary>Raised for every emitted transition (after the consume call returns the same list).</summary>
        public event Action<GraspTransition> TransitionEmitted;

        readonly GraspModePolicy[] _policies;
        readonly HandGraspState[] _hands = { new HandGraspState(), new HandGraspState() };
        readonly List<GraspTransition> _output = new List<GraspTransition>();
        ulong _transitionSequence;

        public BimanualGraspCoordinator(GraspModePolicy[] policies = null)
        {
            _policies = policies != null && policies.Length > 0
                ? (GraspModePolicy[])policies.Clone()
                : GraspModePolicy.Defaults();
        }

        /// <summary>Hand currently owning an object, when any.</summary>
        public bool TryGetOwner(int objectId, out FingerContactHand owner)
        {
            for (int h = 0; h < 2; h++)
            {
                var grasp = _hands[h].ActiveGrasp;
                if (grasp != null && grasp.ObjectId == objectId)
                {
                    owner = (FingerContactHand)h;
                    return true;
                }
            }
            owner = default;
            return false;
        }

        /// <summary>
        /// Consume already authority-gated contact events. Events are applied
        /// in the order supplied (feed them in FingerContactEvent.Sequence
        /// order across both hands). Returns the transitions this batch caused.
        /// </summary>
        public IReadOnlyList<GraspTransition> ConsumeAuthorizedEvents(IEnumerable<FingerContactEvent> events)
        {
            _output.Clear();
            if (events == null)
                throw new ArgumentNullException(nameof(events));
            foreach (var contactEvent in events)
                ConsumeOne(in contactEvent);
            var result = _output.ToArray();
            if (TransitionEmitted != null)
                foreach (var transition in result)
                    TransitionEmitted(transition);
            return result;
        }

        /// <summary>Single-event convenience overload of <see cref="ConsumeAuthorizedEvents"/>.</summary>
        public IReadOnlyList<GraspTransition> ConsumeAuthorizedEvents(in FingerContactEvent contactEvent)
        {
            _output.Clear();
            ConsumeOne(in contactEvent);
            var result = _output.ToArray();
            if (TransitionEmitted != null)
                foreach (var transition in result)
                    TransitionEmitted(transition);
            return result;
        }

        /// <summary>
        /// Reset one hand's grasp state. The CALLER invokes this when the
        /// Source Epoch changes or tracking is lost for that hand; this
        /// coordinator deliberately does not watch sources itself.
        /// Any pending handover involving the hand is aborted.
        /// </summary>
        public IReadOnlyList<GraspTransition> ResetHand(FingerContactHand hand)
        {
            _output.Clear();
            var state = _hands[(int)hand];
            if (state.PendingHandover != null)
                AbortHandover(state.PendingHandover, GraspTransitionReason.HandReset);
            if (state.ActiveGrasp != null)
            {
                Emit(GraspTransitionType.GraspCancelled, state.ActiveGrasp, hand,
                    GraspTransitionReason.HandReset, 0, 0.0, hasOwner: false);
                state.ActiveGrasp = null;
            }
            state.ClearContacts();
            var result = _output.ToArray();
            if (TransitionEmitted != null)
                foreach (var transition in result)
                    TransitionEmitted(transition);
            return result;
        }

        // ------------------------------------------------------- core logic ---

        void ConsumeOne(in FingerContactEvent e)
        {
            // Raw Contact notices are state-machine mirrors, not grasp proof.
            if (e.Type == FingerContactEventType.Contact)
                return;
            var state = _hands[(int)e.Hand];
            switch (e.Type)
            {
                case FingerContactEventType.Down: OnDown(state, e); break;
                case FingerContactEventType.Held: OnHeld(state, e); break;
                case FingerContactEventType.Up: OnUp(state, e, cancelled: false); break;
                case FingerContactEventType.Cancel: OnUp(state, e, cancelled: true); break;
            }
        }

        void OnDown(HandGraspState state, in FingerContactEvent e)
        {
            state.SetContact(e.Finger, e.ObjectId);

            var grasp = state.ActiveGrasp;
            if (grasp == null)
            {
                // Handover receiver path: contact on an object the OTHER hand owns.
                if (TryGetOwner(e.ObjectId, out var owner) && owner != e.Hand)
                {
                    var receiverMask = state.MaskFor(e.ObjectId);
                    if (TrySelectMode(receiverMask, out var mode))
                        EnterHandoverPending(_hands[(int)owner], state, e, mode, receiverMask);
                    return;
                }
                if (TryFormGrasp(state, e.ObjectId, e, GraspTransitionReason.GraspSatisfied))
                    return;
                return;
            }

            if (grasp.ObjectId == e.ObjectId)
            {
                // Same grasp gains/loses fingers: re-evaluate, report composition change.
                var mask = state.MaskFor(e.ObjectId);
                UpdateGraspComposition(state, grasp, mask, e);
            }
            // Contact on a different object while already grasping is tracked for
            // later Up correctness but never merged into the active grasp.
        }

        void OnHeld(HandGraspState state, in FingerContactEvent e)
        {
            state.SetContact(e.Finger, e.ObjectId);
            var grasp = state.ActiveGrasp;
            if (grasp == null)
            {
                if (TryGetOwner(e.ObjectId, out var owner) && owner != e.Hand)
                {
                    var ownerState = _hands[(int)owner];
                    if (ownerState.PendingHandover != null &&
                        ownerState.PendingHandover.ReceiverHand == e.Hand &&
                        ownerState.PendingHandover.ObjectId == e.ObjectId)
                    {
                        // Receiver re-affirms contact during pending handover.
                        var mask = state.MaskFor(e.ObjectId);
                        if (!TrySelectMode(mask, out var mode))
                            AbortHandover(ownerState.PendingHandover, GraspTransitionReason.ReceiverLostGrasp);
                        else if (mode != ownerState.PendingHandover.Mode ||
                                 !SameMask(mask, ownerState.PendingHandover.ReceiverMask))
                            ownerState.PendingHandover = new PendingHandover(
                                ownerState.PendingHandover.OwnerHand, e.Hand, e.ObjectId, mode, mask,
                                ownerState.PendingHandover.StartedAtSequence);
                    }
                }
                return;
            }
            if (grasp.ObjectId == e.ObjectId)
                UpdateGraspComposition(state, grasp, state.MaskFor(e.ObjectId), e);
        }

        void OnUp(HandGraspState state, in FingerContactEvent e, bool cancelled)
        {
            // Spurious release: this finger has no confirmed contact on this
            // object on this hand (e.g. the non-owning hand emits an Up while
            // the owner still holds). Never interpreted as a grasp release.
            if (state.ContactObject((int)e.Finger) != e.ObjectId)
                return;
            state.ClearContact(e.Finger);

            var grasp = state.ActiveGrasp;
            if (grasp != null && grasp.ObjectId == e.ObjectId)
            {
                var mask = state.MaskFor(e.ObjectId);
                if (TrySelectMode(mask, out var mode))
                {
                    UpdateGraspComposition(state, grasp, mask, e);
                    return;
                }
                // Owner's grasp broke.
                if (state.PendingHandover != null && state.PendingHandover.ObjectId == e.ObjectId)
                {
                    var pending = state.PendingHandover;
                    var receiver = _hands[(int)pending.ReceiverHand];
                    var receiverMask = receiver.MaskFor(e.ObjectId);
                    if (cancelled)
                    {
                        // Owner tracking lost during pending handover.
                        AbortHandover(pending, GraspTransitionReason.OwnerCancelled);
                        Emit(GraspTransitionType.GraspCancelled, grasp, e.Hand,
                            GraspTransitionReason.OwnerCancelled, e.Sequence, e.Time, hasOwner: false);
                    }
                    else if (TrySelectMode(receiverMask, out var receiverMode))
                    {
                        // Handover completes: receiver must hold a VALID grasp right now.
                        state.PendingHandover = null;
                        state.ActiveGrasp = null;
                        receiver.ActiveGrasp = new ActiveGrasp(e.ObjectId, receiverMode, CopyMask(receiverMask));
                        Emit(GraspTransitionType.HandoverCompleted, receiver.ActiveGrasp,
                            pending.ReceiverHand, GraspTransitionReason.OwnerReleasedAfterHandover,
                            e.Sequence, e.Time, hasOwner: true);
                        return;
                    }
                    else
                    {
                        // Owner let go before the receiver had a stable grasp.
                        AbortHandover(pending, GraspTransitionReason.ReceiverNotStable);
                    }
                    state.ActiveGrasp = null;
                    return;
                }
                if (cancelled)
                    Emit(GraspTransitionType.GraspCancelled, grasp, e.Hand,
                        GraspTransitionReason.OwnerCancelled, e.Sequence, e.Time, hasOwner: false);
                else
                    Emit(GraspTransitionType.GraspReleased, grasp, e.Hand,
                        GraspTransitionReason.OwnerReleased, e.Sequence, e.Time, hasOwner: false);
                state.ActiveGrasp = null;
                return;
            }

            // Non-owner hand: contact ended during a pending handover (receiver side).
            if (TryGetOwner(e.ObjectId, out var owner) && owner != e.Hand)
            {
                var ownerState = _hands[(int)owner];
                var pending = ownerState.PendingHandover;
                if (pending != null && pending.ReceiverHand == e.Hand)
                {
                    var receiverMask = state.MaskFor(e.ObjectId);
                    if (cancelled || !TrySelectMode(receiverMask, out _))
                        AbortHandover(pending, GraspTransitionReason.ReceiverLostGrasp);
                }
            }
        }

        bool TryFormGrasp(HandGraspState state, int objectId, in FingerContactEvent e,
                          GraspTransitionReason reason)
        {
            var mask = state.MaskFor(objectId);
            if (!TrySelectMode(mask, out var mode))
                return false;
            state.ActiveGrasp = new ActiveGrasp(objectId, mode, CopyMask(mask));
            Emit(GraspTransitionType.GraspAcquired, state.ActiveGrasp, e.Hand,
                reason, e.Sequence, e.Time, hasOwner: true);
            return true;
        }

        void UpdateGraspComposition(HandGraspState state, ActiveGrasp grasp, bool[] mask,
                                    in FingerContactEvent e)
        {
            TrySelectMode(mask, out var mode);
            if (mode == grasp.Mode && SameMask(mask, grasp.FingerMask))
                return;
            grasp.Mode = mode;
            grasp.FingerMask = CopyMask(mask);
            Emit(GraspTransitionType.GraspMaintained, grasp, e.Hand,
                GraspTransitionReason.GraspCompositionChanged, e.Sequence, e.Time, hasOwner: true);
        }

        void EnterHandoverPending(HandGraspState ownerState, HandGraspState receiverState,
                                  in FingerContactEvent e, GraspMode mode, bool[] receiverMask)
        {
            if (ownerState.PendingHandover != null)
            {
                var existing = ownerState.PendingHandover;
                if (existing.ObjectId != e.ObjectId)
                    AbortHandover(existing, GraspTransitionReason.ObjectIdChanged);
                else
                    return; // already pending on this object
            }
            var ownerHand = ownerState == _hands[0] ? FingerContactHand.Left : FingerContactHand.Right;
            var receiverHand = receiverState == _hands[0] ? FingerContactHand.Left : FingerContactHand.Right;
            ownerState.PendingHandover = new PendingHandover(
                ownerHand, receiverHand, e.ObjectId, mode, CopyMask(receiverMask), e.Sequence);
            Emit(GraspTransitionType.HandoverPending, ownerState.ActiveGrasp, ownerHand,
                GraspTransitionReason.ReceiverGrasped, e.Sequence, e.Time, hasOwner: true);
        }

        void AbortHandover(PendingHandover pending, GraspTransitionReason reason)
        {
            var ownerState = _hands[(int)pending.OwnerHand];
            ownerState.PendingHandover = null;
            Emit(GraspTransitionType.HandoverAborted, ownerState.ActiveGrasp, pending.OwnerHand,
                reason, 0, 0.0, hasOwner: ownerState.ActiveGrasp != null);
        }

        bool TrySelectMode(bool[] mask, out GraspMode mode)
        {
            // First satisfied policy in the configured list wins; defaults are
            // ordered so the mode with the most fingers wins.
            foreach (var policy in _policies)
                if (policy.IsSatisfied(mask))
                {
                    mode = policy.Mode;
                    return true;
                }
            mode = GraspMode.None;
            return false;
        }

        static bool SameMask(bool[] a, bool[] b)
        {
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        static bool[] CopyMask(bool[] mask) => (bool[])mask.Clone();

        static FingerContactFinger[] FingersOf(bool[] mask)
        {
            var fingers = new List<FingerContactFinger>(5);
            for (int i = 0; i < mask.Length; i++)
                if (mask[i])
                    fingers.Add((FingerContactFinger)i);
            return fingers.ToArray();
        }

        void Emit(GraspTransitionType type, ActiveGrasp grasp, FingerContactHand ownerHand,
                  GraspTransitionReason reason, ulong triggeringSequence, double time, bool hasOwner)
        {
            _transitionSequence++;
            _output.Add(new GraspTransition
            {
                Type = type,
                ObjectId = grasp?.ObjectId ?? -1,
                OwnerHand = ownerHand,
                HasOwner = hasOwner,
                ParticipatingFingers = grasp != null ? FingersOf(grasp.FingerMask) : Array.Empty<FingerContactFinger>(),
                Mode = grasp?.Mode ?? GraspMode.None,
                Reason = reason,
                TransitionSequence = _transitionSequence,
                TriggeringEventSequence = triggeringSequence,
                Time = time,
            });
        }

        // ----------------------------------------------------------- state ---

        sealed class ActiveGrasp
        {
            public int ObjectId;
            public GraspMode Mode;
            public bool[] FingerMask;
            public ActiveGrasp(int objectId, GraspMode mode, bool[] fingerMask)
            {
                ObjectId = objectId;
                Mode = mode;
                FingerMask = fingerMask;
            }
        }

        sealed class PendingHandover
        {
            public readonly FingerContactHand OwnerHand;
            public readonly FingerContactHand ReceiverHand;
            public readonly int ObjectId;
            public GraspMode Mode;
            public bool[] ReceiverMask;
            public readonly ulong StartedAtSequence;
            public PendingHandover(FingerContactHand ownerHand, FingerContactHand receiverHand,
                                   int objectId, GraspMode mode, bool[] receiverMask,
                                   ulong startedAtSequence)
            {
                OwnerHand = ownerHand;
                ReceiverHand = receiverHand;
                ObjectId = objectId;
                Mode = mode;
                ReceiverMask = receiverMask;
                StartedAtSequence = startedAtSequence;
            }
        }

        sealed class HandGraspState
        {
            /// <summary>Confirmed contact per finger: -1 = none, else ObjectId.</summary>
            readonly int[] _contactObject = { -1, -1, -1, -1, -1 };

            public ActiveGrasp ActiveGrasp;
            public PendingHandover PendingHandover;

            public int ContactObject(int finger) => _contactObject[finger];

            public void SetContact(FingerContactFinger finger, int objectId) =>
                _contactObject[(int)finger] = objectId;

            public void ClearContact(FingerContactFinger finger) =>
                _contactObject[(int)finger] = -1;

            public void ClearContacts()
            {
                for (int i = 0; i < _contactObject.Length; i++)
                    _contactObject[i] = -1;
            }

            /// <summary>Finger mask of confirmed contacts restricted to one object id.</summary>
            public bool[] MaskFor(int objectId)
            {
                var mask = new bool[5];
                for (int i = 0; i < 5; i++)
                    mask[i] = _contactObject[i] == objectId;
                return mask;
            }
        }
    }
}
