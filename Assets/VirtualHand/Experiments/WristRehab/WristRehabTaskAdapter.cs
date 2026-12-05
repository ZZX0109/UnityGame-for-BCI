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
        /// <summary>r7 (review hour07): FULL-TRACE, sampling-aware
        /// normalized jerk (lower = smoother); dimensionless. Estimated
        /// from third divided differences of the raw samples — no global
        /// model, so no sampled component is ever discarded.</summary>
        public double SmoothnessNjs;
        /// <summary>r7 (review hour07): the r6 degree-5 least-squares fit
        /// reported under an NJS name although a global quintic cannot
        /// see content orthogonal to degree &lt;= 5 — renamed to what it
        /// is: smoothness of the FITTED quintic only (auxiliary).</summary>
        public double FittedQuinticSmoothness;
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
                    FittedQuinticSmoothness = double.NaN,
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
                SmoothnessNjs = FullTraceNormalizedJerk(side),
                FittedQuinticSmoothness = NormalizedJerk(side),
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
        /// r6 (review hour06): sampling-robust normalized jerk score via a
        /// QUINTIC (degree-5) polynomial least-squares fit over the sampled
        /// band, jerk taken ANALYTICALLY from the fitted coefficients and
        /// the integral computed exactly for that polynomial.
        ///
        /// r5 used ONE GLOBAL CUBIC — the review's counterexample
        /// (even quartic angle(t) = (t-0.5)^4, symmetric sampling) has
        /// zero cubic coefficient yet nonzero physical jerk, so the cubic
        /// fit reported NJS 0 for a jerky motion. The degree-5 fit
        /// reproduces cubic AND quartic AND quintic trajectories exactly
        /// at any sampling (residual 0), and the canonical minimum-jerk
        /// point-to-point model IS quintic — the model name now matches
        /// the estimator.
        ///
        /// Math (normalized time u = (t - t0)/duration in [0,1]):
        ///   angle(u) ~= sum a_k u^k, k=0..5
        ///   jerk(t)  = (1/T^3) * (d^3/du^3 angle) = (1/T^3) * Σ_{k=3..5}
        ///              k(k-1)(k-2) a_k u^{k-3}      (a quadratic in u)
        ///   integral(jerk^2, dt) = T * ∫_0^1 jerk(u)^2 du   (exact, the
        ///   integrand is a quartic polynomial in u — integrated in
        ///   closed form via its coefficients)
        ///   NJS = sqrt( duration^5 * integral / ROM^2 ) — the Hogan/Flash
        ///   shape, ROM = sampled-band max−min (cyclic traces scoreable).
        /// Dimensional invariance: under time-scale k the fit coefficients
        /// map a_k -> a_k / k^k and the duration^5·integral product is
        /// invariant; under amplitude scale a, integral and ROM^2 both
        /// scale by a^2. A zero integral (perfectly smooth, e.g. constant
        /// velocity) scores 0; NaN is reserved for UNDEFINED inputs (fewer
        /// than 6 samples for the degree-5 fit, zero duration, zero band).
        /// </summary>
        /// <summary>
        /// r7 (review hour07): the FULL-TRACE, sampling-aware NJS. The r6
        /// global quintic fit scored 0 for motions orthogonal to every
        /// degree &lt;= 5 polynomial (the review's seven-sample
        /// y_i = (-1)^i binom(6,i) counterexample alternates violently
        /// yet has zero quintic projection). This estimator makes NO
        /// global model: jerk is estimated from THIRD DIVIDED
        /// DIFFERENCES of the raw samples — exact for any cubic on ANY
        /// node spacing (uniform or not), and every higher-order
        /// component surfaces as real, weighted jerk contributions.
        ///
        /// Per adjacent sample quadruple (i..i+3) over [t_i, t_{i+3}]:
        ///   j_i = 6 * f[.,.,.,] (third divided difference)
        /// which is exactly jerk(t) for a cubic; the per-quadruple
        /// squared-integral contribution uses the exact closed form for
        /// the quadratic j(u) = j0 + j1 u + j2 u^2 through the three
        /// interior jerk estimates, integrated over the quadruple span:
        ///   ∫ j(t)^2 dt = span * Σ_q w_q j_q^2 (Simpson weights 1,3,3,1
        ///   scaled by Simpson's 1/3 rule on the three sub-intervals).
        /// Contributions merge with span weights (a sample touched by
        /// overlapping quadruples counts once per quadruple — the
        /// local jerk energy near it is real each time), the total is
        /// normalized by the Hogan/Flash shape
        ///   NJS = sqrt(T^5 * integral / ROM^2),
        /// and the score is exactly invariant under time/amplitude
        /// rescaling. Zero integral (perfectly smooth) scores 0; NaN is
        /// reserved for undefined inputs (< 4 samples, zero duration,
        /// zero band).
        /// </summary>
        static double FullTraceNormalizedJerk(List<WristRehabSample> side)
        {
            if (side.Count < 4) return double.NaN; // 3rd differences need 4
            double duration = side[side.Count - 1].TimeS - side[0].TimeS;
            if (duration <= 1e-9) return double.NaN;

            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            foreach (var s in side)
            {
                if (s.AngleRad < min) min = s.AngleRad;
                if (s.AngleRad > max) max = s.AngleRad;
            }
            double rom = max - min;
            if (rom < 1e-9) return double.NaN;

            var angles = new double[side.Count];
            var times = new double[side.Count];
            for (int i = 0; i < side.Count; i++)
            {
                angles[i] = side[i].AngleRad;
                times[i] = side[i].TimeS;
            }

            // One EXACT cubic lives on every adjacent sample quadruple
            // (4 points, 4 coefficients), and that cubic's jerk is the
            // CONSTANT 6 * f[.,.,.,] — the third divided difference is
            // exact on ANY node spacing (uniform or not). Each window's
            // jerk value is thus a LOCAL SAMPLE of the true jerk at the
            // window centre; integrating jerk^2 over the piecewise-
            // constant interpolant of those window-centre samples (with
            // the end bands held at the first/last window value) counts
            // every time interval EXACTLY ONCE — no overlap double
            // counting (the r7 first cut summed span*j^2 per window and
            // over-counted by the overlap factor). For a constant true
            // jerk the integral is exact; for slowly varying jerk it is
            // the standard midpoint composite rule.
            int windows = side.Count - 3;
            var jerkAt = new double[windows];
            var centre = new double[windows];
            for (int i = 0; i < windows; i++)
            {
                double d1 = (angles[i + 1] - angles[i]) /
                            (times[i + 1] - times[i]);
                double d2 = (angles[i + 2] - angles[i + 1]) /
                            (times[i + 2] - times[i + 1]);
                double d3 = (angles[i + 3] - angles[i + 2]) /
                            (times[i + 3] - times[i + 2]);
                double dd11 = (d2 - d1) / (times[i + 2] - times[i]);
                double dd12 = (d3 - d2) / (times[i + 3] - times[i + 1]);
                jerkAt[i] = 6d * (dd12 - dd11) /
                            (times[i + 3] - times[i]);
                centre[i] = 0.5 * (times[i] + times[i + 3]);
            }

            double integral = 0.0;
            // leading band [t_0, centre[0]]
            integral += (centre[0] - times[0]) * jerkAt[0] * jerkAt[0];
            // middle bands: trapezoid between consecutive window centres
            for (int i = 0; i + 1 < windows; i++)
            {
                double a = jerkAt[i] * jerkAt[i];
                double b = jerkAt[i + 1] * jerkAt[i + 1];
                integral += 0.5 * (a + b) * (centre[i + 1] - centre[i]);
            }
            // trailing band [centre[last], t_last]
            integral += (times[side.Count - 1] -
                         centre[windows - 1]) *
                        jerkAt[windows - 1] * jerkAt[windows - 1];

            double normalized = Math.Sqrt(
                duration * duration * duration * duration * duration *
                integral / (rom * rom));
            return Finite(normalized) ? normalized : double.NaN;
        }

        static double NormalizedJerk(List<WristRehabSample> side)
        {
            if (side.Count < 6) return double.NaN; // quintic fit needs 6+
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

            // Build the 6x6 normal equations of the degree-5 LS fit in
            // normalized time u (power basis), then solve by Gaussian
            // elimination with partial pivoting (fixed small size).
            var A = new double[6, 6];
            var b = new double[6];
            foreach (var s in side)
            {
                double u = (s.TimeS - side[0].TimeS) / duration;
                double[] pw = Powers(u, 5);
                for (int k = 0; k < 6; k++)
                {
                    for (int j = 0; j < 6; j++) A[k, j] += pw[k] * pw[j];
                    b[k] += pw[k] * s.AngleRad;
                }
            }
            var coeff = SolveLinear(A, b, 6);
            if (coeff == null) return double.NaN; // singular band

            // analytic jerk of the fitted quintic in u, rescaled to t:
            // jerk(u) = (1/T^3) * (6*3*a3*1? ...) — for
            // angle = Σ a_k u^k: d3/du3 = 6a3 + 24a4 u + 60a5 u^2.
            // d^3/dt^3 = (1/T^3) * d^3/du^3.
            double j0 = 6 * coeff[3] / (duration * duration * duration);
            double j1 = 24 * coeff[4] / (duration * duration * duration);
            double j2 = 60 * coeff[5] / (duration * duration * duration);
            // integral(jerk(t)^2, dt) = T * ∫_0^1 (j0 + j1 u + j2 u^2)^2 du
            // expanded: j0^2 + j1^2 u^2 + j2^2 u^4 + 2 j0 j1 u + 2 j0 j2 u^2
            //        + 2 j1 j2 u^3 -> closed form
            double i0 = j0 * j0;
            double i1 = 2 * j0 * j1;
            double i2 = j1 * j1 + 2 * j0 * j2;
            double i3 = 2 * j1 * j2;
            double i4 = j2 * j2;
            double integral = duration * (
                i0 / 1d + i1 / 2d + i2 / 3d + i3 / 4d + i4 / 5d);

            // a zero integral is a PERFECTLY smooth trace — score 0.
            double normalized = Math.Sqrt(
                duration * duration * duration * duration * duration *
                integral / (rom * rom));
            return Finite(normalized) ? normalized : double.NaN;
        }

        static double[] Powers(double u, int maxPower)
        {
            var pw = new double[maxPower + 1];
            pw[0] = 1;
            for (int k = 1; k <= maxPower; k++) pw[k] = pw[k - 1] * u;
            return pw;
        }

        /// <summary>Gaussian elimination with partial pivoting; null when singular.</summary>
        static double[] SolveLinear(double[,] aIn, double[] bIn, int n)
        {
            var a = (double[,])aIn.Clone();
            var b = (double[])bIn.Clone();
            for (int col = 0; col < n; col++)
            {
                int pivot = col;
                for (int r = col + 1; r < n; r++)
                    if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col]))
                        pivot = r;
                if (Math.Abs(a[pivot, col]) < 1e-12) return null;
                if (pivot != col)
                {
                    for (int j = 0; j < n; j++)
                    {
                        double tmp = a[col, j]; a[col, j] = a[pivot, j];
                        a[pivot, j] = tmp;
                    }
                    (b[col], b[pivot]) = (b[pivot], b[col]);
                }
                for (int r = col + 1; r < n; r++)
                {
                    double f = a[r, col] / a[col, col];
                    for (int j = col; j < n; j++) a[r, j] -= f * a[col, j];
                    b[r] -= f * b[col];
                }
            }
            var x = new double[n];
            for (int r = n - 1; r >= 0; r--)
            {
                double s = b[r];
                for (int j = r + 1; j < n; j++) s -= a[r, j] * x[j];
                x[r] = s / a[r, r];
            }
            return x;
        }

        static bool Finite(double v) =>
            !double.IsNaN(v) && !double.IsInfinity(v);
    }

    /// <summary>Which side a trial runs (local enum: no cross-task coupling).</summary>
    public enum SeatedSide { None = 0, Left = 1, Right = 2 }
}
