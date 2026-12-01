using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Frozen rigid palm-frame math shared by the H10 translation and rotation
    /// labs. It is a pure software utility and does not own tracking, contact,
    /// grasp, or object authority.
    /// </summary>
    public static class PalmRelativePoseMath
    {
        public const float UnitScaleTolerance = 1e-3f;

        public static bool TryCompute(
            Vector3 palmPositionM,
            Quaternion palmRotation,
            Vector3 objectPositionM,
            Quaternion objectRotation,
            out Vector3 objectPositionPalmM,
            out Quaternion objectRotationPalm)
        {
            objectPositionPalmM = Vector3.zero;
            objectRotationPalm = Quaternion.identity;
            if (!IsValidPose(palmPositionM, palmRotation) ||
                !IsValidPose(objectPositionM, objectRotation))
                return false;

            Quaternion inversePalm = Quaternion.Inverse(palmRotation);
            objectPositionPalmM = inversePalm * (objectPositionM - palmPositionM);
            objectRotationPalm = Normalize(inversePalm * objectRotation);
            return IsFinite(objectPositionPalmM) && IsUsableRotation(objectRotationPalm);
        }

        public static bool IsValidFixtureFrame(
            float timestampSeconds,
            Vector3 palmScale,
            Vector3 objectScale)
        {
            return IsFinite(timestampSeconds) &&
                   IsUnitPositiveScale(palmScale) &&
                   IsUnitPositiveScale(objectScale);
        }

        public static float GeodesicAngleRad(Quaternion a, Quaternion b)
        {
            if (!IsUsableRotation(a) || !IsUsableRotation(b))
                return float.NaN;
            Quaternion normalizedA = Normalize(a);
            Quaternion normalizedB = Normalize(b);
            float dot = Mathf.Clamp(Mathf.Abs(Quaternion.Dot(normalizedA, normalizedB)), 0f, 1f);
            return 2f * Mathf.Acos(dot);
        }

        public static bool TryShortestAxisAngle(Quaternion value, out Vector3 axis, out float angleRad)
        {
            axis = Vector3.zero;
            angleRad = 0f;
            if (!IsUsableRotation(value))
                return false;

            Quaternion normalized = Normalize(value);
            if (normalized.w < 0f)
                normalized = new Quaternion(-normalized.x, -normalized.y, -normalized.z, -normalized.w);

            float sinHalf = Mathf.Sqrt(normalized.x * normalized.x +
                                       normalized.y * normalized.y +
                                       normalized.z * normalized.z);
            angleRad = 2f * Mathf.Atan2(sinHalf, Mathf.Clamp(normalized.w, 0f, 1f));
            if (sinHalf < 1e-7f)
                return false;

            axis = new Vector3(normalized.x, normalized.y, normalized.z) / sinHalf;
            return IsFinite(axis);
        }

        public static bool IsValidPose(Vector3 positionM, Quaternion rotation)
        {
            return IsFinite(positionM) && IsUsableRotation(rotation);
        }

        public static bool IsUnitPositiveScale(Vector3 scale)
        {
            return IsFinite(scale) &&
                   scale.x > 0f && scale.y > 0f && scale.z > 0f &&
                   Mathf.Abs(scale.x - 1f) <= UnitScaleTolerance &&
                   Mathf.Abs(scale.y - 1f) <= UnitScaleTolerance &&
                   Mathf.Abs(scale.z - 1f) <= UnitScaleTolerance;
        }

        public static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        public static bool IsUsableRotation(Quaternion value)
        {
            if (!IsFinite(value.x) || !IsFinite(value.y) ||
                !IsFinite(value.z) || !IsFinite(value.w))
                return false;
            float normSquared = value.x * value.x + value.y * value.y +
                                value.z * value.z + value.w * value.w;
            return IsFinite(normSquared) && normSquared > 1e-8f && normSquared < 1e8f;
        }

        static Quaternion Normalize(Quaternion value)
        {
            float inverseNorm = 1f / Mathf.Sqrt(value.x * value.x + value.y * value.y +
                                                value.z * value.z + value.w * value.w);
            return new Quaternion(value.x * inverseNorm, value.y * inverseNorm,
                                  value.z * inverseNorm, value.w * inverseNorm);
        }

        static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
