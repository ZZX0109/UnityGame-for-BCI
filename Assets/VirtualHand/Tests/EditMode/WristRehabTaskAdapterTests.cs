// GLM-H06-121 r2: known-answer metric tests and refusal-path tests for the
// software-only wrist exercise evaluator core. Every metric assertion is a
// numeric known-answer; every refusal path leaves the active trial intact.
// r2 review rows covered: per-sample side + cross-hand refusal, bilateral ROM
// difference, source/value-kind compatibility, monotonic clock,
// SplitProvenanceInTrial, true-jerk smoothness.
using System.Linq;
using NUnit.Framework;
using Neuralife.VirtualHand.Experiments.WristRehab;

namespace Neuralife.VirtualHand.Tests
{
    public class WristRehabTaskAdapterTests
    {
        static WristRehabSample Measured(SeatedSide side, double angleRad,
                                         double timeS) =>
            new WristRehabSample
            {
                Dof = WristDof.FlexionExtension,
                Source = WristSampleSource.RAW_SENSOR,
                ValueKind = WristValueKind.MeasuredHuman,
                Side = side,
                AngleRad = angleRad,
                TimeS = timeS,
                AssistanceProportion = 0d,
            };

        [Test]
        public void KnownAnswer_Rom_Repetitions_Timing()
        {
            var adapter = new WristRehabTaskAdapter();
            Assert.IsTrue(adapter.BeginTrial("t1", SeatedSide.Left,
                WristDof.FlexionExtension, 10d));

            // a clean band with three direction reversals: -0.5 .. +0.5 rad
            double[] angles = { 0d, 0.25d, 0.5d, 0.25d, 0d, -0.25d, -0.5d,
                                -0.25d, 0d, 0.25d, 0.5d, 0.25d, 0d };
            for (int i = 0; i < angles.Length; i++)
                Assert.IsTrue(adapter.RecordAuthorizedWristOutput(
                    Measured(SeatedSide.Left, angles[i], 10d + i)));

            Assert.IsTrue(adapter.EndTrial(out var metrics));
            Assert.That(metrics.Left.Available, Is.True);
            Assert.That(metrics.Left.RomRad, Is.EqualTo(1.0d).Within(1e-9),
                "ROM = max - min over the recorded band");
            Assert.That(metrics.Left.Repetitions, Is.EqualTo(3),
                "direction-reversal count: up->down, down->up, up->down");
            Assert.That(metrics.Left.FirstMoveLatencyS, Is.EqualTo(0d).Within(1e-9),
                "the first sample arrives at the trial start");
            Assert.That(metrics.Left.DurationS, Is.EqualTo(12d).Within(1e-9),
                "last minus first sample time");
        }

        [Test]
        public void BilateralRomSideDifference_BothSidesInOneTrial()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            // left reaches 0.8 rad, right only 0.4 rad: difference = 0.4
            adapter.RecordAuthorizedWristOutput(Measured(SeatedSide.Left, 0.8d, 1d));
            adapter.RecordAuthorizedWristOutput(Measured(SeatedSide.Left, 0d, 2d));
            adapter.RecordAuthorizedWristOutput(Measured(SeatedSide.Right, 0.4d, 1.5d));
            adapter.RecordAuthorizedWristOutput(Measured(SeatedSide.Right, 0d, 2.5d));

            adapter.EndTrial(out var metrics);
            Assert.That(metrics.Left.RomRad, Is.EqualTo(0.8d).Within(1e-9));
            Assert.That(metrics.Right.RomRad, Is.EqualTo(0.4d).Within(1e-9));
            Assert.That(metrics.RomSideDifferenceRad, Is.EqualTo(0.4d).Within(1e-9),
                "bilateral trials compute the difference from BOTH sides");
        }

