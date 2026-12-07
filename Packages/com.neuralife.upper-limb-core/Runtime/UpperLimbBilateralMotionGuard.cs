using System;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>Evaluates one synchronized pair of left/right joint-space targets.</summary>
    public delegate bool UpperLimbBilateralPathSafety(
        UpperLimbJointAngles left, UpperLimbJointAngles right);

    /// <summary>
    /// Shared collision-aware path search for bilateral joint targets. Both arms
    /// advance along the same fraction of their requested paths, preserving the
    /// paired command while a consumer supplies rig-specific collision checks.
    /// </summary>
    public static class UpperLimbBilateralMotionGuard
    {
        public static bool TryFindMaximumSafeTargets(
            UpperLimbJointAngles startLeft,
            UpperLimbJointAngles startRight,
            UpperLimbJointAngles goalLeft,
            UpperLimbJointAngles goalRight,
            float maximumAngularSampleDeg,
            int refinementIterations,
            UpperLimbBilateralPathSafety isPairSafe,
            out float safeFraction,
            out UpperLimbJointAngles safeLeft,
            out UpperLimbJointAngles safeRight)
        {
            safeFraction = 0f;
            safeLeft = startLeft;
            safeRight = startRight;
            if (!startLeft.IsFinite || !startRight.IsFinite ||
                !goalLeft.IsFinite || !goalRight.IsFinite ||
                !IsPositiveFinite(maximumAngularSampleDeg) ||
                refinementIterations < 0 || isPairSafe == null)
                return false;

            float maximumJointDelta = 0f;
            for (int dof = 0; dof < 10; dof++)
            {
                float leftDelta = Mathf.Abs(goalLeft.Get(dof) - startLeft.Get(dof));
                float rightDelta = Mathf.Abs(goalRight.Get(dof) - startRight.Get(dof));
                if (!IsFinite(leftDelta) || !IsFinite(rightDelta))
                    return false;
                maximumJointDelta = Mathf.Max(maximumJointDelta,
                    Mathf.Max(leftDelta, rightDelta));
            }

            double requestedSamples = Math.Ceiling(
                (double)maximumJointDelta / maximumAngularSampleDeg);
            if (double.IsNaN(requestedSamples) || double.IsInfinity(requestedSamples) ||
                requestedSamples > int.MaxValue)
                return false;
            int sampleCount = Mathf.Max(1, (int)requestedSamples);

            safeFraction = UpperLimbCollisionMotionGuard.FindMaximumSafeFraction(
                fraction => isPairSafe(
                    Interpolate(startLeft, goalLeft, fraction),
                    Interpolate(startRight, goalRight, fraction)),
                sampleCount, refinementIterations);
            safeLeft = Interpolate(startLeft, goalLeft, safeFraction);
            safeRight = Interpolate(startRight, goalRight, safeFraction);
            return IsFinite(safeFraction) && safeLeft.IsFinite && safeRight.IsFinite;
        }

        static UpperLimbJointAngles Interpolate(
            UpperLimbJointAngles start, UpperLimbJointAngles goal, float fraction)
        {
            UpperLimbJointAngles result = default;
            for (int dof = 0; dof < 10; dof++)
                result = result.With(dof, Mathf.LerpUnclamped(
                    start.Get(dof), goal.Get(dof), fraction));
            return result;
        }

        static bool IsPositiveFinite(float value) => IsFinite(value) && value > 0f;
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
