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
        /// <summary>
        /// Index + Middle + Ring + Little, continuation-only. This explicit
        /// palm/finger cage may maintain an already-owned grasp while Thumb is
        /// released; it cannot acquire from cold state or become a handover
        /// receiver.
        /// </summary>
        FingerCage = 4,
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
        /// <summary>Exact geometric classification when the optional candidate gate is enabled; None in legacy mode.</summary>
        public GraspCandidateMode CandidateMode;
        public GraspTransitionReason Reason;
        /// <summary>Coordinator-internal monotonic transition counter (1-based).</summary>
        public ulong TransitionSequence;
        /// <summary>Sequence of the FingerContactEvent that triggered this transition, when applicable.</summary>
        public ulong TriggeringEventSequence;
        public double Time;
        public FingerContactHand? ReceiverHand;
    }

    /// <summary>
    /// Configurable grasp-mode requirement. The coordinator owns a list of
    /// these; satisfaction is evaluated against the confirmed-contact finger
    /// set of one (hand, objectId). Default set: Pinch, Tripod, Power and the
    /// explicit continuation-only four-non-thumb FingerCage transfer mode.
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
            : this(mode, requiredFingers, Array.Empty<FingerContactFinger>(), 0) { }

        public GraspModePolicy(GraspMode mode, FingerContactFinger[] requiredFingers,
                               FingerContactFinger[] additionalFingerPool, int minimumAdditionalFingers)
        {
            if ((uint)mode < (uint)GraspMode.Pinch ||
                (uint)mode > (uint)GraspMode.FingerCage)
                throw new ArgumentOutOfRangeException(nameof(mode));
            var required = requiredFingers ?? Array.Empty<FingerContactFinger>();
            var pool = additionalFingerPool ?? Array.Empty<FingerContactFinger>();
            if (minimumAdditionalFingers < 0 || minimumAdditionalFingers > pool.Length ||
                required.Length + minimumAdditionalFingers == 0)
                throw new ArgumentException("invalid count of required contacts");

            var seen = new HashSet<FingerContactFinger>();
            foreach (var finger in required)
                ValidateFinger(finger, seen);
            foreach (var finger in pool)
                ValidateFinger(finger, seen);

            Mode = mode;
            RequiredFingers = Array.AsReadOnly((FingerContactFinger[])required.Clone());
            AdditionalFingerPool = Array.AsReadOnly((FingerContactFinger[])pool.Clone());
            MinimumAdditionalFingers = minimumAdditionalFingers;
            UseAdditionalFingerPool = minimumAdditionalFingers > 0;
        }

        static void ValidateFinger(FingerContactFinger finger, HashSet<FingerContactFinger> seen)
        {
            if ((uint)finger >= 5 || !seen.Add(finger))
                throw new ArgumentException("policy contains an invalid or repeated finger");
        }

        /// <summary>
        /// Baseline modes in priority order. Thumb-backed modes retain their
        /// historical priority; FingerCage is considered only when those fail
        /// and an uncontested same-hand grasp already exists, so it cannot
        /// cold-acquire, receive a handover or silently relabel Power.
        /// </summary>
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
            new GraspModePolicy(GraspMode.FingerCage,
                FingerContactFinger.Index, FingerContactFinger.Middle,
                FingerContactFinger.Ring, FingerContactFinger.Little),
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
        /// <summary>Raised after a batch for each otherwise eligible grasp candidate refused by the optional geometry gate.</summary>
        public event Action<GraspCandidate> GeometricCandidateRefused;

        readonly GraspModePolicy[] _policies;
        readonly HandState[] _hands = { new HandState(), new HandState() };
        readonly List<GraspTransition> _output = new List<GraspTransition>();
        readonly List<GraspCandidate> _geometricRefusals = new List<GraspCandidate>();
        readonly bool _useGeometricCandidateGate;
        ulong _transitionSequence, _lastContactSequence;
        bool _busy;
        IReadOnlyList<FingerContactEvent> _frame;
        int _frameIndex;

        public BimanualGraspCoordinator(GraspModePolicy[] policies = null,
                                        bool useGeometricCandidateGate = false)
        {
            _policies = policies == null ? GraspModePolicy.Defaults() : (GraspModePolicy[])policies.Clone();
            if (_policies.Length == 0 || Array.Exists(_policies, policy => policy == null))
                throw new ArgumentException("configure at least one valid grasp policy", nameof(policies));
            _useGeometricCandidateGate = useGeometricCandidateGate;
        }

        public bool TryGetOwner(int objectId, out FingerContactHand owner)
        {
            for (int i = 0; i < _hands.Length; i++)
                if (_hands[i].Grasp?.ObjectId == objectId)
                {
                    owner = (FingerContactHand)i;
                    return true;
                }

            owner = default;
            return false;
        }

        public IReadOnlyList<GraspTransition> ConsumeAuthorizedEvents(IEnumerable<FingerContactEvent> events)
        {
            if (events == null) throw new ArgumentNullException(nameof(events));
            BeginBatch();
            try
            {
                foreach (var contact in events)
                    ConsumeOne(contact);
                return Publish();
            }
            finally { _busy = false; }
        }

        public IReadOnlyList<GraspTransition> ConsumeAuthorizedEvents(in FingerContactEvent contactEvent)
        {
            BeginBatch();
            try
            {
                ConsumeOne(contactEvent);
                return Publish();
            }
            finally { _busy = false; }
        }

        /// <summary>Process a single observation batch. Contacts withdrawn in the batch cannot receive ownership.</summary>
        public IReadOnlyList<GraspTransition> ConsumeAuthorizedFrame(IReadOnlyList<FingerContactEvent> contacts)
        {
            if (contacts == null) throw new ArgumentNullException(nameof(contacts));
            BeginBatch();
            _frame = contacts;
            try
            {
                for (_frameIndex = 0; _frameIndex < contacts.Count; _frameIndex++)
                    ConsumeOne(contacts[_frameIndex]);
                return Publish();
            }
            finally
            {
                _frame = null;
                _busy = false;
            }
        }

        public IReadOnlyList<GraspTransition> ResetHand(FingerContactHand hand)
        {
            if ((uint)hand >= 2) throw new ArgumentOutOfRangeException(nameof(hand));
            BeginBatch();
            try
            {
                var state = State(hand);
                var context = new FingerContactEvent { Hand = hand };
                Abort(hand, GraspTransitionReason.HandReset, context);
                Abort(Other(hand), GraspTransitionReason.HandReset, context);
                if (state.Grasp != null)
                {
                    var grasp = state.Grasp;
                    state.Grasp = null;
                    state.AbortedObject = null;
                    Emit(GraspTransitionType.GraspCancelled, hand, grasp, GraspTransitionReason.HandReset, context, false);
                }
                Array.Clear(state.Contacts, 0, state.Contacts.Length);
                Array.Clear(state.GeometryContacts, 0, state.GeometryContacts.Length);
                return Publish();
            }
            finally { _busy = false; }
        }

        void BeginBatch()
        {
            if (_busy) throw new InvalidOperationException("grasp callbacks cannot re-enter the coordinator");
            _busy = true;
            _output.Clear();
            _geometricRefusals.Clear();
        }

        IReadOnlyList<GraspTransition> Publish()
        {
            var result = _output.ToArray();
            foreach (var transition in result)
                TransitionEmitted?.Invoke(transition);
            foreach (var candidate in _geometricRefusals)
                GeometricCandidateRefused?.Invoke(candidate);
            return result;
        }

        void ConsumeOne(in FingerContactEvent e)
        {
            if ((uint)e.Hand >= 2 || (uint)e.Finger >= 5 ||
                e.Sequence <= _lastContactSequence || double.IsNaN(e.Time) || double.IsInfinity(e.Time))
                return;
            _lastContactSequence = e.Sequence;
            var state = State(e.Hand);
            int finger = (int)e.Finger;
            int? previous = state.Contacts[finger];
            switch (e.Type)
            {
                case FingerContactEventType.Down:
                    if (previous == e.ObjectId) return;
                    if (previous.HasValue)
                        EndContact(e, previous.Value, cancelled: true, objectChanged: true);
                    state.Contacts[finger] = e.ObjectId;
                    state.GeometryContacts[finger] = e;
                    ReconcileDown(e, state);
                    break;
                case FingerContactEventType.Up:
                case FingerContactEventType.Cancel:
                    if (previous == e.ObjectId)
                        EndContact(e, e.ObjectId, e.Type == FingerContactEventType.Cancel,
                            e.CancelReason == FingerContactCancelReason.ObjectSwitch);
                    break;
                case FingerContactEventType.Held:
                    // Held can refresh geometry only for the already active episode.
                    // It cannot seed a grasp after ResetHand or stale state loss.
                    if (previous == e.ObjectId)
                        state.GeometryContacts[finger] = e;
                    break;
            }
        }

        void ReconcileDown(in FingerContactEvent e, HandState state)
        {
            var candidate = MakeGrasp(state, e.ObjectId);
            if (state.Grasp != null)
            {
                if (state.Grasp.ObjectId == e.ObjectId && candidate != null)
                    Maintain(e, state, candidate);
                return;
            }
            if (candidate == null)
                return;

            var otherHand = Other(e.Hand);
            var other = State(otherHand);
            if (other.Grasp?.ObjectId == e.ObjectId)
            {
                bool alreadyPending = other.Receiver != null;
                other.Receiver = candidate;
                other.AbortedObject = null;
                if (!alreadyPending)
                    Emit(GraspTransitionType.HandoverPending, otherHand, candidate,
                        GraspTransitionReason.ReceiverGrasped, e, true, e.Hand);
                return;
            }

            Abort(otherHand, GraspTransitionReason.ObjectIdChanged, e);
            state.Grasp = candidate;
            state.AbortedObject = null;
            Emit(GraspTransitionType.GraspAcquired, e.Hand, candidate,
                GraspTransitionReason.GraspSatisfied, e, true);
        }

        void EndContact(in FingerContactEvent e, int objectId, bool cancelled, bool objectChanged)
        {
            var state = State(e.Hand);
            state.Contacts[(int)e.Finger] = null;
            state.GeometryContacts[(int)e.Finger] = null;
            var otherHand = Other(e.Hand);
            var other = State(otherHand);

            if (other.Receiver?.ObjectId == objectId)
            {
                var candidate = MakeGrasp(state, objectId);
                if (candidate == null)
                    Abort(otherHand, objectChanged ? GraspTransitionReason.ObjectIdChanged :
                        GraspTransitionReason.ReceiverLostGrasp, e);
                else
                    other.Receiver = candidate;
            }

            var grasp = state.Grasp;
            if (grasp?.ObjectId != objectId)
                return;
            var remaining = MakeGrasp(state, objectId);
            if (remaining != null)
            {
                Maintain(e, state, remaining);
                return;
            }

            bool receiverLostInFrame = false;
            if (!cancelled && state.Receiver != null && other.Grasp == null)
            {
                int withdrawn = WithdrawnInFrame(otherHand, objectId);
                var receiver = MakeGrasp(other, objectId, withdrawn);
                receiverLostInFrame = receiver == null && withdrawn != 0;
                if (receiver != null)
                {
                    state.Grasp = state.Receiver = null;
                    state.AbortedObject = null;
                    other.Grasp = receiver;
                    Emit(GraspTransitionType.HandoverCompleted, otherHand, receiver,
                        GraspTransitionReason.OwnerReleasedAfterHandover, e, true, otherHand);
                    return;
                }
            }

            var reason = objectChanged ? GraspTransitionReason.ObjectIdChanged : cancelled
                ? GraspTransitionReason.OwnerCancelled : receiverLostInFrame
                ? GraspTransitionReason.BothHandsLostContact : GraspTransitionReason.ReceiverNotStable;
            if (state.Receiver != null)
                Abort(e.Hand, reason, e);
            else if (!cancelled && state.AbortedObject != objectId && other.Grasp == null && Array.IndexOf(other.Contacts, (int?)objectId) >= 0)
                Emit(GraspTransitionType.HandoverAborted, e.Hand, grasp, reason, e, false, otherHand);

            state.Grasp = null;
            state.AbortedObject = null;
            Emit(cancelled ? GraspTransitionType.GraspCancelled : GraspTransitionType.GraspReleased,
                e.Hand, grasp, cancelled ? reason : GraspTransitionReason.OwnerReleased, e, false);
        }

        void Maintain(in FingerContactEvent e, HandState state, ActiveGrasp candidate)
        {
            if (state.Grasp.Mode == candidate.Mode && state.Grasp.Mask == candidate.Mask &&
                state.Grasp.CandidateMode == candidate.CandidateMode)
                return;
            state.Grasp = candidate;
            Emit(GraspTransitionType.GraspMaintained, e.Hand, candidate,
                GraspTransitionReason.GraspCompositionChanged, e, true);
        }

        void Abort(FingerContactHand owner, GraspTransitionReason reason, in FingerContactEvent e)
        {
            var state = State(owner);
            if (state.Receiver == null) return;
            var receiver = state.Receiver;
            state.Receiver = null;
            state.AbortedObject = receiver.ObjectId;
            Emit(GraspTransitionType.HandoverAborted, owner, receiver, reason, e, true, Other(owner));
        }

        int WithdrawnInFrame(FingerContactHand receiver, int objectId)
        {
            if (_frame == null) return 0;
            int withdrawn = 0;
            ulong seen = _lastContactSequence;
            for (int i = _frameIndex + 1; i < _frame.Count; i++)
            {
                var evt = _frame[i];
                if (evt.Sequence <= seen || (uint)evt.Hand >= 2 || (uint)evt.Finger >= 5 ||
                    double.IsNaN(evt.Time) || double.IsInfinity(evt.Time))
                    continue;
                seen = evt.Sequence;
                if (evt.Hand == receiver && (
                    (evt.ObjectId == objectId && (evt.Type == FingerContactEventType.Cancel || evt.Type == FingerContactEventType.Up)) ||
                    (evt.ObjectId != objectId && evt.Type == FingerContactEventType.Down)))
                    withdrawn |= 1 << (int)evt.Finger;
            }
            return withdrawn;
        }

        ActiveGrasp MakeGrasp(HandState state, int objectId, int excluded = 0)
        {
            var mask = new bool[5];
            int bits = 0;
            for (int i = 0; i < mask.Length; i++)
                if (state.Contacts[i] == objectId && (excluded & (1 << i)) == 0)
                {
                    mask[i] = true;
                    bits |= 1 << i;
                }

            foreach (var policy in _policies)
            {
                // FingerCage is a transition mode, not an acquisition mode.
                // Requiring the same hand's existing uncontested ownership
                // prevents cold acquisition and receiver candidacy. A pending
                // receiver also takes priority, preserving the historical
                // owner-release handover completion path.
                if (policy.Mode == GraspMode.FingerCage &&
                    (state.Grasp?.ObjectId != objectId ||
                     state.Receiver != null))
                    continue;
                if (policy.IsSatisfied(mask))
                {
                    var candidateMode = GraspCandidateMode.None;
                    if (_useGeometricCandidateGate)
                    {
                        var contacts = new GraspContactSet { ObjectId = objectId };
                        for (int i = 0; i < state.GeometryContacts.Length; i++)
                            if ((bits & (1 << i)) != 0 && state.GeometryContacts[i].HasValue)
                                contacts.Contacts.Add(state.GeometryContacts[i].Value);

                        var candidate = GeometricGraspPolicy.EvaluateCandidate(contacts);
                        if (!candidate.IsGrasp)
                        {
                            _geometricRefusals.Add(candidate);
                            return null;
                        }
                        candidateMode = candidate.CandidateMode;
                    }

                    // Keep the established coarse GraspMode for existing mappers
                    // and executors. The candidate mode adds detail without
                    // widening their enum or changing their validation contract.
                    return new ActiveGrasp(objectId, policy.Mode, bits, candidateMode);
                }
            }
            return null;
        }

        void Emit(GraspTransitionType type, FingerContactHand owner, ActiveGrasp grasp,
                  GraspTransitionReason reason, in FingerContactEvent source, bool hasOwner,
                  FingerContactHand? receiver = null)
        {
            var fingers = new List<FingerContactFinger>(5);
            for (int i = 0; i < 5; i++)
                if ((grasp.Mask & (1 << i)) != 0)
                    fingers.Add((FingerContactFinger)i);
            _output.Add(new GraspTransition
            {
                Type = type, ObjectId = grasp.ObjectId, OwnerHand = owner, HasOwner = hasOwner,
                ParticipatingFingers = fingers.ToArray(), Mode = grasp.Mode,
                CandidateMode = grasp.CandidateMode, Reason = reason,
                TransitionSequence = ++_transitionSequence, TriggeringEventSequence = source.Sequence,
                Time = source.Time, ReceiverHand = receiver,
            });
        }

        HandState State(FingerContactHand hand) => _hands[(int)hand];
        static FingerContactHand Other(FingerContactHand hand) =>
            hand == FingerContactHand.Left ? FingerContactHand.Right : FingerContactHand.Left;

        sealed class HandState
        {
            public readonly int?[] Contacts = new int?[5];
            public readonly FingerContactEvent?[] GeometryContacts = new FingerContactEvent?[5];
            public ActiveGrasp Grasp, Receiver;
            public int? AbortedObject;
        }

        sealed class ActiveGrasp
        {
            public readonly int ObjectId, Mask;
            public readonly GraspMode Mode;
            public readonly GraspCandidateMode CandidateMode;
            public ActiveGrasp(int objectId, GraspMode mode, int mask,
                               GraspCandidateMode candidateMode)
            {
                ObjectId = objectId;
                Mode = mode;
                Mask = mask;
                CandidateMode = candidateMode;
            }
        }
    }
}
