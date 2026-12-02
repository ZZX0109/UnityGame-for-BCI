using System;
using Neuralife.VirtualHand.Interaction;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.Manipulation
{
    public enum PalmManipulationExperiment
    {
        Translation = 0,
        Rotation = 1,
    }

    public enum PalmObjectShape
    {
        Sphere = 0,
        Cube = 1,
        Cylinder = 2,
    }

    public enum PalmManipulationCaptureMode
    {
        DiagnosticReplay = 0,
        AcceptedRuntimeObservation = 1,
    }

    /// <summary>A rigid world pose paired with its source timestamp.</summary>
    public readonly struct TimedRigidPose
    {
        public readonly double TimestampS;
        public readonly Vector3 PositionM;
        public readonly Quaternion Rotation;

        public TimedRigidPose(double timestampS, Vector3 positionM, Quaternion rotation)
        {
            TimestampS = timestampS;
            PositionM = positionM;
            Rotation = rotation;
        }
    }

    /// <summary>Exact identity of one Host-accepted routed hand observation.</summary>
    public readonly struct RoutedHandObservationKey
    {
        public readonly FingerContactHand Hand;
        public readonly long SourceEpoch;
        public readonly long SourceRevision;
        public readonly double SourceTimestampS;

        public RoutedHandObservationKey(FingerContactHand hand, long sourceEpoch,
                                        long sourceRevision, double sourceTimestampS)
        {
            Hand = hand;
            SourceEpoch = sourceEpoch;
            SourceRevision = sourceRevision;
            SourceTimestampS = sourceTimestampS;
        }
    }

    /// <summary>Immutable caller-owned object pose and stable experiment identity.</summary>
    public readonly struct TimedObjectPoseObservation
    {
        public readonly int ObjectId;
        public readonly string TargetId;
        public readonly PalmObjectShape ObjectShape;
        public readonly TimedRigidPose WorldPose;

        public TimedObjectPoseObservation(int objectId, string targetId,
                                          PalmObjectShape objectShape,
                                          TimedRigidPose worldPose)
        {
            ObjectId = objectId;
            TargetId = targetId ?? string.Empty;
            ObjectShape = objectShape;
            WorldPose = worldPose;
        }
    }

    /// <summary>
    /// Read-only palm/object observation created only after the recorder has
    /// revalidated the exact Host frame identity and object timestamp.
    /// </summary>
    public readonly struct AcceptedRuntimeObservation
    {
        public readonly RoutedHandObservationKey HandKey;
        public readonly TimedObjectPoseObservation Object;
        public readonly PalmRelativePoseSample RelativePose;
        public readonly string InputSource;
        public readonly string TrackingOriginId;

        internal AcceptedRuntimeObservation(RoutedHandObservationKey handKey,
                                            TimedObjectPoseObservation objectObservation,
                                            PalmRelativePoseSample relativePose,
                                            string inputSource,
                                            string trackingOriginId)
        {
            HandKey = handKey;
            Object = objectObservation;
            RelativePose = relativePose;
            InputSource = inputSource ?? string.Empty;
            TrackingOriginId = trackingOriginId ?? string.Empty;
        }
    }

    /// <summary>
    /// Immutable, single-tick palm/object readback shared by translation and
    /// rotation consumers. Relative position deliberately uses only the palm
    /// world position and rotation. Elena's mirrored/non-unit FBX scale never
    /// enters the metre-valued calculation.
    /// </summary>
    public readonly struct PalmRelativePoseSample
    {
        public const string SourceReplay = "REPLAY";

        public readonly string TrajectoryId;
        public readonly string SampleId;
        public readonly long SourceEpoch;
        public readonly double TimestampS;
        public readonly FingerContactHand Hand;
        public readonly int ObjectId;
        public readonly PalmObjectShape ObjectShape;
        public readonly string SourceType;
        public readonly Vector3 PalmWorldPositionM;
        public readonly Quaternion PalmWorldRotation;
        public readonly Vector3 ObjectWorldPositionM;
        public readonly Quaternion ObjectWorldRotation;
        public readonly Vector3 PalmRelativePositionM;
        public readonly Quaternion PalmRelativeRotation;
        public readonly bool Valid;
        public readonly string InvalidReason;

        PalmRelativePoseSample(string trajectoryId, string sampleId, long sourceEpoch,
            double timestampS, FingerContactHand hand, int objectId, PalmObjectShape objectShape,
            Vector3 palmWorldPositionM, Quaternion palmWorldRotation,
            Vector3 objectWorldPositionM, Quaternion objectWorldRotation,
            Vector3 palmRelativePositionM, Quaternion palmRelativeRotation,
            bool valid, string invalidReason)
        {
            TrajectoryId = trajectoryId;
            SampleId = sampleId;
            SourceEpoch = sourceEpoch;
            TimestampS = timestampS;
            Hand = hand;
            ObjectId = objectId;
            ObjectShape = objectShape;
            SourceType = SourceReplay;
            PalmWorldPositionM = palmWorldPositionM;
            PalmWorldRotation = palmWorldRotation;
            ObjectWorldPositionM = objectWorldPositionM;
            ObjectWorldRotation = objectWorldRotation;
            PalmRelativePositionM = palmRelativePositionM;
            PalmRelativeRotation = palmRelativeRotation;
            Valid = valid;
            InvalidReason = invalidReason ?? string.Empty;
        }

        /// <summary>
        /// Reads both Transforms in one call and assigns the same timestamp to
        /// both. Consumers never pair samples by list index.
        /// </summary>
        public static bool TryCapture(string trajectoryId, string sampleId, long sourceEpoch,
            double timestampS, FingerContactHand hand, int objectId, PalmObjectShape objectShape,
            Transform palm, Transform objectTransform, double timestampToleranceS,
            out PalmRelativePoseSample sample)
        {
            if (palm == null || objectTransform == null)
            {
                sample = Invalid(trajectoryId, sampleId, sourceEpoch, timestampS, hand,
                    objectId, objectShape, "missing_transform");
                return false;
            }

            var palmPose = new TimedRigidPose(timestampS, palm.position, palm.rotation);
            var objectPose = new TimedRigidPose(timestampS, objectTransform.position,
                objectTransform.rotation);
            return TryCreate(trajectoryId, sampleId, sourceEpoch, hand, objectId, objectShape,
                palmPose, objectPose, timestampToleranceS, out sample);
        }

        /// <summary>
        /// Creates a sample only when identity, timestamps, positions and
        /// rotations form one valid rigid-pose pair. No interpolation is done.
        /// </summary>
        public static bool TryCreate(string trajectoryId, string sampleId, long sourceEpoch,
            FingerContactHand hand, int objectId, PalmObjectShape objectShape,
            in TimedRigidPose palmPose, in TimedRigidPose objectPose,
            double timestampToleranceS, out PalmRelativePoseSample sample)
        {
            double timestamp = palmPose.TimestampS;
            string reason = ValidateIdentity(trajectoryId, sampleId, sourceEpoch, hand,
                objectId, objectShape, timestampToleranceS);
            if (reason == null && (!IsFinite(palmPose.TimestampS) ||
                                   !IsFinite(objectPose.TimestampS) ||
                                   palmPose.TimestampS < 0d || objectPose.TimestampS < 0d))
                reason = "invalid_timestamp";
            if (reason == null && Math.Abs(palmPose.TimestampS - objectPose.TimestampS) >
                timestampToleranceS)
                reason = "pose_timestamp_mismatch";
            if (reason == null && (!IsFinite(palmPose.PositionM) ||
                                   !IsFinite(objectPose.PositionM)))
                reason = "non_finite_position";
            if (reason == null && (!IsUsableRotation(palmPose.Rotation) ||
                                   !IsUsableRotation(objectPose.Rotation)))
                reason = "invalid_rotation";

            if (reason != null)
            {
                sample = Invalid(trajectoryId, sampleId, sourceEpoch, timestamp, hand,
                    objectId, objectShape, reason);
                return false;
            }

            Quaternion palmRotation = Canonicalize(palmPose.Rotation);
            Quaternion objectRotation = Canonicalize(objectPose.Rotation);
            var relative = ToPalmFrame(
                new Pose(palmPose.PositionM, palmRotation),
                new Pose(objectPose.PositionM, objectRotation));
            Vector3 relativePosition = relative.position;
            Quaternion relativeRotation = relative.rotation;
            if (!IsFinite(relativePosition) || !IsUsableRotation(relativeRotation))
            {
                sample = Invalid(trajectoryId, sampleId, sourceEpoch, timestamp, hand,
                    objectId, objectShape, "non_finite_relative_pose");
                return false;
            }

            sample = new PalmRelativePoseSample(trajectoryId, sampleId, sourceEpoch,
                timestamp, hand, objectId, objectShape, palmPose.PositionM, palmRotation,
                objectPose.PositionM, objectRotation, relativePosition, relativeRotation,
                true, string.Empty);
            return true;
        }

        internal static Vector3 WorldToPalmPoint(Pose palm, Vector3 worldPointM) =>
            Quaternion.Inverse(palm.rotation) * (worldPointM - palm.position);

        internal static Pose ToPalmFrame(Pose palm, Pose value) =>
            new Pose(WorldToPalmPoint(palm, value.position),
                Canonicalize(Quaternion.Inverse(palm.rotation) * value.rotation));

        public static float GeodesicAngleRad(Quaternion a, Quaternion b)
        {
            if (!IsUsableRotation(a) || !IsUsableRotation(b))
                return float.NaN;
            a = Quaternion.Normalize(a);
            b = Quaternion.Normalize(b);
            Quaternion delta = Canonicalize(Quaternion.Inverse(a) * b);
            float vectorLength = Mathf.Sqrt(delta.x * delta.x + delta.y * delta.y +
                                             delta.z * delta.z);
            return 2f * Mathf.Atan2(vectorLength, Mathf.Abs(delta.w));
        }

        /// <summary>Shortest axis-angle with whole-quaternion q/-q equivalence.</summary>
        public static bool TryShortestAxisAngle(Quaternion value, out Vector3 axis,
            out float angleRad)
        {
            axis = Vector3.zero;
            angleRad = 0f;
            if (!IsUsableRotation(value))
                return false;
            Quaternion q = Canonicalize(value);
            float vectorLength = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z);
            angleRad = 2f * Mathf.Atan2(vectorLength, Mathf.Abs(q.w));
            if (vectorLength < 1e-7f)
                return false;
            axis = new Vector3(q.x, q.y, q.z) / vectorLength;
            return true;
        }

        public static Quaternion Canonicalize(Quaternion value)
        {
            if (!IsUsableRotation(value))
                return value;
            Quaternion normalized = Quaternion.Normalize(value);
            const float signEpsilon = 1e-7f;
            bool negate = normalized.w < -signEpsilon ||
                (Mathf.Abs(normalized.w) <= signEpsilon &&
                 (normalized.x < -signEpsilon ||
                  (Mathf.Abs(normalized.x) <= signEpsilon &&
                   (normalized.y < -signEpsilon ||
                    (Mathf.Abs(normalized.y) <= signEpsilon &&
                     normalized.z < 0f)))));
            return negate ? Negate(normalized) : normalized;
        }

        static string ValidateIdentity(string trajectoryId, string sampleId, long sourceEpoch,
            FingerContactHand hand, int objectId, PalmObjectShape shape,
            double timestampToleranceS)
        {
            if (string.IsNullOrWhiteSpace(trajectoryId)) return "missing_trajectory_id";
            if (string.IsNullOrWhiteSpace(sampleId)) return "missing_sample_id";
            if (sourceEpoch <= 0) return "invalid_source_epoch";
            if ((uint)hand > (uint)FingerContactHand.Right) return "invalid_hand";
            if (objectId <= 0) return "invalid_object_id";
            if ((uint)shape > (uint)PalmObjectShape.Cylinder) return "invalid_object_shape";
            if (!IsFinite(timestampToleranceS) || timestampToleranceS < 0d)
                return "invalid_timestamp_tolerance";
            return null;
        }

        static PalmRelativePoseSample Invalid(string trajectoryId, string sampleId,
            long sourceEpoch, double timestampS, FingerContactHand hand, int objectId,
            PalmObjectShape objectShape, string reason) =>
            new PalmRelativePoseSample(trajectoryId, sampleId, sourceEpoch, timestampS,
                hand, objectId, objectShape, default, default, default, default,
                default, default, false, reason);

        static Quaternion Negate(Quaternion q) =>
            new Quaternion(-q.x, -q.y, -q.z, -q.w);

        public static bool IsUsableRotation(Quaternion q)
        {
            float norm = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return IsFinite(q.x) && IsFinite(q.y) && IsFinite(q.z) && IsFinite(q.w) &&
                   norm > 1e-12f && IsFinite(norm);
        }

        public static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        public static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);
        public static bool IsFinite(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
