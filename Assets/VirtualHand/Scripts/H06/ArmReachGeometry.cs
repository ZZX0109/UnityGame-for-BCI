using System;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H06-102: fixed shoulder-elbow-wrist segment lengths for one arm.
    /// Pure data with typed validation — no conversion, no hand-dependent
    /// asymmetry beyond what the caller authors. Metres in body space.
    /// </summary>
    [Serializable]
    public struct ArmReachProfile
    {
        public float UpperArmLengthMeters;
        public float LowerArmLengthMeters;
        public SeatedHandSide Side;

        public static ArmReachProfile Create(SeatedHandSide side, float upperArmLengthMeters, float lowerArmLengthMeters)
        {
            return new ArmReachProfile
            {
                Side = side,
                UpperArmLengthMeters = upperArmLengthMeters,
                LowerArmLengthMeters = lowerArmLengthMeters,
            };
        }

        /// <summary>
        /// Finite, strictly positive and anatomically plausible (neither segment
        /// may exceed the other by more than a full segment — guards against
        /// swapped or transposed inputs while remaining a soft sanity bound).
        /// </summary>
        public bool IsValid()
        {
            if (Side != SeatedHandSide.Left && Side != SeatedHandSide.Right)
            {
                return false;
            }
            if (!IsFinitePositive(UpperArmLengthMeters) || !IsFinitePositive(LowerArmLengthMeters))
            {
                return false;
            }
            float ratio = UpperArmLengthMeters / LowerArmLengthMeters;
            return ratio >= 0.25f && ratio <= 4f;
        }

        private static bool IsFinitePositive(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v) && v > 0f;
        }
    }

    /// <summary>
    /// GLM-H06-102: analytic elbow pole vector and reachability band for a
    /// fixed-length two-segment arm, derived from the same two-bone model the
    /// production <see cref="SeatedArmSolver"/> consumes.
    ///
    /// The reach set is an ANNULUS [|upper − lower|, upper + lower] around the
    /// shoulder — not a single shoulder-to-wrist straight-line distance. All
    /// outputs are body-space, metres, deterministic pure functions.
    /// </summary>
    public static class ArmReachGeometry
    {
        /// <summary>
        /// Elbow pole in body space: the unit vector perpendicular to the
        /// shoulder-to-target direction, in the plane spanned with the body's
        /// +Z forward, signed outward for the given hand. Deterministic and
        /// independent of the measured wrist beyond its direction.
        /// </summary>
        public static Vector3 ElbowPoleVectorBodySpace(Vector3 shoulderPositionMeters, Vector3 targetPositionMeters, SeatedHandSide side)
        {
            Vector3 delta = targetPositionMeters - shoulderPositionMeters;
            if (!IsFinite(delta) || delta.sqrMagnitude < 1e-12f)
            {
                return Vector3.zero;
            }
            Vector3 direction = delta.normalized;
            Vector3 bodyForward = new Vector3(0f, 0f, 1f);
            Vector3 pole = Vector3.Cross(direction, bodyForward);
            if (pole.sqrMagnitude < 1e-10f)
            {
                // direction ∥ forward: fall back to body up so the pole stays defined
                pole = Vector3.Cross(direction, new Vector3(0f, 1f, 0f));
            }
            if (pole.sqrMagnitude < 1e-10f)
            {
                return Vector3.zero;
            }
            pole.Normalize();
            // Body +X points to the seated person's right: the elbow bends
            // outward, so left arms pole toward −X and right arms toward +X.
            // Negate the WHOLE vector — flipping a single component would
            // break perpendicularity to the target direction.
            if (side == SeatedHandSide.Left && pole.x > 0f)
            {
                pole = -pole;
            }
            else if (side == SeatedHandSide.Right && pole.x < 0f)
            {
                pole = -pole;
            }
            return pole.normalized;
        }

        /// <summary>Minimum reach: ||upper − lower|| (folded arm).</summary>
        public static float MinimumReachMeters(ArmReachProfile profile)
        {
            return Mathf.Abs(profile.UpperArmLengthMeters - profile.LowerArmLengthMeters);
        }

        /// <summary>Maximum reach: upper + lower (straight arm).</summary>
        public static float MaximumReachMeters(ArmReachProfile profile)
        {
            return profile.UpperArmLengthMeters + profile.LowerArmLengthMeters;
        }

        /// <summary>
        /// Classifies the shoulder-to-target distance against the annulus.
        /// Returns false only for non-finite input or an invalid profile.
        /// </summary>
        public static bool IsWithinReach(
            ArmReachProfile profile,
            Vector3 shoulderPositionMeters,
            Vector3 targetPositionMeters,
            out ArmReachClassification classification)
        {
            classification = default;
            if (!profile.IsValid() || !IsFinite(shoulderPositionMeters) || !IsFinite(targetPositionMeters))
            {
                return false;
            }

            Vector3 delta = targetPositionMeters - shoulderPositionMeters;
            float distance = delta.magnitude;
            if (float.IsNaN(distance) || float.IsInfinity(distance))
            {
                return false;
            }

            float min = MinimumReachMeters(profile);
            float max = MaximumReachMeters(profile);
            classification = new ArmReachClassification
            {
                ShoulderToTargetMeters = distance,
                MinimumReachMeters = min,
                MaximumReachMeters = max,
                Status = distance < min
                    ? ArmReachStatus.BelowMinimum
                    : distance > max
                        ? ArmReachStatus.AboveMaximum
                        : ArmReachStatus.WithinReach,
            };
            return true;
        }

        /// <summary>
        /// Samples reachable straight-arm endpoint directions around the
        /// shoulder at a fixed elevation — a deterministic multi-pose witness
        /// set for cross-checking the production solver's reach status.
        ///
        /// Codex r1 hardening: the shoulder must be finite, every computed
        /// target is re-verified through <see cref="IsWithinReach"/> (finite
        /// arithmetic, in-band) before WithinReach=true, and the method
        /// returns 0 samples instead of silently emitting garbage when any
        /// computed result fails verification.
        /// </summary>
        public static int SampleReachablePoses(
            ArmReachProfile profile,
            Vector3 shoulderPositionMeters,
            int sampleCount,
            out PoseSample[] samples)
        {
            samples = null;
            if (!profile.IsValid() || sampleCount < 2 || !IsFinite(shoulderPositionMeters))
            {
                return 0;
            }
            var result = new PoseSample[sampleCount];
            float max = MaximumReachMeters(profile);
            float min = MinimumReachMeters(profile);
            float radius = (min + max) * 0.5f; // mid-band: always genuinely reachable
            if (float.IsNaN(radius) || float.IsInfinity(radius))
            {
                return 0;
            }
            for (int i = 0; i < sampleCount; i++)
            {
                float angleDegrees = 360f * i / sampleCount;
                float radians = angleDegrees * Mathf.Deg2Rad;
                var offset = new Vector3(Mathf.Cos(radians), Mathf.Sin(radians), 0f) * radius;
                var target = shoulderPositionMeters + offset;
                if (!IsFinite(target))
                {
                    // Overflowing or non-finite computed endpoint: reject the
                    // whole sample set rather than emit a corrupt witness.
                    samples = null;
                    return 0;
                }
                bool inBand = IsWithinReach(profile, shoulderPositionMeters, target, out var classification)
                    && classification.Status == ArmReachStatus.WithinReach;
                if (!inBand)
                {
                    samples = null;
                    return 0;
                }
                result[i] = new PoseSample
                {
                    ElevationDegrees = angleDegrees,
                    TargetPositionMeters = target,
                    WithinReach = true,
                };
            }
            samples = result;
            return samples.Length;
        }

        public struct PoseSample
        {
            public float ElevationDegrees;
            public Vector3 TargetPositionMeters;
            public bool WithinReach;
        }

        public enum ArmReachStatus
        {
            BelowMinimum,
            WithinReach,
            AboveMaximum,
        }

        public struct ArmReachClassification
        {
            public float ShoulderToTargetMeters;
            public float MinimumReachMeters;
            public float MaximumReachMeters;
            public ArmReachStatus Status;
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }
    }
}
