// Rehab glove module: the simulated device. Implements the real seam
// (IGloveDataSource) with PRESET-labelled data so the whole pipeline
// is exercisable before the vendor SDK arrives. Two modes per the
// work order: continuous per-finger bend curves and a trigger-style
// whole-hand fist. A programmable drop-out window exercises the
// disconnect detection path of consumers.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed class SimulatedGloveSource : IGloveDataSource
    {
        public const string SourceName = "SimulatedGlove";

        /// <summary>Continuous: each finger follows its own sine wave;
        /// Trigger: all five fingers ramp to a fist and back.</summary>
        public enum Mode { Continuous, TriggerFist }

        readonly float[] _phase = new float[GloveFingers.Count];
        readonly float[] _rate = new float[GloveFingers.Count];
        readonly float[] _amplitude = new float[GloveFingers.Count];
        readonly SeatedHandSide[] _hands =
            { SeatedHandSide.Left, SeatedHandSide.Right };
        readonly bool[] _connected = { true, true };

        Mode _mode;
        float _triggerProgress; // 0..1 fist ramp shared by both hands
        float _triggerDirection = 1f;
        // per-hand clocks: a shared one gave the second hand a dt of 0
        // every tick and froze its fingers in continuous mode (r2 fix)
        readonly double[] _lastTimeS = { double.NaN, double.NaN };
        // per-hand drop-out: consumers must treat this as a disconnect
        bool[] _forcedDisconnect = { false, false };

        public string Name => SourceName;
        public GloveProvenance Provenance => GloveProvenance.Preset;
        public Mode CurrentMode => _mode;

        public SimulatedGloveSource(Mode mode = Mode.Continuous)
        {
            _mode = mode;
            // distinct phase/rate per finger so spread/individual-finger
            // training data is not degenerate
            for (var f = 0; f < GloveFingers.Count; f++)
            {
                _phase[f] = f * 0.8f;
                _rate[f] = 0.6f + f * 0.13f;
                _amplitude[f] = 0.55f + f * 0.08f;
            }
        }

        public void SetMode(Mode mode) => _mode = mode;

        /// <summary>Simulates a cable pull: reads for this hand fail
        /// until restored. IsConnected reflects it immediately.</summary>
        public void ForceDisconnect(SeatedHandSide hand, bool disconnected)
        {
            var i = Index(hand);
            _forcedDisconnect[i] = disconnected;
            _connected[i] = !disconnected;
        }

        public bool IsConnected => _connected[0] && _connected[1];

        public void Connect()
        {
            for (var i = 0; i < _connected.Length; i++)
            {
                _connected[i] = true;
                _forcedDisconnect[i] = false;
            }
        }

        public void Disconnect()
        {
            for (var i = 0; i < _connected.Length; i++)
                _connected[i] = false;
        }

        public bool TryReadFrame(SeatedHandSide hand, double timeS,
            out GloveFrame frame)
        {
            frame = null;
            var i = Index(hand);
            if (!_connected[i]) return false;

            var prev = _lastTimeS[i];
            var dt = double.IsNaN(prev) ? 0.016 : timeS - prev;
            _lastTimeS[i] = timeS;
            frame = new GloveFrame
            {
                Hand = hand,
                TimeS = timeS,
                Provenance = GloveProvenance.Preset,
                SourceId = SourceName,
            };
            if (_mode == Mode.Continuous)
            {
                for (var f = 0; f < GloveFingers.Count; f++)
                {
                    _phase[f] += (float)dt * _rate[f];
                    // bend 0..amplitude, never negative
                    frame.Bend[f] = Mathf01(
                        (Mathf01(Mathf.Sin(_phase[f])) + 1f) * 0.5f *
                        _amplitude[f]);
                }
            }
            else
            {
                _triggerProgress += (float)dt * 0.5f * _triggerDirection;
                if (_triggerProgress > 1f)
                {
                    _triggerProgress = 1f;
                    _triggerDirection = -1f;
                }
                else if (_triggerProgress < 0f)
                {
                    _triggerProgress = 0f;
                    _triggerDirection = 1f;
                }
                for (var f = 0; f < GloveFingers.Count; f++)
                    frame.Bend[f] = _triggerProgress;
            }
            return true;
        }

        static int Index(SeatedHandSide hand) =>
            hand == SeatedHandSide.Left ? 0 : 1;

        static float Mathf01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
