using Neuralife.UpperLimbMetricsLab;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.UpperLimbMetricsLab.Tests
{
    public sealed class UpperLimbMetricMathTests
    {
        [Test]
        public void SegmentLengthDriftIsMeasuredFromCalibratedRigLength()
        {
            bool valid = UpperLimbMetricMath.TryMeasureSegmentLengthDrift(
                Vector3.zero, new Vector3(0f, 0.3f, 0f), 0.28f,
                out float measuredLengthM, out float driftM);

            Assert.IsTrue(valid);
            Assert.That(measuredLengthM, Is.EqualTo(0.3f).Within(0.000001f));
            Assert.That(driftM, Is.EqualTo(0.02f).Within(0.000001f));
        }

        [Test]
        public void NonFiniteRigCoordinatesAreRejectedWithoutProducingAMetric()
        {
            bool valid = UpperLimbMetricMath.TryMeasurePositionResidual(
                new Vector3(float.NaN, 0f, 0f), Vector3.zero, out float residualM);

            Assert.IsFalse(valid);
            Assert.AreEqual(0f, residualM);
        }

        [Test]
        public void InvalidCalibrationLengthIsRejected()
        {
            bool valid = UpperLimbMetricMath.TryMeasureSegmentLengthDrift(
                Vector3.zero, Vector3.up, float.PositiveInfinity, out float measuredLengthM, out float driftM);

            Assert.IsFalse(valid);
            Assert.AreEqual(0f, measuredLengthM);
            Assert.AreEqual(0f, driftM);
        }

        [Test]
        public void ElbowPoleReportsRadialDistanceAndUnitDirection()
        {
            bool valid = UpperLimbMetricMath.TryMeasureElbowPole(
                Vector3.zero, new Vector3(0.3f, 0f, 0.5f), Vector3.forward,
                out float radiusM, out Vector3 directionWorld, out bool singular);

            Assert.IsTrue(valid);
            Assert.IsFalse(singular);
            Assert.That(radiusM, Is.EqualTo(0.3f).Within(0.000001f));
            Assert.That(directionWorld.magnitude, Is.EqualTo(1f).Within(0.000001f));
            Assert.That(directionWorld.x, Is.EqualTo(1f).Within(0.000001f));
        }

        [Test]
        public void CollinearElbowIsReportedAsSingularWithoutInventingDirection()
        {
            bool valid = UpperLimbMetricMath.TryMeasureElbowPole(
                Vector3.zero, new Vector3(0f, 0f, 0.4f), Vector3.forward,
                out float radiusM, out Vector3 directionWorld, out bool singular);

            Assert.IsTrue(valid);
            Assert.IsTrue(singular);
            Assert.AreEqual(0f, radiusM);
            Assert.AreEqual(Vector3.zero, directionWorld);
        }

        [Test]
        public void ElbowPoleRejectsNonFiniteOrUndefinedAxis()
        {
            Assert.IsFalse(UpperLimbMetricMath.TryMeasureElbowPole(
                new Vector3(float.NaN, 0f, 0f), Vector3.up, Vector3.forward,
                out _, out _, out _));
            Assert.IsFalse(UpperLimbMetricMath.TryMeasureElbowPole(
                Vector3.zero, Vector3.up, Vector3.zero, out _, out _, out _));
        }
    }
}
