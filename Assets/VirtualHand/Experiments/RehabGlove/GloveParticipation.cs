// Rehab glove module r6: active-participation analysis (work-order
// algorithm 8/8, module 5). GloveParticipationAnalyzer splits a
// session's motion work into the part the player produced while the
// device was NOT assisting (active) and the part produced under device
// assistance (assisted). The participation index is the active share
// of all observed bend change:
//
//   participation = activeWork / (activeWork + assistedWork)
//
// Work is |dbend| summed over fingers per tick, weighted by the tick
// duration, so a sparse logger cannot dilute the index. Each tick
// carries its own assist flag from the caller (the runtime knows which
// lane drove the hand; a real device-assist adapter would assert it).
// An optional EMG activation proxy (0..1, seam for the P2 BCI module)
// is accumulated as descriptive co-statistics but is NOT mixed into
// the index — no fusion claims before the fusion algorithm exists.
// Descriptive software numbers only; no patient data, no clinical
// claim, no therapy effect.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public struct GloveParticipationMetrics
    {
        public int TickCount;
        public double DurationS;
        /// <summary>Sum over fingers of |dbend| while unassisted,
        /// time-weighted (bend-seconds).</summary>
        public double ActiveWork;
        /// <summary>Same under device assistance.</summary>
        public double AssistedWork;
        /// <summary>ActiveWork / (ActiveWork + AssistedWork), 0..1.
        /// 0 when no work was observed at all.</summary>
        public float ParticipationIndex;
        /// <summary>Share of observed session time the device assisted.</summary>
        public float AssistTimeRatio;
        /// <summary>Descriptive EMG co-statistic; -1 when no EMG input
        /// was provided (the P2 seam is not wired yet).</summary>
        public double MeanEmgActivation;
        public int EmgSampleCount;
    }

    public sealed class GloveParticipationAnalyzer
    {
        readonly SeatedHandSide _hand;
        double _activeWork, _assistedWork, _assistTimeS;
        double _previousTimeS = double.NaN, _firstTimeS = double.NaN;
        double _emgSum;
        float[] _previousBend;
        int _ticks, _emgSamples;

        public GloveParticipationAnalyzer(SeatedHandSide hand)
        {
            _hand = hand;
        }

        public SeatedHandSide Hand => _hand;
        public int TickCount => _ticks;

        /// <summary>Folds one motion tick. The frame is the five-finger
        /// snapshot (any lane — the analyzer measures motion, not
        /// provenance), assisted flags who drove that tick.</summary>
        public void Observe(GloveFrame frame, bool assisted,
            double emgActivation = -1.0)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            if (frame.Hand != _hand)
                throw new ArgumentException(
                    $"analyzer is for {_hand}, got {frame.Hand}");
            if (emgActivation > 1.0)
                throw new ArgumentException(
                    "EMG activation proxy must be within 0..1 (or <0 " +
                    "for absent)");

            var bends = new float[GloveFingers.Count];
            for (var f = 0; f < GloveFingers.Count; f++)
                bends[f] = Mathf.Clamp01(frame.Bend[f]);

            if (_previousBend == null)
            {
                // first tick: initialize; no dt yet, so no work — but
                // the EMG proxy is a valid observation already
                _previousBend = bends;
                _previousTimeS = frame.TimeS;
                _firstTimeS = frame.TimeS;
                _ticks = 1;
            }
            else
            {
                var dt = frame.TimeS - _previousTimeS;
                if (dt < 0)
                    throw new ArgumentException(
                        "ticks must be sequential in time");

                double work = 0;
                for (var f = 0; f < GloveFingers.Count; f++)
                    work += Math.Abs(bends[f] - _previousBend[f]);
                if (assisted)
                {
                    _assistedWork += work * dt;
                    _assistTimeS += dt;
                }
                else
                {
                    _activeWork += work * dt;
                }
                _previousBend = bends;
                _previousTimeS = frame.TimeS;
                _ticks++;
            }

            if (emgActivation >= 0.0)
            {
                _emgSum += emgActivation;
                _emgSamples++;
            }
        }

        public GloveParticipationMetrics Build()
        {
            var duration = _ticks == 0 ? 0.0
                : _previousTimeS - _firstTimeS;
            var metrics = new GloveParticipationMetrics
            {
                TickCount = _ticks,
                DurationS = duration,
                ActiveWork = _activeWork,
                AssistedWork = _assistedWork,
                AssistTimeRatio = duration > 1e-9
                    ? Mathf.Clamp01((float)(_assistTimeS / duration))
                    : 0f,
                MeanEmgActivation = _emgSamples > 0
                    ? _emgSum / _emgSamples
                    : -1.0,
                EmgSampleCount = _emgSamples,
            };
            var total = _activeWork + _assistedWork;
            metrics.ParticipationIndex = total > 1e-9
                ? Mathf.Clamp01((float)(_activeWork / total))
                : 0f;
            return metrics;
        }
    }
}
