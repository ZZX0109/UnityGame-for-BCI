using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.Grasp.Preview
{
    /// <summary>
    /// Software-only constraint preview verbs. These commands describe what a
    /// later physics integration may do; they never write a Rigidbody or infer
    /// contact/force authority.
    /// </summary>
    public enum GraspPreviewCommandType
    {
        Attach = 0,
        Update = 1,
        Transfer = 2,
        Release = 3,
    }

    /// <summary>Typed refusal returned when a coordinator transition cannot produce a preview command.</summary>
    public enum GraspPreviewRefusal
    {
        None = 0,
        InvalidTransition = 1,
        InvalidTransitionSequence = 2,
        DuplicateTransition = 3,
        InvalidObservationIdentity = 4,
        ObservationHandMismatch = 5,
        StaleObservation = 6,
        InvalidObjectPose = 7,
        InvalidAnchorPose = 8,
        MissingActiveGrasp = 9,
        AlreadyBound = 10,
        MissingBinding = 11,
        OwnerMismatch = 12,
        InvalidReceivingTransfer = 13,
        UnsupportedTransition = 14,

        // Descriptive aliases keep callers from having to translate the
        // common terms used by the coordinator/preview boundary.
        InvalidPose = InvalidObjectPose,
        NoCurrentBinding = MissingBinding,
        DuplicateEvent = DuplicateTransition,
    }

    /// <summary>
    /// Caller-supplied identity for a validated tracking observation. Epoch is
    /// the per-hand source segment and revision is the accepted sample within
    /// that segment. This type carries identity only; it does not read a
    /// tracker or grant grasp authority.
    /// </summary>
    public struct GraspObservationIdentity
    {
        public FingerContactHand Hand;
        public long Epoch;
        public long Revision;

        public GraspObservationIdentity(FingerContactHand hand, long epoch, long revision)
        {
            Hand = hand;
            Epoch = epoch;
            Revision = revision;
        }

        public bool IsValid =>
            (uint)Hand <= (uint)FingerContactHand.Right && Epoch > 0 && Revision > 0;

        public override string ToString() =>
            Hand + ":" + Epoch + "/" + Revision;
    }

    /// <summary>
    /// One caller-validated observation used to preview a coordinator
    /// transition. Object and anchor poses are caller-declared world-space
    /// poses and are copied verbatim into emitted commands.
    /// </summary>
    public struct GraspConstraintObservation
    {
        public GraspObservationIdentity Identity;
        public Pose ObjectPose;
        public Pose AnchorPose;

        public GraspConstraintObservation(GraspObservationIdentity identity,
                                          Pose objectPose, Pose anchorPose)
        {
            Identity = identity;
            ObjectPose = objectPose;
            AnchorPose = anchorPose;
        }

        public bool HasFiniteObjectPose => GraspPreviewValidation.IsFinite(ObjectPose);
        public bool HasFiniteAnchorPose => GraspPreviewValidation.IsFinite(AnchorPose);
    }

    /// <summary>
    /// A typed, device/physics-neutral preview instruction. Release commands
    /// intentionally have <see cref="HasPoses"/> false because releasing an
    /// already-bound object does not need a new geometry sample.
    /// </summary>
    public struct GraspPreviewCommand
    {
        public GraspPreviewCommandType Type;
        public int ObjectId;
        public FingerContactHand OwnerHand;
        public FingerContactHand? PreviousOwnerHand;
        public bool HasPreviousOwner;
        public GraspMode Mode;
        public GraspTransitionReason Reason;
        public GraspObservationIdentity Observation;
        public Pose ObjectPose;
        public Pose AnchorPose;
        public bool HasPoses;
        public ulong CommandSequence;
        public ulong TransitionSequence;
        public ulong TriggeringEventSequence;

        public GraspPreviewCommand(GraspPreviewCommandType type,
                                   int objectId,
                                   FingerContactHand ownerHand,
                                   FingerContactHand? previousOwnerHand,
                                   GraspMode mode,
                                   GraspTransitionReason reason,
                                   GraspObservationIdentity observation,
                                   Pose objectPose,
                                   Pose anchorPose,
                                   bool hasPoses,
                                   ulong commandSequence,
                                   ulong transitionSequence,
                                   ulong triggeringEventSequence)
        {
            Type = type;
            ObjectId = objectId;
            OwnerHand = ownerHand;
            PreviousOwnerHand = previousOwnerHand;
            HasPreviousOwner = previousOwnerHand.HasValue;
            Mode = mode;
            Reason = reason;
            Observation = observation;
            ObjectPose = objectPose;
            AnchorPose = anchorPose;
            HasPoses = hasPoses;
            CommandSequence = commandSequence;
            TransitionSequence = transitionSequence;
            TriggeringEventSequence = triggeringEventSequence;
        }
    }

    /// <summary>
    /// Snapshot of the binding state that was established by emitted preview
    /// commands. It is deliberately not an authority query into the grasp
    /// coordinator.
    /// </summary>
    public struct GraspPreviewBinding
    {
        public int ObjectId;
        public FingerContactHand OwnerHand;
        public GraspMode Mode;
        public ulong LastCommandSequence;
        public GraspObservationIdentity LastObservation;

        internal GraspPreviewBinding(int objectId, FingerContactHand ownerHand,
                                     GraspMode mode, ulong lastCommandSequence,
                                     GraspObservationIdentity lastObservation)
        {
            ObjectId = objectId;
            OwnerHand = ownerHand;
            Mode = mode;
            LastCommandSequence = lastCommandSequence;
            LastObservation = lastObservation;
        }
    }

    /// <summary>Sink for already-validated preview commands.</summary>
    public interface IGraspPreviewCommandSink
    {
        void Submit(GraspPreviewCommand command);
    }

    /// <summary>
    /// Sends one already-validated command to a fixed set of non-authoritative
    /// consumers. The mapper still owns command ordering and validation. This
    /// fan-out exists so an experiment can retain its immutable trace while a
    /// physical executor consumes the exact same command, without draining or
    /// re-deriving the coordinator stream a second time.
    /// </summary>
    public sealed class CompositeGraspPreviewCommandSink : IGraspPreviewCommandSink
    {
        readonly IGraspPreviewCommandSink[] _sinks;

        public CompositeGraspPreviewCommandSink(params IGraspPreviewCommandSink[] sinks)
        {
            if (sinks == null || sinks.Length == 0)
                throw new ArgumentException("at least one command sink is required", nameof(sinks));
            _sinks = (IGraspPreviewCommandSink[])sinks.Clone();
            if (Array.Exists(_sinks, value => value == null))
                throw new ArgumentException("command sinks cannot contain null", nameof(sinks));
        }

        public void Submit(GraspPreviewCommand command)
        {
            for (int i = 0; i < _sinks.Length; i++)
                _sinks[i].Submit(command);
        }
    }

    /// <summary>
    /// In-memory sink for deterministic previews and tests. It records only
    /// commands that the mapper accepted; refusals never reach this list.
    /// </summary>
    public sealed class RecordingGraspPreviewCommandSink : IGraspPreviewCommandSink
    {
        readonly List<GraspPreviewCommand> _commands = new List<GraspPreviewCommand>();

        public IReadOnlyList<GraspPreviewCommand> Commands => _commands;

        // Feedback's recording seam exposes Received; retain the same useful
        // spelling for consumers that use several command sinks together.
        public List<GraspPreviewCommand> Received => _commands;

        public int Count => _commands.Count;

        public void Submit(GraspPreviewCommand command) => _commands.Add(command);

        public void Clear() => _commands.Clear();
    }

    /// <summary>Result of one transition-to-command attempt.</summary>
    public sealed class GraspConstraintCommandResult
    {
        public bool Accepted { get; }
        public GraspPreviewRefusal Refusal { get; }
        public bool HasCommand { get; }
        public GraspPreviewCommand Command { get; }

        internal GraspConstraintCommandResult(bool accepted,
                                               GraspPreviewRefusal refusal,
                                               bool hasCommand,
                                               GraspPreviewCommand command)
        {
            Accepted = accepted;
            Refusal = refusal;
            HasCommand = hasCommand;
            Command = command;
        }

        public static GraspConstraintCommandResult Refused(GraspPreviewRefusal refusal) =>
            new GraspConstraintCommandResult(false, refusal, false, default);

        public static GraspConstraintCommandResult Emitted(GraspPreviewCommand command) =>
            new GraspConstraintCommandResult(true, GraspPreviewRefusal.None, true, command);
    }

    /// <summary>Shared finite-pose checks for the preview seam.</summary>
    internal static class GraspPreviewValidation
    {
        public static bool IsFinite(Pose pose)
        {
            var p = pose.position;
            var q = pose.rotation;
            if (!Finite(p.x) || !Finite(p.y) || !Finite(p.z) ||
                !Finite(q.x) || !Finite(q.y) || !Finite(q.z) || !Finite(q.w))
                return false;

            // A zero-length quaternion cannot represent an orientation even if
            // all four components are finite. No normalization or pose rewrite
            // is performed here; accepted values remain caller-owned data.
            var normSquared = Quaternion.Dot(q, q);
            return Finite(normSquared) && normSquared > 1e-10f;
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
