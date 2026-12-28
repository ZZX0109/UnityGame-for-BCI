// Rehab glove module r3: kinematic constraints (work-order algorithm 4).
// GloveKinematicLimiter bounds how fast each finger's bend may change
// (bend units per second), so a sensor glitch or a raw jump cannot snap
// the virtual hand — the two visible failure modes are reverse bending
// (values below 0) and speed-driven clipping through grasped props.
// The limiter works on the normalized 0..1 pipeline frame, sits between
// calibration and channel mapping, and never exceeds the driver
// contract's valid range. Lane rule matches GloveSmoother: constrained
// values are an algorithm estimate even when the raw input was measured.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed class GloveKinematicLimiter
    {
        readonly float[][] _state =
        {
            new float[GloveFingers.Count],
            new float[GloveFingers.Count],
        };
        readonly double[] _lastTimeS = { double.NaN, double.NaN };
        readonly float _maxRatePerSec;

        /// <summary>The configured rate bound (bend units per second).</summary>
        public float RatePerSec => _maxRatePerSec;

        /// <param name="maxRatePerSec">Bend units per second; the full
        /// 0..1 sweep takes 1/rate seconds. Must be positive.</param>
        public GloveKinematicLimiter(float maxRatePerSec)
        {
            if (maxRatePerSec <= 0f)
                throw new ArgumentException("rate must be positive");
            _maxRatePerSec = maxRatePerSec;
        }

        /// <summary>Constrains one frame. The first frame for a hand
        /// initializes the state (pass-through) — no slow wake-up snap
        /// from an assumed zero pose.</summary>
        public GloveFrame Apply(GloveFrame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            var h = frame.Hand == SeatedHandSide.Left ? 0 : 1;
            var constrained = frame.Clone();
            var dt = double.IsNaN(_lastTimeS[h]) ? 0.0
                : frame.TimeS - _lastTimeS[h];
            _lastTimeS[h] = frame.TimeS;
            for (var f = 0; f < GloveFingers.Count; f++)
            {
                var target = Mathf.Clamp01(frame.Bend[f]);
                if (dt <= 0.0 || float.IsNaN(_state[h][f]))
                {
                    // first frame (or a repeated timestamp): adopt target
                    _state[h][f] = target;
                }
                else
                {
                    var maxDelta = _maxRatePerSec * (float)dt;
                    _state[h][f] = Mathf.MoveTowards(_state[h][f],
                        target, maxDelta);
                }
                constrained.Bend[f] = _state[h][f];
            }
            if (frame.Provenance == GloveProvenance.Measured ||
                frame.Provenance == GloveProvenance.Preset)
                constrained.Provenance = GloveProvenance.Estimated;
            return constrained;
        }

        /// <summary>Clears rate state, e.g. after a reconnect so the
        /// next frame re-initializes instead of chasing from stale
        /// values.</summary>
        public void Reset(int side = -1)
        {
            for (var h = 0; h < 2; h++)
            {
                if (side >= 0 && side != h) continue;
                _lastTimeS[h] = double.NaN;
                for (var f = 0; f < GloveFingers.Count; f++)
                    _state[h][f] = float.NaN;
            }
        }
    }
}