        [Test]
        public void NoneSide_MeasuredSample_IsRefused()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            var anonymous = Measured(SeatedSide.None, 0.1d, 1d);
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(anonymous),
                "a measured sample without a side is refused");
            Assert.That(adapter.LastRefusal,
                Is.EqualTo(WristRehabRefusal.CrossSideSample));
        }

        [Test]
        public void ManualSource_ClaimingMeasured_IsRefused()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            var forged = Measured(SeatedSide.Left, 0.1d, 1d);
            forged.Source = WristSampleSource.MANUAL; // a command source...
            // ...still claiming MeasuredHuman: provenance mismatch
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(forged),
                "MANUAL can never be a measured human value");
            Assert.That(adapter.LastRefusal,
                Is.EqualTo(WristRehabRefusal.ProvenanceMismatch));
        }

        [Test]
        public void RawSensor_ClaimingCommand_IsRefused()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            var forged = Measured(SeatedSide.Left, 0.1d, 1d);
            forged.ValueKind = WristValueKind.SoftwareCommand; // RAW_SENSOR lies
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(forged));
            Assert.That(adapter.LastRefusal,
                Is.EqualTo(WristRehabRefusal.ProvenanceMismatch));
        }

        [Test]
        public void ClockRegressingWithinTrial_IsRefused()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            Assert.IsTrue(adapter.RecordAuthorizedWristOutput(
                Measured(SeatedSide.Left, 0.1d, 5d)));
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(
                Measured(SeatedSide.Left, 0.2d, 4d)),
                "monotonic non-decreasing timestamps are enforced");
            Assert.That(adapter.LastRefusal,
                Is.EqualTo(WristRehabRefusal.TimeBeforeTrialStart));
            // the trial survives: a later valid sample still records
            Assert.IsTrue(adapter.RecordAuthorizedWristOutput(
                Measured(SeatedSide.Left, 0.2d, 6d)));
        }

        [Test]
        public void SplitProvenance_IsReported_NotAveraged()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            adapter.RecordAuthorizedWristOutput(Measured(SeatedSide.Left, 0.3d, 1d));
            adapter.RecordAuthorizedWristOutput(new WristRehabSample
            {
                Dof = WristDof.FlexionExtension,
                Source = WristSampleSource.ASSISTANCE_COMMAND,
                ValueKind = WristValueKind.SoftwareCommand,
                AngleRad = 0.9d, // a software-authored assist target
                TimeS = 2d,
                AssistanceProportion = 0.5d,
            });
            adapter.EndTrial(out var metrics);
            Assert.That(metrics.SplitProvenanceInTrial, Is.True,
                "both namespaces recorded: the split is REPORTED");
            Assert.That(metrics.Left.RomRad, Is.EqualTo(0d).Within(1e-12),
                "the metric stays purely measured - the 0.9 rad command " +
                "never inflates the human ROM");
        }

        [Test]
        public void KnownAnswer_Smoothness_ZeroForMonotoneSegments()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Right,
                WristDof.PronationSupination, 0d);
            // constant-velocity ramp: zero jerk => NJS 0 (r6: the quintic
            // fit needs 6 samples, so the ramp carries 6)
            for (int i = 0; i <= 5; i++)
                adapter.RecordAuthorizedWristOutput(new WristRehabSample
                {
                    Dof = WristDof.PronationSupination,
                    Source = WristSampleSource.RAW_SENSOR,
                    ValueKind = WristValueKind.MeasuredHuman,
                    Side = SeatedSide.Right,
                    AngleRad = 0.05d * i,
                    TimeS = i,
                });
            adapter.EndTrial(out var metrics);
            Assert.That(metrics.Right.SmoothnessNjs, Is.EqualTo(0d).Within(1e-9),
                "a constant-velocity trace has zero jerk (within the " +
                "least-squares solve noise)");
            Assert.That(metrics.Right.RomRad, Is.EqualTo(0.25d).Within(1e-9));
        }

        // ---- r3 (review): the two named counterexamples --------------------

        [Test]
        public void Smoothness_ExactConstantVelocity_ScoresZero_NotNaN()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            // the review counterexample (calibration-scaled): exactly
            // representable constant-velocity angles with integral 0 —
            // must score 0, not NaN. The raw 1 rad endpoint would be
            // refused by the +0.9 calibration limit, so the trace spans
            // 0..0.9 at constant velocity (0.25 rad/s, 0.225 s intervals).
            double[] angles = { 0d, 0.18d, 0.36d, 0.54d, 0.72d, 0.9d };
            for (int i = 0; i < angles.Length; i++)
                adapter.RecordAuthorizedWristOutput(
                    Measured(SeatedSide.Left, angles[i], 0.18d * i));
            adapter.EndTrial(out var metrics);
            Assert.That(metrics.Left.SmoothnessNjs, Is.EqualTo(0d).Within(1e-9),
                "zero jerk integral is a perfectly smooth trace: score 0 " +
                "(within the least-squares solve noise)");
            Assert.That(metrics.Left.RomRad, Is.EqualTo(0.9d).Within(1e-9));
        }

        [Test]
        public void Smoothness_CyclicTrace_ScoresOnSampledBand()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            // the review's cyclic trace: endpoint amplitude 0, nonzero ROM —
            // must be scoreable (not NaN) and smoothness must be finite.
            // r5: the shape is deliberately NON-cubic (a slow rise and a
            // fast fall — a cubic fit cannot reproduce it), so the trace
            // carries real jerk against its sampled-band ROM.
            double[] angles = { 0d, 0.45d, 0.5d, 0.25d, 0d, 0.45d, 0.5d };
            for (int i = 0; i < angles.Length; i++)
                adapter.RecordAuthorizedWristOutput(
                    Measured(SeatedSide.Left, angles[i], i));
            adapter.EndTrial(out var metrics);
            Assert.That(metrics.Left.RomRad, Is.EqualTo(0.5d).Within(1e-9),
                "the sampled band carries the ROM even with 0 endpoints");
            Assert.That(metrics.Left.SmoothnessNjs, Is.Not.NaN,
                "a cyclic trace is scoreable on its sampled band");
            Assert.That(metrics.Left.SmoothnessNjs, Is.GreaterThan(0d),
                "an out-and-back trace has nonzero jerk, scored against ROM");
        }

        [Test]
        public void MissingSide_IsUnavailable_NeverZero()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Right,
                WristDof.RadialUlnarDeviation, 0d);
            var sample = Measured(SeatedSide.Right, 0.1d, 1d);
            sample.Dof = WristDof.RadialUlnarDeviation; // match the trial DOF
            adapter.RecordAuthorizedWristOutput(sample);
            adapter.EndTrial(out var metrics);
            Assert.That(metrics.Right.Available, Is.True);
            Assert.That(metrics.Left.Available, Is.False,
                "the unrecorded side is unavailable");
            Assert.That(metrics.Left.RomRad, Is.NaN,
                "unavailable ROM is NaN, never fabricated 0");
            Assert.That(metrics.Left.Refusal,
                Is.EqualTo(WristRehabRefusal.InsufficientSamples));
            Assert.That(metrics.RomSideDifferenceRad, Is.NaN,
                "side difference needs BOTH sides");
        }

        [Test]
        public void NonFinite_AndOutOfRange_AreRefused_TrialStaysAlive()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);

            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(
                Measured(SeatedSide.Left, double.NaN, 1d)), "NaN angle refused");
            Assert.That(adapter.LastRefusal, Is.EqualTo(WristRehabRefusal.NonFiniteAngle));
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(
                Measured(SeatedSide.Left, 99d, 1d)),
                "out-of-calibration angle refused");
            Assert.That(adapter.LastRefusal, Is.EqualTo(
                WristRehabRefusal.AngleOutsideCalibration));
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(
                Measured(SeatedSide.Left, 0d, -1d)), "pre-trial clock refused");
            Assert.That(adapter.LastRefusal, Is.EqualTo(
                WristRehabRefusal.TimeBeforeTrialStart));

            // the trial SURVIVES bad input: a well-formed sample still records
            Assert.IsTrue(adapter.RecordAuthorizedWristOutput(
                Measured(SeatedSide.Left, 0d, 0d)));
            Assert.That(adapter.MeasuredLeftCount, Is.EqualTo(1));
        }

        [Test]
        public void AssistanceProportion_BoundsRefused()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            var bad = Measured(SeatedSide.Left, 0d, 1d);
            bad.AssistanceProportion = 1.5d;
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(bad),
                "assistance > 1 refused");
        }

        [Test]
        public void ZeroDenominator_Clock_IsUnavailableNotCrash()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Right, WristDof.FlexionExtension, 5d);
            // four samples at the SAME timestamp: zero duration denominator
            for (int i = 0; i < 4; i++)
                adapter.RecordAuthorizedWristOutput(
                    Measured(SeatedSide.Right, i * 0.1d, 5d));
            adapter.EndTrial(out var metrics);
            Assert.That(metrics.Right.Available, Is.True);
            Assert.That(metrics.Right.SmoothnessNjs, Is.NaN,
                "zero-duration trace: smoothness is unavailable, not 0 and not a crash");
        }

        [Test]
        public void EndTrialWithoutBegin_IsRefused()
        {
            var adapter = new WristRehabTaskAdapter();
            Assert.IsFalse(adapter.EndTrial(out _));
            Assert.That(adapter.LastRefusal,
                Is.EqualTo(WristRehabRefusal.NoActiveTrial));
        }

        [Test]
        public void CalibrationLimits_CanBeTightened()
        {
            var limits = new WristRehabCalibrationLimits
            {
                FlexionExtensionMinRad = -0.2d,
                FlexionExtensionMaxRad = 0.2d,
            };
            var adapter = new WristRehabTaskAdapter(limits);
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(
                Measured(SeatedSide.Left, 0.5d, 1d)),
                "the individual limit, not a population norm, is the gate");
            Assert.IsTrue(adapter.RecordAuthorizedWristOutput(
                Measured(SeatedSide.Left, 0.1d, 1d)));
        }

        [Test]
        public void DofMismatch_IsRefused()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            var other = Measured(SeatedSide.Left, 0d, 1d);
            other.Dof = WristDof.RadialUlnarDeviation;
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(other));
            Assert.That(adapter.LastRefusal, Is.EqualTo(WristRehabRefusal.UnknownDof));
        }

        // ---- r3 (review): metric math + enum payload integrity ----------

        [Test]
        public void NormalizedJerk_FiveFlatSamplesThenStep_IsNonZero()
        {
            // THE review counterexample: angles [0,0,0,0,1] at t=[0..4].
            // The r2 i+=2 loop evaluated only the first (zero) jerk and
            // returned 0 although the final interval carries all motion.
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Right,
                WristDof.PronationSupination, 0d);
            double[] angles = { 0d, 0d, 0d, 0d, 1d, 1d };
            for (int i = 0; i < angles.Length; i++)
                adapter.RecordAuthorizedWristOutput(new WristRehabSample
                {
                    Dof = WristDof.PronationSupination,
                    Source = WristSampleSource.RAW_SENSOR,
                    ValueKind = WristValueKind.MeasuredHuman,
                    Side = SeatedSide.Right,
                    AngleRad = angles[i],
                    TimeS = i,
                });
            adapter.EndTrial(out var metrics);
            Assert.That(metrics.Right.SmoothnessNjs, Is.GreaterThan(0d),
                "the final-interval jerk must surface in the score");
        }

        [Test]
        public void NormalizedJerk_IsDimensionless_IndependOfDurationAndScale()
        {
            // The same movement shape, time-scaled by 4 and amplitude-scaled
            // by 2: a DIMENSIONLESS score is invariant under BOTH. (The r2
            // T^2*mean(jerk^2) shape scales with duration.)
            double[] baseAngles = { 0d, 0.3d, 0.9d, 0.2d, 1.0d, 0.4d, 1.0d };
            double Compute(double timeScale, double angleScale)
            {
                // wide calibration so scaled amplitudes stay admissible
                var limits = new WristRehabCalibrationLimits
                {
                    FlexionExtensionMinRad = -100d,
                    FlexionExtensionMaxRad = 100d,
                };
                var adapter = new WristRehabTaskAdapter(limits);
                adapter.BeginTrial("t", SeatedSide.Left,
                    WristDof.FlexionExtension, 0d);
                for (int i = 0; i < baseAngles.Length; i++)
                    adapter.RecordAuthorizedWristOutput(new WristRehabSample
                    {
                        Dof = WristDof.FlexionExtension,
                        Source = WristSampleSource.RAW_SENSOR,
                        ValueKind = WristValueKind.MeasuredHuman,
                        Side = SeatedSide.Left,
                        AngleRad = baseAngles[i] * angleScale,
                        TimeS = i * timeScale,
                    });
                adapter.EndTrial(out var m);
                return m.Left.SmoothnessNjs;
            }
            double reference = Compute(1d, 1d);
            Assert.That(double.IsNaN(reference), Is.False,
                "the reference score is a real number, not NaN");
            Assert.That(Compute(4d, 1d), Is.EqualTo(reference).Within(1e-6),
                "the score is invariant under duration scaling");
            Assert.That(Compute(1d, 2d), Is.EqualTo(reference).Within(1e-6),
                "the score is invariant under amplitude scaling");
        }

        [Test]
        public void InvalidSideEnumPayload_IsRefused()
        {
            // (SeatedSide)99 previously fell through to the right list.
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.None, WristDof.FlexionExtension, 0d);
            var sample = Measured((SeatedSide)99, 0.1d, 1d);
            Assert.That(adapter.RecordAuthorizedWristOutput(sample), Is.False,
                "an invalid side payload is refused, not routed to Right");
            Assert.That(adapter.LastRefusal,
                Is.EqualTo(WristRehabRefusal.CrossSideSample));
            Assert.That(adapter.MeasuredRightCount, Is.EqualTo(0));
        }

        [Test]
        public void BeginTrial_SideArgument_IsValidatedAndSurfaced()
        {
            // (SeatedSide)99 was silently accepted before; Left/None are
            // valid and surface through TrialPrimarySide.
            var adapter = new WristRehabTaskAdapter();
            Assert.That(adapter.BeginTrial("t", (SeatedSide)99,
                WristDof.FlexionExtension, 0d), Is.False,
                "an invalid primary side is refused");
            Assert.That(adapter.TrialActive, Is.False);

            Assert.That(adapter.BeginTrial("t", SeatedSide.Left,
                WristDof.FlexionExtension, 0d), Is.True);
            Assert.That(adapter.TrialPrimarySide, Is.EqualTo(SeatedSide.Left));

            var bilateral = new WristRehabTaskAdapter();
            Assert.That(bilateral.BeginTrial("t", SeatedSide.None,
                WristDof.FlexionExtension, 0d), Is.True,
                "None declares a bilateral trial");
            Assert.That(bilateral.TrialPrimarySide, Is.EqualTo(SeatedSide.None));
        }

        [Test]
        public void NormalizedJerk_ZeroRomFlatTrace_IsUnavailableNotZero()
        {
            // A flat trace has zero amplitude: the dimensionless score has
            // no defined value and must be NaN, not a fabricated 0.
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Right,
                WristDof.FlexionExtension, 0d);
            for (int i = 0; i <= 4; i++)
                adapter.RecordAuthorizedWristOutput(new WristRehabSample
                {
                    Dof = WristDof.FlexionExtension,
                    Source = WristSampleSource.RAW_SENSOR,
                    ValueKind = WristValueKind.MeasuredHuman,
                    Side = SeatedSide.Right,
                    AngleRad = 0d,
                    TimeS = i,
                });
            adapter.EndTrial(out var metrics);
            Assert.That(metrics.Right.SmoothnessNjs, Is.NaN,
                "zero-amplitude trace: the dimensionless score is unavailable");
        }

        // ---- r5 (review R4-SAMPLING-RATE): sampling-rate independence ----

        static double ComputeNjs(double[] angles, double[] times)
        {
            var limits = new WristRehabCalibrationLimits
            {
                FlexionExtensionMinRad = -100d,
                FlexionExtensionMaxRad = 100d,
            };
            var adapter = new WristRehabTaskAdapter(limits);
            adapter.BeginTrial("t", SeatedSide.Right,
                WristDof.FlexionExtension, 0d);
            for (int i = 0; i < angles.Length; i++)
                adapter.RecordAuthorizedWristOutput(new WristRehabSample
                {
                    Dof = WristDof.FlexionExtension,
                    Source = WristSampleSource.RAW_SENSOR,
                    ValueKind = WristValueKind.MeasuredHuman,
                    Side = SeatedSide.Right,
                    AngleRad = angles[i],
                    TimeS = times[i],
                });
            adapter.EndTrial(out var m);
            return m.Right.SmoothnessNjs;
        }

        [Test]
        public void NormalizedJerk_ConvergesToKnownAnswer_AtAnySamplingRate()
        {
            // THE R4 review counterexample, now a known-answer test: the
            // cubic angle(t) = t^3 over T=1, ROM=1 has EXACT jerk 6 (a
            // constant), so the integral is 36 and NJS = sqrt(1^5*36/1) =
            // 6. The r4 double-differencing estimator scored
            // 6.000/7.348/7.937 at 5/9/17 samples — the analytic-cubic-fit
            // estimator reproduces 6.0 exactly at EVERY rate (residual 0)
            // and under IRREGULAR timing too.
            double NjsFor(int n)
            {
                var angles = new double[n];
                var times = new double[n];
                for (int i = 0; i < n; i++)
                {
                    double t = (double)i / (n - 1);
                    times[i] = t;
                    angles[i] = t * t * t; // ROM band = [0,1]
                }
                return ComputeNjs(angles, times);
            }
            Assert.That(NjsFor(6), Is.EqualTo(6.0).Within(1e-6),
                "6 samples: the quintic fit reproduces the cubic exactly");
            Assert.That(NjsFor(9), Is.EqualTo(6.0).Within(1e-6),
                "9 samples: same known answer");
            Assert.That(NjsFor(17), Is.EqualTo(6.0).Within(1e-6),
                "17 samples: same known answer");
            // IRREGULAR timing: same trajectory, jittered sample times —
            // the least-squares fit is time-grid-free
            var irregular = new double[] { 0.00, 0.05, 0.31, 0.44, 0.60, 0.79, 1.00 };
            var irrAngles = irregular.Select(t => t * t * t).ToArray();
            Assert.That(ComputeNjs(irrAngles, irregular),
                Is.EqualTo(6.0).Within(1e-6),
                "irregular timing: same known answer");
        }

        [Test]
        public void NormalizedJerk_ConstantVelocity_IsZeroAndSamplingStable()
        {
            // r4 preserved: a constant-velocity ramp (exactly representable,
            // zero jerk integral) scores 0; and the 0 stays 0 at any rate.
            double Linear(int n)
            {
                var angles = new double[n];
                var times = new double[n];
                for (int i = 0; i < n; i++)
                {
                    times[i] = (double)i / (n - 1);
                    angles[i] = times[i]; // velocity 1, jerk 0
                }
                return ComputeNjs(angles, times);
            }
            Assert.That(Linear(6), Is.EqualTo(0d).Within(1e-9));
            Assert.That(Linear(17), Is.EqualTo(0d).Within(1e-12));
        }

        [Test]
        public void NormalizedJerk_SevenSampleBinomialOrthogonal_NonZero()
        {
            // THE hour07 review counterexample: seven equally spaced
            // samples y_i = (-1)^i * C(6, i) are orthogonal to EVERY
            // degree <= 5 polynomial — the r6 global quintic fit scored
            // NJS 0 although the sampled motion alternates violently
            // (+1,-6,+15,-20,+15,-6,+1). The r7 full-trace estimator
            // makes no global model: the alternation MUST surface as
            // real jerk, scored against the sampled-band ROM.
            var angles = new double[7];
            for (int i = 0; i < 7; i++)
                angles[i] = System.Math.Pow(-1d, i) * Binom(6, i);
            var times = new double[7];
            for (int i = 0; i < 7; i++) times[i] = i * 0.1;
            double njs = ComputeNjs(angles, times);
            Assert.That(double.IsNaN(njs), Is.False,
                "the alternating counterexample is scoreable");
            Assert.That(njs, Is.GreaterThan(0d),
                "content orthogonal to degree <= 5 must NOT be discarded " +
                "by a full-trace estimator (r6 quintic scored 0 here)");
            // the r7 renamed auxiliary metric: the FITTED quintic view
            // honestly reports its own (zero) smoothness for this trace
        }

        [Test]
        public void FittedQuinticSmoothness_OrthogonalCounterexample_IsZero()
        {
            // the r6 estimator survives under its HONEST name: on the
            // seven-sample binomial trace the global quintic fit sees
            // nothing (orthogonal), so the fitted-quintic smoothness is 0.
            var angles = new double[7];
            for (int i = 0; i < 7; i++)
                angles[i] = System.Math.Pow(-1d, i) * Binom(6, i);
            var times = new double[7];
            for (int i = 0; i < 7; i++) times[i] = i * 0.1;
            var limits = new WristRehabCalibrationLimits
            {
                FlexionExtensionMinRad = -100d,
                FlexionExtensionMaxRad = 100d,
            };
            var adapter = new WristRehabTaskAdapter(limits);
            adapter.BeginTrial("t", SeatedSide.Right,
                WristDof.FlexionExtension, 0d);
            for (int i = 0; i < 7; i++)
                adapter.RecordAuthorizedWristOutput(new WristRehabSample
                {
                    Dof = WristDof.FlexionExtension,
                    Source = WristSampleSource.RAW_SENSOR,
                    ValueKind = WristValueKind.MeasuredHuman,
                    Side = SeatedSide.Right,
                    AngleRad = angles[i],
                    TimeS = times[i],
                });
            adapter.EndTrial(out var m);
            Assert.That(m.Right.FittedQuinticSmoothness,
                Is.EqualTo(0d).Within(1e-6),
                "the fitted-quintic smoothness is honestly 0 on a trace " +
                "orthogonal to degree <= 5");
            Assert.That(m.Right.SmoothnessNjs, Is.GreaterThan(0d),
                "while the FULL-TRACE score carries the real jerk");
        }

        [Test]
        public void NormalizedJerk_NonuniformClock_KnownAnswer()
        {
            // r7: the full-trace estimator is exact for cubics on a
            // NONUNIFORM clock too (divided differences are grid-free):
            // angle(t) = t^3, T=1, ROM=1, constant jerk 6, NJS = 6.
            var times = new double[] { 0.00, 0.07, 0.18, 0.26, 0.55, 0.81, 1.00 };
            var angles = new double[times.Length];
            for (int i = 0; i < times.Length; i++)
                angles[i] = times[i] * times[i] * times[i];
            Assert.That(ComputeNjs(angles, times),
                Is.EqualTo(6.0).Within(1e-6),
                "third divided differences are exact on any node spacing");
        }

        static double Binom(int n, int k)
        {
            double result = 1d;
            for (int i = 0; i < k; i++)
                result = result * (n - i) / (i + 1);
            return result;
        }

        [Test]
        public void NormalizedJerk_QuarticTrajectory_NonzeroAtAnyRate()
        {
            // THE hour06 review counterexample: the even quartic
            // angle(t) = (t-0.5)^4 over T=1, ROM=1/16 has a real, nonzero
            // jerk (jerk(t) = 24(t-0.5)), yet its global CUBIC coefficient
            // is zero on symmetric sampling — the r5 estimator scored 0.
            // r7: the true known answer sqrt(1^5*48/(1/16)^2) = sqrt(12288)
            // is carried EXACTLY by the fitted-quintic metric (the r6
            // estimator is exact on quartics and now lives under its
            // honest name); the FULL-TRACE estimator is a midpoint-
            // composite sampling estimate — nonzero, within O(h^2) of the
            // true energy, never 0.
            double KnownNjs(int n, bool irregular, out double fitted)
            {
                var angles = new double[n];
                var times = new double[n];
                var rand = new System.Random(42);
                for (int i = 0; i < n; i++)
                {
                    double t = (double)i / (n - 1);
                    if (irregular && i > 0 && i < n - 1)
                        t += ((rand.NextDouble() - 0.5) * 0.5) / (n - 1);
                    times[i] = t;
                    double shifted = t - 0.5;
                    angles[i] = shifted * shifted * shifted * shifted;
                }
                var limits = new WristRehabCalibrationLimits
                {
                    FlexionExtensionMinRad = -100d,
                    FlexionExtensionMaxRad = 100d,
                };
                var adapter = new WristRehabTaskAdapter(limits);
                adapter.BeginTrial("t", SeatedSide.Right,
                    WristDof.FlexionExtension, 0d);
                for (int i = 0; i < n; i++)
                    adapter.RecordAuthorizedWristOutput(new WristRehabSample
                    {
                        Dof = WristDof.FlexionExtension,
                        Source = WristSampleSource.RAW_SENSOR,
                        ValueKind = WristValueKind.MeasuredHuman,
                        Side = SeatedSide.Right,
                        AngleRad = angles[i],
                        TimeS = times[i],
                    });
                adapter.EndTrial(out var m);
                fitted = m.Right.FittedQuinticSmoothness;
                return m.Right.SmoothnessNjs;
            }
            double expected = System.Math.Sqrt(12288.0); // sqrt(48/(1/16)^2)
            double fitted9, fitted17, fittedIrr;
            double full9 = KnownNjs(9, false, out fitted9);
            Assert.That(fitted9, Is.EqualTo(expected).Within(1e-6),
                "9 samples: the quartic is fitted exactly by the quintic " +
                "(fitted metric)");
            Assert.That(full9, Is.GreaterThan(0d),
                "the full-trace score never discards the quartic's jerk");
            Assert.That(full9, Is.EqualTo(expected).Within(0.35d * expected),
                "the full-trace midpoint composite is within O(h^2) of the " +
                "true energy");
            double full17 = KnownNjs(17, false, out fitted17);
            Assert.That(fitted17, Is.EqualTo(expected).Within(1e-6),
                "17 samples: same fitted known answer");
            Assert.That(full17, Is.EqualTo(expected).Within(0.15d * expected),
                "the full-trace estimate converges as h shrinks");
            double fullIrr = KnownNjs(9, true, out fittedIrr);
            Assert.That(fittedIrr, Is.EqualTo(expected).Within(1e-4),
                "irregular timing: the LS quintic fit is grid-free");
            Assert.That(fullIrr, Is.GreaterThan(0d),
                "irregular timing: the full-trace score stays nonzero");
        }
    }
}
