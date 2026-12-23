using System;
using System.Threading;
using UnityEngine;

namespace Neuralife.VirtualHand.Control.Synergy
{
    /// <summary>Router-facing provenance contract for model and solver outputs.</summary>
    internal interface IHandIntentInputProvider : IHandPoseProvider
    {
        string InferenceSourceId { get; }
        string AssistanceSourceId { get; }
        bool TryGetSeparatedLanes(SeatedHandSide side, out long epoch,
            out long revision, out double timestampS, out string inferenceSourceId,
            out string assistanceSourceId, out float[] inference,
            out float[] assistance, out float[] finalControls, out float authority);
        void Clear(SeatedHandSide side);
    }

    /// <summary>One opt-in intent source for the existing router. It provides only predicted fingers.</summary>
    internal sealed class HandSynergyInputProvider : IHandIntentInputProvider
    {
        internal const double SampleLifetime = 0.25;
        static long _nextEpoch;
        readonly HandSynergyDecoder _decoder;
        readonly string _sourceId;
        readonly Sample[] _hands = { new Sample(), new Sample() };
        readonly long _epoch = Interlocked.Increment(ref _nextEpoch);

        sealed class Sample
        {
            public long Sequence;
            public string SourceId;
            public float[] Controls;
            public float[] Inference;
            public float[] Assistance;
            public float Authority;
            public double TimestampS;
            public double ReceivedAt;
        }

        internal HandSynergyInputProvider(HandSynergyBasis basis,
            string sourceId = "hand-synergy")
        {
            if (string.IsNullOrWhiteSpace(sourceId))
                throw new ArgumentException("sourceId must be stable and non-empty", nameof(sourceId));
            _decoder = new HandSynergyDecoder(basis);
            _sourceId = sourceId.Trim();
        }

        public string ProviderName => "Hand synergy";
        public string SourceCategory => "inferred";
        public string InferenceSourceId => _sourceId + ":inference";
        public string AssistanceSourceId => _sourceId + ":assistance";
        internal string ConfiguredSourceId => _sourceId;
        public bool IsActive => GetPose(SeatedHandSide.Left) != null || GetPose(SeatedHandSide.Right) != null;

        internal bool TrySubmit(SeatedHandSide side, long sequence, float[] user, float[] assist,
                                float authority, out HandSynergyDecodeResult result)
        {
            return TrySubmit(side, sequence, _sourceId,
                Time.realtimeSinceStartupAsDouble, user, assist, authority, out result);
        }

        internal bool TrySubmit(SeatedHandSide side, long sequence, double timestampS,
            float[] user, float[] assist, float authority,
            out HandSynergyDecodeResult result)
        {
            return TrySubmit(side, sequence, _sourceId, timestampS,
                user, assist, authority, out result);
        }

        internal bool TrySubmit(SeatedHandSide side, long sequence, string sourceId,
            double timestampS, float[] user, float[] assist, float authority,
            out HandSynergyDecodeResult result)
        {
            var sample = ForSide(side) ?? throw new ArgumentOutOfRangeException(nameof(side));
            result = null;
            if (sequence <= sample.Sequence)
                return false;
            if (string.IsNullOrWhiteSpace(sourceId) ||
                (sample.SourceId != null && !string.Equals(
                    sample.SourceId, sourceId.Trim(), StringComparison.Ordinal)))
                return false;
            double now = Time.realtimeSinceStartupAsDouble;
            if (double.IsNaN(timestampS) || double.IsInfinity(timestampS) ||
                timestampS < 0d ||
                timestampS > now + 0.05d || now - timestampS > SampleLifetime ||
                (sample.Sequence > 0 && timestampS <= sample.TimestampS))
                return false;
            result = _decoder.Decode(user, assist, authority);
            sample.Controls = (float[])result.FinalOutput.Clone();
            sample.Inference = (float[])result.UserOnly.Clone();
            sample.Assistance = (float[])result.AssistanceCommand.Clone();
            sample.Authority = result.Authority;
            sample.Sequence = sequence;
            sample.SourceId = sourceId.Trim();
            sample.TimestampS = timestampS;
            sample.ReceivedAt = now;
            return true;
        }

