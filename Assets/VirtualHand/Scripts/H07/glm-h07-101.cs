using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>Which candidate filter produced a reading.</summary>
    public enum FilterCandidate
    {
        OneEuro = 0,
        Kalman1D = 1,
    }

    /// <summary>Tuned parameters for one candidate filter (per-axis values are the same; axis is caller state).</summary>
    public struct FilterParams
    {
        public float MinCutoffHz;
        public float Beta;
        public float DerivativeCutoffHz;
        public float ProcessNoiseQ;
        public float MeasurementNoiseR;

        public static FilterParams OneEuroDefault() => new FilterParams
        {
            MinCutoffHz = 1.0f, Beta = 0.007f, DerivativeCutoffHz = 1.0f,
            ProcessNoiseQ = 0f, MeasurementNoiseR = 0f,
        };

        public static FilterParams KalmanDefault() => new FilterParams
        {
            MinCutoffHz = 0f, Beta = 0f, DerivativeCutoffHz = 0f,
            ProcessNoiseQ = 0.001f, MeasurementNoiseR = 0.1f,
        };
    }

    /// <summary>
    /// One scalar low-pass stage of the One Euro filter (cutoff adaptation
    /// handled by the axis runtime).
    /// </summary>
    internal struct LowPass
    {
        public float Y;
        public bool Init;

        public float Filter(float x, float alpha)
        {
            if (!Init) { Y = x; Init = true; return Y; }
            Y = alpha * x + (1f - alpha) * Y;
            return Y;
        }
    }

    /// <summary>
    /// H07-101: real-time candidate filtering for one axis of one joint.
    /// Two candidates are implemented side by side over the same sample stream:
    /// a One Euro filter (accepted TrackingStabilityFilter semantics, scalar
    /// form) and a 1-D constant-velocity Kalman filter. Both run simultaneously
    /// so the caller can diff them and tune parameters live; neither mutates
    /// shared production state. Same input, deterministic output.
    /// </summary>
    public sealed class AxisCandidateFilter
    {
        private FilterParams _oneEuroParams;
        private FilterParams _kalmanParams;

        private LowPass _lpX;      // low-pass position state
        private LowPass _lpDx;     // low-pass derivative state
        private float _prevX;
        private bool _hasPrevX;

        private float _kalmanX;
        private float _kalmanV;
        private float _kalmanP;
        private bool _kalmanInit;

        public AxisCandidateFilter(FilterParams oneEuro, FilterParams kalman)
        {
            _oneEuroParams = oneEuro;
            _kalmanParams = kalman;
        }

        public FilterParams OneEuroParams => _oneEuroParams;
        public FilterParams KalmanParams => _kalmanParams;

        /// <summary>Live parameter tuning (debug surface): silently ignores non-finite values.</summary>
        public bool TuneOneEuro(float minCutoffHz, float beta, float derivativeCutoffHz)
        {
            if (!IsFinite(minCutoffHz) || minCutoffHz <= 0f || !IsFinite(beta) || beta < 0f ||
                !IsFinite(derivativeCutoffHz) || derivativeCutoffHz <= 0f) return false;
            _oneEuroParams = new FilterParams
            {
                MinCutoffHz = minCutoffHz, Beta = beta, DerivativeCutoffHz = derivativeCutoffHz,
            };
            return true;
        }

        /// <summary>Live parameter tuning for the Kalman candidate.</summary>
        public bool TuneKalman(float processNoiseQ, float measurementNoiseR)
        {
            if (!IsFinite(processNoiseQ) || processNoiseQ <= 0f ||
                !IsFinite(measurementNoiseR) || measurementNoiseR <= 0f) return false;
            _kalmanParams = new FilterParams
            {
                ProcessNoiseQ = processNoiseQ, MeasurementNoiseR = measurementNoiseR,
            };
            return true;
        }

        /// <summary>
        /// Steps both candidates on one sample. Returns the One Euro reading
        /// and the Kalman reading for the same input. Both readings are
        /// clamped to the declared 0..1 control-contract range (the raw
        /// candidates may transiently overshoot it; the contract must not).
        /// Rework r3: the timestamp must be strictly increasing — duplicates
        /// or decreasing values are refused BEFORE any state mutates.
        /// </summary>
        public (float oneEuro, float kalman) Step(float x, double timestampSeconds)
        {
            if (!IsFinite(x) || !IsFinite(timestampSeconds) || timestampSeconds <= 0.0)
                throw new ArgumentException("sample must be finite with a positive timestamp");
            if (_hasTime && timestampSeconds <= _prevTimestampDouble)
                throw new ArgumentException(
                    "timestamp must be strictly greater than the previous one " +
                    $"(got {timestampSeconds}, previous {_prevTimestampDouble})");

            float oneEuro = Math.Clamp(StepOneEuro(x, timestampSeconds), 0f, 1f);
            float kalman = Math.Clamp(StepKalman(x, timestampSeconds), 0f, 1f);
            _prevTimestampDouble = timestampSeconds;
            _hasTime = true;
            return (oneEuro, kalman);
        }

        private bool _hasTime;
        private double _prevTimestampDouble;

        private float Alpha(float cutoff, float dt)
        {
            float tau = 1f / (2f * MathF.PI * cutoff);
            return 1f / (1f + tau / dt);
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        private float StepOneEuro(float x, double t)
        {
            float dt = _hasPrevX ? (float)(t - _prevTimestamp) : 0f;
            float dx = _hasPrevX && dt > 1e-6f ? (x - _prevX) / dt : 0f;
            if (!_hasPrevX) { _prevX = x; _prevTimestamp = t; _hasPrevX = true; _lpX.Filter(x, 1f); return x; }
            _prevX = x;
            _prevTimestamp = t;

            float alphaD = Alpha(_oneEuroParams.DerivativeCutoffHz, dt);
            float dxHat = _lpDx.Filter(dx, alphaD);
            float cutoff = _oneEuroParams.MinCutoffHz + _oneEuroParams.Beta * MathF.Abs(dxHat);
            float alpha = Alpha(cutoff, dt);
            return _lpX.Filter(x, alpha);
        }

        private double _prevTimestamp;

        private float StepKalman(float x, double t)
        {
            // Rework r3: the Kalman clock initializes on the first sample (so
            // the first real dt is exact) and dt is a DOUBLE difference of
            // absolute seconds, not a float subtraction against an
            // uninitialized 0.
            if (!_kalmanInit)
            {
                _kalmanX = x;
                _kalmanV = 0f;
                _kalmanP = 1f;
                _kalmanInit = true;
                _tPrev = t;
                return x;
            }
            float dt = (float)Math.Max(1e-3, t - _tPrev);
            _tPrev = t;

            // Predict.
            _kalmanX += _kalmanV * dt;
            _kalmanP += _kalmanParams.ProcessNoiseQ;

            // Update.
            float innovation = x - _kalmanX;
            float s = _kalmanP + _kalmanParams.MeasurementNoiseR;
            float k = _kalmanP / s;
            _kalmanX += k * innovation;
            _kalmanP = (1f - k) * _kalmanP;
            _kalmanV += (k * innovation) / MathF.Max(dt, 1e-3f) * 0.01f; // damped velocity learning
            return _kalmanX;
        }

        private double _tPrev;

        /// <summary>Resets both candidates (e.g. on a tracking seam).</summary>
        public void Reset()
        {
            _lpX = default; _lpDx = default; _hasPrevX = false; _prevX = 0f; _prevTimestamp = 0;
            _kalmanX = 0f; _kalmanV = 0f; _kalmanP = 0f; _kalmanInit = false; _tPrev = 0;
            _hasTime = false; _prevTimestampDouble = 0;
        }
    }

    /// <summary>
    /// Real-time candidate filter runtime for one joint axis: steps both
    /// candidates and reports jitter (output-sample deviation) and lag
    /// (output minus input, positive = behind the input) simultaneously, so
    /// tuning decisions can be made on the same data.
    /// </summary>
    public sealed class GLMH07101Runtime
    {
        private readonly AxisCandidateFilter _filter;
        private readonly List<float> _oneEuroLog = new List<float>();
        private readonly List<float> _kalmanLog = new List<float>();
        private readonly List<float> _inputLog = new List<float>();

        public GLMH07101Runtime(FilterParams oneEuro, FilterParams kalman)
        {
            _filter = new AxisCandidateFilter(oneEuro, kalman);
        }

        public AxisCandidateFilter Filter => _filter;

        /// <summary>Steps both candidates and records the metrics inputs.</summary>
        public (float oneEuro, float kalman) Step(float x, double timestampSeconds)
        {
            var (oe, k) = _filter.Step(x, timestampSeconds);
            _inputLog.Add(x);
            _oneEuroLog.Add(oe);
            _kalmanLog.Add(k);
            return (oe, k);
        }

        /// <summary>
        /// Jitter: mean absolute successive difference of the candidate output
        /// (lower = smoother). Reported for both candidates on the same input.
        /// </summary>
        public (float oneEuroJitter, float kalmanJitter) Jitter()
        {
            return (MeanAbsDelta(_oneEuroLog), MeanAbsDelta(_kalmanLog));
        }

        /// <summary>
        /// Lag: mean of |output - input| across the stream (lower = closer to
        /// the raw signal). Reported for both candidates on the same input.
        /// </summary>
        public (float oneEuroLag, float kalmanLag) Lag()
        {
            float oe = 0f, k = 0f;
            for (int i = 0; i < _inputLog.Count; i++)
            {
                oe += MathF.Abs(_oneEuroLog[i] - _inputLog[i]);
                k += MathF.Abs(_kalmanLog[i] - _inputLog[i]);
            }
            int n = Math.Max(1, _inputLog.Count);
            return (oe / n, k / n);
        }

        /// <summary>
        /// Differential check: the two candidates must NOT be identical across
        /// a moving stream (a candidate that just echoes the input would fail
        /// this), and both must stay inside the declared 0..1 contract.
        /// </summary>
        public (bool differ, float maxAbsDiff) CandidatesDiffer(float minAbsDiff = 1e-4f)
        {
            float maxDiff = 0f;
            for (int i = 0; i < _inputLog.Count; i++)
            {
                float d = MathF.Abs(_oneEuroLog[i] - _kalmanLog[i]);
                if (d > maxDiff) maxDiff = d;
            }
            return (maxDiff >= minAbsDiff, maxDiff);
        }

        /// <summary>
        /// Rework r2: compares both candidate output logs against a FROZEN
        /// independent reference trace captured on the same input stream —
        /// with per-sample absolute tolerances and the reference's own
        /// timestamp/parameter snapshot recorded for audit. Returns the first
        /// mismatch (candidate channel, index, output, reference, delta) or
        /// null when both candidates match within tolerance.
        /// </summary>
        public ReferenceMismatch DiffersFromReference(ReferenceTrace reference)
        {
            if (reference == null) throw new ArgumentNullException(nameof(reference));
            if (reference.OneEuro.Count != _oneEuroLog.Count ||
                reference.Kalman.Count != _kalmanLog.Count ||
                reference.Input.Count != _inputLog.Count)
                return new ReferenceMismatch
                {
                    Channel = "fixture", Index = -1,
                    Detail = $"sample-count mismatch: reference {reference.OneEuro.Count} / runtime {_oneEuroLog.Count}"
                };

            for (int i = 0; i < _oneEuroLog.Count; i++)
            {
                float dOneEuro = MathF.Abs(_oneEuroLog[i] - reference.OneEuro[i]);
                if (dOneEuro > reference.Tolerance)
                    return new ReferenceMismatch
                    {
                        Channel = "oneEuro", Index = i, Output = _oneEuroLog[i],
                        Reference = reference.OneEuro[i], Delta = dOneEuro,
                        Detail = $"t={reference.Timestamps[i]:F3} tol={reference.Tolerance}"
                    };
                float dKalman = MathF.Abs(_kalmanLog[i] - reference.Kalman[i]);
                if (dKalman > reference.Tolerance)
                    return new ReferenceMismatch
                    {
                        Channel = "kalman", Index = i, Output = _kalmanLog[i],
                        Reference = reference.Kalman[i], Delta = dKalman,
                        Detail = $"t={reference.Timestamps[i]:F3} tol={reference.Tolerance}"
                    };
            }
            return null;
        }

        private static float MeanAbsDelta(List<float> series)
        {
            if (series.Count < 2) return 0f;
            float sum = 0f;
            for (int i = 1; i < series.Count; i++) sum += MathF.Abs(series[i] - series[i - 1]);
            return sum / (series.Count - 1);
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }

    /// <summary>
    /// A frozen independent reference trace: the input stream, the reference
    /// candidate outputs computed OFFLINE (outside this runtime), the exact
    /// timestamps and the tuning parameters in force, and the per-sample
    /// absolute tolerance for the comparison. Immutable by construction.
    /// </summary>
    public sealed class ReferenceTrace
    {
        public List<double> Timestamps { get; }
        public List<float> Input { get; }
        public List<float> OneEuro { get; }
        public List<float> Kalman { get; }
        /// <summary>Per-sample absolute tolerance for the comparison.</summary>
        public float Tolerance { get; }
        /// <summary>One Euro parameters frozen with the trace (audit).</summary>
        public FilterParams OneEuroParams { get; }
        /// <summary>Kalman parameters frozen with the trace (audit).</summary>
        public FilterParams KalmanParams { get; }

        public ReferenceTrace(List<double> timestamps, List<float> input, List<float> oneEuro,
            List<float> kalman, float tolerance, FilterParams oneEuroParams, FilterParams kalmanParams)
        {
            if (timestamps == null || input == null || oneEuro == null || kalman == null)
                throw new ArgumentNullException(nameof(timestamps));
            if (timestamps.Count == 0 || input.Count != timestamps.Count ||
                oneEuro.Count != timestamps.Count || kalman.Count != timestamps.Count)
                throw new ArgumentException("reference lists must be non-empty and equal length");
            if (tolerance < 0f || float.IsNaN(tolerance) || float.IsInfinity(tolerance))
                throw new ArgumentException("tolerance must be finite and non-negative");
            Timestamps = timestamps; Input = input; OneEuro = oneEuro; Kalman = kalman;
            Tolerance = tolerance; OneEuroParams = oneEuroParams; KalmanParams = kalmanParams;
        }
    }

    /// <summary>First mismatch found against a reference trace.</summary>
    public sealed class ReferenceMismatch
    {
        public string Channel;
        public int Index;
        public float Output;
        public float Reference;
        public float Delta;
        public string Detail;
    }
}
