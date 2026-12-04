using System;
using System.Globalization;

namespace Neuralife.VirtualHand.Control.Synergy
{
    /// <summary>
    /// Provenance category of the producer of a <see cref="LowDimensionalIntentFrame"/>.
    /// Every declared category is non-measured: a model frame can never claim
    /// to be a real-user measurement (H15 provenance contract).
    /// </summary>
    internal enum IntentSourceCategory
    {
        /// <summary>Offline synthetic fixture vectors (tests, deterministic corpora).</summary>
        Synthetic = 0,

        /// <summary>Deterministic replay of a previously recorded model stream.</summary>
        Replay = 1,

        /// <summary>Live model prediction from the declared source id and version.</summary>
        ModelPrediction = 2,
    }

    /// <summary>Typed refusal reason for a model intent frame. A refusal never
    /// mutates the last accepted pose; a VALID frame from a new source epoch
    /// replaces (clears) the pose of the dead epoch.</summary>
    internal enum IntentFrameRefusal
    {
        None = 0,

        /// <summary>The frame reference itself is null.</summary>
        NullFrame,

        /// <summary>Side is not Left/Right (unknown seated-hand side).</summary>
        UnknownSide,

        /// <summary>SourceId or ModelVersion is null/whitespace: the frame does not declare what produced it.</summary>
        SourceMissing,

        /// <summary>SourceCategory is an undeclared enum value (e.g. a cast int).</summary>
        SourceCategoryInvalid,

        /// <summary>BasisId is null/whitespace: the frame does not declare its frozen basis.</summary>
        BasisIdMissing,

        /// <summary>BasisId does not match the provider's frozen basis fingerprint.</summary>
        BasisMismatch,

        /// <summary>The provider has no frozen basis configured, so no frame can be decoded.</summary>
        BasisNotConfigured,

        /// <summary>Epoch must be positive (0 is the unset sentinel of the legacy path).</summary>
        EpochInvalid,

        /// <summary>Sequence must be positive within an epoch.</summary>
        SequenceInvalid,

        /// <summary>Sequence is not ahead of the last accepted frame of the same side epoch.</summary>
        SequenceStale,

        /// <summary>The frame replays an epoch older than the one already
        /// accepted on this side: only strictly newer epochs may replace.</summary>
        EpochStale,

        /// <summary>TimestampS is not finite (or negative).</summary>
        TimestampInvalid,

        /// <summary>Timestamp rewinds behind the last accepted frame of the same side epoch.</summary>
        TimestampNonMonotonic,

        /// <summary>UserLatent is null: a model frame must carry an intent vector.</summary>
        UserLatentMissing,

        /// <summary>A latent vector exceeds the frozen basis rank.</summary>
        LatentTooLong,

        /// <summary>A latent vector contains a non-finite value.</summary>
        LatentNonFinite,

        /// <summary>AssistanceAuthority is not finite.</summary>
        AuthorityNonFinite,

        /// <summary>AssistanceAuthority is outside the frozen [0, 1] range; refused, not clamped.</summary>
        AuthorityOutOfRange,

        /// <summary>The decoder rejected the frame at the projection step (latents so large the
        /// float reconstruction overflows); caught and reported as a typed refusal.</summary>
        DecodeOverflow,
    }

    /// <summary>
    /// One versioned model-prediction frame for the existing
    /// <see cref="HandSynergyInputProvider"/>: side, producer identity
    /// (source id/model version/source category), the frozen basis the model
    /// was built against, per-side stream bookkeeping (epoch/sequence/
    /// monotonic timestamp) and the separated latents for user intent and
    /// assistance plus the assistance authority.
    ///
    /// This is a value carrying a DS-H15-023 style versioned frame; it adds
    /// NO new provider, router or decoder — the frame is validated and then
    /// handed to the existing <see cref="HandSynergyDecoder"/> through the
    /// existing provider, whose Router route is unchanged.
    /// </summary>
    internal sealed class LowDimensionalIntentFrame
    {
        public SeatedHandSide Side { get; }
        public IntentSourceCategory SourceCategory { get; }
        public string SourceId { get; }
        public string ModelVersion { get; }
        public string BasisId { get; }
        public long Epoch { get; }
        public long Sequence { get; }
        public double TimestampS { get; }
        public float[] UserLatent { get; }
        public float[] AssistanceLatent { get; }
        public float AssistanceAuthority { get; }

