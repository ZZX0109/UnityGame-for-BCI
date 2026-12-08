using System;
using System.Threading;
using UnityEngine;

namespace Neuralife.VirtualHand.Control.Synergy
{
    internal static class HandIntentInputTiming
    {
        internal const double SampleLifetimeSeconds = 0.25d;
        internal const double FutureTimestampToleranceSeconds = 0.05d;
    }

    /// <summary>Router contract for provenance-carrying intent producers.</summary>
    internal interface IHandIntentInputProvider : IHandPoseProvider
    {
        bool TryGetSeparatedLanes(SeatedHandSide side, out HandIntentLaneSnapshot snapshot);
        void Clear(SeatedHandSide side);
    }

    /// <summary>
    /// Reused provider view consumed synchronously by the Router. The object
    /// and its fixed-size arrays are updated only when a producer accepts a
    /// new revision; Router-owned lanes copy values only on that revision.
    /// </summary>
    internal sealed class HandIntentLaneSnapshot
    {
        readonly float[] _inference = new float[HandSynergyBasis.ControlCount];
        readonly float[] _assistance = new float[HandSynergyBasis.ControlCount];
        readonly float[] _finalControls = new float[HandSynergyBasis.ControlCount];
        bool _hasAssistance;

        internal long Epoch { get; private set; }
        internal long Revision { get; private set; }
        internal double TimestampS { get; private set; }
        internal string InferenceSourceId { get; private set; }
        internal string AssistanceSourceId { get; private set; }
        internal string ProducerSourceId { get; private set; }
        internal string ProducerCategory { get; private set; }
        internal string ProducerVersion { get; private set; }
        internal float Authority { get; private set; }
        internal bool HasAssistance => _hasAssistance;

        // Internal views are read-only by convention. Router copies these to
        // its own lane buffers only after observing a new revision.
        internal float[] InferenceControlsView => _inference;
        internal float[] AssistanceControlsView => _hasAssistance ? _assistance : null;
        internal float[] FinalControlsView => _finalControls;

        internal float[] InferenceControls =>
            _inference == null ? null : (float[])_inference.Clone();
        internal float[] AssistanceControls =>
            _hasAssistance ? (float[])_assistance.Clone() : null;
        internal float[] FinalControls =>
            _finalControls == null ? null : (float[])_finalControls.Clone();

        internal void Update(long epoch, long revision, double timestampS,
            string inferenceSourceId, string assistanceSourceId,
            string producerSourceId, string producerCategory, string producerVersion,
            float[] inference, float[] assistance, float[] finalControls, float authority)
        {
            CopyControls(inference, _inference, nameof(inference));
            CopyControls(finalControls, _finalControls, nameof(finalControls));
            if (assistance != null)
                CopyControls(assistance, _assistance, nameof(assistance));
            Epoch = epoch;
            Revision = revision;
            TimestampS = timestampS;
            InferenceSourceId = inferenceSourceId;
            AssistanceSourceId = assistanceSourceId;
            ProducerSourceId = producerSourceId;
            ProducerCategory = producerCategory;
            ProducerVersion = producerVersion;
            Authority = authority;
            _hasAssistance = assistance != null;
        }

        static void CopyControls(float[] source, float[] destination, string parameterName)
        {
            if (source == null || source.Length != destination.Length)
                throw new ArgumentException("intent controls must contain exactly 20 values", parameterName);
            Array.Copy(source, destination, destination.Length);
        }
    }

    /// <summary>One opt-in intent source for the existing router. It provides only predicted fingers.</summary>
    internal sealed class HandSynergyInputProvider : IHandIntentInputProvider
    {
        internal const double SampleLifetime =
            HandIntentInputTiming.SampleLifetimeSeconds;
        static long _nextEpoch;
        readonly HandSynergyDecoder _decoder;
        readonly Sample[] _hands = { new Sample(), new Sample() };
        readonly long _epoch = Interlocked.Increment(ref _nextEpoch);
        readonly string _expectedSourceId;
        readonly string _basisFingerprint;

