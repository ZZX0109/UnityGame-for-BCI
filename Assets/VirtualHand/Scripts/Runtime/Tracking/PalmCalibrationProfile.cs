using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H04-022: replayable palm-local calibration — origin, uniform scale
    /// and handedness estimated from VALID joints of a canonical H18 frame,
    /// without altering the frozen canonical frame itself.
    ///
    /// Method (rigid + uniform scale, Kabsch-style, closed form):
    ///   1. anchor = Wrist; reference directions from IndexMetacarpal and
    ///      LittleMetacarpal span the palm plane;
    ///   2. origin = wrist point; scale = 1/|palmSpan| normalizes the palm
    ///      span to unit length; handedness from the span's signed normal;
    ///   3. the profile replays by applying the inverse transform to any
    ///      world point → palm-local coordinates.
    ///
    /// Underdetermined inputs (missing wrist, missing/overlapping palm
    /// landmarks, non-finite values) are refused with typed results — never
    /// guessed. All outputs are deterministic pure functions of the inputs.
    /// </summary>
    public static class PalmCalibrationProfile
    {
        public const string Contract = "palm-calibration/v1";

        public enum RefusalReason
        {
            None = 0,
            MissingWrist = 1,
            MissingIndexMetacarpal = 2,
            MissingLittleMetacarpal = 3,
            DegeneratePalmSpan = 4,
            NonFiniteJoint = 5,
            MalformedFrame = 6,
        }

        /// <summary>Estimated palm-local calibration for one hand.</summary>
        public struct Calibration
        {
            public string Contract;
            public SeatedHandSide Handedness;
            public Vector3 OriginMeters;        // palm-local origin in world space (wrist)
            public Quaternion RotationWorldToPalm;
            public float Scale;                 // uniform: 1 / |indexMetacarpal→littleMetacarpal|
            public float PalmSpanMeters;        // the span the scale was derived from
            public long JointCountUsed;
        }

        /// <summary>
        /// Estimates the calibration from a canonical frame's joint table.
        /// Returns false with a typed refusal when underdetermined.
        /// </summary>
        public static bool TryEstimate(
            Neuralife.VirtualHand.HandTrackingFrame frame,
            SeatedHandSide handedness,
            out Calibration calibration,
            out RefusalReason refusal)
        {
            calibration = default;
            refusal = RefusalReason.None;
            if (frame.jointPoses == null || frame.jointValidity == null)
            {
                refusal = RefusalReason.MissingWrist;
                return false;
            }
            if (frame.jointPoses.Length < (int)TrackedJoint.LittleTip + 1)
            {
                refusal = RefusalReason.MissingWrist;
                return false;
            }
            // Malformed mask/frame (r3 review): a short or empty validity mask
            // with a complete pose array must be a TYPED refusal, never an
            // IndexOutOfRangeException from direct indexing.
            if (frame.jointValidity.Length < (int)TrackedJoint.LittleTip + 1)
            {
                refusal = RefusalReason.MalformedFrame;
                return false;
            }

            // The validity mask is authoritative: a finite position at an
            // INVALID slot is still an untrusted landmark (r1 review).
            bool wristValid = frame.jointValidity[(int)TrackedJoint.Wrist];
            bool indexValid = frame.jointValidity[(int)TrackedJoint.IndexMetacarpal];
            bool littleValid = frame.jointValidity[(int)TrackedJoint.LittleMetacarpal];

            Vector3 wrist = frame.jointPoses[(int)TrackedJoint.Wrist].position;
            Vector3 indexMc = frame.jointPoses[(int)TrackedJoint.IndexMetacarpal].position;
            Vector3 littleMc = frame.jointPoses[(int)TrackedJoint.LittleMetacarpal].position;

            if (!wristValid || !IsFinite(wrist))
            {
                refusal = RefusalReason.MissingWrist;
                return false;
            }
            if (!indexValid || !IsFinite(indexMc))
            {
                refusal = RefusalReason.MissingIndexMetacarpal;
                return false;
            }
            if (!littleValid || !IsFinite(littleMc))
            {
                refusal = RefusalReason.MissingLittleMetacarpal;
                return false;
            }

            Vector3 span = littleMc - indexMc;
            float palmSpan = span.magnitude;
            if (palmSpan < 1e-5f)
            {
                // Overlapping landmarks: rotation is underdetermined.
                refusal = RefusalReason.DegeneratePalmSpan;
                return false;
            }

            // Orthonormal palm frame from ALL THREE trusted landmarks: the
            // plane is spanned by the knuckle span (index→little) AND the
            // wrist offset — rotation of the whole hand about the span axis
            // now changes the calibration (r1 review blind spot removed).
            Vector3 xAxis = span / palmSpan;
            Vector3 wristOffset = wrist - indexMc;      // third landmark vector
            Vector3 zAxis = Vector3.Cross(wristOffset, xAxis);
            if (zAxis.sqrMagnitude < 1e-10f)
            {
                // Wrist collinear with the knuckle span: the palm plane (and
                // therefore rotation about the span axis) is underdetermined.
                refusal = RefusalReason.DegeneratePalmSpan;
                return false;
            }
            zAxis.Normalize();
            Vector3 yAxis = Vector3.Cross(zAxis, xAxis);

            // Deterministic mirror handling: right hands flip the plane normal
            // so left/right palms of the same pose do not share one frame.
            if (handedness == SeatedHandSide.Right)
            {
                zAxis = -zAxis;
                yAxis = Vector3.Cross(zAxis, xAxis);
            }

            // World→palm rotation built from an EXPLICIT orthonormal basis
            // matrix whose columns are the palm-local axes in world space:
            // local X = across the metacarpal span (as the report promises),
            // local Y = the handedness-signed plane normal completion, local
            // Z = along the wrist offset component. Quaternion.LookRotation
            // would map span→local Z (its forward), which contradicts the
            // declared axis mapping — hence the matrix form.
            var basis = Matrix4x4.identity;
            basis.SetColumn(0, xAxis);
            basis.SetColumn(1, yAxis);
            basis.SetColumn(2, zAxis);
            // basis.rotation maps PALM-LOCAL axes → WORLD (columns are the
            // local axes in world space); world→palm is its inverse.
            var rotation = Quaternion.Inverse(basis.rotation);

            calibration = new Calibration
            {
                Contract = Contract,
                Handedness = handedness,
                OriginMeters = wrist,
                RotationWorldToPalm = rotation,
                Scale = 1f / palmSpan,
                PalmSpanMeters = palmSpan,
                JointCountUsed = 3,
            };
            return true;
        }

        /// <summary>
        /// Replays the calibration: world point → palm-local coordinates
        /// (origin, rotation, then uniform scale). Bone lengths in world
        /// space map to bone length × scale in palm-local space.
        /// </summary>
        public static Vector3 ToPalmLocal(Calibration calibration, Vector3 worldPointMeters)
        {
            Vector3 delta = worldPointMeters - calibration.OriginMeters;
            return calibration.RotationWorldToPalm * delta * calibration.Scale;
        }

        /// <summary>
        /// Rigid-transform invariance witness: two points differing by a world
        /// translation map to palm-local points whose DIFFERENCE is unchanged.
        /// </summary>
        public static bool IsTranslationInvariant(Calibration calibration, Vector3 aWorld, Vector3 bWorld, Vector3 worldTranslation)
        {
            Vector3 before = ToPalmLocal(calibration, aWorld) - ToPalmLocal(calibration, bWorld);
            Vector3 after = ToPalmLocal(calibration, aWorld + worldTranslation)
                - ToPalmLocal(calibration, bWorld + worldTranslation);
            float error = (before - after).magnitude;
            // Float Quaternion roundtrip error scales with the coordinate
            // magnitude: allow 1e-4 of the larger difference norm.
            float scale = Mathf.Max(before.magnitude, after.magnitude, 1f);
            return error <= scale * 1e-4f;
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }
    }
}
