using UnityEngine;

namespace Neuralife.UpperLimbMetricsLab
{
    /// <summary>Finite, unit-explicit calculations shared by the runtime recorder and its EditMode checks.</summary>
    public static class UpperLimbMetricMath
    {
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

        public static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        public static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;

        public static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