        sealed class Sample
        {
            // Legacy MANUAL ordering watermark: TrySubmit accepts only
            // strictly increasing sequences against THIS field. Frames never
            // touch it (r3/hour00: a shared counter rejected the next valid
            // manual sequence after a frame).
            public long Sequence;
            // Shared Router revision: advanced by EVERY accepted submission
            // (manual or frame), read by TryGetSeparatedLanes so the Router
            // CaptureIntentLanes gate publishes each change as a new
            // revision regardless of which stream produced it.
            public long PublishedRevision;
            public float[] Controls;
            public float[] Inference;
            public float[] Assistance;
            public bool HasValue;
            public bool HasAssistance;
            public float Authority;
            public double ReceivedAt;
            // Model-frame stream bookkeeping (H15-102). ModelEpoch 0 = the
            // sample came from the legacy MANUAL TrySubmit path, which has
            // no epoch/sequence of its own.
            public long ModelEpoch;
            public long ModelSequence;
            public double ModelTimestamp = double.NegativeInfinity;
            public string ProducerSourceId;
            public string ProducerVersion;
            public IntentSourceCategory ProducerCategory;
            public long ProducerEpoch;
            public long ProducerRevision;
            public double ProducerTimestampS;
            public readonly HandIntentLaneSnapshot LaneSnapshot = new HandIntentLaneSnapshot();
        }

        internal HandSynergyInputProvider(HandSynergyBasis basis, string expectedSourceId = null)
        {
            if (basis == null)
                throw new ArgumentNullException(nameof(basis));
            if (expectedSourceId != null && string.IsNullOrWhiteSpace(expectedSourceId))
                throw new ArgumentException("expectedSourceId must be non-empty when supplied", nameof(expectedSourceId));
            _decoder = new HandSynergyDecoder(basis);
            _basisFingerprint = LowDimensionalIntentFrame.ComputeBasisId(basis);
            _expectedSourceId = expectedSourceId?.Trim();
        }

        public string ProviderName => "Hand synergy";
        public string SourceCategory => "inferred";
        public bool IsActive => IsFresh(_hands[0]) || IsFresh(_hands[1]);
        internal bool HasExpectedSourceIdentity => !string.IsNullOrWhiteSpace(_expectedSourceId);

        /// <summary>The frozen basis this provider decodes against (null until configured).</summary>
        internal HandSynergyBasis Basis => _decoder.Basis;

        internal bool TrySubmit(SeatedHandSide side, long sequence, float[] user, float[] assist,
                                float authority, out HandSynergyDecodeResult result)
        {
            var sample = ForSide(side) ?? throw new ArgumentOutOfRangeException(nameof(side));
            result = null;
            if (sequence <= sample.Sequence)
                return false;
            result = _decoder.Decode(user, assist, authority);
            CopyControls(ref sample.Controls, result.FinalOutput);
            CopyControls(ref sample.Inference, result.UserOnly);
            if (result.AssistanceCommand != null)
                CopyControls(ref sample.Assistance, result.AssistanceCommand);
            sample.HasValue = true;
            sample.HasAssistance = result.AssistanceCommand != null;
            sample.Authority = result.Authority;
            sample.Sequence = sequence;
            sample.PublishedRevision++;
            sample.ReceivedAt = Time.realtimeSinceStartupAsDouble;
            sample.ProducerSourceId = _expectedSourceId ?? "hand-synergy";
            sample.ProducerVersion = "legacy-host-api";
            sample.ProducerCategory = IntentSourceCategory.ModelPrediction;
            sample.ProducerEpoch = _epoch;
            sample.ProducerRevision = sequence;
            sample.ProducerTimestampS = sample.ReceivedAt;
            UpdateLaneSnapshot(sample);
            return true;
        }

