using System;
using Neuralife.VirtualHand;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Metrics for the elbow hinge and forearm axial-rotation subset of the
    /// anatomical elbow JCS. Carrying angle and residual swing remain explicit
    /// metrics; they are not folded into elbow flexion or pronation.
    /// </summary>
    [Serializable]
    public struct UpperLimbAnatomicalElbowMapResult
    {
        public UpperLimbJointAngles jointAngles;
        public float commonHumerusRotationDeg;
        public float elbowFlexionDeltaDeg;
        public float forearmPronationDeltaDeg;
        public float runtimeForearmPronationDeltaDeg;
        public float carryingAngleResidualDeg;
        public float forearmNonAxialResidualDeg;
    }

    /// <summary>
    /// Per-side neutral calibration that tracks humerus segment motion with the
    /// stable ISB option-1 frame, then decomposes elbow flexion around the neutral
    /// option-2 humerus Z axis and forearm axial rotation around forearm Y. Option 2
    /// is retained as a hinge reference; its pose-dependent frame delta is not used
    /// as humerus motion. This version does not infer shoulder or wrist channels.
    /// </summary>
    [Serializable]
    public struct UpperLimbAnatomicalElbowCalibration
    {
        public int schemaVersion;
        public SeatedHandSide side;
        public UpperLimbAnatomicalSegmentFrame neutralHumerusOption1Frame;
        public UpperLimbAnatomicalSegmentFrame neutralHumerusOption2Frame;
        public UpperLimbAnatomicalSegmentFrame neutralForearmFrame;
        public UpperLimbJointAngles neutralJointAngles;
        public UpperLimbAxisCalibrationProvenance provenance;
        public string calibrationId;
        public string sourceId;
        public string sourceFrameId;
        public string calibrationPoseId;
        public string evidenceReference;
        public bool syntheticFixture;

        public bool IsValid => schemaVersion == 1 &&
            (side == SeatedHandSide.Left || side == SeatedHandSide.Right) &&
            neutralHumerusOption1Frame.IsValid && neutralHumerusOption2Frame.IsValid && neutralForearmFrame.IsValid &&
            neutralJointAngles.IsFinite &&
            (provenance == UpperLimbAxisCalibrationProvenance.AnatomicalLandmarks ||
             provenance == UpperLimbAxisCalibrationProvenance.ManualEdit) &&
            (!syntheticFixture || provenance == UpperLimbAxisCalibrationProvenance.ManualEdit) &&
            !string.IsNullOrWhiteSpace(calibrationId) && !string.IsNullOrWhiteSpace(sourceId) &&
            !string.IsNullOrWhiteSpace(sourceFrameId) && !string.IsNullOrWhiteSpace(calibrationPoseId) &&
            !string.IsNullOrWhiteSpace(evidenceReference);

        public static bool TryCreate(
            UpperLimbAnatomicalFrameSet neutralFrames,
            UpperLimbJointAngles neutralJointAngles,
            out UpperLimbAnatomicalElbowCalibration calibration,
            out string error)
        {
            calibration = default;
            if (neutralFrames == null || !neutralFrames.IsValid || !neutralJointAngles.IsFinite)
            {
                error = "Valid neutral anatomical frames and finite neutral joint angles are required.";
                return false;
            }

            calibration = new UpperLimbAnatomicalElbowCalibration
            {
                schemaVersion = 1,
                side = neutralFrames.side,
                neutralHumerusOption1Frame = neutralFrames.humerusOption1,
                neutralHumerusOption2Frame = neutralFrames.humerus,
                neutralForearmFrame = neutralFrames.forearm,
                neutralJointAngles = neutralJointAngles,
                provenance = neutralFrames.provenance,
                calibrationId = neutralFrames.calibrationId,
                sourceId = neutralFrames.sourceId,
                sourceFrameId = neutralFrames.sourceFrameId,
                calibrationPoseId = neutralFrames.calibrationPoseId,
                evidenceReference = neutralFrames.evidenceReference,
                syntheticFixture = neutralFrames.syntheticFixture
            };
            if (!calibration.IsValid)
            {
                calibration = default;
                error = "The anatomical elbow calibration failed validation.";
                return false;
            }

            error = null;
            return true;
        }

        public bool TryMap(
            UpperLimbAnatomicalFrameSet currentFrames,
            out UpperLimbAnatomicalElbowMapResult result,
            out string error)
        {
            result = default;
            if (!IsValid || currentFrames == null || !currentFrames.IsValid)
            {
                error = "A valid neutral elbow calibration and current anatomical frames are required.";
                return false;
            }
            if (currentFrames.side != side ||
                !string.Equals(currentFrames.calibrationId, calibrationId, StringComparison.Ordinal) ||
                !string.Equals(currentFrames.sourceId, sourceId, StringComparison.Ordinal) ||
                !string.Equals(currentFrames.sourceFrameId, sourceFrameId, StringComparison.Ordinal) ||
                !string.Equals(currentFrames.calibrationPoseId, calibrationPoseId, StringComparison.Ordinal) ||
                !string.Equals(currentFrames.evidenceReference, evidenceReference, StringComparison.Ordinal) ||
                currentFrames.provenance != provenance ||
                currentFrames.syntheticFixture != syntheticFixture)
            {
                error = "Current elbow frames do not match this side's neutral source calibration.";
                return false;
            }

            // Option 2 supplies the calibrated hinge axis below, but its Z axis is
            // intentionally pose-dependent. Use stable option 1 to track the
            // humerus segment so forearm rotation cannot masquerade as shoulder motion.
            if (!currentFrames.humerusOption1.TryGetDeltaFrom(
                    neutralHumerusOption1Frame, out Quaternion humerusDeltaBody, out error))
                return false;
            if (!currentFrames.forearm.TryGetDeltaFrom(
                    neutralForearmFrame, out Quaternion forearmDeltaBody, out error))
                return false;

            Vector3 elbowFlexionAxisBody = neutralHumerusOption2Frame.axisZBody.normalized;
            Vector3 neutralForearmLongAxisBody = neutralForearmFrame.axisYBody.normalized;
            Vector3 currentForearmLongInNeutralBody =
                (Quaternion.Inverse(humerusDeltaBody) * currentFrames.forearm.axisYBody).normalized;
            Vector3 neutralFlexionPlaneDirection = Vector3.ProjectOnPlane(
                neutralForearmLongAxisBody, elbowFlexionAxisBody);
            Vector3 currentFlexionPlaneDirection = Vector3.ProjectOnPlane(
                currentForearmLongInNeutralBody, elbowFlexionAxisBody);
            if (!IsFinite(neutralFlexionPlaneDirection) || !IsFinite(currentFlexionPlaneDirection) ||
                neutralFlexionPlaneDirection.sqrMagnitude <= 0.0001f ||
                currentFlexionPlaneDirection.sqrMagnitude <= 0.0001f)
            {
                error = "Elbow flexion is singular because a forearm long axis is parallel to the calibrated hinge axis.";
                return false;
            }

            neutralFlexionPlaneDirection.Normalize();
            currentFlexionPlaneDirection.Normalize();
            float elbowFlexionDeltaDeg = Vector3.SignedAngle(
                neutralFlexionPlaneDirection, currentFlexionPlaneDirection,
                elbowFlexionAxisBody);
            Quaternion elbowFlexionDeltaBody = Quaternion.AngleAxis(
                elbowFlexionDeltaDeg, elbowFlexionAxisBody);
            Vector3 predictedForearmLongAxisBody =
                (elbowFlexionDeltaBody * neutralForearmLongAxisBody).normalized;
            float carryingAngleResidualDeg = Vector3.Angle(
                predictedForearmLongAxisBody, currentForearmLongInNeutralBody);

            Quaternion forearmRelativeToHumerusDelta =
                (Quaternion.Inverse(humerusDeltaBody) * forearmDeltaBody).normalized;
            Quaternion afterElbowFlexion =
                (Quaternion.Inverse(elbowFlexionDeltaBody) * forearmRelativeToHumerusDelta).normalized;
            if (!TryGetTwistAroundAxis(afterElbowFlexion, neutralForearmLongAxisBody,
                    out Quaternion forearmTwist, out float forearmPronationDeltaDeg))
            {
                error = "Forearm axial rotation could not be separated around the calibrated forearm long axis.";
                return false;
            }

            Quaternion forearmSwing = (afterElbowFlexion * Quaternion.Inverse(forearmTwist)).normalized;
            float forearmNonAxialResidualDeg = Quaternion.Angle(Quaternion.identity, forearmSwing);
            float sideSign = side == SeatedHandSide.Right ? 1f : -1f;
            float runtimeForearmPronationDeltaDeg = -sideSign * forearmPronationDeltaDeg;
            UpperLimbJointAngles target = neutralJointAngles;
            target.elbowFlexionDeg += elbowFlexionDeltaDeg;
            target.forearmPronationDeg += runtimeForearmPronationDeltaDeg;
            if (!target.IsFinite || !IsFinite(carryingAngleResidualDeg) ||
                !IsFinite(forearmNonAxialResidualDeg))
            {
                error = "The mapped anatomical elbow target contains non-finite values.";
                return false;
            }

            result = new UpperLimbAnatomicalElbowMapResult
            {
                jointAngles = target,
                commonHumerusRotationDeg = Quaternion.Angle(Quaternion.identity, humerusDeltaBody),
                elbowFlexionDeltaDeg = elbowFlexionDeltaDeg,
                forearmPronationDeltaDeg = forearmPronationDeltaDeg,
                runtimeForearmPronationDeltaDeg = runtimeForearmPronationDeltaDeg,
                carryingAngleResidualDeg = carryingAngleResidualDeg,
                forearmNonAxialResidualDeg = forearmNonAxialResidualDeg
            };
            error = null;
            return true;
        }

        /// <summary>
        /// Creates the existing versioned joint-input frame. Joint angles inferred
        /// from anatomical frames retain KinematicInference provenance; source clock,
        /// epoch, revision, and timestamp remain caller supplied.
        /// </summary>
        public bool TryCreateJointInputFrame(
            UpperLimbAnatomicalFrameSet currentFrames,
            long epoch, long revision, double timestampS, string clockId,
            out UpperLimbJointInputFrame frame,
            out UpperLimbAnatomicalElbowMapResult result,
            out string error)
        {
            frame = default;
            if (epoch < 1 || revision < 1 || !IsFinite(timestampS) || timestampS <= 0d ||
                string.IsNullOrWhiteSpace(clockId) || clockId != clockId.Trim())
            {
                result = default;
                error = "A positive epoch, revision, timestamp, and trimmed source clock ID are required.";
                return false;
            }
            if (!TryMap(currentFrames, out result, out error))
                return false;

            frame = new UpperLimbJointInputFrame
            {
                recordType = UpperLimbJointInputFrame.RecordTypeValue,
                schemaVersion = UpperLimbJointInputFrame.CurrentSchemaVersion,
                bodyFrame = UpperLimbJointInputFrame.CanonicalBodyFrame,
                angleUnit = "rad",
                elbowFlexionConventionVersion = 1,
                jointIdentitySchema = UpperLimbJointInputFrame.CanonicalJointIdentitySchema,
                side = side,
                epoch = epoch,
                revision = revision,
                timestampS = timestampS,
                clockId = clockId,
                provenance = UpperLimbInputProvenance.KinematicInference,
                sourceId = currentFrames.sourceId.Trim(),
                originalProvenance = UpperLimbInputProvenance.Unknown,
                originalSourceId = string.Empty,
                jointAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(result.jointAngles)
            };
            return true;
        }

        static bool TryGetTwistAroundAxis(
            Quaternion rotation, Vector3 axis,
            out Quaternion twist, out float signedAngleDeg)
        {
            twist = Quaternion.identity;
            signedAngleDeg = 0f;
            if (!IsRotation(rotation) || !IsDirection(axis))
                return false;

            Quaternion normalized = rotation.normalized;
            Vector3 vectorPart = new Vector3(normalized.x, normalized.y, normalized.z);
            Vector3 projectedVectorPart = Vector3.Project(vectorPart, axis.normalized);
            float normSquared = projectedVectorPart.sqrMagnitude + normalized.w * normalized.w;
            if (!IsFinite(normSquared) || normSquared <= 0.000001f)
                return false;

            float inverseNorm = 1f / Mathf.Sqrt(normSquared);
            twist = new Quaternion(
                projectedVectorPart.x * inverseNorm,
                projectedVectorPart.y * inverseNorm,
                projectedVectorPart.z * inverseNorm,
                normalized.w * inverseNorm);
            Vector3 twistVectorPart = new Vector3(twist.x, twist.y, twist.z);
            float signedAngle = 2f * Mathf.Atan2(
                Vector3.Dot(twistVectorPart, axis.normalized), twist.w) * Mathf.Rad2Deg;
            signedAngleDeg = Mathf.DeltaAngle(0f, signedAngle);
            return IsRotation(twist) && IsFinite(signedAngleDeg);
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        static bool IsRotation(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;

        static bool IsDirection(Vector3 value) => IsFinite(value) && value.sqrMagnitude > 0.000001f;
    }
}