        public void Clear(SeatedHandSide side)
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
        public bool TryGetSeparatedLanes(
            SeatedHandSide side, out long epoch, out long revision,
            out double timestampS, out string inferenceSourceId,
            out string assistanceSourceId, out float[] inference,
            out float[] assistance, out float[] finalControls,
            out float authority)
        {
            epoch = _epoch;
            revision = 0;
            timestampS = 0d;
            inferenceSourceId = InferenceSourceId;
            assistanceSourceId = AssistanceSourceId;
            inference = assistance = finalControls = null;
            authority = 0f;
            var sample = ForSide(side);
            if (sample == null || sample.Controls == null || sample.SourceId == null ||
                Time.realtimeSinceStartupAsDouble - sample.ReceivedAt > SampleLifetime)
                return false;
            revision = sample.Sequence;
            timestampS = sample.TimestampS;
            inferenceSourceId = sample.SourceId + ":inference";
            assistanceSourceId = sample.SourceId + ":assistance";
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

    /// <summary>
    /// Freshness-checked direct-control proposal input for solvers such as
    /// H05 fingertip IK. Targets remain MANUAL; this provider carries only
    /// the solver's bounded INFERENCE output into the common router.
    /// </summary>
    internal sealed class HandDirectIntentInputProvider : IHandIntentInputProvider
    {
        internal const double SampleLifetime = 0.25;
        static long _nextEpoch;
        readonly Sample[] _hands = { new Sample(), new Sample() };
        readonly long _epoch = Interlocked.Increment(ref _nextEpoch);

        sealed class Sample
        {
            public long Sequence;
            public float[] Controls;
            public double TimestampS;
            public double ReceivedAt;
        }

        public string ProviderName => "Fingertip IK proposal";
        public string SourceCategory => "inferred";
        public string InferenceSourceId => "fingertip-ik:inference";
        public string AssistanceSourceId => "fingertip-ik:assistance";
        public bool IsActive => GetPose(SeatedHandSide.Left) != null ||
                                GetPose(SeatedHandSide.Right) != null;

        internal bool TrySubmit(SeatedHandSide side, long sequence,
            double timestampS, float[] controls20, out string refusal)
        {
            refusal = string.Empty;
            var sample = ForSide(side);
            if (sample == null)
            {
                refusal = "invalid hand side";
                return false;
            }
            if (sequence <= sample.Sequence)
            {
                refusal = "duplicate or stale proposal sequence";
                return false;
            }
            if (double.IsNaN(timestampS) || double.IsInfinity(timestampS) ||
                timestampS < 0d)
            {
                refusal = "proposal timestamp must be finite and non-negative";
                return false;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (timestampS > now + 0.05d || now - timestampS > SampleLifetime)
            {
                refusal = "proposal timestamp is future-dated or stale";
                return false;
            }
            if (sample.Sequence > 0 && timestampS <= sample.TimestampS)
            {
                refusal = "proposal timestamp must increase within this epoch";
                return false;
            }
            if (!HandRigDriver.IsValidControlArray(controls20))
            {
                refusal = "proposal must contain 20 finite controls in [0,1]";
                return false;
            }

            sample.Sequence = sequence;
            sample.TimestampS = timestampS;
            sample.ReceivedAt = now;
            sample.Controls = (float[])controls20.Clone();
            return true;
        }

        public float[] GetPose(SeatedHandSide side)
        {
            var sample = ForSide(side);
            return sample == null || sample.Controls == null ||
                   Time.realtimeSinceStartupAsDouble - sample.ReceivedAt > SampleLifetime
                ? null : (float[])sample.Controls.Clone();
        }

        public bool TryGetSeparatedLanes(SeatedHandSide side, out long epoch,
            out long revision, out double timestampS, out string inferenceSourceId,
            out string assistanceSourceId, out float[] inference,
            out float[] assistance, out float[] finalControls, out float authority)
        {
            epoch = _epoch;
            revision = 0;
            timestampS = 0d;
            inferenceSourceId = InferenceSourceId;
            assistanceSourceId = AssistanceSourceId;
            inference = assistance = finalControls = null;
            authority = 0f;
            var sample = ForSide(side);
            if (sample == null || sample.Controls == null ||
                Time.realtimeSinceStartupAsDouble - sample.ReceivedAt > SampleLifetime)
                return false;
            revision = sample.Sequence;
            timestampS = sample.TimestampS;
            inference = (float[])sample.Controls.Clone();
            finalControls = (float[])sample.Controls.Clone();
            return true;
        }

        public void Clear(SeatedHandSide side)
        {
            var sample = ForSide(side) ?? throw new ArgumentOutOfRangeException(nameof(side));
            sample.Controls = null;
            sample.TimestampS = 0d;
            sample.ReceivedAt = 0d;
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
