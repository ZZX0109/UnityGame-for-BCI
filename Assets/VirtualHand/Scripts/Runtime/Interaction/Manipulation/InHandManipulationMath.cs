using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.Manipulation
{
    /// <summary>One keyed Elena fingertip or skin point expressed in world metres.</summary>
    public readonly struct InHandFingerPoint
    {
        public readonly FingerContactFinger Finger;
        public readonly Vector3 WorldPositionM;

        public InHandFingerPoint(FingerContactFinger finger, Vector3 worldPositionM)
        {
            Finger = finger;
            WorldPositionM = worldPositionM;
        }
    }

    /// <summary>
    /// Deterministic palm-local summary of one active finger constellation.
    /// The mask retains identity; rotation is present only when a non-degenerate
    /// three-finger basis was explicitly requested and recovered.
    /// </summary>
    public readonly struct InHandConstellation
    {
        public readonly bool Valid;
        public readonly uint FingerMask;
        public readonly int PointCount;
        public readonly Vector3 CentroidPalmM;
        public readonly bool HasRotation;
        public readonly Quaternion RotationPalm;
        public readonly FingerContactFinger FirstBasisFinger;
        public readonly FingerContactFinger SecondBasisFinger;
        public readonly FingerContactFinger ThirdBasisFinger;

        internal InHandConstellation(uint fingerMask, int pointCount,
            Vector3 centroidPalmM, bool hasRotation, Quaternion rotationPalm,
            FingerContactFinger firstBasisFinger,
            FingerContactFinger secondBasisFinger,
            FingerContactFinger thirdBasisFinger)
        {
            Valid = true;
            FingerMask = fingerMask;
            PointCount = pointCount;
            CentroidPalmM = centroidPalmM;
            HasRotation = hasRotation;
            RotationPalm = rotationPalm;
            FirstBasisFinger = firstBasisFinger;
            SecondBasisFinger = secondBasisFinger;
            ThirdBasisFinger = thirdBasisFinger;
        }
    }

    /// <summary>
    /// Pure rigid-pose math shared by the Stage 2 experiment and its gates.
    /// It owns no contact state, recorder, Transform or physics object.
    /// </summary>
    public static class InHandManipulationMath
    {
        /// <summary>Magnitude of the cross product, i.e. twice triangle area.</summary>
        public const float MinimumTriangleDoubleAreaM2 = 1e-5f;

        readonly struct LocalFingerPoint
        {
            public readonly FingerContactFinger Finger;
            public readonly Vector3 PositionPalmM;

            public LocalFingerPoint(FingerContactFinger finger, Vector3 positionPalmM)
            {
                Finger = finger;
                PositionPalmM = positionPalmM;
            }
        }

        /// <summary>
        /// Converts a world point through a rigid palm Pose. Transform scale is
        /// intentionally absent, so mirrored/non-unit Elena ancestry cannot
        /// contaminate metre-valued data.
        /// </summary>
        public static bool TryWorldToPalmPoint(Pose palmWorldPose, Vector3 worldPointM,
            out Vector3 pointPalmM, out string invalidReason)
        {
            pointPalmM = default;
            invalidReason = string.Empty;
            if (!PalmRelativePoseSample.IsFinite(palmWorldPose.position) ||
                !PalmRelativePoseSample.IsUsableRotation(palmWorldPose.rotation))
            {
                invalidReason = "invalid_palm_pose";
                return false;
            }
            if (!PalmRelativePoseSample.IsFinite(worldPointM))
            {
                invalidReason = "non_finite_finger_point";
                return false;
            }

            Pose normalizedPalm = new Pose(palmWorldPose.position,
                PalmRelativePoseSample.Canonicalize(palmWorldPose.rotation));
            pointPalmM = PalmRelativePoseSample.WorldToPalmPoint(normalizedPalm,
                worldPointM);
            if (!PalmRelativePoseSample.IsFinite(pointPalmM))
            {
                pointPalmM = default;
                invalidReason = "non_finite_palm_point";
                return false;
            }
            return true;
        }

        /// <summary>
        /// Builds a deterministic constellation after sorting by finger identity.
        /// Translation requires two unique points. Rotation additionally chooses
        /// the maximum-area three-finger triangle; equal areas retain enum order.
        /// </summary>
        public static bool TryBuildConstellation(Pose palmWorldPose,
            IReadOnlyList<InHandFingerPoint> worldPoints, bool requireRotation,
            out InHandConstellation constellation, out string invalidReason)
        {
            constellation = default;
            invalidReason = string.Empty;
            if (!PalmRelativePoseSample.IsFinite(palmWorldPose.position) ||
                !PalmRelativePoseSample.IsUsableRotation(palmWorldPose.rotation))
            {
                invalidReason = "invalid_palm_pose";
                return false;
            }
            if (worldPoints == null || worldPoints.Count < 2)
            {
                invalidReason = "translation_requires_two_points";
                return false;
            }
            if (requireRotation && worldPoints.Count < 3)
            {
                invalidReason = "rotation_requires_three_points";
                return false;
            }
            if (worldPoints.Count > 5)
            {
                invalidReason = "too_many_finger_points";
                return false;
            }

            var seen = new bool[5];
            var local = new List<LocalFingerPoint>(worldPoints.Count);
            uint mask = 0;
            for (int i = 0; i < worldPoints.Count; i++)
            {
                InHandFingerPoint value = worldPoints[i];
                int finger = (int)value.Finger;
                if ((uint)finger > (uint)FingerContactFinger.Little)
                {
                    invalidReason = "invalid_finger";
                    return false;
                }
                if (seen[finger])
                {
                    invalidReason = "duplicate_finger";
                    return false;
                }
                if (!TryWorldToPalmPoint(palmWorldPose, value.WorldPositionM,
                        out Vector3 pointPalmM, out invalidReason))
                    return false;

                seen[finger] = true;
                mask |= 1u << finger;
                local.Add(new LocalFingerPoint(value.Finger, pointPalmM));
            }
            local.Sort((left, right) => left.Finger.CompareTo(right.Finger));
            // Accumulate only after canonical finger ordering. Use double
            // intermediates so permutations of the same keyed inputs produce
            // byte-stable float output instead of order-dependent sums.
            double centroidX = 0d, centroidY = 0d, centroidZ = 0d;
            for (int i = 0; i < local.Count; i++)
            {
                centroidX += local[i].PositionPalmM.x;
                centroidY += local[i].PositionPalmM.y;
                centroidZ += local[i].PositionPalmM.z;
            }
            var centroid = new Vector3(
                (float)(centroidX / local.Count),
                (float)(centroidY / local.Count),
                (float)(centroidZ / local.Count));

            if (!requireRotation)
            {
                constellation = new InHandConstellation(mask, local.Count, centroid,
                    false, Quaternion.identity, local[0].Finger, local[1].Finger,
                    default);
                return true;
            }

            float bestDoubleArea = -1f;
            int bestA = -1, bestB = -1, bestC = -1;
            for (int a = 0; a < local.Count - 2; a++)
            for (int b = a + 1; b < local.Count - 1; b++)
            for (int c = b + 1; c < local.Count; c++)
            {
                Vector3 ab = local[b].PositionPalmM - local[a].PositionPalmM;
                Vector3 ac = local[c].PositionPalmM - local[a].PositionPalmM;
                float doubleArea = Vector3.Cross(ab, ac).magnitude;
                if (!PalmRelativePoseSample.IsFinite(doubleArea))
                {
                    invalidReason = "non_finite_triangle_area";
                    return false;
                }
                // Strict improvement preserves the lexicographically first
                // enum-ordered triple when areas are equal within float noise.
                if (doubleArea > bestDoubleArea + 1e-9f)
                {
                    bestDoubleArea = doubleArea;
                    bestA = a;
                    bestB = b;
                    bestC = c;
                }
            }

            if (bestA < 0 || bestDoubleArea < MinimumTriangleDoubleAreaM2)
            {
                invalidReason = "degenerate_constellation";
                return false;
            }

            Vector3 x = local[bestB].PositionPalmM - local[bestA].PositionPalmM;
            Vector3 towardThird = local[bestC].PositionPalmM -
                                  local[bestA].PositionPalmM;
            if (x.sqrMagnitude < 1e-12f)
            {
                invalidReason = "degenerate_constellation";
                return false;
            }
            x.Normalize();
            Vector3 y = towardThird - Vector3.Dot(towardThird, x) * x;
            if (y.sqrMagnitude < 1e-12f)
            {
                invalidReason = "degenerate_constellation";
                return false;
            }
            y.Normalize();
            Vector3 z = Vector3.Cross(x, y);
            if (z.sqrMagnitude < 1e-12f)
            {
                invalidReason = "degenerate_constellation";
                return false;
            }
            z.Normalize();
            Quaternion rotation = PalmRelativePoseSample.Canonicalize(
                Quaternion.LookRotation(z, y));
            if (!PalmRelativePoseSample.IsUsableRotation(rotation))
            {
                invalidReason = "invalid_constellation_rotation";
                return false;
            }

            constellation = new InHandConstellation(mask, local.Count, centroid,
                true, rotation, local[bestA].Finger, local[bestB].Finger,
                local[bestC].Finger);
            return true;
        }

        /// <summary>
        /// Solves an absolute desired object Pose in the palm frame. A changed
        /// contact set is explicitly refused; callers rebase on the actual object
        /// Pose at a finger-transfer boundary rather than introducing a jump.
        /// </summary>
        public static bool TrySolvePalmRelativeTarget(
            in InHandConstellation reference,
            in InHandConstellation current,
            Pose referenceObjectPalmPose,
            bool includeRotation,
            out Pose desiredObjectPalmPose,
            out string invalidReason)
        {
            desiredObjectPalmPose = default;
            invalidReason = string.Empty;
            if (!reference.Valid || !current.Valid)
            {
                invalidReason = "invalid_constellation";
                return false;
            }
            if (reference.FingerMask != current.FingerMask ||
                reference.PointCount != current.PointCount)
            {
                invalidReason = "contact_set_changed";
                return false;
            }
            if (!PalmRelativePoseSample.IsFinite(referenceObjectPalmPose.position) ||
                !PalmRelativePoseSample.IsUsableRotation(referenceObjectPalmPose.rotation))
            {
                invalidReason = "invalid_reference_object_pose";
                return false;
            }

            Quaternion delta = Quaternion.identity;
            if (includeRotation)
            {
                if (!reference.HasRotation || !current.HasRotation ||
                    reference.FirstBasisFinger != current.FirstBasisFinger ||
                    reference.SecondBasisFinger != current.SecondBasisFinger ||
                    reference.ThirdBasisFinger != current.ThirdBasisFinger)
                {
                    invalidReason = "rotation_basis_changed";
                    return false;
                }
                delta = PalmRelativePoseSample.Canonicalize(
                    current.RotationPalm * Quaternion.Inverse(reference.RotationPalm));
            }

            Vector3 desiredPosition = current.CentroidPalmM + delta *
                (referenceObjectPalmPose.position - reference.CentroidPalmM);
            Quaternion desiredRotation = PalmRelativePoseSample.Canonicalize(
                delta * referenceObjectPalmPose.rotation);
            if (!PalmRelativePoseSample.IsFinite(desiredPosition) ||
                !PalmRelativePoseSample.IsUsableRotation(desiredRotation))
            {
                invalidReason = "non_finite_target_pose";
                return false;
            }

            desiredObjectPalmPose = new Pose(desiredPosition, desiredRotation);
            return true;
        }

        /// <summary>Shortest angle with whole-quaternion q/-q equivalence.</summary>
        public static float QuaternionAngleRad(Quaternion first, Quaternion second) =>
            PalmRelativePoseSample.GeodesicAngleRad(first, second);
    }
}
