using System;
using Neuralife.VirtualHand;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>Landmarks used by the ISB Part II shoulder/elbow/forearm definitions.</summary>
    public enum UpperLimbAnatomicalLandmarkId
    {
        C7 = 0,
        T8 = 1,
        IJ = 2,
        PX = 3,
        SC = 4,
        AC = 5,
        TS = 6,
        AI = 7,
        AA = 8,
        GH = 9,
        EL = 10,
        EM = 11,
        RS = 12,
        US = 13,
        MC2HeadCenter = 14,
        MC3HeadCenter = 15,
        MC3BaseMidpoint = 16,
        MC5HeadCenter = 17
    }

    [Serializable]
    public struct UpperLimbAnatomicalLandmarkObservation
    {
        public UpperLimbAnatomicalLandmarkId id;
        public bool isValid;
        public Vector3 positionSourceM;
    }

    /// <summary>
    /// One sourced landmark capture. Positions use metres in sourceFrameId and are
    /// rigidly mapped to the pelvis body frame by sourceToBodyRotation/sourceOriginBodyM.
    /// </summary>
    [Serializable]
    public sealed class UpperLimbAnatomicalLandmarkSet
    {
        public const string ExpectedBodyFrameConventionId =
            "pelvis-origin/metres/+X-wearer-right/+Y-up/+Z-forward";

        public int schemaVersion = 2;
        public SeatedHandSide side;
        public UpperLimbAxisCalibrationProvenance provenance;
        public string calibrationId;
        public string sourceId;
        public string sourceFrameId;
        public string bodyFrameConventionId = ExpectedBodyFrameConventionId;
        public string calibrationPoseId;
        public string evidenceReference;
        public bool syntheticFixture;
        public Vector3 sourceOriginBodyM;
        public Quaternion sourceToBodyRotation = Quaternion.identity;
        public UpperLimbAnatomicalLandmarkObservation[] landmarks;

        public bool TryValidate(out string error)
        {
            error = null;
            if (schemaVersion != 1 && schemaVersion != 2)
            {
                error = "Unsupported anatomical landmark schema version.";
                return false;
            }
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
            {
                error = "A left or right side is required.";
                return false;
            }
            if (provenance != UpperLimbAxisCalibrationProvenance.AnatomicalLandmarks &&
                provenance != UpperLimbAxisCalibrationProvenance.ManualEdit)
            {
                error = "This landmark builder accepts AnatomicalLandmarks or ManualEdit provenance only.";
                return false;
            }
            if (syntheticFixture && provenance != UpperLimbAxisCalibrationProvenance.ManualEdit)
            {
                error = "Synthetic fixtures must retain ManualEdit provenance.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(calibrationId) || string.IsNullOrWhiteSpace(sourceId) ||
                string.IsNullOrWhiteSpace(sourceFrameId) || string.IsNullOrWhiteSpace(calibrationPoseId) ||
                string.IsNullOrWhiteSpace(evidenceReference))
            {
                error = "Calibration ID, source ID/frame, capture pose, and evidence reference are required.";
                return false;
            }
            if (bodyFrameConventionId != ExpectedBodyFrameConventionId)
            {
                error = "The landmark set must explicitly map to the pelvis body-frame convention.";
                return false;
            }
            if (!IsFinite(sourceOriginBodyM) || !IsFinite(sourceToBodyRotation) ||
                sourceToBodyRotation.x * sourceToBodyRotation.x +
                sourceToBodyRotation.y * sourceToBodyRotation.y +
                sourceToBodyRotation.z * sourceToBodyRotation.z +
                sourceToBodyRotation.w * sourceToBodyRotation.w <= 0.000001f)
            {
                error = "The source-to-body rigid transform is invalid.";
                return false;
            }
            if (landmarks == null || landmarks.Length == 0)
            {
                error = "No anatomical landmark observations were supplied.";
                return false;
            }
            for (int i = 0; i < landmarks.Length; i++)
            {
                if (!Enum.IsDefined(typeof(UpperLimbAnatomicalLandmarkId), landmarks[i].id))
                {
                    error = "An observation contains an unknown anatomical landmark ID.";
                    return false;
                }
                if (schemaVersion == 1 && landmarks[i].id > UpperLimbAnatomicalLandmarkId.US)
                {
                    error = "Hand landmarks require anatomical landmark schema version 2.";
                    return false;
                }
                for (int j = 0; j < i; j++)
                {
                    if (landmarks[j].id == landmarks[i].id)
                    {
                        error = "Landmark " + landmarks[i].id + " occurs more than once.";
                        return false;
                    }
                }
                if (landmarks[i].isValid && !IsFinite(landmarks[i].positionSourceM))
                {
                    error = "Landmark " + landmarks[i].id + " contains a non-finite position.";
                    return false;
                }
            }
            if (schemaVersion == 2)
            {
                UpperLimbAnatomicalLandmarkId[] requiredHandLandmarks =
                {
                    UpperLimbAnatomicalLandmarkId.MC2HeadCenter,
                    UpperLimbAnatomicalLandmarkId.MC3HeadCenter,
                    UpperLimbAnatomicalLandmarkId.MC3BaseMidpoint,
                    UpperLimbAnatomicalLandmarkId.MC5HeadCenter
                };
                for (int i = 0; i < requiredHandLandmarks.Length; i++)
                {
                    bool found = false;
                    for (int j = 0; j < landmarks.Length; j++)
                    {
                        if (landmarks[j].id != requiredHandLandmarks[i])
                            continue;
                        found = landmarks[j].isValid;
                        break;
                    }
                    if (!found)
                    {
                        error = "Schema version 2 requires valid hand landmark " +
                                requiredHandLandmarks[i] + ".";
                        return false;
                    }
                }
            }
            return true;
        }

        public bool TryGetBodyPosition(
            UpperLimbAnatomicalLandmarkId id, out Vector3 positionBodyM, out string error)
        {
            positionBodyM = default;
            if (!TryValidate(out error))
                return false;

            int found = -1;
            for (int i = 0; i < landmarks.Length; i++)
            {
                if (landmarks[i].id != id)
                    continue;
                if (found >= 0)
                {
                    error = "Landmark " + id + " occurs more than once.";
                    return false;
                }
                found = i;
            }
            if (found < 0 || !landmarks[found].isValid)
            {
                error = "Required landmark " + id + " is missing or invalid.";
                return false;
            }

            Vector3 sourcePosition = landmarks[found].positionSourceM;
            if (!IsFinite(sourcePosition))
            {
                error = "Landmark " + id + " contains a non-finite position.";
                return false;
            }
            positionBodyM = sourceOriginBodyM + sourceToBodyRotation.normalized * sourcePosition;
            if (!IsFinite(positionBodyM))
            {
                positionBodyM = default;
                error = "Landmark " + id + " mapped to a non-finite body position.";
                return false;
            }
            error = null;
            return true;
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public enum UpperLimbFrameHandedness
    {
        Degenerate = 0,
        RightHanded = 1,
        LeftHanded = -1
    }

    /// <summary>
    /// Anatomical segment frame as three explicit axes. The ISB Part II convention
    /// can be left-handed, so it is intentionally not collapsed into a Quaternion.
    /// </summary>
    [Serializable]
    public struct UpperLimbAnatomicalSegmentFrame
    {
        public string conventionId;
        public Vector3 originBodyM;
        public Vector3 axisXBody;
        public Vector3 axisYBody;
        public Vector3 axisZBody;
        public UpperLimbFrameHandedness handedness;

        public bool IsValid
        {
            get
            {
                if (string.IsNullOrWhiteSpace(conventionId) || !IsFinite(originBodyM) ||
                    !IsUnit(axisXBody) || !IsUnit(axisYBody) || !IsUnit(axisZBody) ||
                    Mathf.Abs(Vector3.Dot(axisXBody, axisYBody)) > 0.001f ||
                    Mathf.Abs(Vector3.Dot(axisXBody, axisZBody)) > 0.001f ||
                    Mathf.Abs(Vector3.Dot(axisYBody, axisZBody)) > 0.001f)
                    return false;

                float determinant = Vector3.Dot(Vector3.Cross(axisXBody, axisYBody), axisZBody);
                UpperLimbFrameHandedness computed = Mathf.Abs(determinant) < 0.95f
                    ? UpperLimbFrameHandedness.Degenerate
                    : determinant > 0f
                        ? UpperLimbFrameHandedness.RightHanded
                        : UpperLimbFrameHandedness.LeftHanded;
                return handedness == computed;
            }
        }

        /// <summary>Converts only a proper right-handed frame to Unity's quaternion representation.</summary>
        public bool TryGetQuaternionBody(out Quaternion rotationBody)
        {
            rotationBody = Quaternion.identity;
            if (!IsValid || handedness != UpperLimbFrameHandedness.RightHanded)
                return false;
            rotationBody = Quaternion.LookRotation(axisZBody, axisYBody);
            return IsFinite(rotationBody);
        }

        /// <summary>
        /// Returns the proper quaternion used for relative-rotation calculations.
        /// Left-handed ISB frames retain their anatomical X/Y axes and use a fixed
        /// Z reflection, matching the delta calculation below.
        /// </summary>
        public bool TryGetProperRotationBody(out Quaternion rotationBody)
        {
            rotationBody = Quaternion.identity;
            if (!IsValid || !TryGetProperQuaternion(this, out rotationBody))
                return false;
            return IsFinite(rotationBody);
        }

        /// <summary>
        /// Computes the proper body-space rotation from a reference anatomical frame
        /// to this frame. A fixed Z-axis reflection is applied to both frames when
        /// their convention is left-handed; the relative rotation remains proper.
        /// </summary>
        public bool TryGetDeltaFrom(
            UpperLimbAnatomicalSegmentFrame referenceFrame,
            out Quaternion deltaRotationBody,
            out string error)
        {
            deltaRotationBody = Quaternion.identity;
            if (!IsValid || !referenceFrame.IsValid)
            {
                error = "Both anatomical segment frames must be valid.";
                return false;
            }
            if (!string.Equals(conventionId, referenceFrame.conventionId, StringComparison.Ordinal))
            {
                error = "Segment frame convention IDs do not match.";
                return false;
            }
            if (handedness != referenceFrame.handedness)
            {
                error = "Segment frame handedness changed; the reference cannot be used for a rotation delta.";
                return false;
            }
            if (!TryGetProperQuaternion(this, out Quaternion currentRotation) ||
                !TryGetProperQuaternion(referenceFrame, out Quaternion referenceRotation))
            {
                error = "Anatomical segment axes could not be mapped to a proper orientation.";
                return false;
            }

            deltaRotationBody = (currentRotation * Quaternion.Inverse(referenceRotation)).normalized;
            if (!IsFinite(deltaRotationBody))
            {
                deltaRotationBody = Quaternion.identity;
                error = "The anatomical frame rotation delta is non-finite.";
                return false;
            }
            error = null;
            return true;
        }

        static bool TryGetProperQuaternion(
            UpperLimbAnatomicalSegmentFrame frame, out Quaternion rotation)
        {
            rotation = Quaternion.identity;
            Vector3 properForward = frame.handedness == UpperLimbFrameHandedness.LeftHanded
                ? -frame.axisZBody : frame.axisZBody;
            rotation = Quaternion.LookRotation(properForward, frame.axisYBody);
            return IsFinite(rotation) && Vector3.Dot(rotation * Vector3.right, frame.axisXBody) >= 0.999f;
        }

        static bool IsUnit(Vector3 value) => IsFinite(value) && Mathf.Abs(value.sqrMagnitude - 1f) <= 0.001f;
        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
    }

    [Serializable]
    public sealed class UpperLimbAnatomicalFrameSet
    {
        public int schemaVersion = 2;
        public SeatedHandSide side;
        public string calibrationId;
        public string sourceId;
        public string sourceFrameId;
        public string calibrationPoseId;
        public string evidenceReference;
        public UpperLimbAxisCalibrationProvenance provenance;
        public bool syntheticFixture;
        public float humerusForearmReferenceAngleDeg;
        public UpperLimbAnatomicalSegmentFrame thorax;
        public UpperLimbAnatomicalSegmentFrame clavicle;
        public UpperLimbAnatomicalSegmentFrame scapula;
        public UpperLimbAnatomicalSegmentFrame humerusOption1;
        public UpperLimbAnatomicalSegmentFrame humerus;
        public UpperLimbAnatomicalSegmentFrame forearm;
        public bool hasHandFrame;
        public UpperLimbAnatomicalSegmentFrame hand;

        public bool IsValid => (schemaVersion == 2 || schemaVersion == 3) &&
            (schemaVersion == 2 && !hasHandFrame || schemaVersion == 3 && hasHandFrame && hand.IsValid) &&
            (side == SeatedHandSide.Left || side == SeatedHandSide.Right) &&
            !string.IsNullOrWhiteSpace(calibrationId) && !string.IsNullOrWhiteSpace(sourceId) &&
            !string.IsNullOrWhiteSpace(sourceFrameId) && !string.IsNullOrWhiteSpace(calibrationPoseId) &&
            !string.IsNullOrWhiteSpace(evidenceReference) &&
            (provenance == UpperLimbAxisCalibrationProvenance.AnatomicalLandmarks ||
             provenance == UpperLimbAxisCalibrationProvenance.ManualEdit) &&
            (!syntheticFixture || provenance == UpperLimbAxisCalibrationProvenance.ManualEdit) &&
            IsFinite(humerusForearmReferenceAngleDeg) && thorax.IsValid && clavicle.IsValid &&
            scapula.IsValid && humerusOption1.IsValid && humerus.IsValid && forearm.IsValid;

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>
    /// Maps a sourced forearm anatomical frame to the existing avatar wrist target.
    /// The calibrated wrist offset and hand orientation come from the bound avatar's
    /// captured neutral pose; runtime elbow solving and bone writing remain shared.
    /// </summary>
    [Serializable]
    public struct UpperLimbAnatomicalWristTargetCalibration
    {
        public int schemaVersion;
        public SeatedHandSide side;
        public UpperLimbAnatomicalSegmentFrame neutralForearmFrame;
        public Vector3 wristOffsetFromForearmOriginBodyM;
        public Quaternion neutralWristRotationBody;
        public UpperLimbAxisCalibrationProvenance provenance;
        public string calibrationId;
        public string sourceId;
        public string sourceFrameId;
        public string calibrationPoseId;
        public string evidenceReference;
        public string avatarPoseId;
        public bool syntheticFixture;

        public bool IsValid => schemaVersion == 1 &&
            (side == SeatedHandSide.Left || side == SeatedHandSide.Right) &&
            neutralForearmFrame.IsValid && IsFinite(wristOffsetFromForearmOriginBodyM) &&
            IsRotation(neutralWristRotationBody) &&
            (provenance == UpperLimbAxisCalibrationProvenance.AnatomicalLandmarks ||
             provenance == UpperLimbAxisCalibrationProvenance.ManualEdit) &&
            (!syntheticFixture || provenance == UpperLimbAxisCalibrationProvenance.ManualEdit) &&
            !string.IsNullOrWhiteSpace(calibrationId) && !string.IsNullOrWhiteSpace(sourceId) &&
            !string.IsNullOrWhiteSpace(sourceFrameId) && !string.IsNullOrWhiteSpace(calibrationPoseId) &&
            !string.IsNullOrWhiteSpace(evidenceReference) && !string.IsNullOrWhiteSpace(avatarPoseId);

        public static bool TryCreate(
            UpperLimbAnatomicalFrameSet neutralFrames,
            Vector3 neutralWristPositionBodyM,
            Quaternion neutralWristRotationBody,
            string avatarPoseId,
            out UpperLimbAnatomicalWristTargetCalibration calibration,
            out string error)
        {
            calibration = default;
            if (neutralFrames == null || !neutralFrames.IsValid)
            {
                error = "A valid neutral anatomical frame set is required.";
                return false;
            }
            if (!IsFinite(neutralWristPositionBodyM) || !IsRotation(neutralWristRotationBody))
            {
                error = "The bound avatar wrist pose must be finite and have a nonzero rotation.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(avatarPoseId))
            {
                error = "The avatar's current pose ID is required for neutral retargeting.";
                return false;
            }

            calibration = new UpperLimbAnatomicalWristTargetCalibration
            {
                schemaVersion = 1,
                side = neutralFrames.side,
                neutralForearmFrame = neutralFrames.forearm,
                wristOffsetFromForearmOriginBodyM =
                    neutralWristPositionBodyM - neutralFrames.forearm.originBodyM,
                neutralWristRotationBody = neutralWristRotationBody.normalized,
                provenance = neutralFrames.provenance,
                calibrationId = neutralFrames.calibrationId,
                sourceId = neutralFrames.sourceId,
                sourceFrameId = neutralFrames.sourceFrameId,
                calibrationPoseId = neutralFrames.calibrationPoseId,
                evidenceReference = neutralFrames.evidenceReference,
                avatarPoseId = avatarPoseId.Trim(),
                syntheticFixture = neutralFrames.syntheticFixture
            };
            if (!calibration.IsValid)
            {
                calibration = default;
                error = "The anatomical wrist-target calibration failed validation.";
                return false;
            }
            error = null;
            return true;
        }

        public bool TryMap(
            UpperLimbAnatomicalFrameSet currentFrames,
            out Vector3 wristPositionBodyM,
            out Quaternion wristRotationBody,
            out string error)
        {
            wristPositionBodyM = default;
            wristRotationBody = Quaternion.identity;
            if (!IsValid || currentFrames == null || !currentFrames.IsValid)
            {
                error = "A valid neutral calibration and current anatomical frame set are required.";
                return false;
            }
            if (currentFrames.side != side ||
                currentFrames.provenance != provenance ||
                currentFrames.syntheticFixture != syntheticFixture ||
                !string.Equals(currentFrames.calibrationId, calibrationId, StringComparison.Ordinal) ||
                !string.Equals(currentFrames.sourceId, sourceId, StringComparison.Ordinal) ||
                !string.Equals(currentFrames.sourceFrameId, sourceFrameId, StringComparison.Ordinal) ||
                !string.Equals(currentFrames.calibrationPoseId, calibrationPoseId, StringComparison.Ordinal) ||
                !string.Equals(currentFrames.evidenceReference, evidenceReference, StringComparison.Ordinal))
            {
                error = "Current anatomical frames do not match this side's neutral source calibration.";
                return false;
            }
            if (!currentFrames.forearm.TryGetDeltaFrom(
                    neutralForearmFrame, out Quaternion forearmDeltaBody, out error))
                return false;

            wristPositionBodyM = currentFrames.forearm.originBodyM +
                forearmDeltaBody * wristOffsetFromForearmOriginBodyM;
            wristRotationBody = (forearmDeltaBody * neutralWristRotationBody).normalized;
            if (!IsFinite(wristPositionBodyM) || !IsRotation(wristRotationBody))
            {
                wristPositionBodyM = default;
                wristRotationBody = Quaternion.identity;
                error = "The mapped anatomical wrist target is non-finite.";
                return false;
            }
            error = null;
            return true;
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static bool IsRotation(Quaternion value) => IsFinite(value) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;
    }

    /// <summary>
    /// Builds the right-side ISB Part II thorax, clavicle, scapula, both humerus
    /// coordinate-system options, forearm, and (for landmark schema v2) third-metacarpal
    /// hand frame from a sourced 3-D landmark capture. Left captures
    /// are mirrored into the canonical right-side definition, then the resulting
    /// axes are reflected back into the pelvis body frame. No joint angles or ROM
    /// are inferred here.
    /// </summary>
    public static class UpperLimbAnatomicalFrameBuilder
    {
        const float DirectionEpsilon = 0.000001f;
        const string ThoraxFrameId = "ISB.Wu2005.PartII.Thorax";
        const string ClavicleFrameId = "ISB.Wu2005.PartII.Clavicle";
        const string ScapulaFrameId = "ISB.Wu2005.PartII.Scapula";
        const string HumerusOption1FrameId = "ISB.Wu2005.PartII.Humerus.Option1";
        const string HumerusFrameId = "ISB.Wu2005.PartII.Humerus.Option2";
        const string ForearmFrameId = "ISB.Wu2005.PartII.Forearm";
        const string HandFrameId = "ISB.Wu2005.PartII.Hand.Metacarpal3";

        public static bool TryBuild(
            UpperLimbAnatomicalLandmarkSet landmarks,
            out UpperLimbAnatomicalFrameSet frames,
            out string error)
        {
            frames = null;
            if (landmarks == null)
            {
                error = "An anatomical landmark set is required.";
                return false;
            }
            if (!landmarks.TryValidate(out error))
            {
                return false;
            }

            if (!TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.IJ, out Vector3 ij, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.C7, out Vector3 c7, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.T8, out Vector3 t8, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.PX, out Vector3 px, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.SC, out Vector3 sc, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.AC, out Vector3 ac, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.TS, out Vector3 ts, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.AI, out Vector3 ai, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.AA, out Vector3 aa, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.GH, out Vector3 gh, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.EL, out Vector3 el, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.EM, out Vector3 em, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.RS, out Vector3 rs, out error) ||
                !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.US, out Vector3 us, out error))
                return false;

            UpperLimbAnatomicalSegmentFrame hand = default;
            bool hasHandFrame = landmarks.schemaVersion == 2;
            if (hasHandFrame &&
                (!TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.MC2HeadCenter,
                    out Vector3 mc2Head, out error) ||
                 !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.MC3HeadCenter,
                    out Vector3 mc3Head, out error) ||
                 !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.MC3BaseMidpoint,
                    out Vector3 mc3Base, out error) ||
                 !TryGetCanonical(landmarks, UpperLimbAnatomicalLandmarkId.MC5HeadCenter,
                    out Vector3 mc5Head, out error) ||
                 !TryBuildHand(mc2Head, mc3Head, mc3Base, mc5Head,
                    out hand, out error)))
                return false;

            Vector3 elbowCenter = (el + em) * 0.5f;
            if (!TryBuildThorax(ij, c7, t8, px, out UpperLimbAnatomicalSegmentFrame thorax, out error) ||
                !TryBuildClavicle(sc, ac, thorax, out UpperLimbAnatomicalSegmentFrame clavicle, out error) ||
                !TryBuildScapula(aa, ts, ai, thorax, out UpperLimbAnatomicalSegmentFrame scapula, out error) ||
                !TryBuildHumerusOption1(gh, elbowCenter, el, em, thorax,
                    out UpperLimbAnatomicalSegmentFrame humerusOption1, out error) ||
                !TryBuildHumerus(gh, elbowCenter, us, thorax, out UpperLimbAnatomicalSegmentFrame humerus,
                    out float referenceAngleDeg, out error) ||
                !TryBuildForearm(us, rs, elbowCenter, thorax,
                    out UpperLimbAnatomicalSegmentFrame forearm, out error))
                return false;

            bool mirrorBack = landmarks.side == SeatedHandSide.Left;
            if (mirrorBack)
            {
                thorax = ReflectToBody(thorax);
                clavicle = ReflectToBody(clavicle);
                scapula = ReflectToBody(scapula);
                humerusOption1 = ReflectToBody(humerusOption1);
                humerus = ReflectToBody(humerus);
                forearm = ReflectToBody(forearm);
                if (hasHandFrame)
                    hand = ReflectToBody(hand);
            }

            frames = new UpperLimbAnatomicalFrameSet
            {
                schemaVersion = hasHandFrame ? 3 : 2,
                side = landmarks.side,
                calibrationId = landmarks.calibrationId.Trim(),
                sourceId = landmarks.sourceId.Trim(),
                sourceFrameId = landmarks.sourceFrameId.Trim(),
                calibrationPoseId = landmarks.calibrationPoseId.Trim(),
                evidenceReference = landmarks.evidenceReference.Trim(),
                provenance = landmarks.provenance,
                syntheticFixture = landmarks.syntheticFixture,
                humerusForearmReferenceAngleDeg = referenceAngleDeg,
                thorax = thorax,
                clavicle = clavicle,
                scapula = scapula,
                humerusOption1 = humerusOption1,
                humerus = humerus,
                forearm = forearm,
                hasHandFrame = hasHandFrame,
                hand = hand
            };
            if (!frames.IsValid)
            {
                frames = null;
                error = "The built anatomical frame set failed orthogonality or source validation.";
                return false;
            }
            error = null;
            return true;
        }

        static bool TryBuildThorax(Vector3 ij, Vector3 c7, Vector3 t8, Vector3 px,
            out UpperLimbAnatomicalSegmentFrame frame, out string error)
        {
            Vector3 upperMidpoint = (ij + c7) * 0.5f;
            Vector3 lowerMidpoint = (t8 + px) * 0.5f;
            if (!TryDirection(upperMidpoint - lowerMidpoint, out Vector3 y))
                return Fail(ThoraxFrameId, out frame, out error);
            Vector3 planeNormal = Vector3.Cross(c7 - ij, lowerMidpoint - ij);
            if (!TryOrient(planeNormal, Vector3.right, out Vector3 z))
                return Fail(ThoraxFrameId, out frame, out error);
            if (!TryOrient(Vector3.Cross(z, y), Vector3.forward, out Vector3 x) ||
                !TryOrient(Vector3.Cross(x, z), Vector3.up, out y))
                return Fail(ThoraxFrameId, out frame, out error);
            return MakeFrame(ThoraxFrameId, ij, x, y, z, out frame, out error);
        }

        static bool TryBuildClavicle(Vector3 sc, Vector3 ac,
            UpperLimbAnatomicalSegmentFrame thorax,
            out UpperLimbAnatomicalSegmentFrame frame, out string error)
        {
            if (!TryOrient(ac - sc, Vector3.right, out Vector3 z) ||
                !TryOrient(Vector3.Cross(z, thorax.axisYBody), Vector3.forward, out Vector3 x) ||
                !TryOrient(Vector3.Cross(x, z), Vector3.up, out Vector3 y))
                return Fail(ClavicleFrameId, out frame, out error);
            return MakeFrame(ClavicleFrameId, sc, x, y, z, out frame, out error);
        }

        static bool TryBuildScapula(Vector3 aa, Vector3 ts, Vector3 ai,
            UpperLimbAnatomicalSegmentFrame thorax,
            out UpperLimbAnatomicalSegmentFrame frame, out string error)
        {
            if (!TryOrient(aa - ts, Vector3.right, out Vector3 z) ||
                !TryOrient(Vector3.Cross(ai - ts, aa - ts), thorax.axisXBody, out Vector3 x) ||
                !TryOrient(Vector3.Cross(x, z), Vector3.up, out Vector3 y))
                return Fail(ScapulaFrameId, out frame, out error);
            return MakeFrame(ScapulaFrameId, aa, x, y, z, out frame, out error);
        }

        static bool TryBuildHumerus(Vector3 gh, Vector3 elbowCenter, Vector3 ulnarStyloid,
            UpperLimbAnatomicalSegmentFrame thorax,
            out UpperLimbAnatomicalSegmentFrame frame, out float referenceAngleDeg, out string error)
        {
            frame = default;
            referenceAngleDeg = 0f;
            if (!TryDirection(gh - elbowCenter, out Vector3 y) ||
                !TryDirection(elbowCenter - ulnarStyloid, out Vector3 forearmY))
                return Fail(HumerusFrameId, out frame, out error);
            referenceAngleDeg = Vector3.Angle(y, forearmY);
            if (!TryOrient(Vector3.Cross(y, forearmY), Vector3.right, out Vector3 z) ||
                !TryOrient(Vector3.Cross(z, y), thorax.axisXBody, out Vector3 x))
                return Fail(HumerusFrameId, out frame, out error);
            return MakeFrame(HumerusFrameId, gh, x, y, z, out frame, out error);
        }

        static bool TryBuildHumerusOption1(Vector3 gh, Vector3 elbowCenter,
            Vector3 lateralEpicondyle, Vector3 medialEpicondyle,
            UpperLimbAnatomicalSegmentFrame thorax,
            out UpperLimbAnatomicalSegmentFrame frame, out string error)
        {
            frame = default;
            if (!TryDirection(gh - elbowCenter, out Vector3 y) ||
                !TryOrient(Vector3.Cross(lateralEpicondyle - medialEpicondyle,
                    gh - elbowCenter), thorax.axisXBody, out Vector3 x) ||
                !TryOrient(Vector3.Cross(y, x), Vector3.right, out Vector3 z))
                return Fail(HumerusOption1FrameId, out frame, out error);
            return MakeFrame(HumerusOption1FrameId, gh, x, y, z, out frame, out error);
        }

        static bool TryBuildForearm(Vector3 us, Vector3 rs, Vector3 elbowCenter,
            UpperLimbAnatomicalSegmentFrame thorax,
            out UpperLimbAnatomicalSegmentFrame frame, out string error)
        {
            if (!TryDirection(elbowCenter - us, out Vector3 y) ||
                !TryOrient(Vector3.Cross(rs - us, elbowCenter - us), thorax.axisXBody, out Vector3 x) ||
                !TryOrient(Vector3.Cross(y, x), Vector3.right, out Vector3 z))
                return Fail(ForearmFrameId, out frame, out error);
            return MakeFrame(ForearmFrameId, us, x, y, z, out frame, out error);
        }

        static bool TryBuildHand(Vector3 mc2Head, Vector3 mc3Head, Vector3 mc3Base,
            Vector3 mc5Head, out UpperLimbAnatomicalSegmentFrame frame, out string error)
        {
            frame = default;
            if (!TryDirection(mc3Base - mc3Head, out Vector3 y) ||
                !TryDirection(Vector3.ProjectOnPlane(mc2Head - mc5Head, y), out Vector3 z))
                return Fail(HandFrameId, out frame, out error);
            Vector3 xCandidate = Vector3.Cross(z, y);
            if (!TryDirection(xCandidate, out Vector3 x))
                return Fail(HandFrameId, out frame, out error);
            Vector3 origin = (mc3Base + mc3Head) * 0.5f;
            return MakeFrame(HandFrameId, origin, x, y, z, out frame, out error);
        }

        static bool TryGetCanonical(UpperLimbAnatomicalLandmarkSet landmarks,
            UpperLimbAnatomicalLandmarkId id, out Vector3 position, out string error)
        {
            if (!landmarks.TryGetBodyPosition(id, out position, out error))
                return false;
            if (landmarks.side == SeatedHandSide.Left)
                position.x = -position.x;
            return true;
        }

        static UpperLimbAnatomicalSegmentFrame ReflectToBody(UpperLimbAnatomicalSegmentFrame frame)
        {
            frame.originBodyM.x = -frame.originBodyM.x;
            frame.axisXBody.x = -frame.axisXBody.x;
            frame.axisYBody.x = -frame.axisYBody.x;
            frame.axisZBody.x = -frame.axisZBody.x;
            frame.handedness = GetHandedness(frame.axisXBody, frame.axisYBody, frame.axisZBody);
            return frame;
        }

        static bool MakeFrame(string id, Vector3 origin, Vector3 x, Vector3 y, Vector3 z,
            out UpperLimbAnatomicalSegmentFrame frame, out string error)
        {
            frame = new UpperLimbAnatomicalSegmentFrame
            {
                conventionId = id,
                originBodyM = origin,
                axisXBody = x,
                axisYBody = y,
                axisZBody = z,
                handedness = GetHandedness(x, y, z)
            };
            if (!frame.IsValid)
            {
                frame = default;
                error = id + " landmarks are degenerate or do not form an orthogonal frame.";
                return false;
            }
            error = null;
            return true;
        }

        static UpperLimbFrameHandedness GetHandedness(Vector3 x, Vector3 y, Vector3 z)
        {
            float determinant = Vector3.Dot(Vector3.Cross(x, y), z);
            if (!IsFinite(determinant) || Mathf.Abs(determinant) < 0.95f)
                return UpperLimbFrameHandedness.Degenerate;
            return determinant > 0f
                ? UpperLimbFrameHandedness.RightHanded
                : UpperLimbFrameHandedness.LeftHanded;
        }

        static bool TryOrient(Vector3 candidate, Vector3 directionHint, out Vector3 normalized)
        {
            if (!TryDirection(candidate, out normalized) || !TryDirection(directionHint, out Vector3 hint))
                return false;
            float alignment = Vector3.Dot(normalized, hint);
            if (Mathf.Abs(alignment) < 0.001f)
            {
                normalized = default;
                return false;
            }
            if (alignment < 0f)
                normalized = -normalized;
            return true;
        }

        static bool TryDirection(Vector3 value, out Vector3 normalized)
        {
            normalized = default;
            if (!IsFinite(value) || value.sqrMagnitude <= DirectionEpsilon)
                return false;
            normalized = value.normalized;
            return true;
        }

        static bool Fail(string frameId, out UpperLimbAnatomicalSegmentFrame frame, out string error)
        {
            frame = default;
            error = frameId + " landmark geometry is missing, collinear, or has an unresolved axis sign.";
            return false;
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
