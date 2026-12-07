using System;
using Neuralife.VirtualHand;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Metrics for the shoulder fit, elbow hinge, forearm axial-rotation subset,
    /// and optional wrist FE/RU fit. Carrying angle and residual swing remain
    /// explicit metrics; they are not folded into elbow flexion or pronation.
    /// </summary>
    [Serializable]
    public struct UpperLimbAnatomicalElbowMapResult
    {
        public UpperLimbJointAngles jointAngles;
        public float commonHumerusRotationDeg;
        public float humerothoracicRotationDeg;
        public float shoulderOrientationResidualDeg;
        public float shoulderJacobianRankMetric;
        public float shoulderSeedDeltaDeg;
        public float wristFlexionDeltaDeg;
        public float wristDeviationDeltaDeg;
        public float wristOrientationResidualDeg;
        public float wristForearmPronationAdjustmentDeg;
        public float wristSeedDeltaDeg;
        public int shoulderSolverIterations;
        public bool shoulderMapped;
        public bool shoulderRomLimited;
        public bool wristMapped;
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
    /// as humerus motion. When calibrated with avatar geometry, the stable humerus
    /// delta is thorax-compensated and inverse-fitted to the existing shoulder FK.
    /// With a schema-v3 hand frame, wrist FE/RU are solved through the same avatar
    /// FK and quaternion wrist-orientation mapper.
    /// </summary>
    [Serializable]
    public struct UpperLimbAnatomicalElbowCalibration
    {
        public int schemaVersion;
        public SeatedHandSide side;
        public UpperLimbAnatomicalSegmentFrame neutralHumerusOption1Frame;
        public UpperLimbAnatomicalSegmentFrame neutralHumerusOption2Frame;
        public UpperLimbAnatomicalSegmentFrame neutralForearmFrame;
        public UpperLimbAnatomicalSegmentFrame neutralThoraxFrame;
        public UpperLimbJointAngles neutralJointAngles;
        public bool hasShoulderCalibration;
        public UpperLimbArmGeometry shoulderGeometry;
        public UpperLimbRomProfile shoulderRomProfile;
        public Quaternion neutralAvatarUpperRotationBody;
        public bool hasWristCalibration;
        public UpperLimbAnatomicalSegmentFrame neutralHandFrame;
        public Quaternion neutralSourceForearmRotationBody;
        public Quaternion neutralAvatarForearmRotationBody;
        public Quaternion neutralAvatarWristRotationBody;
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
            (!hasShoulderCalibration ||
                (neutralThoraxFrame.IsValid && shoulderGeometry.IsValid && shoulderGeometry.side == side &&
                 shoulderRomProfile.IsValid && IsRotation(neutralAvatarUpperRotationBody))) &&
            (!hasWristCalibration ||
                (hasShoulderCalibration && neutralHandFrame.IsValid &&
                 IsRotation(neutralSourceForearmRotationBody) &&
                 IsRotation(neutralAvatarForearmRotationBody) &&
                 IsRotation(neutralAvatarWristRotationBody))) &&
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
                neutralThoraxFrame = neutralFrames.thorax,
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

        /// <summary>
        /// Creates a combined shoulder/elbow calibration against the exact geometry,
        /// ROM profile, and FK used by the bound avatar runtime.
        /// </summary>
        public static bool TryCreate(
            UpperLimbAnatomicalFrameSet neutralFrames,
            UpperLimbJointAngles neutralJointAngles,
            UpperLimbArmGeometry geometry,
            UpperLimbRomProfile romProfile,
            out UpperLimbAnatomicalElbowCalibration calibration,
            out string error)
        {
            calibration = default;
            if (!TryCreate(neutralFrames, neutralJointAngles, out calibration, out error))
                return false;
            if (!geometry.IsValid || geometry.side != neutralFrames.side || !romProfile.IsValid)
            {
                calibration = default;
                error = "A valid same-side avatar geometry and ROM profile are required for shoulder mapping.";
                return false;
            }

            UpperLimbJointAngles acceptedNeutral = romProfile.Clamp(neutralJointAngles, out bool wasClamped);
            if (wasClamped || !acceptedNeutral.ApproximatelyEquals(neutralJointAngles, 0.0001f) ||
                !UpperLimbKinematics.TryForward(geometry, neutralJointAngles, romProfile,
                    out UpperLimbKinematicPose neutralPose, out bool fkClamped) || fkClamped)
            {
                calibration = default;
                error = "Neutral avatar joint angles must be finite, supported, and inside the supplied ROM profile.";
                return false;
            }

            calibration.hasShoulderCalibration = true;
            calibration.shoulderGeometry = geometry;
            calibration.shoulderRomProfile = romProfile;
            calibration.neutralAvatarUpperRotationBody = neutralPose.upperArmRotationBody;
            calibration.neutralAvatarForearmRotationBody = neutralPose.forearmRotationBody;
            calibration.neutralAvatarWristRotationBody = neutralPose.wristRotationBody;
            if (neutralFrames.hasHandFrame)
            {
                if (!neutralFrames.forearm.TryGetProperRotationBody(
                        out calibration.neutralSourceForearmRotationBody))
                {
                    calibration = default;
                    error = "The neutral source forearm frame could not be converted to its proper comparison rotation.";
                    return false;
                }
                calibration.neutralHandFrame = neutralFrames.hand;
                calibration.hasWristCalibration = true;
            }
            if (!calibration.IsValid)
            {
                calibration = default;
                error = "The combined anatomical shoulder/elbow calibration failed validation.";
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
            return TryMap(currentFrames, neutralJointAngles, out result, out error);
        }

        /// <summary>
        /// Maps one sample while seeding shoulder and optional wrist inverse fits
        /// from the last accepted joint state. Streaming callers should pass their
        /// previous accepted state to preserve the local solution branches.
        /// </summary>
        public bool TryMap(
            UpperLimbAnatomicalFrameSet currentFrames,
            UpperLimbJointAngles shoulderContinuitySeed,
            out UpperLimbAnatomicalElbowMapResult result,
            out string error)
        {
            result = default;
            if (!IsValid || currentFrames == null || !currentFrames.IsValid ||
                (hasShoulderCalibration && !shoulderContinuitySeed.IsFinite))
            {
                error = "A valid neutral calibration, current anatomical frames, and finite shoulder continuity seed are required.";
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
            if (hasWristCalibration && !currentFrames.hasHandFrame)
            {
                error = "A current third-metacarpal hand frame is required by this wrist calibration.";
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

            UpperLimbJointAngles mappedJoints = neutralJointAngles;
            bool shoulderMapped = false;
            float humerothoracicRotationDeg = 0f;
            float shoulderResidualDeg = 0f;
            float shoulderRankMetric = 1f;
            float shoulderSeedDeltaDeg = 0f;
            float wristFlexionDeltaDeg = 0f;
            float wristDeviationDeltaDeg = 0f;
            float wristOrientationResidualDeg = 0f;
            float wristForearmPronationAdjustmentDeg = 0f;
            float wristSeedDeltaDeg = 0f;
            int shoulderIterations = 0;
            bool shoulderRomLimited = false;
            if (hasShoulderCalibration)
            {
                if (!currentFrames.thorax.TryGetDeltaFrom(
                        neutralThoraxFrame, out Quaternion thoraxDeltaBody, out error))
                    return false;

                // Both deltas are left-acting rotations in the calibrated body frame.
                // Removing the thorax delta prevents whole-trunk motion from being
                // re-labelled as shoulder motion.
                Quaternion humerothoracicDelta =
                    (Quaternion.Inverse(thoraxDeltaBody) * humerusDeltaBody).normalized;
                humerothoracicRotationDeg = Quaternion.Angle(Quaternion.identity, humerothoracicDelta);
                Quaternion targetUpperRotationBody =
                    (humerothoracicDelta * neutralAvatarUpperRotationBody).normalized;
                UpperLimbJointAngles shoulderSeed = neutralJointAngles;
                shoulderSeed.shoulderFlexionDeg = shoulderContinuitySeed.shoulderFlexionDeg;
                shoulderSeed.shoulderAbductionDeg = shoulderContinuitySeed.shoulderAbductionDeg;
                shoulderSeed.shoulderRotationDeg = shoulderContinuitySeed.shoulderRotationDeg;
                if (!UpperLimbAnatomicalShoulderSolver.TrySolve(
                        shoulderGeometry, shoulderRomProfile, shoulderSeed,
                        targetUpperRotationBody, out UpperLimbJointAngles shoulderJoints,
                        out shoulderResidualDeg, out shoulderRankMetric, out shoulderIterations,
                        out shoulderRomLimited, out error))
                {
                    result = new UpperLimbAnatomicalElbowMapResult
                    {
                        jointAngles = neutralJointAngles,
                        commonHumerusRotationDeg = Quaternion.Angle(Quaternion.identity, humerusDeltaBody),
                        humerothoracicRotationDeg = humerothoracicRotationDeg,
                        shoulderOrientationResidualDeg = shoulderResidualDeg,
                        shoulderJacobianRankMetric = shoulderRankMetric,
                        shoulderSolverIterations = shoulderIterations,
                        shoulderMapped = false,
                        shoulderRomLimited = shoulderRomLimited
                    };
                    return false;
                }

                mappedJoints.shoulderFlexionDeg = shoulderJoints.shoulderFlexionDeg;
                mappedJoints.shoulderAbductionDeg = shoulderJoints.shoulderAbductionDeg;
                mappedJoints.shoulderRotationDeg = shoulderJoints.shoulderRotationDeg;
                shoulderSeedDeltaDeg = Mathf.Max(
                    Mathf.Abs(shoulderJoints.shoulderFlexionDeg - shoulderSeed.shoulderFlexionDeg),
                    Mathf.Abs(shoulderJoints.shoulderAbductionDeg - shoulderSeed.shoulderAbductionDeg),
                    Mathf.Abs(shoulderJoints.shoulderRotationDeg - shoulderSeed.shoulderRotationDeg));
                shoulderMapped = true;
            }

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
            UpperLimbJointAngles target = mappedJoints;
            target.elbowFlexionDeg += elbowFlexionDeltaDeg;
            target.forearmPronationDeg += runtimeForearmPronationDeltaDeg;
            bool wristMapped = false;
            if (hasWristCalibration)
            {
                if (!currentFrames.hand.TryGetDeltaFrom(
                        neutralHandFrame, out Quaternion handDeltaBody, out error))
                    return false;

                // Remove common forearm motion before mapping the hand. Convert the
                // remaining relative rotation through the neutral source and avatar
                // forearm bases so wrist FE/RU remain independent of forearm pronation.
                Quaternion wristMotionSourceBody =
                    (Quaternion.Inverse(forearmDeltaBody) * handDeltaBody).normalized;
                Quaternion wristMotionSourceLocal =
                    (Quaternion.Inverse(neutralSourceForearmRotationBody) *
                     wristMotionSourceBody * neutralSourceForearmRotationBody).normalized;
                Quaternion sourceToAvatarForearm =
                    (Quaternion.Inverse(neutralAvatarForearmRotationBody) *
                     neutralSourceForearmRotationBody).normalized;
                Quaternion wristMotionAvatarLocal =
                    (sourceToAvatarForearm * wristMotionSourceLocal *
                     Quaternion.Inverse(sourceToAvatarForearm)).normalized;

                UpperLimbJointAngles wristSeed = target;
                wristSeed.wristFlexionDeg = shoulderContinuitySeed.wristFlexionDeg;
                wristSeed.wristDeviationDeg = shoulderContinuitySeed.wristDeviationDeg;
                UpperLimbJointAngles checkedWristSeed = shoulderRomProfile.Clamp(
                    wristSeed, out bool wristSeedWasClamped);
                if (wristSeedWasClamped || !checkedWristSeed.ApproximatelyEquals(wristSeed, 0.0001f) ||
                    !UpperLimbKinematics.TryForward(shoulderGeometry, wristSeed, shoulderRomProfile,
                        out UpperLimbKinematicPose currentAvatarPose, out bool avatarPoseClamped) ||
                    avatarPoseClamped)
                {
                    error = "The mapped shoulder/elbow/forearm state or wrist continuity seed is outside the calibrated avatar ROM.";
                    return false;
                }

                Quaternion avatarNeutralForearmToWrist =
                    (Quaternion.Inverse(neutralAvatarForearmRotationBody) *
                     neutralAvatarWristRotationBody).normalized;
                Quaternion targetWristRotationBody =
                    (currentAvatarPose.forearmRotationBody * wristMotionAvatarLocal *
                     avatarNeutralForearmToWrist).normalized;
                UpperLimbWristOrientationMapResult mappedWrist =
                    UpperLimbKinematics.DecomposeWristOrientation(
                        shoulderGeometry, shoulderRomProfile, wristSeed,
                        targetWristRotationBody);
                wristOrientationResidualDeg = mappedWrist.orientationResidualDeg;
                if (!mappedWrist.IsConverged)
                {
                    error = "The anatomical wrist orientation is singular, outside calibrated ROM, or did not converge.";
                    return false;
                }

                wristForearmPronationAdjustmentDeg = Mathf.DeltaAngle(
                    target.forearmPronationDeg, mappedWrist.jointAngles.forearmPronationDeg);
                if (Mathf.Abs(wristForearmPronationAdjustmentDeg) > 0.5f)
                {
                    error = "The wrist orientation fit would change forearm pronation by " +
                            wristForearmPronationAdjustmentDeg.ToString("F3") +
                            " degrees, exceeding the 0.5-degree wrist/forearm decoupling tolerance.";
                    return false;
                }

                target.wristFlexionDeg = mappedWrist.jointAngles.wristFlexionDeg;
                target.wristDeviationDeg = mappedWrist.jointAngles.wristDeviationDeg;
                if (!UpperLimbKinematics.TryForward(shoulderGeometry, target, shoulderRomProfile,
                        out UpperLimbKinematicPose mappedWristPose, out bool wristPoseClamped) ||
                    wristPoseClamped)
                {
                    error = "The separated wrist channels do not produce a valid avatar pose inside the calibrated ROM.";
                    return false;
                }
                wristOrientationResidualDeg = Quaternion.Angle(
                    targetWristRotationBody, mappedWristPose.wristRotationBody);
                if (!IsFinite(wristOrientationResidualDeg) || wristOrientationResidualDeg > 0.5f)
                {
                    error = "The wrist FE/RU channels do not reproduce the requested anatomical wrist orientation without changing forearm pronation.";
                    return false;
                }
                wristFlexionDeltaDeg = target.wristFlexionDeg - neutralJointAngles.wristFlexionDeg;
                wristDeviationDeltaDeg = target.wristDeviationDeg - neutralJointAngles.wristDeviationDeg;
                wristSeedDeltaDeg = Mathf.Max(
                    Mathf.Abs(target.wristFlexionDeg - wristSeed.wristFlexionDeg),
                    Mathf.Abs(target.wristDeviationDeg - wristSeed.wristDeviationDeg));
                wristMapped = true;
            }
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
                humerothoracicRotationDeg = humerothoracicRotationDeg,
                shoulderOrientationResidualDeg = shoulderResidualDeg,
                shoulderJacobianRankMetric = shoulderRankMetric,
                shoulderSeedDeltaDeg = shoulderSeedDeltaDeg,
                wristFlexionDeltaDeg = wristFlexionDeltaDeg,
                wristDeviationDeltaDeg = wristDeviationDeltaDeg,
                wristOrientationResidualDeg = wristOrientationResidualDeg,
                wristForearmPronationAdjustmentDeg = wristForearmPronationAdjustmentDeg,
                wristSeedDeltaDeg = wristSeedDeltaDeg,
                shoulderSolverIterations = shoulderIterations,
                shoulderMapped = shoulderMapped,
                shoulderRomLimited = shoulderRomLimited,
                wristMapped = wristMapped,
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
            return TryCreateJointInputFrame(currentFrames, neutralJointAngles,
                epoch, revision, timestampS, clockId, out frame, out result, out error);
        }

        /// <summary>
        /// Creates a versioned input frame using a caller-supplied previous state
        /// as the shoulder and optional wrist inverse-fit seed. Preserve the
        /// caller's stream clock, epoch, revision, and timestamp in the emitted frame.
        /// </summary>
        public bool TryCreateJointInputFrame(
            UpperLimbAnatomicalFrameSet currentFrames,
            UpperLimbJointAngles shoulderContinuitySeed,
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
            if (!TryMap(currentFrames, shoulderContinuitySeed, out result, out error))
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

    /// <summary>
    /// Fits the stable, thorax-relative humerus orientation to the three shoulder
    /// channels in the production FK. It does not substitute generic Euler angles
    /// for the avatar's calibrated axis order.
    /// </summary>
    public static class UpperLimbAnatomicalShoulderSolver
    {
        const int MaximumIterations = 40;
        const float FiniteDifferenceDeg = 0.5f;
        const float MaximumStepDeg = 18f;
        const float OrientationToleranceDeg = 0.25f;
        const float SingularRankMetricThreshold = 0.00001f;

        public static bool TrySolve(
            UpperLimbArmGeometry geometry,
            UpperLimbRomProfile romProfile,
            UpperLimbJointAngles initial,
            Quaternion targetUpperRotationBody,
            out UpperLimbJointAngles solved,
            out float orientationResidualDeg,
            out float jacobianRankMetric,
            out int iterations,
            out bool romLimited,
            out string error)
        {
            solved = initial;
            orientationResidualDeg = float.PositiveInfinity;
            jacobianRankMetric = 0f;
            iterations = 0;
            romLimited = false;
            if (!geometry.IsValid || !romProfile.IsValid || !initial.IsFinite ||
                !IsRotation(targetUpperRotationBody))
            {
                error = "Valid shoulder geometry, ROM, joint angles, and target rotation are required.";
                return false;
            }

            UpperLimbJointAngles current = romProfile.Clamp(initial, out bool initialWasClamped);
            if (initialWasClamped || !current.ApproximatelyEquals(initial, 0.0001f))
            {
                error = "The neutral shoulder seed lies outside the supplied ROM profile.";
                romLimited = true;
                return false;
            }

            targetUpperRotationBody = targetUpperRotationBody.normalized;
            double damping = 0.001;
            bool encounteredLimit = false;
            for (int iteration = 0; iteration < MaximumIterations; iteration++)
            {
                iterations = iteration + 1;
                if (!UpperLimbKinematics.TryForward(geometry, current, romProfile,
                        out UpperLimbKinematicPose currentPose, out bool wasClamped) || wasClamped)
                {
                    error = "The shoulder FK rejected a candidate pose.";
                    return false;
                }

                Vector3 rotationError = RotationVector(
                    targetUpperRotationBody * Quaternion.Inverse(currentPose.upperArmRotationBody));
                orientationResidualDeg = rotationError.magnitude * Mathf.Rad2Deg;
                if (!TryBuildJacobian(geometry, romProfile, current,
                        out Vector3 column0, out Vector3 column1, out Vector3 column2,
                        out jacobianRankMetric))
                {
                    error = "The shoulder orientation Jacobian could not be evaluated.";
                    return false;
                }
                if (jacobianRankMetric <= SingularRankMetricThreshold)
                {
                    error = "Shoulder channels are locally singular; orientation is not uniquely observable at this pose.";
                    romLimited = encounteredLimit;
                    return false;
                }
                if (orientationResidualDeg <= OrientationToleranceDeg)
                {
                    solved = current;
                    romLimited = false;
                    error = null;
                    return true;
                }

                double g00 = Vector3.Dot(column0, column0);
                double g01 = Vector3.Dot(column0, column1);
                double g02 = Vector3.Dot(column0, column2);
                double g11 = Vector3.Dot(column1, column1);
                double g12 = Vector3.Dot(column1, column2);
                double g22 = Vector3.Dot(column2, column2);
                double a00 = g00 + damping;
                double a11 = g11 + damping;
                double a22 = g22 + damping;
                double r0 = Vector3.Dot(column0, rotationError);
                double r1 = Vector3.Dot(column1, rotationError);
                double r2 = Vector3.Dot(column2, rotationError);
                if (!TrySolveSymmetric3x3(a00, g01, g02, a11, g12, a22,
                        r0, r1, r2, out double step0, out double step1, out double step2))
                {
                    error = "The damped shoulder update could not be solved.";
                    return false;
                }

                double stepMagnitude = Math.Sqrt(step0 * step0 + step1 * step1 + step2 * step2);
                double maximumStepRad = MaximumStepDeg * Mathf.Deg2Rad;
                if (stepMagnitude > maximumStepRad)
                {
                    double scale = maximumStepRad / stepMagnitude;
                    step0 *= scale;
                    step1 *= scale;
                    step2 *= scale;
                }

                bool improved = false;
                for (int lineSearch = 0; lineSearch < 6; lineSearch++)
                {
                    double scale = Math.Pow(0.5, lineSearch);
                    UpperLimbJointAngles requested = current;
                    requested.shoulderFlexionDeg += (float)(step0 * scale * Mathf.Rad2Deg);
                    requested.shoulderAbductionDeg += (float)(step1 * scale * Mathf.Rad2Deg);
                    requested.shoulderRotationDeg += (float)(step2 * scale * Mathf.Rad2Deg);
                    UpperLimbJointAngles candidate = romProfile.Clamp(requested, out bool candidateClamped);
                    encounteredLimit |= candidateClamped;
                    if (!UpperLimbKinematics.TryForward(geometry, candidate, romProfile,
                            out UpperLimbKinematicPose candidatePose, out bool candidateFkClamped) ||
                        candidateFkClamped)
                        continue;

                    Vector3 candidateError = RotationVector(
                        targetUpperRotationBody * Quaternion.Inverse(candidatePose.upperArmRotationBody));
                    float candidateResidualRad = candidateError.magnitude;
                    if (candidateResidualRad < rotationError.magnitude - 0.000001f)
                    {
                        current = candidate;
                        damping = Math.Max(0.000001, damping * 0.35);
                        improved = true;
                        break;
                    }
                }

                if (!improved)
                {
                    damping *= 10.0;
                    encounteredLimit |= IsAtShoulderRomBoundary(current, romProfile, 0.01f);
                    if (damping > 1.0)
                        break;
                }
            }

            if (UpperLimbKinematics.TryForward(geometry, current, romProfile,
                    out UpperLimbKinematicPose finalPose, out _))
            {
                orientationResidualDeg = Quaternion.Angle(
                    targetUpperRotationBody, finalPose.upperArmRotationBody);
                TryBuildJacobian(geometry, romProfile, current,
                    out _, out _, out _, out jacobianRankMetric);
            }
            solved = current;
            romLimited = encounteredLimit || IsAtShoulderRomBoundary(current, romProfile, 0.01f);
            error = romLimited
                ? "Shoulder target is not reachable inside the configured ROM profile; residual=" + orientationResidualDeg.ToString("F3") + " deg."
                : "Shoulder orientation did not converge within tolerance; residual=" + orientationResidualDeg.ToString("F3") + " deg.";
            return false;
        }

        static bool TryBuildJacobian(
            UpperLimbArmGeometry geometry,
            UpperLimbRomProfile romProfile,
            UpperLimbJointAngles current,
            out Vector3 column0,
            out Vector3 column1,
            out Vector3 column2,
            out float rankMetric)
        {
            column0 = Vector3.zero;
            column1 = Vector3.zero;
            column2 = Vector3.zero;
            rankMetric = 0f;
            if (!TryColumn(0, geometry, romProfile, current, out column0) ||
                !TryColumn(1, geometry, romProfile, current, out column1) ||
                !TryColumn(2, geometry, romProfile, current, out column2))
                return false;

            double g00 = Vector3.Dot(column0, column0);
            double g01 = Vector3.Dot(column0, column1);
            double g02 = Vector3.Dot(column0, column2);
            double g11 = Vector3.Dot(column1, column1);
            double g12 = Vector3.Dot(column1, column2);
            double g22 = Vector3.Dot(column2, column2);
            double denominator = g00 * g11 * g22;
            if (double.IsNaN(denominator) || double.IsInfinity(denominator) || denominator <= 1e-12)
                return false;
            double determinant = g00 * (g11 * g22 - g12 * g12) -
                g01 * (g01 * g22 - g12 * g02) + g02 * (g01 * g12 - g11 * g02);
            rankMetric = Mathf.Clamp01((float)(determinant / denominator));
            return IsFinite(rankMetric);
        }

        static bool TryColumn(
            int shoulderDof,
            UpperLimbArmGeometry geometry,
            UpperLimbRomProfile romProfile,
            UpperLimbJointAngles current,
            out Vector3 column)
        {
            column = Vector3.zero;
            int jointIndex = shoulderDof;
            float value = current.Get(jointIndex);
            UpperLimbJointAngles plus = romProfile.Clamp(
                current.With(jointIndex, value + FiniteDifferenceDeg), out _);
            UpperLimbJointAngles minus = romProfile.Clamp(
                current.With(jointIndex, value - FiniteDifferenceDeg), out _);
            float deltaRad = (plus.Get(jointIndex) - minus.Get(jointIndex)) * Mathf.Deg2Rad;
            if (Mathf.Abs(deltaRad) < 0.000001f ||
                !UpperLimbKinematics.TryForward(geometry, plus, romProfile,
                    out UpperLimbKinematicPose plusPose, out _) ||
                !UpperLimbKinematics.TryForward(geometry, minus, romProfile,
                    out UpperLimbKinematicPose minusPose, out _))
                return false;

            column = RotationVector(
                plusPose.upperArmRotationBody * Quaternion.Inverse(minusPose.upperArmRotationBody)) / deltaRad;
            return IsFinite(column);
        }

        static bool TrySolveSymmetric3x3(
            double a00, double a01, double a02,
            double a11, double a12, double a22,
            double r0, double r1, double r2,
            out double x0, out double x1, out double x2)
        {
            double c00 = a11 * a22 - a12 * a12;
            double c01 = a02 * a12 - a01 * a22;
            double c02 = a01 * a12 - a02 * a11;
            double c11 = a00 * a22 - a02 * a02;
            double c12 = a01 * a02 - a00 * a12;
            double c22 = a00 * a11 - a01 * a01;
            double determinant = a00 * c00 + a01 * c01 + a02 * c02;
            if (double.IsNaN(determinant) || double.IsInfinity(determinant) || Math.Abs(determinant) < 1e-12)
            {
                x0 = x1 = x2 = 0.0;
                return false;
            }

            x0 = (c00 * r0 + c01 * r1 + c02 * r2) / determinant;
            x1 = (c01 * r0 + c11 * r1 + c12 * r2) / determinant;
            x2 = (c02 * r0 + c12 * r1 + c22 * r2) / determinant;
            return !double.IsNaN(x0) && !double.IsInfinity(x0) &&
                   !double.IsNaN(x1) && !double.IsInfinity(x1) &&
                   !double.IsNaN(x2) && !double.IsInfinity(x2);
        }

        static bool IsAtShoulderRomBoundary(
            UpperLimbJointAngles joints, UpperLimbRomProfile rom, float toleranceDeg) =>
            Mathf.Abs(joints.shoulderFlexionDeg - rom.shoulderFlexion.minDeg) <= toleranceDeg ||
            Mathf.Abs(joints.shoulderFlexionDeg - rom.shoulderFlexion.maxDeg) <= toleranceDeg ||
            Mathf.Abs(joints.shoulderAbductionDeg - rom.shoulderAbduction.minDeg) <= toleranceDeg ||
            Mathf.Abs(joints.shoulderAbductionDeg - rom.shoulderAbduction.maxDeg) <= toleranceDeg ||
            Mathf.Abs(joints.shoulderRotationDeg - rom.shoulderRotation.minDeg) <= toleranceDeg ||
            Mathf.Abs(joints.shoulderRotationDeg - rom.shoulderRotation.maxDeg) <= toleranceDeg;

        static Vector3 RotationVector(Quaternion rotation)
        {
            rotation = rotation.normalized;
            if (rotation.w < 0f)
                rotation = new Quaternion(-rotation.x, -rotation.y, -rotation.z, -rotation.w);
            rotation.ToAngleAxis(out float angleDeg, out Vector3 axis);
            if (angleDeg > 180f)
                angleDeg -= 360f;
            if (Mathf.Abs(angleDeg) < 0.0001f || axis.sqrMagnitude < 0.000001f)
                return Vector3.zero;
            return axis.normalized * (angleDeg * Mathf.Deg2Rad);
        }

        static bool IsRotation(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;

        static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
