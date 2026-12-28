// Rehab glove module: the three P0 algorithms from the work order,
// as pure testable classes.
//
// GloveSmoother      — EMA filter per finger per hand; kills virtual-
//                      hand jitter. Alpha 1 = raw, smaller = smoother.
// GloveCalibration   — per-finger per-hand ROM capture: learns the
//                      player's personal min/max bend, then rescales
//                      raw 0..1 sensor values into the personal range.
// GloveToChannels    — maps five bend values onto the frozen 20-channel
//                      virtual-hand contract (Thumb.CMC/MCP/IP/opposition,
//                      then per-finger MCP/PIP/DIP/spread). A blend of
//                      pip/dip coupling keeps the virtual motion natural.
//                      Output provenance follows the input frame's lane.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed class GloveSmoother
    {
        readonly float[][] _state =
        {
            new float[GloveFingers.Count],
            new float[GloveFingers.Count],
        };
        readonly float _alpha;
        readonly double[] last = { double.NaN, double.NaN };
        public void Clear(int side) { last[side] = double.NaN; Array.Clear(_state[side], 0, 5); }

        /// <param name="alpha">1 = raw pass-through, 0.1 = heavy smoothing.</param>
        public GloveSmoother(float alpha = 0.35f)
        {
            if (alpha <= 0f || alpha > 1f)
                throw new ArgumentException("alpha in (0,1]");
            _alpha = alpha;
        }

        public GloveFrame Filter(GloveFrame raw, bool seedFromFirst = false)
        {
            if (raw == null) throw new ArgumentNullException(nameof(raw));
            var h = raw.Hand == SeatedHandSide.Left ? 0 : 1;
            var smoothed = raw.Clone();
            smoothed.Origin = raw.Provenance;
            var dt = raw.TimeS - last[h];
            float alpha = double.IsNaN(dt) || dt <= 0 ? (seedFromFirst ? 1 : _alpha) : 1 - Mathf.Pow(1 - _alpha, (float)dt * 60);
            last[h] = raw.TimeS;
            for (var f = 0; f < GloveFingers.Count; f++)
            {
                _state[h][f] = Mathf.Lerp(_state[h][f], raw.Bend[f],
                    alpha);
                smoothed.Bend[f] = _state[h][f];
            }
            // the smoothed value is an algorithm estimate of the motion,
            // even when the raw input was measured — keep the lane honest
            if (raw.Provenance == GloveProvenance.Measured ||
                raw.Provenance == GloveProvenance.Preset)
                smoothed.Provenance = GloveProvenance.Estimated;
            return smoothed;
        }

        public void Reset()
        {
            Clear(0); Clear(1);
        }
    }

    public sealed class GloveCalibration
    {
        readonly float[][] _min =
        {
            new float[GloveFingers.Count],
            new float[GloveFingers.Count],
        };
        readonly float[][] _max =
        {
            new float[GloveFingers.Count],
            new float[GloveFingers.Count],
        };
        readonly bool[][] _seen =
        {
            new bool[GloveFingers.Count],
            new bool[GloveFingers.Count],
        };

        readonly CalibrationWindow[] windows = { new CalibrationWindow(), new CalibrationWindow() };
        readonly float[][] stableOpen = new float[2][];
        readonly bool[] ready = new bool[2];
        public bool IsCalibrated => ready[0] && ready[1];

        /// <summary>Folds one frame into the personal ROM envelope.</summary>
        public void Observe(GloveFrame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            if (!frame.Sane() || frame.Mirror) return;
            var h = frame.Hand == SeatedHandSide.Left ? 0 : 1;
            if (windows[h].Add(frame, out var mean))
            {
                if (Array.TrueForAll(mean, x => x < .35f)) stableOpen[h] = mean;
                else if (stableOpen[h] != null)
                {
                    ready[h] = true;
                    for (int i = 0; i < 5; i++) ready[h] &= mean[i] - stableOpen[h][i] >= .25f;
                }
            }
            for (var f = 0; f < GloveFingers.Count; f++)
            {
                var v = Mathf.Clamp01(frame.Bend[f]);
                if (!_seen[h][f])
                {
                    _min[h][f] = v;
                    _max[h][f] = v;
                    _seen[h][f] = true;
                }
                else if (v < _min[h][f]) _min[h][f] = v;
                else if (v > _max[h][f]) _max[h][f] = v;
            }
        }

        /// <summary>Maps a raw bend into the personal range. Before
        /// calibration (or a degenerate range) this is the identity.</summary>
        public float Normalize(SeatedHandSide hand, int finger, float bend)
        {
            var h = hand == SeatedHandSide.Left ? 0 : 1;
            if (!_seen[h][finger]) return Mathf.Clamp01(bend);
            var span = _max[h][finger] - _min[h][finger];
            if (span < 0.05f) return 0f; // no personal motion observed
            return Mathf.Clamp01((Mathf.Clamp01(bend) - _min[h][finger]) /
                                 span);
        }
    }

    public static class GloveToChannels
    {
        public const int ChannelCount = 20;

        /// <summary>Maps five bend values onto the frozen 20-channel
        /// virtual-hand contract. Bend 0..1 drives MCP 100%, PIP 85%,
        /// DIP 70% of the bend (a natural curl gradient); the spread
        /// channel opposes the bend (fingers splay as they open).
        /// Thumb gets CMC/MCP/IP from its bend and opposition 100%.</summary>
        public static float[] Map(GloveFrame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            var channels = new float[ChannelCount];
            // clamp each bend once at the boundary: the spread channel
            // (1-bend) would otherwise leave [0,1] on a raw 1.0000001
            var b = new float[GloveFingers.Count];
            for (var f = 0; f < GloveFingers.Count; f++)
                b[f] = Mathf.Clamp01(frame.Bend[f]);

            channels[0] = b[GloveFingers.Thumb]; // CMC.flexion
            channels[1] = b[GloveFingers.Thumb]; // MCP.flexion
            channels[2] = b[GloveFingers.Thumb]; // IP.flexion
            channels[3] = b[GloveFingers.Thumb]; // opposition
            MapFinger(channels, 4, b[GloveFingers.Index]);
            MapFinger(channels, 8, b[GloveFingers.Middle]);
            MapFinger(channels, 12, b[GloveFingers.Ring]);
            MapFinger(channels, 16, b[GloveFingers.Little]);
            return channels;
        }

        static void MapFinger(float[] channels, int baseIndex, float bend)
        {
            channels[baseIndex + 0] = bend;              // MCP
            channels[baseIndex + 1] = bend * 0.85f;      // PIP
            channels[baseIndex + 2] = bend * 0.70f;      // DIP
            channels[baseIndex + 3] = 1f - bend;         // spread
        }
    }
}
