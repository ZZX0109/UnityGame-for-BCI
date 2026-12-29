using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Interaction.Grasp.Preview
{
    /// <summary>
    /// Thin R14 mapping seam from authorized R13 coordinator transitions to
    /// software-only attach/update/transfer/release preview commands.
    ///
    /// The coordinator remains the only grasp authority. This mapper does not
    /// inspect contacts, query a tracker, infer a receiver, or decide whether a
    /// transition should have happened. Its small amount of state is only the
    /// binding state created by commands it has actually emitted, plus cursors
    /// used to reject replayed transition identities and stale observations.
    /// </summary>
    public sealed class GraspConstraintCommandMapper
    {
        readonly IGraspPreviewCommandSink _sink;
        readonly Dictionary<int, BindingState> _bindings = new Dictionary<int, BindingState>();
        readonly HandObservationCursor[] _observationCursors =
            { new HandObservationCursor(), new HandObservationCursor() };
        // R13's coordinator emits one monotonically increasing transition
        // sequence per instance. A watermark rejects replayed/out-of-order
        // transitions without retaining an unbounded event-id set.
        ulong _lastTransitionSequence;
        ulong _nextCommandSequence;

        sealed class BindingState
        {
            public int ObjectId;
            public FingerContactHand OwnerHand;
            public GraspMode Mode;
            public ulong LastCommandSequence;
            public GraspObservationIdentity LastObservation;
        }

        sealed class HandObservationCursor
        {
            public bool HasValue;
            public long Epoch;
            public long Revision;
        }

        public GraspConstraintCommandMapper(IGraspPreviewCommandSink sink)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        }

        /// <summary>Number of currently bound objects according to emitted commands only.</summary>
        public int CurrentBindingCount => _bindings.Count;

        /// <summary>
        /// Map one coordinator transition. A result is accepted only after the
        /// corresponding command has been submitted to the sink.
        /// </summary>
        public GraspConstraintCommandResult Submit(GraspTransition transition,
                                                   GraspConstraintObservation observation)
        {
            var refusal = ValidateTransitionShape(transition);
            if (refusal != GraspPreviewRefusal.None)
                return GraspConstraintCommandResult.Refused(refusal);

            if (transition.TransitionSequence <= _lastTransitionSequence)
                return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.DuplicateTransition);

            refusal = ValidateObservation(transition, observation);
            if (refusal != GraspPreviewRefusal.None)
                return GraspConstraintCommandResult.Refused(refusal);

            refusal = ValidateObservationAge(observation.Identity);
            if (refusal != GraspPreviewRefusal.None)
                return GraspConstraintCommandResult.Refused(refusal);

            // Shape, identity and pose data have all passed. From this point
            // onward the transition is consumed exactly once, even when its
            // valid coordinator state cannot produce a command (for example,
            // an update without an emitted binding). Invalid caller data above
            // remains retryable with the same transition and corrected data.
            _lastTransitionSequence = transition.TransitionSequence;

            BindingState binding;
            switch (transition.Type)
            {
                case GraspTransitionType.GraspAcquired:
                    if (!transition.HasOwner || transition.Mode == GraspMode.None)
                        return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.MissingActiveGrasp);
                    if (_bindings.ContainsKey(transition.ObjectId))
                        return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.AlreadyBound);
                    return EmitAttach(transition, observation);

                case GraspTransitionType.GraspMaintained:
                    if (!transition.HasOwner || transition.Mode == GraspMode.None)
                        return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.MissingActiveGrasp);
                    if (!_bindings.TryGetValue(transition.ObjectId, out binding))
                        return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.MissingBinding);
                    if (binding.OwnerHand != transition.OwnerHand)
                        return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.OwnerMismatch);
                    return EmitUpdate(transition, observation, binding);

                case GraspTransitionType.HandoverCompleted:
                    if (!transition.HasOwner || transition.Mode == GraspMode.None)
                        return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.MissingActiveGrasp);
                    if (!transition.ReceiverHand.HasValue ||
                        transition.ReceiverHand.Value != transition.OwnerHand)
                        return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.InvalidReceivingTransfer);
                    if (!_bindings.TryGetValue(transition.ObjectId, out binding))
                        return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.MissingBinding);
                    if (binding.OwnerHand == transition.OwnerHand)
                        return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.InvalidReceivingTransfer);
                    return EmitTransfer(transition, observation, binding);

                case GraspTransitionType.GraspReleased:
                case GraspTransitionType.GraspCancelled:
                    if (transition.HasOwner)
                        return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.InvalidTransition);
                    if (!_bindings.TryGetValue(transition.ObjectId, out binding))
                        return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.MissingBinding);
                    if (binding.OwnerHand != transition.OwnerHand)
                        return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.OwnerMismatch);
                    return EmitRelease(transition, observation, binding);

                default:
                    // Pending and aborted handovers intentionally produce no
                    // constraint command: ownership has not changed and the
                    // mapper must not make a second authority decision.
                    return GraspConstraintCommandResult.Refused(GraspPreviewRefusal.UnsupportedTransition);
            }
        }

        // Called only with a verified terminal physical-drop record. The sink
        // has already destroyed the joint. Consume the matching coordinator
        // cancellation exactly once, without sending a second Release.
        internal bool AcknowledgePhysicalDrop(GraspTransition transition,
            GraspConstraintObservation observation, ulong lastCommand)
        {
            if (transition.Type != GraspTransitionType.GraspCancelled || transition.HasOwner ||
                transition.TransitionSequence <= _lastTransitionSequence ||
                ValidateTransitionShape(transition) != GraspPreviewRefusal.None ||
                ValidateObservation(transition, observation) != GraspPreviewRefusal.None ||
                ValidateObservationAge(observation.Identity) != GraspPreviewRefusal.None ||
                !_bindings.TryGetValue(transition.ObjectId, out var state) ||
                state.OwnerHand != transition.OwnerHand || state.LastCommandSequence != lastCommand ||
                state.LastObservation.Epoch != observation.Identity.Epoch)
                return false;
            _lastTransitionSequence = transition.TransitionSequence;
            _bindings.Remove(transition.ObjectId);
            CommitObservation(observation.Identity);
            return true;
        }

        /// <summary>Read the mapper's current emitted-command binding state.</summary>
        public bool TryGetBinding(int objectId, out GraspPreviewBinding binding)
        {
            if (_bindings.TryGetValue(objectId, out var state))
            {
                binding = new GraspPreviewBinding(state.ObjectId, state.OwnerHand, state.Mode,
                                                  state.LastCommandSequence, state.LastObservation);
                return true;
            }

            binding = default;
            return false;
        }

        GraspConstraintCommandResult EmitAttach(GraspTransition transition,
                                                GraspConstraintObservation observation)
        {
            var command = MakeCommand(GraspPreviewCommandType.Attach, transition, observation,
                                      previousOwner: null, hasPoses: true);
            _sink.Submit(command);
            _bindings.Add(transition.ObjectId, new BindingState
            {
                ObjectId = transition.ObjectId,
                OwnerHand = transition.OwnerHand,
                Mode = transition.Mode,
                LastCommandSequence = command.CommandSequence,
                LastObservation = observation.Identity,
            });
            CommitObservation(observation.Identity);
            return GraspConstraintCommandResult.Emitted(command);
        }

        GraspConstraintCommandResult EmitUpdate(GraspTransition transition,
                                                GraspConstraintObservation observation,
                                                BindingState binding)
        {
            var command = MakeCommand(GraspPreviewCommandType.Update, transition, observation,
                                      previousOwner: null, hasPoses: true);
            _sink.Submit(command);
            binding.Mode = transition.Mode;
            binding.LastCommandSequence = command.CommandSequence;
            binding.LastObservation = observation.Identity;
            CommitObservation(observation.Identity);
            return GraspConstraintCommandResult.Emitted(command);
        }

        GraspConstraintCommandResult EmitTransfer(GraspTransition transition,
                                                  GraspConstraintObservation observation,
                                                  BindingState binding)
        {
            var previousOwner = binding.OwnerHand;
            var command = MakeCommand(GraspPreviewCommandType.Transfer, transition, observation,
                                      previousOwner, hasPoses: true);
            _sink.Submit(command);
            binding.OwnerHand = transition.OwnerHand;
            binding.Mode = transition.Mode;
            binding.LastCommandSequence = command.CommandSequence;
            binding.LastObservation = observation.Identity;
            CommitObservation(observation.Identity);
            return GraspConstraintCommandResult.Emitted(command);
        }

        GraspConstraintCommandResult EmitRelease(GraspTransition transition,
                                                 GraspConstraintObservation observation,
                                                 BindingState binding)
        {
            // Release is keyed by the emitted binding's owner, rather than
            // trusting a second ownership inference from a transition payload.
            var command = MakeCommand(GraspPreviewCommandType.Release, transition, observation,
                                      previousOwner: null, hasPoses: false,
                                      ownerOverride: binding.OwnerHand);
            _sink.Submit(command);
            _bindings.Remove(transition.ObjectId);
            CommitObservation(observation.Identity);
            return GraspConstraintCommandResult.Emitted(command);
        }

        GraspPreviewCommand MakeCommand(GraspPreviewCommandType type,
                                        GraspTransition transition,
                                        GraspConstraintObservation observation,
                                        FingerContactHand? previousOwner,
                                        bool hasPoses,
                                        FingerContactHand? ownerOverride = null)
        {
            return new GraspPreviewCommand(
                type,
                transition.ObjectId,
                ownerOverride ?? transition.OwnerHand,
                previousOwner,
                transition.Mode,
                transition.Reason,
                observation.Identity,
                observation.ObjectPose,
                observation.AnchorPose,
                hasPoses,
                ++_nextCommandSequence,
                transition.TransitionSequence,
                transition.TriggeringEventSequence);
        }

        GraspPreviewRefusal ValidateTransitionShape(GraspTransition transition)
        {
            if (!Enum.IsDefined(typeof(GraspTransitionType), transition.Type) ||
                !Enum.IsDefined(typeof(FingerContactHand), transition.OwnerHand))
                return GraspPreviewRefusal.InvalidTransition;
            if (transition.TransitionSequence == 0)
                return GraspPreviewRefusal.InvalidTransitionSequence;

            switch (transition.Type)
            {
                case GraspTransitionType.GraspAcquired:
                case GraspTransitionType.GraspMaintained:
                case GraspTransitionType.GraspReleased:
                case GraspTransitionType.GraspCancelled:
                case GraspTransitionType.HandoverCompleted:
                case GraspTransitionType.HandoverPending:
                case GraspTransitionType.HandoverAborted:
                    return GraspPreviewRefusal.None;
                default:
                    return GraspPreviewRefusal.InvalidTransition;
            }
        }

        GraspPreviewRefusal ValidateObservation(GraspTransition transition,
                                                GraspConstraintObservation observation)
        {
            if (!observation.Identity.IsValid)
                return GraspPreviewRefusal.InvalidObservationIdentity;

            // The transition's effective owner is the hand whose observation
            // authorized this command. HandoverCompleted uses the coordinator's
            // new owner/receiver payload exactly as emitted by R13.
            if (observation.Identity.Hand != transition.OwnerHand)
                return GraspPreviewRefusal.ObservationHandMismatch;

            bool requiresPose = transition.Type != GraspTransitionType.GraspReleased &&
                                transition.Type != GraspTransitionType.GraspCancelled;
            if (!requiresPose)
                return GraspPreviewRefusal.None;
            if (!observation.HasFiniteObjectPose)
                return GraspPreviewRefusal.InvalidObjectPose;
            if (!observation.HasFiniteAnchorPose)
                return GraspPreviewRefusal.InvalidAnchorPose;
            return GraspPreviewRefusal.None;
        }

        GraspPreviewRefusal ValidateObservationAge(GraspObservationIdentity identity)
        {
            var cursor = _observationCursors[(int)identity.Hand];
            if (!cursor.HasValue)
                return GraspPreviewRefusal.None;
            // A cancellation/reset/loss can be emitted against the last valid
            // sample, so equality is valid for every command. An older
            // epoch/revision is stale regardless of transition kind.
            if (identity.Epoch < cursor.Epoch ||
                identity.Epoch == cursor.Epoch && identity.Revision < cursor.Revision)
                return GraspPreviewRefusal.StaleObservation;
            return GraspPreviewRefusal.None;
        }

        void CommitObservation(GraspObservationIdentity identity)
        {
            var cursor = _observationCursors[(int)identity.Hand];
            cursor.HasValue = true;
            cursor.Epoch = identity.Epoch;
            cursor.Revision = identity.Revision;
        }
    }
}
