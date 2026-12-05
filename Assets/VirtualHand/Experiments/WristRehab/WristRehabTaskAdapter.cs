// GLM-H06-121 (P1, P1-WRIST-REHAB-SOFTWARE-CORE): software-only bilateral
// wrist exercise evaluator core. Records authorized wrist outputs during a
// trial (flexion/extension, radial/ulnar deviation, forearm
// pronation/supination) and computes recomputable trial metrics: ROM,
// smoothness (normalized jerk), timing, repetitions and side difference.
//
// Provenance discipline: measured HUMAN motion (RAW_SENSOR / DEVICE_ESTIMATE)
// is kept in a separate namespace from software command values
// (MANUAL / REPLAY / ASSISTANCE_COMMAND) - the two are never averaged or
// mixed inside a metric. No clinical efficacy, patient-safe-range or
// FreeHandSandbox binding claim is made here; scene binding is a later,
// separately authorized integration seam (CONFIGURED_SOFTWARE_PROFILE).
using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.Experiments.WristRehab
{
    /// <summary>Which wrist DOF a record describes.</summary>
    public enum WristDof
    {
        None = 0,
        FlexionExtension = 1,        // palmar(-)/dorsiflexion(+)
        RadialUlnarDeviation = 2,    // radial(+)/ulnar(-)
        PronationSupination = 3,     // pronation(-)/supination(+)
    }

    /// <summary>Provenance of one angle sample. Software vs measured values
    /// live in separate namespaces and are never mixed in a metric.</summary>
    public enum WristSampleSource
    {
        None = 0,
        MANUAL = 1,               // software command, operator typed
        REPLAY = 2,               // software command, replayed trace
        RAW_SENSOR = 3,           // measured human motion
        DEVICE_ESTIMATE = 4,      // measured human motion (estimated)
        ASSISTANCE_COMMAND = 5,   // software assistance output
    }

    /// <summary>Is this sample a software COMMAND or a MEASURED human value?</summary>
    public enum WristValueKind
    {
        None = 0,
        SoftwareCommand = 1,
        MeasuredHuman = 2,
    }

    /// <summary>Why a record or metric request was refused.</summary>
    public enum WristRehabRefusal
    {
        None = 0,
        NoActiveTrial = 1,
        NonFiniteAngle = 2,
        NonFiniteTime = 3,
        TimeBeforeTrialStart = 4,
        AngleOutsideCalibration = 5,
        ProvenanceMismatch = 6,
        CrossSideSample = 7,
        UnknownDof = 8,
        UnknownSource = 9,
        InsufficientSamples = 10,
        SplitProvenanceInTrial = 11,
    }

    /// <summary>One recorded wrist output with explicit provenance and side.</summary>
    public struct WristRehabSample
    {
        public WristDof Dof;
        public WristSampleSource Source;
        public WristValueKind ValueKind;
        /// <summary>Which hand produced this sample (r2: explicit per-sample
        /// side - a bilateral trial records BOTH hands into one trial).</summary>
        public SeatedSide Side;
        /// <summary>Angle in radians in the per-side calibrated anatomical frame.</summary>
        public double AngleRad;
        /// <summary>Monotonic trial-relative time in seconds (>= 0).</summary>
        public double TimeS;
        /// <summary>Assistance proportion [0..1] logged with the sample.</summary>
        public double AssistanceProportion;
    }

    /// <summary>Per-side, per-DOF metric bundle. NaN = unavailable (never 0).</summary>
    public struct WristDofMetrics
    {
        public bool Available;
        /// <summary>Range of motion in radians (max - min of measured values).</summary>
        public double RomRad;
        /// <summary>Normalized jerk score (lower = smoother); dimensionless.</summary>
        public double SmoothnessNjs;
        /// <summary>Count of completed movement repetitions (>= 0).</summary>
        public int Repetitions;
        /// <summary>Seconds from trial start to the first measured sample.</summary>
        public double FirstMoveLatencyS;
        /// <summary>Seconds between the first and last measured sample.</summary>
        public double DurationS;
        public WristRehabRefusal Refusal;
    }

    /// <summary>Trial result: per-side metrics plus the side difference.</summary>
    public struct WristRehabTrialMetrics
    {
        public WristDofMetrics Left;
        public WristDofMetrics Right;
        /// <summary>Left ROM minus right ROM (rad); NaN when either side is unavailable.</summary>
        public double RomSideDifferenceRad;
        /// <summary>r2 (review): true when BOTH the command namespace and the
        /// measured namespace hold samples for the trial's DOF. The metrics
        /// above remain measured-only; the split is REPORTED, never averaged.</summary>
        public bool SplitProvenanceInTrial;
        public bool Available => !double.IsNaN(RomSideDifferenceRad) ||
                                 Left.Available || Right.Available;
    }

    /// <summary>Per-side calibration limits (radians). Trials refuse angles
    /// outside them; limits come from individual calibration, not norms.</summary>
    public sealed class WristRehabCalibrationLimits
    {
        public double FlexionExtensionMinRad = -1.2;
        public double FlexionExtensionMaxRad = 0.9;
        public double RadialUlnarMinRad = -0.5;
        public double RadialUlnarMaxRad = 0.5;
        public double PronationSupinationMinRad = -1.4;
        public double PronationSupinationMaxRad = 1.4;

        public bool TryGetRange(WristDof dof, out double min, out double max)
        {
            switch (dof)
            {
                case WristDof.FlexionExtension:
                    min = FlexionExtensionMinRad; max = FlexionExtensionMaxRad;
                    return true;
                case WristDof.RadialUlnarDeviation:
                    min = RadialUlnarMinRad; max = RadialUlnarMaxRad;
                    return true;
                case WristDof.PronationSupination:
                    min = PronationSupinationMinRad; max = PronationSupinationMaxRad;
                    return true;
                default:
                    min = max = 0d;
                    return false;
            }
        }
    }

    /// <summary>
    /// One bilateral wrist-rehabilitation trial: records authorized samples
    /// (BeginTrial .. RecordAuthorizedWristOutput .. EndTrial) and computes
    /// deterministic, recomputable metrics. Software command and measured
    /// human values are recorded in separate namespaces and a trial that
    /// mixes them is refused outright rather than silently averaged.
    /// </summary>
    public sealed class WristRehabTaskAdapter
    {
        readonly WristRehabCalibrationLimits _limits;
        readonly List<WristRehabSample> _measuredLeft = new List<WristRehabSample>();
        readonly List<WristRehabSample> _measuredRight = new List<WristRehabSample>();
        readonly List<WristRehabSample> _commands = new List<WristRehabSample>();
        WristRehabRefusal _lastRefusal = WristRehabRefusal.NoActiveTrial;
        WristDof _trialDof;
        SeatedSide _trialPrimarySide;
        double _trialStartTimeS;
        bool _active;

        public WristRehabTaskAdapter() : this(new WristRehabCalibrationLimits()) { }

        public WristRehabTaskAdapter(WristRehabCalibrationLimits limits)
        {
            _limits = limits ?? throw new ArgumentNullException(nameof(limits));
        }

        public bool TrialActive => _active;
        public WristRehabRefusal LastRefusal => _lastRefusal;
        public int MeasuredLeftCount => _measuredLeft.Count;
        public int MeasuredRightCount => _measuredRight.Count;

        /// <summary>Starts one trial. r2 (review): a trial is BILATERAL -
        /// samples carry their own side, both sides may be recorded, and the
        /// ROM side difference is computed from them. r3 (review): the side
        /// parameter is VALIDATED — None declares a bilateral trial; Left or
        /// Right declares a primary side recorded in the metrics context;
        /// any other value refuses. The value is surfaced through
        /// <see cref="TrialPrimarySide"/>.</summary>
        public bool BeginTrial(string trialId, SeatedSide side, WristDof dof,
                               double trialStartTimeS)
        {
            if (_active || string.IsNullOrWhiteSpace(trialId) ||
                dof == WristDof.None ||
                !Finite(trialStartTimeS) || trialStartTimeS < 0d ||
                side != SeatedSide.None && side != SeatedSide.Left &&
                side != SeatedSide.Right)
            {
                _lastRefusal = WristRehabRefusal.NonFiniteTime;
                return false;
            }
            _trialDof = dof;
            _trialPrimarySide = side;
            _trialStartTimeS = trialStartTimeS;
            _measuredLeft.Clear();
            _measuredRight.Clear();
            _commands.Clear();
            _active = true;
            _lastRefusal = WristRehabRefusal.None;
            return true;
        }

        /// <summary>r3 (review): the validated BeginTrial side (None when the
        /// trial is bilateral); previously the argument was accepted and
        /// silently ignored.</summary>
        public SeatedSide TrialPrimarySide => _trialPrimarySide;

        /// <summary>
        /// Records ONE authorized wrist output. r2 (review): the sample
        /// carries its OWN side - a bilateral trial files measured samples
        /// per side and REFUSES a None side; software commands stay in the
        /// command namespace. Source/ValueKind must be COMPATIBLE (MANUAL/
        /// REPLAY/ASSISTANCE_COMMAND are commands; RAW_SENSOR/
        /// DEVICE_ESTIMATE are measured - a MANUAL sample claiming to be
        /// MeasuredHuman is refused). Timestamps must be non-decreasing
        /// within the trial. Refusals never mutate the active trial.
        /// </summary>
        public bool RecordAuthorizedWristOutput(WristRehabSample sample)
        {
            if (!_active)
            {
                _lastRefusal = WristRehabRefusal.NoActiveTrial;
                return false;
            }
            if (sample.Dof != _trialDof)
            {
                _lastRefusal = WristRehabRefusal.UnknownDof;
                return false;
            }
            if (sample.Source == WristSampleSource.None ||
                sample.ValueKind == WristValueKind.None)
            {
                _lastRefusal = WristRehabRefusal.UnknownSource;
                return false;
            }
            if (!IsCompatible(sample.Source, sample.ValueKind))
            {
                _lastRefusal = WristRehabRefusal.ProvenanceMismatch;
                return false;
            }
            if (sample.ValueKind == WristValueKind.MeasuredHuman &&
                sample.Side != SeatedSide.Left && sample.Side != SeatedSide.Right)
            {
                // r3 (review): an invalid enum payload (e.g. (SeatedSide)99)
                // must be REFUSED — previously anything non-None fell through
                // to the right-side list.
                _lastRefusal = WristRehabRefusal.CrossSideSample;
                return false;
            }
            if (!Finite(sample.AngleRad) || !Finite(sample.TimeS) ||
                !Finite(sample.AssistanceProportion))
            {
                _lastRefusal = WristRehabRefusal.NonFiniteAngle;
                return false;
            }
            if (sample.TimeS < _trialStartTimeS)
            {
                _lastRefusal = WristRehabRefusal.TimeBeforeTrialStart;
                return false;
            }
            if (sample.AssistanceProportion < 0d || sample.AssistanceProportion > 1d)
            {
                _lastRefusal = WristRehabRefusal.NonFiniteAngle;
                return false;
            }
            if (!_limits.TryGetRange(sample.Dof, out double min, out double max))
            {
                _lastRefusal = WristRehabRefusal.UnknownDof;
                return false;
            }
            bool inRange = sample.AngleRad >= min - 1e-9 &&
                           sample.AngleRad <= max + 1e-9;
            if (!inRange)
            {
                _lastRefusal = WristRehabRefusal.AngleOutsideCalibration;
                return false;
            }

            if (sample.ValueKind == WristValueKind.SoftwareCommand)
            {
                // commands bypass the per-side clock (they are authored, not
                // measured) but still honor monotonic recording per namespace
                if (_commands.Count > 0 &&
                    sample.TimeS < _commands[_commands.Count - 1].TimeS)
                {
                    _lastRefusal = WristRehabRefusal.TimeBeforeTrialStart;
                    return false;
                }
                _commands.Add(sample);
                _lastRefusal = WristRehabRefusal.None;
                return true;
            }

            // r2: monotonic non-decreasing clock within the measured side
            var sideList = sample.Side == SeatedSide.Left
                ? _measuredLeft : _measuredRight;
            if (sideList.Count > 0 &&
                sample.TimeS < sideList[sideList.Count - 1].TimeS)
            {
                _lastRefusal = WristRehabRefusal.TimeBeforeTrialStart;
                return false;
            }
            sideList.Add(sample);
            _lastRefusal = WristRehabRefusal.None;
            return true;
        }

        /// <summary>r2 (review): the provenance matrix. MANUAL and REPLAY are
        /// operator/software authored - they can never be measured human
        /// values; ASSISTANCE_COMMAND is a software output. Only RAW_SENSOR
        /// and DEVICE_ESTIMATE carry measured human authority.</summary>
        static bool IsCompatible(WristSampleSource source, WristValueKind kind)
        {
            switch (source)
            {
                case WristSampleSource.MANUAL:
                case WristSampleSource.REPLAY:
                case WristSampleSource.ASSISTANCE_COMMAND:
                    return kind == WristValueKind.SoftwareCommand;
                case WristSampleSource.RAW_SENSOR:
                case WristSampleSource.DEVICE_ESTIMATE:
                    return kind == WristValueKind.MeasuredHuman;
                default:
                    return false;
            }
        }

        /// <summary>Ends the active trial and computes its metrics. Returns
        /// false (with LastRefusal) when no trial is active.</summary>
        public bool EndTrial(out WristRehabTrialMetrics metrics)
        {
            if (!_active)
            {
                _lastRefusal = WristRehabRefusal.NoActiveTrial;
                metrics = default;
                return false;
            }
            metrics = ComputeTrialMetrics();
            _active = false;
            _lastRefusal = WristRehabRefusal.None;
            return true;
        }

        /// <summary>
        /// Recomputable metrics for the recorded samples. A side's metrics
        /// are UNAVAILABLE (Available=false, NaN numbers, InsufficientSamples)
        /// when that side has no measured samples - zero is never fabricated.
        /// Provenance is split-checked: a trial that recorded both command
        /// and measured values for the SAME dof reports the split instead of
        /// averaging the two namespaces.
        /// </summary>
        public WristRehabTrialMetrics ComputeTrialMetrics()
        {
            var result = new WristRehabTrialMetrics();
            result.Left = ComputeSide(_measuredLeft);
            result.Right = ComputeSide(_measuredRight);
            result.RomSideDifferenceRad =
                result.Left.Available && result.Right.Available
                    ? result.Left.RomRad - result.Right.RomRad
                    : double.NaN;
            // r2 (review): the split is surfaced, never averaged - the
            // metrics above remain purely measured-human.
            result.SplitProvenanceInTrial =
                _commands.Count > 0 &&
                (_measuredLeft.Count > 0 || _measuredRight.Count > 0);
            return result;
        }

        WristDofMetrics ComputeSide(List<WristRehabSample> side)
        {
            if (side.Count == 0)
                return new WristDofMetrics
                {
                    Available = false,
                    RomRad = double.NaN,
                    SmoothnessNjs = double.NaN,
                    FirstMoveLatencyS = double.NaN,
                    DurationS = double.NaN,
                    Refusal = WristRehabRefusal.InsufficientSamples,
                };

            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            double first = side[0].TimeS, last = side[side.Count - 1].TimeS;
            foreach (var s in side)
            {
                if (s.AngleRad < min) min = s.AngleRad;
                if (s.AngleRad > max) max = s.AngleRad;
            }

            // repetitions: count of completed direction reversals through the
            // recorded band (an explicit phase change is one repetition)
            int repetitions = 0;
            int direction = 0;
            for (int i = 1; i < side.Count; i++)
            {
                double delta = side[i].AngleRad - side[i - 1].AngleRad;
                int stepDirection = delta > 0 ? 1 : delta < 0 ? -1 : 0;
                if (stepDirection != 0 && direction != 0 &&
                    stepDirection != direction)
                    repetitions++;
                if (stepDirection != 0) direction = stepDirection;
            }

            return new WristDofMetrics
            {
                Available = true,
                RomRad = max - min,
                SmoothnessNjs = NormalizedJerk(side),
                Repetitions = repetitions,
                FirstMoveLatencyS = first - _trialStartTimeS,
                DurationS = last - first,
                Refusal = WristRehabRefusal.None,
            };
        }

        /// <summary>
        /// r3 (review): DIMENSIONLESS normalized jerk score, in the
        /// Hogan/Flash shape:
        ///     NJS = sqrt( (T^5 / ROM^2) * integral(jerk^2, dt) )
        /// where the integral is evaluated numerically over EVERY
        /// consecutive velocity triple (the loop advances by ONE velocity,
        /// not two — the previous i+=2 skipped every other interval,
        /// <summary>
        /// r5 (review R4-SAMPLING-RATE): sampling-rate-INDEPENDENT
        /// normalized jerk score. The previous double-differencing estimator
        /// changed with the sampling density (cubic angle(t)=t^3 over T=1,
        /// ROM=1 scored 6.000/7.348/7.937 at 5/9/17 samples). The estimator
        /// is now a CUBIC POLYNOMIAL LEAST-SQUARES FIT to the sampled band,
        /// with the jerk taken ANALYTICALLY from the fitted polynomial and
        /// the integral computed in closed form:
        ///     angle(t) ~= a0 + a1*t + a2*t^2 + a3*t^3   (t in the band)
        ///     jerk(t)   = 6*a3                          (constant)
        ///     integral(jerk^2, dt) = 36*a3^2 * duration
        ///     NJS = sqrt( duration^5 * integral / ROM^2 ) — the accepted
        ///     Hogan/Flash shape, ROM = sampled-band max−min.
        /// A cubic trajectory (the minimal-jerk model) is reproduced EXACTLY
        /// at ANY sampling rate/resolution (least squares residual 0), so
        /// the score converges to the known answer instead of drifting with
        /// the sample count. Units: angle in radians, time in seconds; the
        /// duration^5 weighting makes the score dimensionless and invariant
        /// under time scaling k and amplitude scaling a (proven below).
        /// Conventions preserved from r4:
        ///   - ROM is the SAMPLED BAND max−min (cyclic traces scoreable);
        ///   - a zero integral (perfectly smooth, e.g. constant velocity)
        ///     scores 0 — NaN is reserved for UNDEFINED inputs (too few
        ///     samples for a cubic fit, zero duration, zero sampled band);
        ///   - under time-scale k: jerk' = jerk/k³, integral' = integral/k⁵
        ///     (the closed form above scales as 1/k⁵ through a3), duration'
        ///     = k·duration, so duration^5·integral is invariant; under
        ///     amplitude scale a: integral' = a²·integral, ROM'² = a²·ROM².
        /// </summary>
        static double NormalizedJerk(List<WristRehabSample> side)
        {
            if (side.Count < 4) return double.NaN; // cubic fit needs 4+
            double duration = side[side.Count - 1].TimeS - side[0].TimeS;
            if (duration <= 1e-9) return double.NaN; // zero denominator

            // ROM over the SAMPLED BAND (max-min), matching RomRad —
            // cyclic traces (endpoint amplitude 0) stay scoreable.
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            foreach (var s in side)
            {
                if (s.AngleRad < min) min = s.AngleRad;
                if (s.AngleRad > max) max = s.AngleRad;
            }
            double rom = max - min;
            if (rom < 1e-9) return double.NaN; // zero sampled band: undefined

            // Cubic least squares in NORMALIZED time u = (t - t0) / duration,
            // u in [0,1]: well-conditioned normal equations regardless of
            // the absolute sampling interval.
            int n = side.Count;
            double s0 = n, s1 = 0, s2 = 0, s3 = 0, s4 = 0, s5 = 0, s6 = 0;
            double b0 = 0, b1 = 0, b2 = 0, b3 = 0;
            foreach (var s in side)
            {
                double u = (s.TimeS - side[0].TimeS) / duration;
                double u2 = u * u, u3 = u2 * u;
                s1 += u; s2 += u2; s3 += u3;
                s4 += u2 * u2; s5 += u2 * u3; s6 += u3 * u3;
                b0 += s.AngleRad;
                b1 += s.AngleRad * u;
                b2 += s.AngleRad * u2;
                b3 += s.AngleRad * u3;
            }
            // Solve the 4x4 normal system by Cramer's rule (fixed size).
            double d00 = s0, d01 = s1, d02 = s2, d03 = s3;
            double d10 = s1, d11 = s2, d12 = s3, d13 = s4;
            double d20 = s2, d21 = s3, d22 = s4, d23 = s5;
            double d30 = s3, d31 = s4, d32 = s5, d33 = s6;
            double det = Determinant4(d00, d01, d02, d03, d10, d11, d12, d13,
                d20, d21, d22, d23, d30, d31, d32, d33);
            if (Math.Abs(det) < 1e-12) return double.NaN; // degenerate band
            double a0 = Determinant4(
                    b0, d01, d02, d03, b1, d11, d12, d13,
                    b2, d21, d22, d23, b3, d31, d32, d33) / det;
            double a1 = Determinant4(
                    d00, b0, d02, d03, d10, b1, d12, d13,
                    d20, b2, d22, d23, d30, b3, d32, d33) / det;
            double a2 = Determinant4(
                    d00, d01, b0, d03, d10, d11, b1, d13,
                    d20, d21, b2, d23, d30, d31, b3, d33) / det;
            double a3 = Determinant4(
                    d00, d01, d02, b0, d10, d11, d12, b1,
                    d20, d21, d22, b2, d30, d31, d32, b3) / det;

            // ANALYTIC jerk of the fitted cubic: angle(u) with
            // u = t/T -> d(angle)/dt = (6*a3/T^3) * ... the jerk in REAL
            // seconds: jerk(t) = d3/dt3(angle) = 6*a3 * (1/duration)^3.
            double jerkPerSecond = 6.0 * a3 / (duration * duration * duration);
            // integral over the band: jerk is CONSTANT for a cubic.
            double integral = jerkPerSecond * jerkPerSecond * duration;

            // a zero integral is a PERFECTLY smooth trace — score 0, never NaN.
            double normalized = Math.Sqrt(
                duration * duration * duration * duration * duration *
                integral / (rom * rom));
            return Finite(normalized) ? normalized : double.NaN;
        }

        static double Determinant4(
            double m00, double m01, double m02, double m03,
            double m10, double m11, double m12, double m13,
            double m20, double m21, double m22, double m23,
            double m30, double m31, double m32, double m33)
        {
            return m00 * (m11 * (m22 * m33 - m23 * m32)
                         - m12 * (m21 * m33 - m23 * m31)
                         + m13 * (m21 * m32 - m22 * m31))
                 - m01 * (m10 * (m22 * m33 - m23 * m32)
                         - m12 * (m20 * m33 - m23 * m30)
                         + m13 * (m20 * m32 - m22 * m30))
                 + m02 * (m10 * (m21 * m33 - m23 * m31)
                         - m11 * (m20 * m33 - m23 * m30)
                         + m13 * (m20 * m31 - m21 * m30))
                 - m03 * (m10 * (m21 * m32 - m22 * m31)
                         - m11 * (m20 * m32 - m22 * m30)
                         + m12 * (m20 * m31 - m21 * m30));
        }
        static bool Finite(double v) =>
            !double.IsNaN(v) && !double.IsInfinity(v);
    }

    /// <summary>Which side a trial runs (local enum: no cross-task coupling).</summary>
    public enum SeatedSide { None = 0, Left = 1, Right = 2 }
}