        public LowDimensionalIntentFrame(SeatedHandSide side, IntentSourceCategory sourceCategory,
            string sourceId, string modelVersion, string basisId,
            long epoch, long sequence, double timestampS,
            float[] userLatent, float[] assistanceLatent, float assistanceAuthority)
        {
            Side = side;
            SourceCategory = sourceCategory;
            SourceId = sourceId;
            ModelVersion = modelVersion;
            BasisId = basisId;
            Epoch = epoch;
            Sequence = sequence;
            TimestampS = timestampS;
            UserLatent = userLatent;
            AssistanceLatent = assistanceLatent;
            AssistanceAuthority = assistanceAuthority;
        }

        /// <summary>
        /// Self-consistency checks that need no provider state. Returns
        /// <see cref="IntentFrameRefusal.None"/> when the frame is decodable
        /// in principle; stream ordering (sequence/timestamp/epoch) and the
        /// basis identity are checked by the provider, which owns that state.
        /// </summary>
        internal IntentFrameRefusal Validate(int basisRank)
        {
            if (!Enum.IsDefined(typeof(IntentSourceCategory), SourceCategory))
                return IntentFrameRefusal.SourceCategoryInvalid;
            if (string.IsNullOrWhiteSpace(SourceId) || string.IsNullOrWhiteSpace(ModelVersion))
                return IntentFrameRefusal.SourceMissing;
            if (string.IsNullOrWhiteSpace(BasisId))
                return IntentFrameRefusal.BasisIdMissing;
            if (Epoch <= 0)
                return IntentFrameRefusal.EpochInvalid;
            if (Sequence <= 0)
                return IntentFrameRefusal.SequenceInvalid;
            if (!double.IsFinite(TimestampS) || TimestampS < 0d)
                return IntentFrameRefusal.TimestampInvalid;
            if (UserLatent == null)
                return IntentFrameRefusal.UserLatentMissing;
            var latentProblem = ValidateLatents(basisRank, UserLatent, AssistanceLatent);
            if (latentProblem != IntentFrameRefusal.None)
                return latentProblem;
            if (!float.IsFinite(AssistanceAuthority))
                return IntentFrameRefusal.AuthorityNonFinite;
            if (AssistanceAuthority < HandSynergyDecoder.AuthorityMin ||
                AssistanceAuthority > HandSynergyDecoder.AuthorityMax)
                return IntentFrameRefusal.AuthorityOutOfRange;
            return IntentFrameRefusal.None;
        }

        static IntentFrameRefusal ValidateLatents(int basisRank, float[] userLatent, float[] assistanceLatent)
        {
            if (userLatent.Length > basisRank)
                return IntentFrameRefusal.LatentTooLong;
            foreach (float value in userLatent)
                if (!float.IsFinite(value))
                    return IntentFrameRefusal.LatentNonFinite;
            if (assistanceLatent != null)
            {
                if (assistanceLatent.Length > basisRank)
                    return IntentFrameRefusal.LatentTooLong;
                foreach (float value in assistanceLatent)
                    if (!float.IsFinite(value))
                        return IntentFrameRefusal.LatentNonFinite;
            }
            return IntentFrameRefusal.None;
        }

        /// <summary>Invariant-culture rendering used by the parity fixtures.</summary>
        internal string Describe() =>
            SourceId + " v" + ModelVersion + " epoch " + Epoch.ToString(CultureInfo.InvariantCulture) +
            " seq " + Sequence.ToString(CultureInfo.InvariantCulture) + " @ " +
            TimestampS.ToString("R", CultureInfo.InvariantCulture) + " s";
    }
}
