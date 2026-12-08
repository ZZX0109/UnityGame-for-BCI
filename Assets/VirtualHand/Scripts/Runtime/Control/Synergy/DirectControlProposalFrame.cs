using System;

namespace Neuralife.VirtualHand.Control.Synergy
{
    /// <summary>Typed refusal reasons for a direct solver proposal.</summary>
    public enum DirectControlProposalRefusal
    {
        None = 0,
        NullFrame,
        UnknownSide,
        SourceMissing,
        ProducerVersionMissing,
        EpochInvalid,
        SequenceInvalid,
        TimestampInvalid,
        ControlsMissing,
        ControlsWrongLength,
        ControlsNonFinite,
        ControlsOutOfRange,
        SourceIdentityMismatch,
        ProducerVersionMismatch,
        EpochStale,
        SequenceStale,
        TimestampNonMonotonic,
        TimestampStale,
        ProviderUnavailable,
    }

    /// <summary>
    /// Immutable, side-specific 20-channel proposal from a software solver.
    /// It carries solver lineage and never represents a device measurement.
    /// </summary>
    public sealed class DirectControlProposalFrame
    {
        readonly float[] _controls20;

        public const string ProducerCategory = "software-solver";
        public SeatedHandSide Side { get; }
        public string SourceId { get; }
        public string ProducerVersion { get; }
        public long Epoch { get; }
        public long Sequence { get; }
        public double TimestampS { get; }

        public float[] Controls20 =>
            _controls20 == null ? null : (float[])_controls20.Clone();

        public DirectControlProposalFrame(SeatedHandSide side, string sourceId,
            string producerVersion, long epoch, long sequence, double timestampS,
            float[] controls20)
        {
            Side = side;
            SourceId = sourceId?.Trim();
            ProducerVersion = producerVersion?.Trim();
            Epoch = epoch;
            Sequence = sequence;
            TimestampS = timestampS;
            _controls20 = controls20 == null ? null : (float[])controls20.Clone();
        }

        public DirectControlProposalRefusal Validate()
        {
            if (Side != SeatedHandSide.Left && Side != SeatedHandSide.Right)
                return DirectControlProposalRefusal.UnknownSide;
            if (string.IsNullOrWhiteSpace(SourceId))
                return DirectControlProposalRefusal.SourceMissing;
            if (string.IsNullOrWhiteSpace(ProducerVersion))
                return DirectControlProposalRefusal.ProducerVersionMissing;
            if (Epoch <= 0)
                return DirectControlProposalRefusal.EpochInvalid;
            if (Sequence <= 0)
                return DirectControlProposalRefusal.SequenceInvalid;
            if (!double.IsFinite(TimestampS) || TimestampS < 0d)
                return DirectControlProposalRefusal.TimestampInvalid;
            if (_controls20 == null)
                return DirectControlProposalRefusal.ControlsMissing;
            if (_controls20.Length != 20)
                return DirectControlProposalRefusal.ControlsWrongLength;
            foreach (float value in _controls20)
            {
                if (!float.IsFinite(value))
                    return DirectControlProposalRefusal.ControlsNonFinite;
                if (value < 0f || value > 1f)
                    return DirectControlProposalRefusal.ControlsOutOfRange;
            }
            return DirectControlProposalRefusal.None;
        }

        internal float[] CopyControls20() =>
            _controls20 == null ? null : (float[])_controls20.Clone();

        internal void CopyControlsTo(float[] destination)
        {
            if (destination == null || destination.Length != 20)
                throw new ArgumentException("destination must contain exactly 20 values", nameof(destination));
            if (_controls20 == null || _controls20.Length != 20)
                throw new InvalidOperationException("the proposal has no valid 20-channel payload");
            Array.Copy(_controls20, destination, 20);
        }

        internal string InferenceLaneSourceId =>
            ProducerCategory + ":" + SourceId + "@" + ProducerVersion + ":inference";
    }
}
