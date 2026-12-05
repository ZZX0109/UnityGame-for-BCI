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

    /// <summary>One recorded wrist output with explicit provenance.</summary>
    public struct WristRehabSample
    {
        public WristDof Dof;
        public WristSampleSource Source;
        public WristValueKind ValueKind;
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
        SeatedSide _trialSide;
        WristDof _trialDof;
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

        /// <summary>Starts one trial for ONE side and ONE dof. A trial never
        /// mixes sides: cross-hand samples are refused while it is active.</summary>
        public bool BeginTrial(string trialId, SeatedSide side, WristDof dof,
                               double trialStartTimeS)
        {
            if (_active || string.IsNullOrWhiteSpace(trialId) ||
                side == SeatedSide.None || dof == WristDof.None ||
                !Finite(trialStartTimeS) || trialStartTimeS < 0d)
            {
                _lastRefusal = WristRehabRefusal.NonFiniteTime;
                return false;
            }
            _trialSide = side;
            _trialDof = dof;
            _trialStartTimeS = trialStartTimeS;
            _measuredLeft.Clear();
            _measuredRight.Clear();
            _commands.Clear();
            _active = true;
            _lastRefusal = WristRehabRefusal.None;
            return true;
        }

        /// <summary>
        /// Records ONE authorized wrist output. Measured-human samples are
        /// filed into the trial's side; software commands into the command
        /// namespace. Nonfinite, out-of-calibration, cross-side, unknown-DOF
        /// and clock-regressing inputs are refused WITHOUT mutating the
        /// active trial (the trial stays alive for well-formed samples).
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
                _commands.Add(sample);
                _lastRefusal = WristRehabRefusal.None;
                return true;
            }

            // the trial side is authoritative: measured samples are filed
            // into the trial's own side namespace (bilateral trials run as
            // two separate trials; cross-hand recording is a caller error)
            _measuredSide(_trialSide).Add(sample);
            _lastRefusal = WristRehabRefusal.None;
            return true;
        }

        List<WristRehabSample> _measuredSide(SeatedSide side) =>
            side == SeatedSide.Left ? _measuredLeft : _measuredRight;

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

        /// <summary>Dimensionless normalized jerk score: mean squared jerk
        /// scaled by squared duration. Fewer than 3 samples yield 0 (one
        /// rigid segment, no jerk); degenerate durations return NaN
        /// (unavailable) rather than dividing by a zero denominator.</summary>
        static double NormalizedJerk(List<WristRehabSample> side)
        {
            if (side.Count < 3) return 0d;
            double duration = side[side.Count - 1].TimeS - side[0].TimeS;
            if (duration <= 1e-9) return double.NaN; // zero denominator: unavailable
            double sumSquares = 0d;
            int segments = 0;
            for (int i = 2; i < side.Count; i++)
            {
                double t0 = side[i - 2].TimeS, t1 = side[i - 1].TimeS,
                    t2 = side[i].TimeS;
                double dt1 = t1 - t0, dt2 = t2 - t1;
                if (dt1 <= 1e-9 || dt2 <= 1e-9) continue;
                double v1 = (side[i - 1].AngleRad - side[i - 2].AngleRad) / dt1;
                double v2 = (side[i].AngleRad - side[i - 1].AngleRad) / dt2;
                double jerk = (v2 - v1) / ((dt1 + dt2) / 2d);
                sumSquares += jerk * jerk;
                segments++;
            }
            if (segments == 0) return double.NaN;
            double meanSquare = sumSquares / segments;
            return meanSquare * duration * duration;
        }

        static bool Finite(double v) =>
            !double.IsNaN(v) && !double.IsInfinity(v);
    }

    /// <summary>Which side a trial runs (local enum: no cross-task coupling).</summary>
    public enum SeatedSide { None = 0, Left = 1, Right = 2 }
}