        /// <summary>
        /// Validate and submit one versioned model frame (H15-102). The
        /// frame is checked for side, source identity/category, basis
        /// identity, latent rank/finiteness and per-side epoch/sequence/
        /// timestamp ordering and the Host-clock live window BEFORE the
        /// existing decoder runs; any refusal leaves the last accepted pose
        /// untouched, and a valid frame from a NEW source epoch replaces the
        /// pose of the dead epoch. TimestampS uses Unity realtime seconds.
        /// Router consumption is unchanged.
        /// </summary>
        internal bool TrySubmitModelFrame(LowDimensionalIntentFrame frame,
            out HandSynergyDecodeResult result, out IntentFrameRefusal refusal)
        {
            result = null;
            var sample = frame != null ? ForSide(frame.Side) : null;
            if (sample == null)
            {
                refusal = frame == null
                    ? IntentFrameRefusal.NullFrame
                    : IntentFrameRefusal.UnknownSide;
                return false;
            }
            if (_decoder.Basis == null)
            {
                refusal = IntentFrameRefusal.BasisNotConfigured;
                return false;
            }
            refusal = frame.Validate(_decoder.Basis.Rank);
            if (refusal != IntentFrameRefusal.None)
                return false;
            if (!string.Equals(frame.BasisId, _basisFingerprint, StringComparison.Ordinal))
            {
                refusal = IntentFrameRefusal.BasisMismatch;
                return false;
            }
            if (_expectedSourceId != null &&
                !string.Equals(frame.SourceId, _expectedSourceId, StringComparison.Ordinal))
            {
                refusal = IntentFrameRefusal.SourceIdentityMismatch;
                return false;
            }
            if (sample.ModelEpoch != 0 && frame.Epoch < sample.ModelEpoch)
            {
                // Replay of an already-retired epoch: only strictly newer
                // epochs may replace (same-epoch ordering is checked below;
                // a FIRST frame on a side may use any positive epoch).
                refusal = IntentFrameRefusal.EpochStale;
                return false;
            }
            if (sample.ModelEpoch == frame.Epoch)
            {
                // Same stream: per-side ordering must hold.
                if (frame.Sequence <= sample.ModelSequence)
                {
                    refusal = IntentFrameRefusal.SequenceStale;
                    return false;
                }
                if (frame.TimestampS < sample.ModelTimestamp)
                {
                    refusal = IntentFrameRefusal.TimestampNonMonotonic;
                    return false;
                }
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (frame.TimestampS > now +
                    HandIntentInputTiming.FutureTimestampToleranceSeconds)
            {
                refusal = IntentFrameRefusal.TimestampFuture;
                return false;
            }
            if (now - frame.TimestampS > SampleLifetime)
            {
                refusal = IntentFrameRefusal.TimestampStale;
                return false;
            }
            try
            {
                result = _decoder.Decode(frame.UserLatent, frame.AssistanceLatent,
                    frame.AssistanceAuthority);
            }
            catch (ArgumentOutOfRangeException)
            {
                // Projection overflow (huge-but-finite latents): typed
                // refusal, last accepted pose untouched.
                result = null;
                refusal = IntentFrameRefusal.DecodeOverflow;
                return false;
            }

            // Accepted: atomically replace the stored pose (an epoch switch
            // here is what "clears" the dead epoch's pose - the new frame's
            // decode with a fresh ReceivedAt takes over).
            CopyControls(ref sample.Controls, result.FinalOutput);
            CopyControls(ref sample.Inference, result.UserOnly);
            if (result.AssistanceCommand != null)
                CopyControls(ref sample.Assistance, result.AssistanceCommand);
            sample.HasValue = true;
            sample.HasAssistance = result.AssistanceCommand != null;
            sample.Authority = result.Authority;
            // r3 (hour00): the frame path advances ONLY the shared
            // PublishedRevision the Router's CaptureIntentLanes gate reads;
            // the legacy MANUAL ordering watermark (sample.Sequence) is
            // untouched, so the next valid manual sequence is still accepted
            // after any number of frames.
            sample.PublishedRevision++;
            sample.ReceivedAt = Time.realtimeSinceStartupAsDouble;
            sample.ModelEpoch = frame.Epoch;
            sample.ModelSequence = frame.Sequence;
            sample.ModelTimestamp = frame.TimestampS;
            sample.ProducerSourceId = frame.SourceId;
            sample.ProducerVersion = frame.ModelVersion;
            sample.ProducerCategory = frame.SourceCategory;
            sample.ProducerEpoch = frame.Epoch;
            sample.ProducerRevision = frame.Sequence;
            sample.ProducerTimestampS = frame.TimestampS;
            UpdateLaneSnapshot(sample);
            refusal = IntentFrameRefusal.None;
            return true;
        }

        public void Clear(SeatedHandSide side)
        {
            var sample = ForSide(side) ?? throw new ArgumentOutOfRangeException(nameof(side));
            sample.HasValue = false;
            sample.HasAssistance = false;
            sample.Authority = 0f;
        }

        public float[] GetPose(SeatedHandSide side)
        {
            var sample = ForSide(side);
            if (sample == null || !IsFresh(sample))
                return null;
            return (float[])sample.Controls.Clone();
        }

        /// <summary>
        /// Exposes the already decoded audit lanes without re-decoding or
        /// treating the signed assistance increment as an absolute 0..1 pose.
        /// The caller may drive only finalControls; inference and assistance
        /// remain separate provenance records.
        /// </summary>
        bool IHandIntentInputProvider.TryGetSeparatedLanes(
            SeatedHandSide side, out HandIntentLaneSnapshot snapshot) =>
            TryGetSeparatedLanesSnapshot(side, out snapshot);

        internal bool TryGetSeparatedLanesSnapshot(
            SeatedHandSide side, out HandIntentLaneSnapshot snapshot)
        {
            snapshot = null;
            var sample = ForSide(side);
            if (sample == null || !IsFresh(sample))
                return false;
            snapshot = sample.LaneSnapshot;
            return true;
        }

        bool IsFresh(Sample sample) => sample.HasValue &&
            Time.realtimeSinceStartupAsDouble - sample.ReceivedAt <= SampleLifetime;

        void UpdateLaneSnapshot(Sample sample)
        {
            long epoch = sample.ProducerEpoch > 0 ? sample.ProducerEpoch : _epoch;
            long revision = sample.ProducerRevision > 0
                ? sample.ProducerRevision : sample.PublishedRevision;
            string sourceId = sample.ProducerSourceId ?? "hand-synergy";
            string inferenceId = FormatLaneSourceId(sourceId, sample.ProducerVersion,
                sample.ProducerCategory, "inference");
            string assistanceId = FormatLaneSourceId(sourceId, sample.ProducerVersion,
                sample.ProducerCategory, "assistance");
            sample.LaneSnapshot.Update(epoch, revision, sample.ProducerTimestampS,
                inferenceId, assistanceId, sourceId,
                FormatProducerCategory(sample.ProducerCategory), sample.ProducerVersion,
                sample.Inference, sample.HasAssistance ? sample.Assistance : null,
                sample.Controls, sample.Authority);
        }

        static void CopyControls(ref float[] destination, float[] source)
        {
            if (source == null)
            {
                destination = null;
                return;
            }
            if (destination == null || destination.Length != source.Length)
                destination = new float[source.Length];
            Array.Copy(source, destination, source.Length);
        }

        internal bool TryGetSeparatedLanes(
            SeatedHandSide side, out long epoch, out long revision,
            out double timestampS, out float[] inference,
            out float[] assistance, out float[] finalControls,
            out float authority)
        {
            epoch = revision = 0;
            timestampS = 0d;
            inference = assistance = finalControls = null;
            authority = 0f;
            if (!TryGetSeparatedLanesSnapshot(side, out var snapshot))
                return false;
            epoch = snapshot.Epoch;
            revision = snapshot.Revision;
            timestampS = snapshot.TimestampS;
            inference = snapshot.InferenceControls;
            assistance = snapshot.AssistanceControls;
            finalControls = snapshot.FinalControls;
            authority = snapshot.Authority;
            return true;
        }

        static string FormatLaneSourceId(string sourceId, string producerVersion,
            IntentSourceCategory category, string lane)
        {
            if (string.Equals(producerVersion, "legacy-host-api", StringComparison.Ordinal))
                return sourceId + ":" + lane;
            return FormatProducerCategory(category) + ":" + sourceId + "@" +
                (producerVersion ?? "unknown-version") + ":" + lane;
        }

        static string FormatProducerCategory(IntentSourceCategory category)
        {
            switch (category)
            {
                case IntentSourceCategory.Synthetic:
                    return "synthetic";
                case IntentSourceCategory.Replay:
                    return "replay";
                case IntentSourceCategory.ModelPrediction:
                    return "model-prediction";
                default:
                    return "unknown-producer";
            }
        }

        Sample ForSide(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _hands[0] : side == SeatedHandSide.Right ? _hands[1] : null;

        public bool TryGetWrist(SeatedHandSide side, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            return false;
        }
    }
    /// <summary>
    /// The H05 solver's bounded 20-channel proposals use the same Router
    /// intent route as Synergy, with distinct software-solver lineage.
    /// </summary>
    internal sealed class HandDirectIntentInputProvider : IHandIntentInputProvider
    {
        internal const double SampleLifetime =
            HandIntentInputTiming.SampleLifetimeSeconds;
        readonly string _expectedSourceId;
        readonly string _basisFingerprint;
        readonly string _expectedVersion;
        readonly Sample[] _hands = { new Sample(), new Sample() };

        sealed class Sample
        {
            public long Epoch;
            public long Sequence;
            public double TimestampS;
            public double ReceivedAt;
            public float[] Controls;
            public bool HasValue;
            public string SourceId;
            public string ProducerVersion;
            public readonly HandIntentLaneSnapshot LaneSnapshot = new HandIntentLaneSnapshot();
        }

        internal HandDirectIntentInputProvider(string expectedSourceId,
            string expectedVersion)
        {
            if (string.IsNullOrWhiteSpace(expectedSourceId))
                throw new ArgumentException("expectedSourceId is required", nameof(expectedSourceId));
            if (string.IsNullOrWhiteSpace(expectedVersion))
                throw new ArgumentException("expectedVersion is required", nameof(expectedVersion));
            _expectedSourceId = expectedSourceId.Trim();
            _expectedVersion = expectedVersion.Trim();
        }

        public string ProviderName => "Direct software solver proposal";
        public string SourceCategory => DirectControlProposalFrame.ProducerCategory;
        public bool IsActive => IsFresh(_hands[0]) || IsFresh(_hands[1]);

        internal bool TrySubmit(DirectControlProposalFrame frame,
            out DirectControlProposalRefusal refusal)
        {
            refusal = frame == null
                ? DirectControlProposalRefusal.NullFrame : frame.Validate();
            if (refusal != DirectControlProposalRefusal.None)
                return false;
            if (!string.Equals(frame.SourceId, _expectedSourceId, StringComparison.Ordinal))
            {
                refusal = DirectControlProposalRefusal.SourceIdentityMismatch;
                return false;
            }
            if (!string.Equals(frame.ProducerVersion, _expectedVersion, StringComparison.Ordinal))
            {
                refusal = DirectControlProposalRefusal.ProducerVersionMismatch;
                return false;
            }

            var sample = ForSide(frame.Side);
            if (sample == null)
            {
                refusal = DirectControlProposalRefusal.UnknownSide;
                return false;
            }
            if (frame.Epoch < sample.Epoch)
            {
                refusal = DirectControlProposalRefusal.EpochStale;
                return false;
            }
            if (frame.Epoch == sample.Epoch && frame.Sequence <= sample.Sequence)
            {
                refusal = DirectControlProposalRefusal.SequenceStale;
                return false;
            }
            if (frame.Epoch == sample.Epoch && sample.Sequence > 0 &&
                frame.TimestampS < sample.TimestampS)
            {
                refusal = DirectControlProposalRefusal.TimestampNonMonotonic;
                return false;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (frame.TimestampS > now +
                    HandIntentInputTiming.FutureTimestampToleranceSeconds ||
                now - frame.TimestampS > SampleLifetime)
            {
                refusal = DirectControlProposalRefusal.TimestampStale;
                return false;
            }

            sample.Epoch = frame.Epoch;
            sample.Sequence = frame.Sequence;
            sample.TimestampS = frame.TimestampS;
            sample.ReceivedAt = now;
            if (sample.Controls == null ||
                sample.Controls.Length != HandSynergyBasis.ControlCount)
                sample.Controls = new float[HandSynergyBasis.ControlCount];
            frame.CopyControlsTo(sample.Controls);
            sample.SourceId = frame.SourceId;
            sample.ProducerVersion = frame.ProducerVersion;
            sample.HasValue = true;
            string inferenceId = DirectControlProposalFrame.ProducerCategory + ":" +
                sample.SourceId + "@" + sample.ProducerVersion + ":inference";
            string assistanceId = DirectControlProposalFrame.ProducerCategory + ":" +
                sample.SourceId + "@" + sample.ProducerVersion + ":assistance";
            sample.LaneSnapshot.Update(sample.Epoch, sample.Sequence, sample.TimestampS,
                inferenceId, assistanceId, sample.SourceId,
                DirectControlProposalFrame.ProducerCategory, sample.ProducerVersion,
                sample.Controls, null, sample.Controls, 0f);
            return true;
        }

        public float[] GetPose(SeatedHandSide side)
        {
            var sample = ForSide(side);
            return sample == null || !IsFresh(sample)
                ? null : (float[])sample.Controls.Clone();
        }

        bool IHandIntentInputProvider.TryGetSeparatedLanes(
            SeatedHandSide side, out HandIntentLaneSnapshot snapshot)
        {
            snapshot = null;
            var sample = ForSide(side);
            if (sample == null || !IsFresh(sample))
                return false;
            snapshot = sample.LaneSnapshot;
            return true;
        }

        bool IsFresh(Sample sample) => sample.HasValue &&
            Time.realtimeSinceStartupAsDouble - sample.ReceivedAt <= SampleLifetime;

        public void Clear(SeatedHandSide side)
        {
            var sample = ForSide(side);
            if (sample == null)
                throw new ArgumentOutOfRangeException(nameof(side));
            sample.HasValue = false;
        }

        public bool TryGetWrist(SeatedHandSide side, out Vector3 position,
            out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            return false;
        }

        Sample ForSide(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _hands[0] :
            side == SeatedHandSide.Right ? _hands[1] : null;
    }

}
