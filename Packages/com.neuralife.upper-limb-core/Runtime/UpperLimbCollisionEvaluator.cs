using System;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>Geometric capsule-proxy collision result; it is not a physics/contact authority.</summary>
    [Serializable]
    public struct UpperLimbCollisionEvaluation
    {
        public UpperLimbCollisionStatus status;
        public float minimumClearanceM;
        public bool evaluatedTrunk;
        public bool evaluatedOppositeArm;

        public bool IsEvaluated => status == UpperLimbCollisionStatus.Clear ||
            status == UpperLimbCollisionStatus.Contact ||
            status == UpperLimbCollisionStatus.Penetration;

        public static UpperLimbCollisionEvaluation NotEvaluated => new UpperLimbCollisionEvaluation
        {
            status = UpperLimbCollisionStatus.NotEvaluated,
            minimumClearanceM = -1f
        };
    }

    /// <summary>
    /// Estimates arm-to-trunk and left-to-right arm clearance from calibrated
    /// segment endpoints. The proxy never contacts, moves, owns, or constrains
    /// scene objects and must not be interpreted as a physics collision query.
    /// A negative clearance down to the configured penetration tolerance is
    /// classified as Contact; it still represents overlap in the proxy model.
    /// </summary>
    public static class UpperLimbCollisionEvaluator
    {
        public const string ModelId = "metric-segment-capsules-v1";

        public static UpperLimbCollisionEvaluation Evaluate(
            UpperLimbKinematicPose arm, float upperArmRadiusM, float forearmRadiusM,
            Vector3 trunkStartBodyM, Vector3 trunkEndBodyM, float trunkRadiusM,
            UpperLimbKinematicPose oppositeArm, bool hasOppositeArm,
            float contactMarginM = 0.005f, float penetrationToleranceM = 0.005f)
        {
            if (!IsFinite(arm.shoulderPositionBodyM) || !IsFinite(arm.elbowPositionBodyM) ||
                !IsFinite(arm.wristPositionBodyM) || !IsFinite(trunkStartBodyM) ||
                !IsFinite(trunkEndBodyM) || !IsPositiveFinite(upperArmRadiusM) ||
                !IsPositiveFinite(forearmRadiusM) || !IsPositiveFinite(trunkRadiusM) ||
                !IsNonNegativeFinite(contactMarginM) || !IsNonNegativeFinite(penetrationToleranceM) ||
                Vector3.Distance(trunkStartBodyM, trunkEndBodyM) < 0.001f ||
                (hasOppositeArm && (!IsFinite(oppositeArm.shoulderPositionBodyM) ||
                    !IsFinite(oppositeArm.elbowPositionBodyM) || !IsFinite(oppositeArm.wristPositionBodyM))))
            {
                return new UpperLimbCollisionEvaluation
                {
                    status = UpperLimbCollisionStatus.InvalidSample,
                    minimumClearanceM = -1f,
                    evaluatedTrunk = false,
                    evaluatedOppositeArm = false
                };
            }

            float minimumClearance = float.PositiveInfinity;
            IncludeClearance(ref minimumClearance,
                SegmentDistance(arm.shoulderPositionBodyM, arm.elbowPositionBodyM,
                    trunkStartBodyM, trunkEndBodyM) - upperArmRadiusM - trunkRadiusM);
            IncludeClearance(ref minimumClearance,
                SegmentDistance(arm.elbowPositionBodyM, arm.wristPositionBodyM,
                    trunkStartBodyM, trunkEndBodyM) - forearmRadiusM - trunkRadiusM);

            if (hasOppositeArm)
            {
                IncludeClearance(ref minimumClearance,
                    SegmentDistance(arm.shoulderPositionBodyM, arm.elbowPositionBodyM,
                        oppositeArm.shoulderPositionBodyM, oppositeArm.elbowPositionBodyM) -
                    2f * upperArmRadiusM);
                IncludeClearance(ref minimumClearance,
                    SegmentDistance(arm.shoulderPositionBodyM, arm.elbowPositionBodyM,
                        oppositeArm.elbowPositionBodyM, oppositeArm.wristPositionBodyM) -
                    upperArmRadiusM - forearmRadiusM);
                IncludeClearance(ref minimumClearance,
                    SegmentDistance(arm.elbowPositionBodyM, arm.wristPositionBodyM,
                        oppositeArm.shoulderPositionBodyM, oppositeArm.elbowPositionBodyM) -
                    forearmRadiusM - upperArmRadiusM);
                IncludeClearance(ref minimumClearance,
                    SegmentDistance(arm.elbowPositionBodyM, arm.wristPositionBodyM,
                        oppositeArm.elbowPositionBodyM, oppositeArm.wristPositionBodyM) -
                    2f * forearmRadiusM);
            }

            if (!IsFinite(minimumClearance))
            {
                return new UpperLimbCollisionEvaluation
                {
                    status = UpperLimbCollisionStatus.InvalidSample,
                    minimumClearanceM = -1f,
                    evaluatedTrunk = true,
                    evaluatedOppositeArm = hasOppositeArm
                };
            }

            UpperLimbCollisionStatus status = minimumClearance < -penetrationToleranceM
                ? UpperLimbCollisionStatus.Penetration
                : minimumClearance <= contactMarginM
                    ? UpperLimbCollisionStatus.Contact
                    : UpperLimbCollisionStatus.Clear;
            return new UpperLimbCollisionEvaluation
            {
                status = status,
                minimumClearanceM = minimumClearance,
                evaluatedTrunk = true,
                evaluatedOppositeArm = hasOppositeArm
            };
        }

        static float SegmentDistance(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            Vector3 d1 = q1 - p1;
            Vector3 d2 = q2 - p2;
            Vector3 r = p1 - p2;
            float a = Vector3.Dot(d1, d1);
            float e = Vector3.Dot(d2, d2);
            float f = Vector3.Dot(d2, r);
            float s;
            float t;

            if (a <= 0.000001f && e <= 0.000001f)
                return Vector3.Distance(p1, p2);
            if (a <= 0.000001f)
            {
                s = 0f;
                t = Mathf.Clamp01(f / e);
            }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 0.000001f)
                {
                    t = 0f;
                    s = Mathf.Clamp01(-c / a);
                }
                else
                {
                    float b = Vector3.Dot(d1, d2);
                    float denominator = a * e - b * b;
                    s = Mathf.Abs(denominator) > 0.000001f
                        ? Mathf.Clamp01((b * f - c * e) / denominator)
                        : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f)
                    {
                        t = 0f;
                        s = Mathf.Clamp01(-c / a);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = Mathf.Clamp01((b - c) / a);
                    }
                }
            }

            Vector3 closestOnFirst = p1 + d1 * s;
            Vector3 closestOnSecond = p2 + d2 * t;
            return Vector3.Distance(closestOnFirst, closestOnSecond);
        }

        static void IncludeClearance(ref float current, float candidate)
        {
            if (!IsFinite(candidate))
                current = float.NaN;
            else if (!float.IsNaN(current))
                current = Mathf.Min(current, candidate);
        }

        static bool IsPositiveFinite(float value) => IsFinite(value) && value > 0f;
        static bool IsNonNegativeFinite(float value) => IsFinite(value) && value >= 0f;
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
    }

    /// <summary>
    /// Applies shared clearance policy and finds the last admissible point
    /// along a sampled joint-space path. The caller chooses sampling density
    /// from the path's angular span.
    /// </summary>
    public static class UpperLimbCollisionMotionGuard
    {
        public const float PreexistingPenetrationComparisonToleranceM = 0.0001f;

        /// <summary>
        /// Applies the same evaluator-status policy in every project adapter.
        /// Contact-band clearance, including negative clearance inside the
        /// evaluator's configured penetration tolerance, remains admissible.
        /// A pose already classified as Penetration may only stay level or
        /// improve, within the numerical comparison tolerance.
        /// </summary>
        public static bool IsSafeRelativeToStart(
            UpperLimbCollisionEvaluation candidate, UpperLimbCollisionEvaluation start)
        {
            if (!candidate.IsEvaluated || !start.IsEvaluated ||
                float.IsNaN(candidate.minimumClearanceM) || float.IsInfinity(candidate.minimumClearanceM) ||
                float.IsNaN(start.minimumClearanceM) || float.IsInfinity(start.minimumClearanceM))
                return false;

            if (start.status == UpperLimbCollisionStatus.Penetration)
                return candidate.minimumClearanceM >=
                       start.minimumClearanceM - PreexistingPenetrationComparisonToleranceM;

            return candidate.status != UpperLimbCollisionStatus.Penetration;
        }

        public static float FindMaximumSafeFraction(
            Func<float, bool> isSafe, int sampleCount, int refinementIterations)
        {
            if (isSafe == null || sampleCount < 1 || refinementIterations < 0 || !isSafe(0f))
                return 0f;

            float lastSafe = 0f;
            for (int sample = 1; sample <= sampleCount; sample++)
            {
                float fraction = (float)sample / sampleCount;
                if (isSafe(fraction))
                {
                    lastSafe = fraction;
                    continue;
                }

                float firstUnsafe = fraction;
                for (int iteration = 0; iteration < refinementIterations; iteration++)
                {
                    float midpoint = (lastSafe + firstUnsafe) * 0.5f;
                    if (isSafe(midpoint))
                        lastSafe = midpoint;
                    else
                        firstUnsafe = midpoint;
                }
                return lastSafe;
            }

            return 1f;
        }
    }
}
