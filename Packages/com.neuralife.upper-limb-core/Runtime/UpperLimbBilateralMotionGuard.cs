using System;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>Evaluates one synchronized pair of left/right joint-space targets.</summary>
    public delegate bool UpperLimbBilateralPathSafety(
        UpperLimbJointAngles left, UpperLimbJointAngles right);

    /// <summary>
    /// Shared collision-aware path search for bilateral joint targets. Both arms
    /// advance along the same fraction of their position-changing joint paths.
    /// Distal rotation channels advance to their requested values when their
    /// own sampled path remains safe.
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

            float maximumPositionJointDelta = 0f;
            float maximumDistalRotationDelta = 0f;
            for (int dof = 0; dof < 10; dof++)
            {
                float leftDelta = Mathf.Abs(goalLeft.Get(dof) - startLeft.Get(dof));
                float rightDelta = Mathf.Abs(goalRight.Get(dof) - startRight.Get(dof));
                if (!IsFinite(leftDelta) || !IsFinite(rightDelta))
                    return false;
                if (IsDistalRotationDof(dof))
                    maximumDistalRotationDelta = Mathf.Max(maximumDistalRotationDelta,
                        Mathf.Max(leftDelta, rightDelta));
                else
                    maximumPositionJointDelta = Mathf.Max(maximumPositionJointDelta,
                        Mathf.Max(leftDelta, rightDelta));
            }

            if (!isPairSafe(startLeft, startRight))
                return true;

            bool preserveDistalRotationTargets = DistalRotationPathIsSafe(
                startLeft, startRight, goalLeft, goalRight,
                maximumDistalRotationDelta, maximumAngularSampleDeg, isPairSafe);

            float maximumPathSampleDelta = preserveDistalRotationTargets
                ? maximumPositionJointDelta
                : Mathf.Max(maximumPositionJointDelta, maximumDistalRotationDelta);
            double requestedSamples = Math.Ceiling(
                (double)maximumPathSampleDelta / maximumAngularSampleDeg);
            if (double.IsNaN(requestedSamples) || double.IsInfinity(requestedSamples) ||
                requestedSamples > int.MaxValue)
                return false;
            int sampleCount = Mathf.Max(1, (int)requestedSamples);

            safeFraction = UpperLimbCollisionMotionGuard.FindMaximumSafeFraction(
                fraction => isPairSafe(
                    Interpolate(startLeft, goalLeft, fraction, preserveDistalRotationTargets),
                    Interpolate(startRight, goalRight, fraction, preserveDistalRotationTargets)),
                sampleCount, refinementIterations);
            safeLeft = Interpolate(startLeft, goalLeft, safeFraction, preserveDistalRotationTargets);
            safeRight = Interpolate(startRight, goalRight, safeFraction, preserveDistalRotationTargets);
            return IsFinite(safeFraction) && safeLeft.IsFinite && safeRight.IsFinite;
        }

        /// <summary>
        /// Computes each arm's safe progress with the opposite arm held at its
        /// starting pose, then validates the combined pair path. An isolated
        /// trunk constraint on one side therefore does not reduce the other
        /// side's motion; shared inter-arm constraints still limit the pair.
        /// </summary>
        public static bool TryFindMaximumIndependentSafeTargets(
            UpperLimbJointAngles startLeft,
            UpperLimbJointAngles startRight,
            UpperLimbJointAngles goalLeft,
            UpperLimbJointAngles goalRight,
            float maximumAngularSampleDeg,
            int refinementIterations,
            UpperLimbBilateralPathSafety isPairSafe,
            out float leftSafeFraction,
            out float rightSafeFraction,
            out UpperLimbJointAngles safeLeft,
            out UpperLimbJointAngles safeRight)
        {
            leftSafeFraction = 0f;
            rightSafeFraction = 0f;
            safeLeft = startLeft;
            safeRight = startRight;

            if (!TryFindMaximumSafeTargets(
                    startLeft, startRight, goalLeft, startRight,
                    maximumAngularSampleDeg, refinementIterations, isPairSafe,
                    out float leftOnlyFraction, out UpperLimbJointAngles leftOnlySafe, out _))
                return false;

            if (!TryFindMaximumSafeTargets(
                    startLeft, startRight, startLeft, goalRight,
                    maximumAngularSampleDeg, refinementIterations, isPairSafe,
                    out float rightOnlyFraction, out _, out UpperLimbJointAngles rightOnlySafe))
                return false;

            if (!TryFindMaximumSafeTargets(
                    startLeft, startRight, leftOnlySafe, rightOnlySafe,
                    maximumAngularSampleDeg, refinementIterations, isPairSafe,
                    out float pairSafeFraction, out safeLeft, out safeRight))
                return false;

            leftSafeFraction = leftOnlyFraction * pairSafeFraction;
            rightSafeFraction = rightOnlyFraction * pairSafeFraction;
            return IsFinite(leftSafeFraction) && IsFinite(rightSafeFraction) &&
                   safeLeft.IsFinite && safeRight.IsFinite;
        }

        static bool DistalRotationPathIsSafe(
            UpperLimbJointAngles startLeft, UpperLimbJointAngles startRight,
            UpperLimbJointAngles goalLeft, UpperLimbJointAngles goalRight,
            float maximumRotationDeltaDeg, float maximumAngularSampleDeg,
            UpperLimbBilateralPathSafety isPairSafe)
        {
            if (maximumRotationDeltaDeg <= 0.0001f)
                return true;

            double requestedSamples = Math.Ceiling(
                (double)maximumRotationDeltaDeg / maximumAngularSampleDeg);
            if (double.IsNaN(requestedSamples) || double.IsInfinity(requestedSamples) ||
                requestedSamples > int.MaxValue)
                return false;
            int sampleCount = Mathf.Max(1, (int)requestedSamples);
            for (int sample = 1; sample <= sampleCount; sample++)
            {
                float fraction = (float)sample / sampleCount;
                if (!isPairSafe(
                        InterpolateDistalRotation(startLeft, goalLeft, fraction),
                        InterpolateDistalRotation(startRight, goalRight, fraction)))
                    return false;
            }

            return true;
        }

        static UpperLimbJointAngles InterpolateDistalRotation(
            UpperLimbJointAngles start, UpperLimbJointAngles goal, float fraction)
        {
            UpperLimbJointAngles result = start;
            for (int dof = 4; dof <= 6; dof++)
                result = result.With(dof, Mathf.LerpUnclamped(
                    start.Get(dof), goal.Get(dof), fraction));
            return result;
        }

        static UpperLimbJointAngles Interpolate(
            UpperLimbJointAngles start, UpperLimbJointAngles goal, float fraction,
            bool preserveDistalRotationTargets)
        {
            UpperLimbJointAngles result = default;
            for (int dof = 0; dof < 10; dof++)
            {
                if (preserveDistalRotationTargets && IsDistalRotationDof(dof))
                {
                    result = result.With(dof, goal.Get(dof));
                    continue;
                }
                result = result.With(dof, Mathf.LerpUnclamped(
                    start.Get(dof), goal.Get(dof), fraction));
            }
            return result;
        }

        static bool IsDistalRotationDof(int dof) => dof >= 4 && dof <= 6;
        static bool IsPositiveFinite(float value) => IsFinite(value) && value > 0f;
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
