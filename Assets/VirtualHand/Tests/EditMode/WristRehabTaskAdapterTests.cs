// GLM-H06-121: known-answer metric tests and refusal-path tests for the
// software-only wrist exercise evaluator core. Every metric assertion is a
// numeric known-answer; every refusal path leaves the active trial intact.
using NUnit.Framework;
using Neuralife.VirtualHand.Experiments.WristRehab;

namespace Neuralife.VirtualHand.Tests
{
    public class WristRehabTaskAdapterTests
    {
        static WristRehabSample Measured(double angleRad, double timeS) =>
            new WristRehabSample
            {
                Dof = WristDof.FlexionExtension,
                Source = WristSampleSource.RAW_SENSOR,
                ValueKind = WristValueKind.MeasuredHuman,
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

            // a clean two-repetition band: -0.5 .. +0.5 rad, 1 s per sample
            double[] angles = { 0d, 0.25d, 0.5d, 0.25d, 0d, -0.25d, -0.5d,
                                -0.25d, 0d, 0.25d, 0.5d, 0.25d, 0d };
            for (int i = 0; i < angles.Length; i++)
                Assert.IsTrue(adapter.RecordAuthorizedWristOutput(
                    Measured(angles[i], 10d + i)));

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
        public void KnownAnswer_Smoothness_ZeroForMonotoneSegments()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Right,
                WristDof.PronationSupination, 0d);
            // constant-velocity ramp: zero jerk => NJS 0
            adapter.RecordAuthorizedWristOutput(new WristRehabSample
            {
                Dof = WristDof.PronationSupination,
                Source = WristSampleSource.RAW_SENSOR,
                ValueKind = WristValueKind.MeasuredHuman,
                AngleRad = 0d, TimeS = 0d,
            });
            adapter.RecordAuthorizedWristOutput(new WristRehabSample
            {
                Dof = WristDof.PronationSupination,
                Source = WristSampleSource.RAW_SENSOR,
                ValueKind = WristValueKind.MeasuredHuman,
                AngleRad = 0.1d, TimeS = 1d,
            });
            adapter.RecordAuthorizedWristOutput(new WristRehabSample
            {
                Dof = WristDof.PronationSupination,
                Source = WristSampleSource.RAW_SENSOR,
                ValueKind = WristValueKind.MeasuredHuman,
                AngleRad = 0.2d, TimeS = 2d,
            });
            adapter.EndTrial(out var metrics);
            Assert.That(metrics.Right.SmoothnessNjs, Is.EqualTo(0d).Within(1e-12),
                "a constant-velocity trace has zero jerk");
            Assert.That(metrics.Right.RomRad, Is.EqualTo(0.2d).Within(1e-9));
        }

        [Test]
        public void MissingSide_IsUnavailable_NeverZero()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Right,
                WristDof.RadialUlnarDeviation, 0d);
            adapter.RecordAuthorizedWristOutput(new WristRehabSample
            {
                Dof = WristDof.RadialUlnarDeviation,
                Source = WristSampleSource.RAW_SENSOR,
                ValueKind = WristValueKind.MeasuredHuman,
                AngleRad = 0.1d, TimeS = 1d,
            });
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

            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(Measured(
                double.NaN, 1d)), "NaN angle refused");
            Assert.That(adapter.LastRefusal, Is.EqualTo(WristRehabRefusal.NonFiniteAngle));
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(Measured(
                99d, 1d)), "out-of-calibration angle refused");
            Assert.That(adapter.LastRefusal, Is.EqualTo(
                WristRehabRefusal.AngleOutsideCalibration));
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(Measured(
                0d, -1d)), "pre-trial clock refused");
            Assert.That(adapter.LastRefusal, Is.EqualTo(
                WristRehabRefusal.TimeBeforeTrialStart));

            // the trial SURVIVES bad input: a well-formed sample still records
            Assert.IsTrue(adapter.RecordAuthorizedWristOutput(Measured(0d, 0d)));
            Assert.That(adapter.MeasuredLeftCount, Is.EqualTo(1));
        }

        [Test]
        public void AssistanceProportion_BoundsRefused()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            var bad = Measured(0d, 1d);
            bad.AssistanceProportion = 1.5d;
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(bad),
                "assistance > 1 refused");
            Assert.That(adapter.LastRefusal, Is.EqualTo(
                WristRehabRefusal.NonFiniteAngle));
        }

        [Test]
        public void CommandsStayInTheirOwnNamespace_NotInMeasuredMetrics()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            adapter.RecordAuthorizedWristOutput(Measured(0.3d, 1d));
            adapter.RecordAuthorizedWristOutput(new WristRehabSample
            {
                Dof = WristDof.FlexionExtension,
                Source = WristSampleSource.ASSISTANCE_COMMAND,
                ValueKind = WristValueKind.SoftwareCommand,
                AngleRad = 99d, // far outside calibration, but commands are a
                                // separate namespace - and STILL not measured
                TimeS = 2d,
                AssistanceProportion = 0.5d,
            });
            adapter.EndTrial(out var metrics);
            Assert.That(metrics.Left.RomRad, Is.EqualTo(0d).Within(1e-12),
                "only the MEASURED sample drives the metric - the 99 rad " +
                "software command never leaks into human ROM");
        }

        [Test]
        public void ZeroDenominator_Clock_IsUnavailableNotCrash()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Right, WristDof.FlexionExtension, 5d);
            // three samples at the SAME timestamp: zero duration denominator
            for (int i = 0; i < 3; i++)
                adapter.RecordAuthorizedWristOutput(Measured(i * 0.1d, 5d));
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
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(Measured(0.5d, 1d)),
                "the individual limit, not a population norm, is the gate");
            Assert.IsTrue(adapter.RecordAuthorizedWristOutput(Measured(0.1d, 1d)));
        }

        [Test]
        public void DofMismatch_IsRefused()
        {
            var adapter = new WristRehabTaskAdapter();
            adapter.BeginTrial("t", SeatedSide.Left, WristDof.FlexionExtension, 0d);
            var other = Measured(0d, 1d);
            other.Dof = WristDof.RadialUlnarDeviation;
            Assert.IsFalse(adapter.RecordAuthorizedWristOutput(other));
            Assert.That(adapter.LastRefusal, Is.EqualTo(WristRehabRefusal.UnknownDof));
        }
    }
}
