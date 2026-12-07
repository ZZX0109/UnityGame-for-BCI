using UnityEngine;

namespace Neuralife.UpperLimbMetricsLab
{
    /// <summary>Finite, unit-explicit calculations shared by the runtime recorder and its EditMode checks.</summary>
    public static class UpperLimbMetricMath
    {
        // Numerical geometry epsilon in metres. This only prevents an undefined
        // direction near collinearity; it is not an acceptance or clinical limit.
        const float ElbowPoleSingularityEpsilonM = 0.000001f;

        public static bool TryMeasurePositionResidual(Vector3 actual, Vector3 reference, out float residualM)
        {
            residualM = 0f;
            if (!IsFinite(actual) || !IsFinite(reference)) return false;
            residualM = Vector3.Distance(actual, reference);
            return IsFinite(residualM);
        }

        public static bool TryMeasureRotationResidual(Quaternion actual, Quaternion reference, out float residualDeg)
        {
            residualDeg = 0f;
            if (!IsFinite(actual) || !IsFinite(reference)) return false;
            residualDeg = Quaternion.Angle(actual, reference);
            return IsFinite(residualDeg);
        }

        public static bool TryMeasureSegmentLengthDrift(
            Vector3 start, Vector3 end, float calibratedLengthM,
            out float measuredLengthM, out float driftM)
        {
            measuredLengthM = 0f;
            driftM = 0f;
            if (!IsFinite(start) || !IsFinite(end) || !IsFinite(calibratedLengthM) || calibratedLengthM <= 0f)
                return false;

            measuredLengthM = Vector3.Distance(start, end);
            if (!IsFinite(measuredLengthM)) return false;
            driftM = measuredLengthM - calibratedLengthM;
            return IsFinite(driftM);
        }

        public static bool TryMeasureElbowPole(
            Vector3 shoulder, Vector3 elbow, Vector3 wrist,
            out float radiusM, out Vector3 directionWorld, out bool isSingular)
        {
            radiusM = 0f;
            directionWorld = Vector3.zero;
            isSingular = false;
            if (!IsFinite(shoulder) || !IsFinite(elbow) || !IsFinite(wrist)) return false;

            Vector3 shoulderToWrist = wrist - shoulder;
            float axisLengthSquared = shoulderToWrist.sqrMagnitude;
            float epsilonSquared = ElbowPoleSingularityEpsilonM * ElbowPoleSingularityEpsilonM;
            if (!IsFinite(axisLengthSquared) || axisLengthSquared <= epsilonSquared) return false;

            Vector3 shoulderToElbow = elbow - shoulder;
            float projection = Vector3.Dot(shoulderToElbow, shoulderToWrist) / axisLengthSquared;
            if (!IsFinite(projection)) return false;
            Vector3 radial = shoulderToElbow - shoulderToWrist * projection;
            radiusM = radial.magnitude;
            if (!IsFinite(radiusM)) return false;

            if (radiusM <= ElbowPoleSingularityEpsilonM)
            {
                isSingular = true;
                return true;
            }

            directionWorld = radial / radiusM;
            return IsFinite(directionWorld);
        }

        public static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        public static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;

        public static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
