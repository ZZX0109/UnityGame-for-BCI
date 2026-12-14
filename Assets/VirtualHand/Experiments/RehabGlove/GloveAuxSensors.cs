// Rehab glove module r12: the multimodal input seam (module 6, item 1
// — P2). Mirrors IGloveDataSource: a real EEG/EMG/eye-tracking SDK
// implements IAuxSensorSource behind its own adapter; the downstream
// pipeline only ever sees AuxSamples. Until a vendor SDK lands, the
// only implementation is SimulatedEmgSource (PRESET lane) — a real
// device implementation would label MEASURED. The seam exposes an
// EMG activation proxy (0..1, the value GloveParticipationAnalyzer
// already accepts) plus optional gaze/intent affordances, so the
// intent-driven mode (mode 4) can later assert "confirmed intent"
// without changing the assessment chain.
//
// No fusion claims: the seam transports data, it does not interpret
// it. No patient data, no clinical claim.
using System;

namespace Neuralife.VirtualHand.RehabGlove
{
    /// <summary>One multimodal sample: where/when it came from and a
    /// 0..1 activation proxy. Provenance lanes are mandatory.</summary>
    public readonly struct AuxSample
    {
        /// <summary>EMG muscle-activation proxy 0..1.</summary>
        public readonly float EmgActivation;
        public readonly double TimeS;
        public readonly GloveProvenance Provenance;
        public readonly string SourceId;

        public AuxSample(float emgActivation, double timeS,
            GloveProvenance provenance, string sourceId)
        {
            EmgActivation = emgActivation;
            TimeS = timeS;
            Provenance = provenance;
            SourceId = sourceId ?? "unknown";
        }
    }

    /// <summary>The multimodal device seam (EEG/EMG/eye tracking).
    /// Implementations poll per-hand activation samples; a null/false
    /// read means "no new data", never zero activation.</summary>
    public interface IAuxSensorSource
    {
        string Name { get; }
        bool IsConnected { get; }
        GloveProvenance Provenance { get; }
        void Connect();
        void Disconnect();
        /// <summary>Polls the latest activation sample for one hand.
        /// Returns false when disconnected or when no new data is
        /// available — the consumer keeps its previous state.</summary>
        bool TryReadActivation(SeatedHandSide hand, double timeS,
            out AuxSample sample);
    }

    /// <summary>The simulated multimodal device (PRESET lane): a smooth
    /// activation wave that co-varies with a bend-like sine so the
    /// intent/assessment chain has plausible non-degenerate data
    /// before real hardware exists.</summary>
    public sealed class SimulatedEmgSource : IAuxSensorSource
    {
        public const string SourceName = "SimulatedEmg";

        readonly double[] _lastTimeS =
            {
                double.NaN, double.NaN,
            };
        readonly float[] _phase = { 0.4f, 1.1f };
        bool _connectedFlag = true;

        public string Name => SourceName;
        public GloveProvenance Provenance => GloveProvenance.Preset;
        public bool IsConnected => _connectedFlag;

        public void Connect() => _connectedFlag = true;

        public void Disconnect() => _connectedFlag = false;

        public bool TryReadActivation(SeatedHandSide hand, double timeS,
            out AuxSample sample)
        {
            sample = default;
            if (!_connectedFlag) return false;
            var i = hand == SeatedHandSide.Left ? 0 : 1;
            var dt = double.IsNaN(_lastTimeS[i])
                ? 0.016 : timeS - _lastTimeS[i];
            if (dt < 0) return false; // rewind: no data, keep state
            _lastTimeS[i] = timeS;
            _phase[i] += (float)dt * 0.8f;
            // 0.15..0.95 smooth wave, never pinned at the rails
            var activation = 0.55f + 0.4f * Clamp01((float)Math.Sin(_phase[i]));
            sample = new AuxSample(activation, timeS,
                GloveProvenance.Preset, SourceName);
            return true;
        }

        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
