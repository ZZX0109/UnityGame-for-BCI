using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Control.Synergy
{
    /// <summary>One opt-in intent source for the existing router. It provides only predicted fingers.</summary>
    internal sealed class HandSynergyInputProvider : IHandPoseProvider
    {
        internal const double SampleLifetime = 0.25;
        readonly HandSynergyDecoder _decoder;
        readonly Sample[] _hands = { new Sample(), new Sample() };

        sealed class Sample
        {
            public long Sequence;
            public float[] Controls;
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
            sample.Sequence = sequence;
            sample.ReceivedAt = Time.realtimeSinceStartupAsDouble;
            return true;
        }

        internal void Clear(SeatedHandSide side)
        {
            var sample = ForSide(side) ?? throw new ArgumentOutOfRangeException(nameof(side));
            sample.Controls = null;
        }

        public float[] GetPose(SeatedHandSide side)
        {
            var sample = ForSide(side);
            if (sample == null || sample.Controls == null ||
                Time.realtimeSinceStartupAsDouble - sample.ReceivedAt > SampleLifetime)
                return null;
            return sample.Controls;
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
