using System;
using System.Globalization;
using System.Text;
using System.Threading;
using UnityEngine;

namespace Neuralife.VirtualHand.Control.Synergy
{
    /// <summary>One opt-in intent source for the existing router. It provides only predicted fingers.</summary>
    internal sealed class HandSynergyInputProvider : IHandPoseProvider
    {
        internal const double SampleLifetime = 0.25;
        static long _nextEpoch;
        readonly HandSynergyDecoder _decoder;
        readonly Sample[] _hands = { new Sample(), new Sample() };
        readonly long _epoch = Interlocked.Increment(ref _nextEpoch);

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
            public float Authority;
            public double ReceivedAt;
            // Model-frame stream bookkeeping (H15-102). ModelEpoch 0 = the
            // sample came from the legacy MANUAL TrySubmit path, which has
            // no epoch/sequence of its own.
            public long ModelEpoch;
            public long ModelSequence;
            public double ModelTimestamp = double.NegativeInfinity;
        }

        internal HandSynergyInputProvider(HandSynergyBasis basis)
        {
            _decoder = new HandSynergyDecoder(basis);
        }

        public string ProviderName => "Hand synergy";
        public string SourceCategory => "inferred";
        public bool IsActive => GetPose(SeatedHandSide.Left) != null || GetPose(SeatedHandSide.Right) != null;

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
            sample.Controls = (float[])result.FinalOutput.Clone();
            sample.Inference = (float[])result.UserOnly.Clone();
            sample.Assistance = (float[])result.AssistanceCommand.Clone();
            sample.Authority = result.Authority;
            sample.Sequence = sequence;
            sample.PublishedRevision++;
            sample.ReceivedAt = Time.realtimeSinceStartupAsDouble;
            return true;
        }

        /// <summary>
        /// FNV-1a 64 identity fingerprint of the frozen basis the provider
        /// decodes against. A model frame must declare the SAME basis id.
        /// This is a version tag computed over the basis JSON (mean,
        /// components, scales, fit metadata), not a security boundary: the
        /// check prevents feeding latents through a basis the model was not
        /// built against.
        /// </summary>
        internal static string BasisFingerprint(HandSynergyBasis basis)
        {
            if (basis == null)
                return string.Empty;
            ulong hash = 14695981039346656037UL;
            foreach (byte b in Encoding.UTF8.GetBytes(basis.ToJson()))
            {
                hash ^= b;
                hash *= 1099511628211UL;
            }
            return hash.ToString("x16", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Validate and submit one versioned model frame (H15-102). The
        /// frame is checked for side, source identity/category, basis
        /// identity, latent rank/finiteness and per-side epoch/sequence/
        /// timestamp ordering BEFORE the existing decoder runs; any refusal
        /// leaves the last accepted pose untouched, and a valid frame from
        /// a NEW source epoch replaces the pose of the dead epoch. The
        /// runtime freshness gate stays the existing SampleLifetime one.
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
            if (!string.Equals(frame.BasisId, BasisFingerprint(_decoder.Basis), StringComparison.Ordinal))
            {
                refusal = IntentFrameRefusal.BasisMismatch;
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
            sample.Controls = (float[])result.FinalOutput.Clone();
            sample.Inference = (float[])result.UserOnly.Clone();
            sample.Assistance = (float[])result.AssistanceCommand.Clone();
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
            refusal = IntentFrameRefusal.None;
            return true;
        }

        internal void Clear(SeatedHandSide side)
        {
            var sample = ForSide(side) ?? throw new ArgumentOutOfRangeException(nameof(side));
            sample.Controls = null;
            sample.Inference = null;
            sample.Assistance = null;
            sample.Authority = 0f;
        }

        public float[] GetPose(SeatedHandSide side)
        {
            var sample = ForSide(side);
            if (sample == null || sample.Controls == null ||
                Time.realtimeSinceStartupAsDouble - sample.ReceivedAt > SampleLifetime)
                return null;
            return sample.Controls;
        }

        /// <summary>
        /// Exposes the already decoded audit lanes without re-decoding or
        /// treating the signed assistance increment as an absolute 0..1 pose.
        /// The caller may drive only finalControls; inference and assistance
        /// remain separate provenance records.
        /// </summary>
        internal bool TryGetSeparatedLanes(
            SeatedHandSide side, out long epoch, out long revision,
            out double timestampS, out float[] inference,
            out float[] assistance, out float[] finalControls,
            out float authority)
        {
            epoch = _epoch;
            revision = 0;
            timestampS = 0d;
            inference = assistance = finalControls = null;
            authority = 0f;
            var sample = ForSide(side);
            if (sample == null || sample.Controls == null ||
                Time.realtimeSinceStartupAsDouble - sample.ReceivedAt > SampleLifetime)
                return false;
            revision = sample.PublishedRevision;
            timestampS = sample.ReceivedAt;
            inference = sample.Inference;
            assistance = sample.Assistance;
            finalControls = sample.Controls;
            authority = sample.Authority;
            return true;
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
}
