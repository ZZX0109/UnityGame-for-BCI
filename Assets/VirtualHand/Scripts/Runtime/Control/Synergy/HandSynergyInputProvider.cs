using System;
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
            public long Sequence;
            public float[] Controls;
            public float[] Inference;
            public float[] Assistance;
            public float Authority;
            public double ReceivedAt;
        }

        internal HandSynergyInputProvider(HandSynergyBasis basis)
        {
            _decoder = new HandSynergyDecoder(basis);
        }

        public string ProviderName => "Hand synergy";
        public string SourceCategory => "inferred";
        public bool IsActive => GetPose(SeatedHandSide.Left) != null || GetPose(SeatedHandSide.Right) != null;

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
            sample.ReceivedAt = Time.realtimeSinceStartupAsDouble;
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
            revision = sample.Sequence;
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
