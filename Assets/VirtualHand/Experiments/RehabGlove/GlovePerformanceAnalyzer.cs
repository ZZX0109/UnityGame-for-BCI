// Rehab glove module r5: motion-performance analysis (work-order
// algorithm 7, module 5). GlovePerformanceAnalyzer folds a session of
// frames into four descriptive metrics per hand — active ROM, mean
// speed, stability (inverse speed variability), and individuation
// (how independently the fingers move). Everything is computed from
// the frames it is fed: on the simulated source the output describes
// PRESET data, with a real glove it describes the player. Lane
// discipline: one analyzer session describes exactly one provenance
// lane — feeding frames of another lane throws, so a MEASURED session
// can never be silently mixed with a PRESET rehearsal. Descriptive
// software numbers only; no patient data, no clinical claim.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public struct GlovePerformanceMetrics
    {
        public int FrameCount, ValidPairs;
        public string Exclusion;
        public double DurationS;
        /// <summary>Per-finger observed bend range (max-min), 0..1.</summary>
        public float[] Rom;
        /// <summary>Per-finger time-weighted mean |dbend/dt|, bend/s.</summary>
        public float[] MeanSpeed;
        /// <summary>1 - coefficient of variation of speed per finger;
        /// 1 = metronome steady, 0 = erratic or undefined.</summary>
        public float[] Stability;
        /// <summary>0..1 hand summary: 1 = fingers move independently,
        /// 0 = all fingers as one (synergistic fist).</summary>
        public float Individuation;
        public GloveProvenance Provenance;
    }

    public sealed class GlovePerformanceAnalyzer
    {
        readonly SeatedHandSide _hand;
        readonly GloveProvenance _lane;
        readonly float[] _min = new float[GloveFingers.Count];
        readonly float[] _max = new float[GloveFingers.Count];
        readonly float[] _previousBend = new float[GloveFingers.Count];
        // speed accumulators (time-weighted): sum|speed|*dt, sum speed^2*dt
        readonly double[] _absSpeedDt = new double[GloveFingers.Count];
        readonly double[] _sqSpeedDt = new double[GloveFingers.Count];
        readonly double[] _sum = new double[GloveFingers.Count];
        readonly double[] _product = new double[GloveFingers.Count *
            GloveFingers.Count];
        static int P(int i, int j) =>
            i * GloveFingers.Count + j;
        readonly double[] _sqSum = new double[GloveFingers.Count];
        double _firstTimeS = double.NaN, _lastTimeS, _previousTimeS,
            _dtSum;
        int _frames;

        public GlovePerformanceAnalyzer(SeatedHandSide hand,
            GloveProvenance lane)
        {
            _hand = hand;
            _lane = lane;
        }

        public SeatedHandSide Hand => _hand;
        public GloveProvenance Lane => _lane;
        public int FrameCount => _frames;

        /// <summary>Folds one frame into the session. Frames must be
        /// sequential in time, for the session's hand and lane.</summary>
        public void Observe(GloveFrame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            if (frame.Hand != _hand)
                throw new ArgumentException(
                    $"analyzer is for {_hand}, got {frame.Hand}");
            if (frame.Provenance != _lane)
                throw new ArgumentException(
                    "lane mismatch: one session describes exactly one " +
                    "provenance lane");
            if (_frames > 0 && frame.TimeS < _lastTimeS)
                throw new ArgumentException(
                    "frames must be sequential in time");

            var bends = new float[GloveFingers.Count];
            for (var f = 0; f < GloveFingers.Count; f++)
                bends[f] = Mathf.Clamp01(frame.Bend[f]);

            if (_frames == 0)
            {
                for (var f = 0; f < GloveFingers.Count; f++)
                {
                    _min[f] = bends[f];
                    _max[f] = bends[f];
                    _previousBend[f] = bends[f];
                }
                _firstTimeS = frame.TimeS;
            }
            else
            {
                var dt = frame.TimeS - _previousTimeS;
                if (dt > 1e-6)
                {
                    for (var f = 0; f < GloveFingers.Count; f++)
                    {
                        var speed = Math.Abs(bends[f] - _previousBend[f]) /
                            dt;
                        _absSpeedDt[f] += speed * dt;
                        _sqSpeedDt[f] += speed * speed * dt;
                    }
                    _dtSum += dt;
                }
                for (var f = 0; f < GloveFingers.Count; f++)
                {
                    if (bends[f] < _min[f]) _min[f] = bends[f];
                    if (bends[f] > _max[f]) _max[f] = bends[f];
                    _previousBend[f] = bends[f];
                }
            }

            for (var i = 0; i < GloveFingers.Count; i++)
            {
                _sum[i] += bends[i];
                _sqSum[i] += bends[i] * bends[i];
                for (var j = 0; j < GloveFingers.Count; j++)
                    _product[P(i, j)] += bends[i] * bends[j];
            }
            _previousTimeS = frame.TimeS;
            _lastTimeS = frame.TimeS;
            _frames++;
        }

        public GlovePerformanceMetrics Build()
        {
            var metrics = new GlovePerformanceMetrics
            {
                FrameCount = _frames,
                DurationS = _frames == 0 ? 0 : _lastTimeS - _firstTimeS,
                Rom = new float[GloveFingers.Count],
                MeanSpeed = new float[GloveFingers.Count],
                Stability = new float[GloveFingers.Count],
                Individuation = 0f,
                Provenance = _lane,
            };
            if (_frames == 0) {metrics.Exclusion="暂无样本";return metrics;}

            for (var f = 0; f < GloveFingers.Count; f++)
            {
                metrics.Rom[f] = _max[f] - _min[f];
                if (_dtSum > 1e-9)
                {
                    var meanSpeed = _absSpeedDt[f] / _dtSum;
                    var meanSqSpeed = _sqSpeedDt[f] / _dtSum;
                    metrics.MeanSpeed[f] = (float)meanSpeed;
                    var speedVar = meanSqSpeed - meanSpeed * meanSpeed;
                    var cv = meanSpeed > 1e-9
                        ? Math.Sqrt(Math.Max(0.0, speedVar)) / meanSpeed
                        : 1.0;
                    metrics.Stability[f] =
                        Mathf.Clamp01(1f - (float)cv);
                }
            }
            metrics.Individuation = ComputeIndividuation(out metrics.ValidPairs);
            if(metrics.ValidPairs==0) metrics.Exclusion=Array.Exists(metrics.Rom,x=>x>.001f)?"缺少共同变化的指对":"静止";
            return metrics;
        }

        /// <summary>Mean over finger pairs of 1 - |correlation| of the
        /// bend traces; the synergistic fist (all fingers together)
        /// scores ~0, independently moving fingers score near 1.</summary>
        float ComputeIndividuation(out int pairs)
        {
            pairs=0;
            if (_frames < 2) return 0f;
            double sum = 0;

            for (var i = 0; i < GloveFingers.Count; i++)
            for (var j = i + 1; j < GloveFingers.Count; j++)
            {
                var cov = _product[P(i, j)] / _frames -
                          _sum[i] / _frames * (_sum[j] / _frames);
                var varI = _sqSum[i] / _frames -
                           (_sum[i] / _frames) * (_sum[i] / _frames);
                var varJ = _sqSum[j] / _frames -
                           (_sum[j] / _frames) * (_sum[j] / _frames);
                var denom = Math.Sqrt(Math.Max(0.0, varI * varJ));
                if(varI<1e-7 || varJ<1e-7) continue;
                {
                    var r = cov / denom;
                    sum += 1.0 - Math.Min(1.0, Math.Abs(r));
                }
                pairs++;
            }
            return pairs == 0 ? float.NaN : Mathf.Clamp01((float)(sum / pairs));
        }
    }
}
