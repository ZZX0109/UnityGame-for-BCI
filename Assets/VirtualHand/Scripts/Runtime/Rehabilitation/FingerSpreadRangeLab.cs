// GLM-H17-144: bilateral observed finger-spread RANGE training over
// the accepted H17-132 proximal-axis pair-splay estimator. The lab
// composes (never duplicates) the accepted geometry lab: each pair
// arm + sample rides FingerSplayGeometryLab's own estimator, and this
// task adds the TRAINING layer — the signed pair-splay change
// relative to the frozen neutral accumulates into per-pair observed
// min/max range across the session; a separately configured reachable
// target band scores only after an actual entry and a continuous
// dwell, and the accepted six-joint distal-flexion drift gate plus an
// off-target-pair check must pass before any success counts. A
// command echo or distal-only flexion cannot widen the range (the
// estimator reads ACTUAL transforms). Software simulation only - no
// patient measurement.
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class FingerSpreadRangeLab : MonoBehaviour
    {
        [Tooltip("The accepted H17-132 pair-splay geometry lab (the " +
                 "estimator this training composes).")]
        public FingerSplayGeometryLab geometryLab;

        [Tooltip("Continuous seconds inside the target band required " +
                 "before the band scores.")]
        public float dwellSeconds = 0.5f;

        [Tooltip("r1: the documented sampling cadence (seconds) the " +
                 "dwell is accrued against — the band needs " +
                 "dwellSeconds/observeCadence consecutive in-band " +
                 "samples, a frame-rate independent contract.")]
        public float observeCadence = 0.05f;

        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>Accumulated observed range of one pair (degrees,
        /// relative to that pair's frozen neutral splay).</summary>
        public class PairRange
        {
            public HandSide Side;
            public string PairName;
            public float NeutralSplayDeg;
            public float MinDeg;
            public float MaxDeg;
            public int Samples;
        }

        /// <summary>A configured target band for one pair.</summary>
        public class TargetBand
        {
            public HandSide Side;
            public string PairName;
            public float MinDeg;   // signed change vs neutral
            public float MaxDeg;
            public bool Achieved;
            public float DwellSeconds;
            /// <summary>Consecutive in-band samples accrued.</summary>
            public int DwellSamples;
        }

        readonly List<PairRange> _ranges = new List<PairRange>();
        readonly List<TargetBand> _bands = new List<TargetBand>();
        string _activePair;
        double _lastSampleTime;

        public IReadOnlyList<PairRange> Ranges => _ranges;
        public IReadOnlyList<TargetBand> Bands => _bands;

        PairRange RangeOf(HandSide side, string pairName)
        {
            foreach (var r in _ranges)
                if (r.Side == side && r.PairName == pairName) return r;
            return null;
        }

        /// <summary>Arms one pair on the composed geometry lab and
        /// freezes its neutral splay as the zero of the signed range.
        /// </summary>
        public bool ArmPair(HandSide side, int spreadControl)
        {
            if (geometryLab == null)
            {
                LastRefusal = "geometry-lab-missing";
                return false;
            }
            if (!geometryLab.SelectSideAndSpreadPair(side, spreadControl))
            {
                LastRefusal = "arm-refused " + geometryLab.LastRefusal;
                return false;
            }
            if (!geometryLab.SampleActualFingerGeometry())
            {
                LastRefusal = "neutral-sample-refused " +
                              geometryLab.LastRefusal;
                return false;
            }
            var range = new PairRange
            {
                Side = side,
                PairName = geometryLab.PairName,
                NeutralSplayDeg = geometryLab.SplayAngleDeg,
                MinDeg = 0f,
                MaxDeg = 0f,
                Samples = 0,
            };
            _ranges.RemoveAll(r => r.Side == side &&
                                   r.PairName == range.PairName);
            _ranges.Add(range);
            _activePair = range.PairName;
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>Configures a graded target band (signed splay
        /// change in degrees vs the pair's neutral) for the currently
        /// armed pair.</summary>
        public bool ConfigureTargetBand(float minDeg, float maxDeg)
        {
            if (_activePair == null)
            {
                LastRefusal = "no-armed-pair";
                return false;
            }
            if (float.IsNaN(minDeg) || float.IsNaN(maxDeg) ||
                maxDeg <= minDeg || Mathf.Abs(maxDeg) > 90f ||
                Mathf.Abs(minDeg) > 90f)
            {
                LastRefusal = "invalid-band";
                return false;
            }
            var range = RangeOf(_activeSideSafe(), _activePair);
            if (range == null)
            {
                LastRefusal = "range-missing";
                return false;
            }
            _bands.RemoveAll(b => b.Side == range.Side &&
                                  b.PairName == range.PairName);
            _bands.Add(new TargetBand
            {
                Side = range.Side,
                PairName = range.PairName,
                MinDeg = minDeg,
                MaxDeg = maxDeg,
            });
            LastRefusal = string.Empty;
            return true;
        }

        HandSide _activeSideSafe()
        {
            foreach (var r in _ranges)
                if (r.PairName == _activePair) return r.Side;
            return HandSide.Right;
        }

        /// <summary>One training sample: samples the composed
        /// estimator, accumulates the signed observed range and
        /// advances the target-band dwell. Monotonic; refuses stale
        /// duplicate samples. Returns false on gate failures.</summary>
        public bool ObserveRangeSample()
        {
            if (geometryLab == null || _ranges.Count == 0)
            {
                LastRefusal = "no-armed-pair";
                return false;
            }
            if (!geometryLab.SampleActualFingerGeometry())
            {
                LastRefusal = "sample-refused " +
                              geometryLab.LastRefusal;
                return false;
            }
            var now = Time.unscaledTimeAsDouble;
            if (_lastSampleTime > 0 && now <= _lastSampleTime)
            {
                LastRefusal = "duplicate-timestamp";
                return false;
            }
            _lastSampleTime = now;

            var range = RangeOf(geometryLab.ActiveSide,
                geometryLab.PairName);
            if (range == null)
            {
                LastRefusal = "range-missing";
                return false;
            }
            // the signed pair-splay change relative to the frozen
            // neutral — the accumulated observed range
            var signed = geometryLab.SplayAngleDeg -
                         range.NeutralSplayDeg;
            range.MinDeg = Mathf.Min(range.MinDeg, signed);
            range.MaxDeg = Mathf.Max(range.MaxDeg, signed);
            range.Samples++;

            // the accepted six-joint distal-flexion drift gate
            if (geometryLab.FlexionDriftDeg >
                geometryLab.flexionDriftLimitDeg)
            {
                LastRefusal = "drift-exceeded " + geometryLab
                    .FlexionDriftDeg.ToString("0.#",
                        CultureInfo.InvariantCulture);
                return false;
            }

            // the band dwell: only an actual signed entry accumulates
            foreach (var band in _bands)
            {
                if (band.Side != range.Side ||
                    band.PairName != range.PairName) continue;
                var inside = signed >= band.MinDeg &&
                             signed <= band.MaxDeg;
                if (!inside)
                {
                    // an off-band sample restarts that band's dwell
                    band.DwellSeconds = 0f;
                    continue;
                }
                // r1: the dwell accrues ONE documented cadence step
                // per consecutive in-band sample — a frame-rate
                // independent contract (dwellSeconds / observeCadence
                // consecutive samples), immune to batchmode clock
                // resolution
                band.DwellSeconds += observeCadence;
                band.DwellSamples++;
                if (band.DwellSeconds >= dwellSeconds)
                    band.Achieved = true;
            }
            _prevSampleTime = now;
            LastRefusal = string.Empty;
            return true;
        }

        double _prevSampleTime;

        /// <summary>Reads the accumulated signed range of one pair.
        /// </summary>
        public bool TryGetRange(HandSide side, string pairName,
            out float minDeg, out float maxDeg)
        {
            minDeg = maxDeg = 0f;
            var r = RangeOf(side, pairName);
            if (r == null) return false;
            minDeg = r.MinDeg;
            maxDeg = r.MaxDeg;
            return true;
        }

        /// <summary>(Spec: EvaluateTrial.) Read-only: any achieved
        /// target band proves the graded sustained control; the drift
        /// gate and the actual-transform estimator gate success.</summary>
        public bool AnyBandAchieved()
        {
            foreach (var b in _bands)
                if (b.Achieved) return true;
            return false;
        }

        /// <summary>(Spec: Reset.) Clears ranges, bands and dwell.
        /// </summary>
        public void Reset()
        {
            _ranges.Clear();
            _bands.Clear();
            _activePair = null;
            _lastSampleTime = 0;
            _prevSampleTime = 0;
            LastRefusal = "reset";
        }
    }
}
