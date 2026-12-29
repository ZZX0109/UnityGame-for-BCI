using System;
using UnityEngine;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Describes where an upper-limb pose came from. Simulated and inferred
    /// values are deliberately distinct from values measured by a device.
    /// </summary>
    public enum UpperLimbInputProvenance
    {
        Unknown = 0,
        Preset = 1,
        Simulated = 2,
        Replay = 3,
        DeviceEstimate = 4,
        SensorMeasured = 5,
        KinematicInference = 6,
        Assistance = 7
    }

    public enum UpperLimbInputFrameStatus
    {
        None = 0,
        Fresh = 1,
        StaleHeld = 2
    }

    public enum UpperLimbInputFrameReceiptKind
    {
        Accepted = 0,
        SourceChanged = 1,
        Rejected = 2,
        TrackingLost = 3,
        TrackingRecovered = 4,
        StreamEnded = 5
    }

    public enum UpperLimbIkStatus
    {
        InvalidInput = 0,
        Converged = 1,
        BestEffort = 2,
        PositionClamped = 3
    }

    public enum UpperLimbTrunkMode
    {
        FixedReference = 0,
        FreeReference = 1,
        CompensationRecord = 2
    }

    public enum UpperLimbCollisionStatus
    {
        NotEvaluated = 0,
        Clear = 1,
        Contact = 2,
        Penetration = 3,
        InvalidSample = 4
    }

    public enum UpperLimbControlEventKind
    {
        ControlGrantAcquired = 0,
        ControlGrantLost = 1,
        InputRejected = 2,
        InputRecovered = 3,
        MotionPaused = 4,
        MotionResumed = 5,
        MotionCancelled = 6,
        PoseReset = 7,
        ProvenanceChanged = 8,
        TrunkModeChanged = 9,
        PoseRestored = 10,
        SafeRecoveryRequested = 11,
        CollisionMotionLimited = 12,
        CollisionMotionReleased = 13,
        AssistanceChanged = 14,
        HandProviderRouteBound = 15,
        HandProviderRouteReleased = 16,
        InputFrameAccepted = 17,
        InputFrameSourceChanged = 18,
        InputFrameRejected = 19,
        InputFrameTrackingLost = 20,
        InputFrameTrackingRecovered = 21,
        InputFrameEnded = 22
    }

    [Flags]
    public enum UpperLimbJointLimitMask
    {
        None = 0,
        ShoulderFlexion = 1 << 0,
        ShoulderAbduction = 1 << 1,
        ShoulderRotation = 1 << 2,
        ElbowFlexion = 1 << 3,
        ForearmPronation = 1 << 4,
        WristFlexion = 1 << 5,
        WristDeviation = 1 << 6,
        ClavicleProtraction = 1 << 7,
        ClavicleElevation = 1 << 8,
        ClavicleAxialRotation = 1 << 9
    }

    /// <summary>Inclusive angular interval in degrees.</summary>
    [Serializable]
    public struct UpperLimbAngleRange
    {
        public float minDeg;
        public float maxDeg;

        public UpperLimbAngleRange(float min, float max)
        {
            minDeg = min;
            maxDeg = max;
        }

        public bool IsValid => IsFinite(minDeg) && IsFinite(maxDeg) && minDeg <= maxDeg;
        public float Clamp(float value) => Mathf.Clamp(value, minDeg, maxDeg);

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>
    /// ROM limits for seven arm and three clavicle channels. LabDefault is an
    /// engineering simulation envelope and must not be presented as a
    /// clinical reference or patient-specific prescription.
    /// </summary>
    [Serializable]
    public struct UpperLimbRomProfile
    {
        public int schemaVersion;
        public UpperLimbAngleRange shoulderFlexion;
        public UpperLimbAngleRange shoulderAbduction;
        public UpperLimbAngleRange shoulderRotation;
        public UpperLimbAngleRange elbowFlexion;
        public UpperLimbAngleRange forearmPronation;
        public UpperLimbAngleRange wristFlexion;
        public UpperLimbAngleRange wristDeviation;
        public UpperLimbAngleRange clavicleProtraction;
        public UpperLimbAngleRange clavicleElevation;
        public UpperLimbAngleRange clavicleAxialRotation;

        public static UpperLimbRomProfile LabDefault => new UpperLimbRomProfile
        {
            schemaVersion = 2,
            shoulderFlexion = new UpperLimbAngleRange(-45f, 150f),
            shoulderAbduction = new UpperLimbAngleRange(-20f, 130f),
            shoulderRotation = new UpperLimbAngleRange(-90f, 90f),
            elbowFlexion = new UpperLimbAngleRange(0f, 145f),
            forearmPronation = new UpperLimbAngleRange(-90f, 90f),
            wristFlexion = new UpperLimbAngleRange(-70f, 70f),
            wristDeviation = new UpperLimbAngleRange(-35f, 35f),
            // Engineering-only simulation envelope; these are not clinical ROM limits.
            clavicleProtraction = new UpperLimbAngleRange(-25f, 25f),
            clavicleElevation = new UpperLimbAngleRange(-10f, 20f),
            clavicleAxialRotation = new UpperLimbAngleRange(-10f, 40f)
        };

        /// <summary>
        /// Task-specific envelope reported for three feeding activities. Its
        /// signs follow the coordinate convention documented by the caller;
        /// it is not a normal-ROM table or a clinical limit.
        /// </summary>
        public static UpperLimbRomProfile FeedingTaskReference => new UpperLimbRomProfile
        {
            schemaVersion = 2,
            shoulderFlexion = new UpperLimbAngleRange(5f, 45f),
            shoulderAbduction = new UpperLimbAngleRange(5f, 35f),
            shoulderRotation = new UpperLimbAngleRange(5f, 25f),
            elbowFlexion = new UpperLimbAngleRange(70f, 130f),
            forearmPronation = new UpperLimbAngleRange(-60f, 40f),
            wristFlexion = new UpperLimbAngleRange(-25f, 10f),
            wristDeviation = new UpperLimbAngleRange(-20f, 5f),
            // The feeding-task source does not define girdle channels.
            clavicleProtraction = new UpperLimbAngleRange(0f, 0f),
            clavicleElevation = new UpperLimbAngleRange(0f, 0f),
            clavicleAxialRotation = new UpperLimbAngleRange(0f, 0f)
        };

        /// <summary>Upgrades serialized seven-channel profiles without changing their original limits.</summary>
        public UpperLimbRomProfile UpgradeLegacy()
        {
            if (schemaVersion >= 2)
                return this;
            UpperLimbRomProfile defaults = LabDefault;
            clavicleProtraction = defaults.clavicleProtraction;
            clavicleElevation = defaults.clavicleElevation;
            clavicleAxialRotation = defaults.clavicleAxialRotation;
            schemaVersion = 2;
            return this;
        }

        public bool IsValid => shoulderFlexion.IsValid && shoulderAbduction.IsValid &&
            shoulderRotation.IsValid && elbowFlexion.IsValid && forearmPronation.IsValid &&
            wristFlexion.IsValid && wristDeviation.IsValid &&
            clavicleProtraction.IsValid && clavicleElevation.IsValid &&
            clavicleAxialRotation.IsValid;

        public UpperLimbJointAngles Clamp(UpperLimbJointAngles value, out bool wasClamped)
        {
            UpperLimbJointAngles result = value;
            result.shoulderFlexionDeg = shoulderFlexion.Clamp(value.shoulderFlexionDeg);
            result.shoulderAbductionDeg = shoulderAbduction.Clamp(value.shoulderAbductionDeg);
            result.shoulderRotationDeg = shoulderRotation.Clamp(value.shoulderRotationDeg);
            result.elbowFlexionDeg = elbowFlexion.Clamp(value.elbowFlexionDeg);
            result.forearmPronationDeg = forearmPronation.Clamp(value.forearmPronationDeg);
            result.wristFlexionDeg = wristFlexion.Clamp(value.wristFlexionDeg);
            result.wristDeviationDeg = wristDeviation.Clamp(value.wristDeviationDeg);
            result.clavicleProtractionDeg = clavicleProtraction.Clamp(value.clavicleProtractionDeg);
            result.clavicleElevationDeg = clavicleElevation.Clamp(value.clavicleElevationDeg);
            result.clavicleAxialRotationDeg = clavicleAxialRotation.Clamp(value.clavicleAxialRotationDeg);
            wasClamped = !value.ApproximatelyEquals(result, 0.0001f);
            return result;
        }

        public UpperLimbJointLimitMask GetLimitMask(UpperLimbJointAngles value)
        {
            UpperLimbJointLimitMask mask = UpperLimbJointLimitMask.None;
            if (!shoulderFlexion.IsValid || !Within(value.shoulderFlexionDeg, shoulderFlexion)) mask |= UpperLimbJointLimitMask.ShoulderFlexion;
            if (!shoulderAbduction.IsValid || !Within(value.shoulderAbductionDeg, shoulderAbduction)) mask |= UpperLimbJointLimitMask.ShoulderAbduction;
            if (!shoulderRotation.IsValid || !Within(value.shoulderRotationDeg, shoulderRotation)) mask |= UpperLimbJointLimitMask.ShoulderRotation;
            if (!elbowFlexion.IsValid || !Within(value.elbowFlexionDeg, elbowFlexion)) mask |= UpperLimbJointLimitMask.ElbowFlexion;
            if (!forearmPronation.IsValid || !Within(value.forearmPronationDeg, forearmPronation)) mask |= UpperLimbJointLimitMask.ForearmPronation;
            if (!wristFlexion.IsValid || !Within(value.wristFlexionDeg, wristFlexion)) mask |= UpperLimbJointLimitMask.WristFlexion;
            if (!wristDeviation.IsValid || !Within(value.wristDeviationDeg, wristDeviation)) mask |= UpperLimbJointLimitMask.WristDeviation;
            if (!clavicleProtraction.IsValid || !Within(value.clavicleProtractionDeg, clavicleProtraction)) mask |= UpperLimbJointLimitMask.ClavicleProtraction;
            if (!clavicleElevation.IsValid || !Within(value.clavicleElevationDeg, clavicleElevation)) mask |= UpperLimbJointLimitMask.ClavicleElevation;
            if (!clavicleAxialRotation.IsValid || !Within(value.clavicleAxialRotationDeg, clavicleAxialRotation)) mask |= UpperLimbJointLimitMask.ClavicleAxialRotation;
            return mask;
        }

        public UpperLimbJointLimitMask GetActiveLimitMask(UpperLimbJointAngles value, float toleranceDeg = 0.05f)
        {
            UpperLimbJointLimitMask mask = UpperLimbJointLimitMask.None;
            if (AtLimit(value.shoulderFlexionDeg, shoulderFlexion, toleranceDeg)) mask |= UpperLimbJointLimitMask.ShoulderFlexion;
            if (AtLimit(value.shoulderAbductionDeg, shoulderAbduction, toleranceDeg)) mask |= UpperLimbJointLimitMask.ShoulderAbduction;
            if (AtLimit(value.shoulderRotationDeg, shoulderRotation, toleranceDeg)) mask |= UpperLimbJointLimitMask.ShoulderRotation;
            if (AtLimit(value.elbowFlexionDeg, elbowFlexion, toleranceDeg)) mask |= UpperLimbJointLimitMask.ElbowFlexion;
            if (AtLimit(value.forearmPronationDeg, forearmPronation, toleranceDeg)) mask |= UpperLimbJointLimitMask.ForearmPronation;
            if (AtLimit(value.wristFlexionDeg, wristFlexion, toleranceDeg)) mask |= UpperLimbJointLimitMask.WristFlexion;
            if (AtLimit(value.wristDeviationDeg, wristDeviation, toleranceDeg)) mask |= UpperLimbJointLimitMask.WristDeviation;
            if (AtLimit(value.clavicleProtractionDeg, clavicleProtraction, toleranceDeg)) mask |= UpperLimbJointLimitMask.ClavicleProtraction;
            if (AtLimit(value.clavicleElevationDeg, clavicleElevation, toleranceDeg)) mask |= UpperLimbJointLimitMask.ClavicleElevation;
            if (AtLimit(value.clavicleAxialRotationDeg, clavicleAxialRotation, toleranceDeg)) mask |= UpperLimbJointLimitMask.ClavicleAxialRotation;
            return mask;
        }

        static bool Within(float value, UpperLimbAngleRange range) =>
            !float.IsNaN(value) && !float.IsInfinity(value) &&
            value >= range.minDeg && value <= range.maxDeg;

        static bool AtLimit(float value, UpperLimbAngleRange range, float toleranceDeg) =>
            !range.IsValid || float.IsNaN(value) || float.IsInfinity(value) ||
            value <= range.minDeg + Mathf.Max(0f, toleranceDeg) ||
            value >= range.maxDeg - Mathf.Max(0f, toleranceDeg);
    }

    /// <summary>Seven arm channels and three real clavicle channels for one side, in degrees.</summary>
    [Serializable]
    public struct UpperLimbJointAngles
    {
        public float shoulderFlexionDeg;
        public float shoulderAbductionDeg;
        public float shoulderRotationDeg;
        public float elbowFlexionDeg;
        public float forearmPronationDeg;
        public float wristFlexionDeg;
        public float wristDeviationDeg;
        public float clavicleProtractionDeg;
        public float clavicleElevationDeg;
        public float clavicleAxialRotationDeg;

        public static UpperLimbJointAngles Neutral => default;

        public bool IsFinite => IsFiniteValue(shoulderFlexionDeg) && IsFiniteValue(shoulderAbductionDeg) &&
            IsFiniteValue(shoulderRotationDeg) && IsFiniteValue(elbowFlexionDeg) &&
            IsFiniteValue(forearmPronationDeg) && IsFiniteValue(wristFlexionDeg) &&
            IsFiniteValue(wristDeviationDeg) && IsFiniteValue(clavicleProtractionDeg) &&
            IsFiniteValue(clavicleElevationDeg) && IsFiniteValue(clavicleAxialRotationDeg);

        public float Get(int index)
        {
            switch (index)
            {
                case 0: return shoulderFlexionDeg;
                case 1: return shoulderAbductionDeg;
                case 2: return shoulderRotationDeg;
                case 3: return elbowFlexionDeg;
                case 4: return forearmPronationDeg;
                case 5: return wristFlexionDeg;
                case 6: return wristDeviationDeg;
                case 7: return clavicleProtractionDeg;
                case 8: return clavicleElevationDeg;
                case 9: return clavicleAxialRotationDeg;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        public UpperLimbJointAngles With(int index, float value)
        {
            UpperLimbJointAngles result = this;
            switch (index)
            {
                case 0: result.shoulderFlexionDeg = value; break;
                case 1: result.shoulderAbductionDeg = value; break;
                case 2: result.shoulderRotationDeg = value; break;
                case 3: result.elbowFlexionDeg = value; break;
                case 4: result.forearmPronationDeg = value; break;
                case 5: result.wristFlexionDeg = value; break;
                case 6: result.wristDeviationDeg = value; break;
                case 7: result.clavicleProtractionDeg = value; break;
                case 8: result.clavicleElevationDeg = value; break;
                case 9: result.clavicleAxialRotationDeg = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
            return result;
        }

        public bool ApproximatelyEquals(UpperLimbJointAngles other, float toleranceDeg)
        {
            for (int i = 0; i < 10; i++)
                if (Mathf.Abs(Get(i) - other.Get(i)) > toleranceDeg)
                    return false;
            return true;
        }

        static bool IsFiniteValue(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>Canonical ten-joint input vector in radians; ordering matches the v1 identity schema.</summary>
    [Serializable]
    public struct UpperLimbJointAnglesRadians
    {
        public float shoulderFlexionRad;
        public float shoulderAbductionRad;
        public float shoulderRotationRad;
        public float elbowFlexionRad;
        public float forearmPronationRad;
        public float wristFlexionRad;
        public float wristDeviationRad;
        public float clavicleProtractionRad;
        public float clavicleElevationRad;
        public float clavicleAxialRotationRad;

        public bool IsFinite => IsFiniteValue(shoulderFlexionRad) && IsFiniteValue(shoulderAbductionRad) &&
            IsFiniteValue(shoulderRotationRad) && IsFiniteValue(elbowFlexionRad) &&
            IsFiniteValue(forearmPronationRad) && IsFiniteValue(wristFlexionRad) &&
            IsFiniteValue(wristDeviationRad) && IsFiniteValue(clavicleProtractionRad) &&
            IsFiniteValue(clavicleElevationRad) && IsFiniteValue(clavicleAxialRotationRad);

        public float Get(int index)
        {
            switch (index)
            {
                case 0: return shoulderFlexionRad;
                case 1: return shoulderAbductionRad;
                case 2: return shoulderRotationRad;
                case 3: return elbowFlexionRad;
                case 4: return forearmPronationRad;
                case 5: return wristFlexionRad;
                case 6: return wristDeviationRad;
                case 7: return clavicleProtractionRad;
                case 8: return clavicleElevationRad;
                case 9: return clavicleAxialRotationRad;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        public UpperLimbJointAnglesRadians With(int index, float value)
        {
            UpperLimbJointAnglesRadians result = this;
            switch (index)
            {
                case 0: result.shoulderFlexionRad = value; break;
                case 1: result.shoulderAbductionRad = value; break;
                case 2: result.shoulderRotationRad = value; break;
                case 3: result.elbowFlexionRad = value; break;
                case 4: result.forearmPronationRad = value; break;
                case 5: result.wristFlexionRad = value; break;
                case 6: result.wristDeviationRad = value; break;
                case 7: result.clavicleProtractionRad = value; break;
                case 8: result.clavicleElevationRad = value; break;
                case 9: result.clavicleAxialRotationRad = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
            return result;
        }

        public UpperLimbJointAngles ToDegrees() => new UpperLimbJointAngles
        {
            shoulderFlexionDeg = shoulderFlexionRad * Mathf.Rad2Deg,
            shoulderAbductionDeg = shoulderAbductionRad * Mathf.Rad2Deg,
            shoulderRotationDeg = shoulderRotationRad * Mathf.Rad2Deg,
            elbowFlexionDeg = elbowFlexionRad * Mathf.Rad2Deg,
            forearmPronationDeg = forearmPronationRad * Mathf.Rad2Deg,
            wristFlexionDeg = wristFlexionRad * Mathf.Rad2Deg,
            wristDeviationDeg = wristDeviationRad * Mathf.Rad2Deg,
            clavicleProtractionDeg = clavicleProtractionRad * Mathf.Rad2Deg,
            clavicleElevationDeg = clavicleElevationRad * Mathf.Rad2Deg,
            clavicleAxialRotationDeg = clavicleAxialRotationRad * Mathf.Rad2Deg
        };

        public static UpperLimbJointAnglesRadians FromDegrees(UpperLimbJointAngles degrees) =>
            new UpperLimbJointAnglesRadians
            {
                shoulderFlexionRad = degrees.shoulderFlexionDeg * Mathf.Deg2Rad,
                shoulderAbductionRad = degrees.shoulderAbductionDeg * Mathf.Deg2Rad,
                shoulderRotationRad = degrees.shoulderRotationDeg * Mathf.Deg2Rad,
                elbowFlexionRad = degrees.elbowFlexionDeg * Mathf.Deg2Rad,
                forearmPronationRad = degrees.forearmPronationDeg * Mathf.Deg2Rad,
                wristFlexionRad = degrees.wristFlexionDeg * Mathf.Deg2Rad,
                wristDeviationRad = degrees.wristDeviationDeg * Mathf.Deg2Rad,
                clavicleProtractionRad = degrees.clavicleProtractionDeg * Mathf.Deg2Rad,
                clavicleElevationRad = degrees.clavicleElevationDeg * Mathf.Deg2Rad,
                clavicleAxialRotationRad = degrees.clavicleAxialRotationDeg * Mathf.Deg2Rad
            };

        static bool IsFiniteValue(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>
    /// Versioned source frame for a single side's ten anatomical joint angles.
    /// Source timestamps are meaningful only within clockId; maximum silence is
    /// supplied by the caller from its frozen input specification.
    /// </summary>
    [Serializable]
    public struct UpperLimbJointInputFrame
    {
        public const int CurrentSchemaVersion = 1;
        public const string RecordTypeValue = "upper_limb_joint_input";
        public const string CanonicalBodyFrame = "pelvis_bodySpace(+Y-up,+X-wearer-right,+Z-forward)";
        public const string CanonicalJointIdentitySchema = "shoulder_flexion,shoulder_abduction,shoulder_rotation,elbow_flexion,forearm_pronation,wrist_flexion,wrist_deviation,clavicle_protraction,clavicle_elevation,clavicle_axial_rotation";

        public string recordType;
        public int schemaVersion;
        public string bodyFrame;
        public string angleUnit;
        public int elbowFlexionConventionVersion;
        public string jointIdentitySchema;
        public SeatedHandSide side;
        public long epoch;
        public long revision;
        public double timestampS;
        public string clockId;
        public UpperLimbInputProvenance provenance;
        public string sourceId;
        public bool hasOriginalInputMetadata;
        public UpperLimbInputProvenance originalProvenance;
        public string originalSourceId;
        public bool hasConfidence;
        public float confidence;
        public UpperLimbJointAnglesRadians jointAnglesRad;
    }

    [Serializable]
    public struct UpperLimbRawNumericField
    {
        public string fieldName;
        public string rawValue;
    }

    [Serializable]
    public struct UpperLimbInputFrameReceipt
    {
        public string recordType;
        public int schemaVersion;
        public UpperLimbInputFrameReceiptKind receiptKind;
        public double receivedAtS;
        public double maximumSilenceS;
        public string reason;
        public UpperLimbJointInputFrame frame;
        // Non-finite raw numeric values are strings so the JSONL record remains valid JSON.
        public UpperLimbRawNumericField[] rawNonFiniteValues;
    }

    /// <summary>
    /// Composes a caller-supplied joint-space assistance offset with a user
    /// target. This is a control seam only; it does not define an assistance
    /// policy or a patient-specific prescription.
    /// </summary>
    public static class UpperLimbAssistanceMixer
    {
        public static bool TryCompose(
            UpperLimbRomProfile romProfile,
            UpperLimbJointAngles userTarget,
            UpperLimbJointAngles assistanceDelta,
            float assistanceStrength,
            out UpperLimbJointAngles acceptedUserTarget,
            out UpperLimbJointAngles acceptedTarget,
            out UpperLimbJointAngles appliedAssistance,
            out UpperLimbJointLimitMask limitMask,
            out bool wasClamped,
            out bool hasAssistance)
        {
            acceptedUserTarget = default;
            acceptedTarget = default;
            appliedAssistance = default;
            limitMask = UpperLimbJointLimitMask.None;
            wasClamped = false;
            hasAssistance = false;
            if (!romProfile.IsValid || !userTarget.IsFinite || !assistanceDelta.IsFinite ||
                float.IsNaN(assistanceStrength) || float.IsInfinity(assistanceStrength) ||
                assistanceStrength < 0f || assistanceStrength > 1f)
                return false;

            acceptedUserTarget = romProfile.Clamp(userTarget, out bool userWasClamped);
            UpperLimbJointAngles requestedTarget = acceptedUserTarget;
            for (int i = 0; i < 10; i++)
            {
                float value = acceptedUserTarget.Get(i) +
                    assistanceDelta.Get(i) * assistanceStrength;
                if (float.IsNaN(value) || float.IsInfinity(value))
                {
                    acceptedUserTarget = default;
                    return false;
                }
                requestedTarget = requestedTarget.With(i, value);
            }

            acceptedTarget = romProfile.Clamp(requestedTarget, out bool assistanceWasClamped);
            for (int i = 0; i < 10; i++)
                appliedAssistance = appliedAssistance.With(i,
                    acceptedTarget.Get(i) - acceptedUserTarget.Get(i));
            limitMask = romProfile.GetLimitMask(userTarget) |
                romProfile.GetLimitMask(requestedTarget) |
                romProfile.GetActiveLimitMask(acceptedTarget);
            wasClamped = userWasClamped || assistanceWasClamped;
            hasAssistance = assistanceStrength > 0f &&
                !appliedAssistance.ApproximatelyEquals(default, 0.000001f);
            if (!hasAssistance)
            {
                acceptedTarget = acceptedUserTarget;
                appliedAssistance = default;
            }
            return true;
        }
    }

    /// <summary>
    /// Neutral-pose geometry for one arm. Bone lengths and neutral directions
    /// should come from the bound avatar or an explicitly sourced calibration.
    /// </summary>
    [Serializable]
    public struct UpperLimbArmGeometry
    {
        public SeatedHandSide side;
        public Vector3 shoulderPositionBodyM;
        public bool supportsClavicleArticulation;
        public Vector3 claviclePivotPositionBodyM;
        public Quaternion neutralClavicleRotationBody;
        public Vector3 clavicleProtractionAxisBody;
        public Vector3 clavicleElevationAxisBody;
        public Vector3 clavicleAxialRotationAxisBody;
        public float upperArmLengthM;
        public float forearmLengthM;
        // Flexion of the captured bound pose relative to full elbow extension.
        public float restElbowFlexionDeg;
        public Vector3 neutralUpperDirectionBody;
        public Vector3 neutralForearmDirectionBody;
        public Vector3 upperArmSegmentVectorLocalM;
        public Vector3 forearmSegmentVectorLocalM;
        public Quaternion neutralUpperRotationBody;
        public Quaternion neutralForearmRotationBody;
        public Quaternion neutralHandRelativeRotation;
        public Vector3 shoulderFlexionAxisBody;
        public Vector3 shoulderAbductionAxisBody;
        // Positive rotation axis in body space, already signed for this side.
        public Vector3 shoulderRotationAxisBody;
        public Vector3 elbowFlexionAxisBody;
        public Vector3 forearmLongAxisLocal;
        public Vector3 wristFlexionAxisLocal;
        public Vector3 wristDeviationAxisLocal;
        public Vector3 stableElbowPoleBody;
        public UpperLimbAxisCalibrationProvenance axisCalibrationProvenance;
        public string axisCalibrationId;
        public string axisCalibrationEvidenceReference;

        public bool HasAnatomicallyCalibratedAxes =>
            axisCalibrationProvenance == UpperLimbAxisCalibrationProvenance.AnatomicalLandmarks ||
            axisCalibrationProvenance == UpperLimbAxisCalibrationProvenance.CalibratedMovement;

        public bool IsValid =>
            (side == SeatedHandSide.Left || side == SeatedHandSide.Right) &&
            IsFinite(shoulderPositionBodyM) && IsFinite(upperArmLengthM) && upperArmLengthM > 0.001f &&
            IsFinite(forearmLengthM) && forearmLengthM > 0.001f &&
            IsFinite(restElbowFlexionDeg) && restElbowFlexionDeg >= 0f && restElbowFlexionDeg <= 180f &&
            IsDirection(neutralUpperDirectionBody) && IsDirection(neutralForearmDirectionBody) &&
            IsDirection(upperArmSegmentVectorLocalM) && IsDirection(forearmSegmentVectorLocalM) &&
            Mathf.Abs(upperArmSegmentVectorLocalM.magnitude - upperArmLengthM) <= 0.005f &&
            Mathf.Abs(forearmSegmentVectorLocalM.magnitude - forearmLengthM) <= 0.005f &&
            IsRotation(neutralUpperRotationBody) && IsRotation(neutralForearmRotationBody) &&
            IsRotation(neutralHandRelativeRotation) && IsDirection(shoulderFlexionAxisBody) &&
            IsDirection(shoulderAbductionAxisBody) && IsDirection(shoulderRotationAxisBody) &&
            IsDirection(elbowFlexionAxisBody) && IsDirection(forearmLongAxisLocal) &&
            IsDirection(wristFlexionAxisLocal) && IsDirection(wristDeviationAxisLocal) &&
            (!supportsClavicleArticulation ||
                (IsFinite(claviclePivotPositionBodyM) && IsRotation(neutralClavicleRotationBody) &&
                 IsDirection(clavicleProtractionAxisBody) && IsDirection(clavicleElevationAxisBody) &&
                 IsDirection(clavicleAxialRotationAxisBody))) &&
            IsFinite(stableElbowPoleBody);

        public static UpperLimbArmGeometry CreateLaboratoryDefault(
            SeatedHandSide side, Vector3 shoulderPositionBodyM,
            float upperArmLengthM = 0.30f, float forearmLengthM = 0.27f)
        {
            float sideSign = side == SeatedHandSide.Right ? 1f : -1f;
            return new UpperLimbArmGeometry
            {
                side = side,
                shoulderPositionBodyM = shoulderPositionBodyM,
                upperArmLengthM = upperArmLengthM,
                forearmLengthM = forearmLengthM,
                neutralUpperDirectionBody = Vector3.down,
                neutralForearmDirectionBody = Vector3.down,
                upperArmSegmentVectorLocalM = Vector3.down * upperArmLengthM,
                forearmSegmentVectorLocalM = Vector3.down * forearmLengthM,
                neutralUpperRotationBody = Quaternion.identity,
                neutralForearmRotationBody = Quaternion.identity,
                neutralHandRelativeRotation = Quaternion.identity,
                shoulderFlexionAxisBody = Vector3.left,
                shoulderAbductionAxisBody = Vector3.forward * sideSign,
                shoulderRotationAxisBody = Vector3.down * sideSign,
                elbowFlexionAxisBody = Vector3.left,
                forearmLongAxisLocal = Vector3.down,
                wristFlexionAxisLocal = Vector3.left,
                wristDeviationAxisLocal = Vector3.forward * sideSign,
                stableElbowPoleBody = Vector3.back,
                axisCalibrationProvenance = UpperLimbAxisCalibrationProvenance.PresentationOnlyDefault,
                axisCalibrationId = "Neuralife.UpperLimbKinematics.PresentationOnlyDefault.v1",
                axisCalibrationEvidenceReference = "Generic simulation geometry; not anatomical measurement."
            };
        }

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        static bool IsDirection(Vector3 value) => IsFinite(value) && value.sqrMagnitude > 0.000001f;
        static bool IsRotation(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;
    }

    /// <summary>Where the joint-axis directions for an arm came from.</summary>
    public enum UpperLimbAxisCalibrationProvenance
    {
        Unspecified = 0,
        PresentationOnlyDefault = 1,
        RigDerivedApproximation = 2,
        ManualEdit = 3,
        AnatomicalLandmarks = 4,
        CalibratedMovement = 5
    }

    /// <summary>
    /// Optional per-side axis calibration. Body-frame axes use the pelvis body
    /// convention; local axes are expressed in the elbow or wrist Transform
    /// frame named by the field. Existing rigs without this calibration continue
    /// to use geometry-derived axes, which remain explicitly approximate.
    /// </summary>
    [Serializable]
    public struct UpperLimbSideAxisCalibration
    {
        public bool enabled;
        public UpperLimbAxisCalibrationProvenance provenance;
        public string calibrationId;
        public string evidenceReference;
        public Vector3 shoulderFlexionAxisBody;
        public Vector3 shoulderAbductionAxisBody;
        public Vector3 shoulderRotationAxisBody;
        public Vector3 elbowFlexionAxisBody;
        public Vector3 forearmLongAxisLocal;
        public Vector3 wristFlexionAxisLocal;
        public Vector3 wristDeviationAxisLocal;
        public Vector3 clavicleProtractionAxisBody;
        public Vector3 clavicleElevationAxisBody;
        public Vector3 clavicleAxialRotationAxisBody;

        public bool TryNormalize(out UpperLimbSideAxisCalibration normalized, out string error)
        {
            normalized = default;
            error = null;
            if (!enabled)
            {
                error = "Axis calibration is disabled.";
                return false;
            }
            if (provenance == UpperLimbAxisCalibrationProvenance.Unspecified ||
                !Enum.IsDefined(typeof(UpperLimbAxisCalibrationProvenance), provenance))
            {
                error = "An explicit axis calibration provenance is required.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(calibrationId) || string.IsNullOrWhiteSpace(evidenceReference))
            {
                error = "Axis calibration ID and evidence reference are required.";
                return false;
            }
            if (!TryNormalizeDirection(shoulderFlexionAxisBody, out Vector3 shoulderFlexion) ||
                !TryNormalizeDirection(shoulderAbductionAxisBody, out Vector3 shoulderAbduction) ||
                !TryNormalizeDirection(shoulderRotationAxisBody, out Vector3 shoulderRotation) ||
                !TryNormalizeDirection(elbowFlexionAxisBody, out Vector3 elbowFlexion) ||
                !TryNormalizeDirection(forearmLongAxisLocal, out Vector3 forearmLong) ||
                !TryNormalizeDirection(wristFlexionAxisLocal, out Vector3 wristFlexion) ||
                !TryNormalizeDirection(wristDeviationAxisLocal, out Vector3 wristDeviation) ||
                !TryNormalizeDirection(clavicleProtractionAxisBody, out Vector3 clavicleProtraction) ||
                !TryNormalizeDirection(clavicleElevationAxisBody, out Vector3 clavicleElevation) ||
                !TryNormalizeDirection(clavicleAxialRotationAxisBody, out Vector3 clavicleAxial))
            {
                error = "Every calibrated axis must be finite and have a nonzero direction.";
                return false;
            }
            if (Vector3.Cross(shoulderFlexion, shoulderAbduction).sqrMagnitude < 0.0025f ||
                Vector3.Cross(wristFlexion, wristDeviation).sqrMagnitude < 0.0025f)
            {
                error = "Shoulder flexion/abduction and wrist flexion/deviation axes must be distinct.";
                return false;
            }

            normalized = new UpperLimbSideAxisCalibration
            {
                enabled = true,
                provenance = provenance,
                calibrationId = calibrationId.Trim(),
                evidenceReference = evidenceReference.Trim(),
                shoulderFlexionAxisBody = shoulderFlexion,
                shoulderAbductionAxisBody = shoulderAbduction,
                shoulderRotationAxisBody = shoulderRotation,
                elbowFlexionAxisBody = elbowFlexion,
                forearmLongAxisLocal = forearmLong,
                wristFlexionAxisLocal = wristFlexion,
                wristDeviationAxisLocal = wristDeviation,
                clavicleProtractionAxisBody = clavicleProtraction,
                clavicleElevationAxisBody = clavicleElevation,
                clavicleAxialRotationAxisBody = clavicleAxial
            };
            return true;
        }

        public bool TryApply(ref UpperLimbArmGeometry geometry, out string error)
        {
            if (!TryNormalize(out UpperLimbSideAxisCalibration normalized, out error))
                return false;

            geometry.shoulderFlexionAxisBody = normalized.shoulderFlexionAxisBody;
            geometry.shoulderAbductionAxisBody = normalized.shoulderAbductionAxisBody;
            geometry.shoulderRotationAxisBody = normalized.shoulderRotationAxisBody;
            geometry.elbowFlexionAxisBody = normalized.elbowFlexionAxisBody;
            geometry.forearmLongAxisLocal = normalized.forearmLongAxisLocal;
            geometry.wristFlexionAxisLocal = normalized.wristFlexionAxisLocal;
            geometry.wristDeviationAxisLocal = normalized.wristDeviationAxisLocal;
            geometry.clavicleProtractionAxisBody = normalized.clavicleProtractionAxisBody;
            geometry.clavicleElevationAxisBody = normalized.clavicleElevationAxisBody;
            geometry.clavicleAxialRotationAxisBody = normalized.clavicleAxialRotationAxisBody;
            geometry.axisCalibrationProvenance = normalized.provenance;
            geometry.axisCalibrationId = normalized.calibrationId;
            geometry.axisCalibrationEvidenceReference = normalized.evidenceReference;
            error = null;
            return true;
        }

        static bool TryNormalizeDirection(Vector3 value, out Vector3 normalized)
        {
            normalized = default;
            float lengthSq = value.sqrMagnitude;
            if (!IsFinite(value) || float.IsNaN(lengthSq) || float.IsInfinity(lengthSq) || lengthSq <= 0.000001f)
                return false;
            normalized = value / Mathf.Sqrt(lengthSq);
            return true;
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>FK output in the pelvis/body coordinate frame, with metres and Unity XYZW rotations.</summary>
    public struct UpperLimbKinematicPose
    {
        public Vector3 shoulderPositionBodyM;
        public Quaternion clavicleRotationBody;
        public Vector3 elbowPositionBodyM;
        public Vector3 wristPositionBodyM;
        public Quaternion upperArmRotationBody;
        public Quaternion forearmRotationBody;
        public Quaternion wristRotationBody;
    }

    /// <summary>
    /// Converts metric body-space coordinates using only rigid translation and
    /// rotation. Imported skeleton scale (often centimeters-to-meters) must not
    /// scale kinematic lengths or task targets a second time.
    /// </summary>
    public static class UpperLimbCoordinateFrames
    {
        public static Vector3 BodyToWorldPosition(Transform bodySpace, Vector3 positionBodyM) =>
            bodySpace ? bodySpace.position + bodySpace.rotation * positionBodyM : positionBodyM;

        public static Vector3 WorldToBodyPosition(Transform bodySpace, Vector3 positionWorldM) =>
            bodySpace ? Quaternion.Inverse(bodySpace.rotation) * (positionWorldM - bodySpace.position) : positionWorldM;

        public static Quaternion BodyToWorldRotation(Transform bodySpace, Quaternion rotationBody) =>
            bodySpace ? bodySpace.rotation * rotationBody : rotationBody;

        public static Quaternion WorldToBodyRotation(Transform bodySpace, Quaternion rotationWorld) =>
            bodySpace ? Quaternion.Inverse(bodySpace.rotation) * rotationWorld : rotationWorld;
    }

    /// <summary>
    /// A rigid, scale-independent world pose used to anchor wrist IK targets.
    /// Fixed-reference targets use the startup torso pose; free and compensation
    /// targets use the current torso pose.
    /// </summary>
    [Serializable]
    public struct UpperLimbTargetReferenceFrame
    {
        public Vector3 positionWorldM;
        public Quaternion rotationWorld;

        public bool IsFinite => IsFiniteVector(positionWorldM) && IsFiniteQuaternion(rotationWorld);

        public Vector3 ToWorldPosition(Vector3 positionReferenceM) =>
            positionWorldM + rotationWorld * positionReferenceM;

        public Vector3 ToReferencePosition(Vector3 positionWorldM) =>
            Quaternion.Inverse(rotationWorld) * (positionWorldM - this.positionWorldM);

        public Quaternion ToWorldRotation(Quaternion rotationReference) =>
            rotationWorld * rotationReference;

        public Quaternion ToReferenceRotation(Quaternion rotationWorldValue) =>
            Quaternion.Inverse(rotationWorld) * rotationWorldValue;

        public static UpperLimbTargetReferenceFrame FromTransform(Transform transform) =>
            transform
                ? new UpperLimbTargetReferenceFrame
                {
                    positionWorldM = transform.position,
                    rotationWorld = transform.rotation
                }
                : new UpperLimbTargetReferenceFrame
                {
                    positionWorldM = Vector3.zero,
                    rotationWorld = Quaternion.identity
                };

        static bool IsFiniteVector(Vector3 value) =>
            IsFiniteComponent(value.x) && IsFiniteComponent(value.y) && IsFiniteComponent(value.z);

        static bool IsFiniteQuaternion(Quaternion value) =>
            IsFiniteComponent(value.x) && IsFiniteComponent(value.y) &&
            IsFiniteComponent(value.z) && IsFiniteComponent(value.w) &&
            value.x * value.x + value.y * value.y +
            value.z * value.z + value.w * value.w > 0.000001f;

        static bool IsFiniteComponent(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>Versioned upper-limb record; additive to and independent of the public hand-frame contract.</summary>
    [Serializable]
    public struct UpperLimbMotionFrame
    {
        public string recordType;
        public int schemaVersion;
        public string bodyFrame;
        public string spatialFrame;
        public string positionUnit;
        public string angleUnit;
        // Schema 5 adds canonical radians; schema 6 adds optional wrist endpoint-prediction telemetry.
        public string canonicalAngleUnit;
        public string legacyAngleUnit;
        // 1: 0 degrees is full extension; positive values bend the elbow.
        // 0 means a legacy trace whose zero is the captured bound-pose angle.
        public int elbowFlexionConventionVersion;
        public string jointIdentitySchema;
        public SeatedHandSide side;
        public long epoch;
        public long revision;
        public double timestampS;
        public UpperLimbInputProvenance provenance;
        public UpperLimbInputProvenance originalProvenance;
        public string sourceId;
        public string originalSourceId;
        public UpperLimbInputFrameStatus inputFrameStatus;
        public bool hasSourceInputFrame;
        public bool hasFreshSourceInput;
        public long sourceEpoch;
        public long sourceRevision;
        public double sourceTimestampS;
        public string sourceClockId;
        public double sourceArrivalAgeS;
        // False means this side has not supplied original input metadata (for example, before its first replay sample).
        public bool hasOriginalInputMetadata;
        // Confidence is source metadata, not controller validity; consumers must ignore confidence when false.
        public bool hasConfidence;
        public float confidence;
        public bool hasPose;
        public bool isValid;
        public bool isJointLimited;
        public bool hasMeasuredInput;
        public bool hasEndEffectorTarget;
        // Schema 6: prediction is an inferred wrist target; source fields above keep original provenance.
        public bool hasWristPosePrediction;
        public string wristPosePredictionClockId;
        public float wristPosePredictionHorizonS;
        public float wristPosePredictionSourceAgeS;
        public bool hasAssistance;
        public UpperLimbIkStatus ikStatus;
        public UpperLimbJointAngles userInputAngles;
        // Actually applied additive joint correction in degrees, after ROM clipping.
        public UpperLimbJointAngles assistanceAngles;
        public string assistanceSourceId;
        public UpperLimbJointAngles finalOutputAngles;
        public UpperLimbJointAnglesRadians userInputAnglesRad;
        public UpperLimbJointAnglesRadians assistanceAnglesRad;
        public UpperLimbJointAnglesRadians finalOutputAnglesRad;
        public UpperLimbJointAnglesRadians jointAnglesRad;
        public UpperLimbJointAnglesRadians jointVelocityRadS;
        public UpperLimbJointAnglesRadians jointAccelerationRadS2;
        // Compatibility alias for consumers of the original v1 motion frame.
        // New readers should use finalOutputAngles.
        public UpperLimbJointAngles jointAngles;
        public UpperLimbJointAngles jointVelocityDegS;
        public UpperLimbJointAngles jointAccelerationDegS2;
        public float continuityRmsDegS;
        public float maximumJointAccelerationDegS2;
        public UpperLimbJointLimitMask jointLimitMask;
        public UpperLimbCollisionStatus collisionStatus;
        public bool hasCollisionEvaluation;
        public string collisionEvaluationModel;
        public float collisionMinimumClearanceM;
        public UpperLimbTrunkMode trunkMode;
        public Vector3 trunkDisplacementWorldM;
        public Quaternion trunkRotationFromReferenceWorld;
        public Vector3 targetReferenceFramePositionWorldM;
        public Quaternion targetReferenceFrameRotationWorld;
        public Vector3 shoulderPositionBodyM;
        public Vector3 elbowPositionBodyM;
        public Vector3 wristPositionBodyM;
        public Vector3 handPositionBodyM;
        // FK-model reference values evaluated in the same body frame as the bound-rig sample.
        // These are software diagnostics, not direct sensor or clinical measurements.
        public bool hasKinematicReferencePose;
        public Vector3 kinematicShoulderPositionBodyM;
        public Vector3 kinematicElbowPositionBodyM;
        public Vector3 kinematicWristPositionBodyM;
        public Quaternion kinematicUpperArmRotationBody;
        public Quaternion kinematicForearmRotationBody;
        public Quaternion kinematicWristRotationBody;
        public float calibratedUpperArmLengthM;
        public float calibratedForearmLengthM;
        public Quaternion shoulderRotationBody;
        public Quaternion elbowRotationBody;
        public Quaternion wristRotationBody;
        public Quaternion handRotationBody;
        public Vector3 shoulderPositionWorldM;
        public Vector3 elbowPositionWorldM;
        public Vector3 wristPositionWorldM;
        public Vector3 handPositionWorldM;
        public Quaternion shoulderRotationWorld;
        public Quaternion elbowRotationWorld;
        public Quaternion wristRotationWorld;
        public Quaternion handRotationWorld;
        public Vector3 requestedWristReferenceBodyM;
        public Vector3 requestedWristBodyM;
        public Vector3 reachableWristBodyM;
        public Vector3 solvedWristBodyM;
        public Quaternion requestedWristRotationBody;
        public Quaternion reachableWristRotationBody;
        public Quaternion solvedWristRotationBody;
        public Vector3 requestedWristWorldM;
        public Vector3 reachableWristWorldM;
        public Vector3 solvedWristWorldM;
        public Quaternion requestedWristRotationWorld;
        public Quaternion reachableWristRotationWorld;
        public Quaternion solvedWristRotationWorld;
        public float positionResidualM;
        public float orientationResidualDeg;
        public bool hasIkSolverMetrics;
        public float ikSolverPositionResidualM;
        public float ikSolverOrientationResidualDeg;
        public float ikSolverElbowPoleResidualM;
        public Vector3 ikSolverElbowPoleReferenceBodyM;
        public bool hasElbowPoleResidual;
        public float elbowPoleResidualM;
        public bool hasSpatialTarget;
        public bool spatialTargetReached;
        public string spatialTargetId;
        public float spatialTargetDistanceM;
        public float[] userHandControls20;
        public float[] assistanceHandControls20;
        public float[] finalHandControls20;
    }

    [Serializable]
    public struct UpperLimbControlEvent
    {
        public string recordType;
        public int schemaVersion;
        public UpperLimbControlEventKind eventKind;
        public SeatedHandSide side;
        public double timestampS;
        public UpperLimbInputProvenance previousProvenance;
        public UpperLimbInputProvenance currentProvenance;
        public long epoch;
        public long revision;
        public bool accepted;
        public string controlOwner;
        public string reason;
    }

    [Serializable]
    public sealed class UpperLimbPoseSnapshot
    {
        public int schemaVersion = 2;
        public string recordType = "upper_limb_pose_snapshot";
        // 0 means a legacy captured-pose-relative elbow angle; capture writes the current extension-relative convention.
        public int elbowFlexionConventionVersion;
        public string savedAtUtc;
        public UpperLimbJointAngles leftTarget;
        public UpperLimbJointAngles rightTarget;
        public float[] leftHandControls20 = new float[20];
        public float[] rightHandControls20 = new float[20];
        public UpperLimbTrunkMode trunkMode;
    }

    /// <summary>
    /// Versioned input command used by JSONL replay. The original source is
    /// preserved separately from the current REPLAY transport provenance.
    /// </summary>
    [Serializable]
    public struct UpperLimbReplayCommandFrame
    {
        public int schemaVersion;
        public SeatedHandSide side;
        public long sequence;
        public double timestampS;
        public UpperLimbInputProvenance provenance;
        public UpperLimbInputProvenance originalProvenance;
        public string sourceId;
        public bool hasConfidence;
        public float confidence;
        public UpperLimbJointAngles jointAngles;
        // 0 means legacy captured-pose-relative elbow angles; 1 means anatomical extension-relative angles.
        public int elbowFlexionConventionVersion;
    }

    [Serializable]
    public struct UpperLimbIkOptions
    {
        public int maxIterations;
        // Reserve the last few iterations for the wrist when elbow placement is secondary.
        [System.NonSerialized] public int wristRefinementIterations;
        // Optional convergence goal. The original admission test is unchanged.
        [System.NonSerialized] public float wristRefinementGoalM;
        public float damping;
        public float maximumStepDeg;
        public float finiteDifferenceDeg;
        public float orientationWeightM;
        public float elbowPoleWeight;
        public float positionToleranceM;
        public float orientationToleranceDeg;

        public static UpperLimbIkOptions Default => new UpperLimbIkOptions
        {
            maxIterations = 40,
            damping = 0.10f,
            maximumStepDeg = 8f,
            finiteDifferenceDeg = 0.25f,
            orientationWeightM = 0.12f,
            elbowPoleWeight = 1f,
            positionToleranceM = 0.01f,
            orientationToleranceDeg = 4f
        };

        public bool IsValid => maxIterations > 0 && maxIterations <= 200 &&
            wristRefinementIterations >= 0 && wristRefinementIterations < maxIterations &&
            wristRefinementGoalM >= 0f && wristRefinementGoalM <= positionToleranceM &&
            IsFinite(damping) && damping > 0f && damping <= 10f &&
            IsFinite(maximumStepDeg) && maximumStepDeg > 0f && maximumStepDeg <= 45f &&
            IsFinite(finiteDifferenceDeg) && finiteDifferenceDeg > 0.001f && finiteDifferenceDeg <= 5f &&
            IsFinite(orientationWeightM) && orientationWeightM > 0f && orientationWeightM <= 2f &&
            IsFinite(elbowPoleWeight) && elbowPoleWeight >= 0f && elbowPoleWeight <= 2f &&
            IsFinite(positionToleranceM) && positionToleranceM > 0f && positionToleranceM <= 0.2f &&
            IsFinite(orientationToleranceDeg) && orientationToleranceDeg > 0f && orientationToleranceDeg <= 45f;

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public struct UpperLimbIkResult
    {
        public UpperLimbIkStatus status;
        public UpperLimbJointAngles jointAngles;
        public UpperLimbKinematicPose pose;
        public SeatedArmSolver.Solution analyticReach;
        public Vector3 requestedWristBodyM;
        public Vector3 reachableWristBodyM;
        public float positionResidualM;
        public float elbowPoleResidualM;
        public float orientationResidualDeg;
        public int iterations;

        public bool IsValid => status != UpperLimbIkStatus.InvalidInput;
        public bool IsConverged => status == UpperLimbIkStatus.Converged;

        /// <summary>Checks the wrist residuals independently of elbow-pole convergence.</summary>
        public bool MeetsPoseTolerances(UpperLimbIkOptions options) =>
            positionResidualM >= 0f && positionResidualM <= options.positionToleranceM &&
            orientationResidualDeg >= 0f && orientationResidualDeg <= options.orientationToleranceDeg;
    }

    public enum UpperLimbWristOrientationMapStatus
    {
        InvalidInput,
        Converged,
        BestEffort
    }

    public struct UpperLimbWristOrientationMapResult
    {
        public UpperLimbWristOrientationMapStatus status;
        public UpperLimbJointAngles jointAngles;
        public float orientationResidualDeg;
        public int iterations;

        public bool IsValid => status != UpperLimbWristOrientationMapStatus.InvalidInput;
        public bool IsConverged => status == UpperLimbWristOrientationMapStatus.Converged;
    }

    /// <summary>
    /// Continuous ten-channel FK with seven-channel arm IK. The existing SeatedArmSolver remains
    /// the reachability and elbow-pole authority; this solver adds joint limits,
    /// wrist orientation, and cross-frame continuity around that same geometry.
    /// </summary>
    public static class UpperLimbKinematics
    {
        // Existing bound-rig FK acceptance uses 1 mm position precision; this keeps pole convergence at that engineering scale.
        public const float ElbowPoleConvergenceToleranceMeters = 0.001f;
        const int DofCount = 7;
        const int PoseTaskDimension = 6;
        const int ElbowPoleTaskDimension = 2;
        const int TaskDimension = PoseTaskDimension + ElbowPoleTaskDimension;

        public static bool TryForward(
            UpperLimbArmGeometry geometry, UpperLimbJointAngles joints,
            UpperLimbRomProfile rom, out UpperLimbKinematicPose pose,
            out bool wasClamped)
        {
            pose = default;
            wasClamped = false;
            if (!geometry.IsValid || !rom.IsValid || !joints.IsFinite ||
                (!geometry.supportsClavicleArticulation && HasClavicleMotion(joints)))
                return false;

            joints = rom.Clamp(joints, out wasClamped);
            pose = ForwardUnchecked(geometry, joints);
            return IsFinite(pose.shoulderPositionBodyM) && IsFinite(pose.elbowPositionBodyM) && IsFinite(pose.wristPositionBodyM) &&
                   IsRotation(pose.clavicleRotationBody) &&
                   IsRotation(pose.upperArmRotationBody) && IsRotation(pose.forearmRotationBody) &&
                   IsRotation(pose.wristRotationBody);
        }

        /// <summary>
        /// Decomposes a body-space wrist quaternion into the calibrated forearm
        /// pronation and wrist flexion/deviation channels. Shoulder and elbow
        /// angles stay fixed; the returned channels seed the full-arm IK solve.
        /// </summary>
        public static UpperLimbWristOrientationMapResult DecomposeWristOrientation(
            UpperLimbArmGeometry geometry, UpperLimbRomProfile rom,
            UpperLimbJointAngles initial, Quaternion requestedWristRotationBody)
        {
            UpperLimbWristOrientationMapResult invalid = new UpperLimbWristOrientationMapResult
            {
                status = UpperLimbWristOrientationMapStatus.InvalidInput,
                jointAngles = initial,
                orientationResidualDeg = float.PositiveInfinity
            };
            if (!geometry.IsValid || !rom.IsValid || !initial.IsFinite ||
                (!geometry.supportsClavicleArticulation && HasClavicleMotion(initial)) ||
                !IsRotation(requestedWristRotationBody))
                return invalid;

            const int maximumIterations = 32;
            const float finiteDifferenceDeg = 0.5f;
            const float maximumStepDeg = 12f;
            const float toleranceDeg = 0.1f;
            float damping = 0.05f;
            initial = rom.Clamp(initial, out _);
            requestedWristRotationBody = requestedWristRotationBody.normalized;
            UpperLimbJointAngles current = initial;
            UpperLimbKinematicPose currentPose;
            int iterations = 0;

            for (; iterations < maximumIterations; iterations++)
            {
                if (!TryForward(geometry, current, rom, out currentPose, out _))
                    return invalid;
                Vector3 error = RotationVector(
                    requestedWristRotationBody * Quaternion.Inverse(currentPose.wristRotationBody));
                float residualDeg = error.magnitude * Mathf.Rad2Deg;
                if (residualDeg <= toleranceDeg)
                {
                    return new UpperLimbWristOrientationMapResult
                    {
                        status = UpperLimbWristOrientationMapStatus.Converged,
                        jointAngles = current,
                        orientationResidualDeg = residualDeg,
                        iterations = iterations
                    };
                }

                var jacobian = new double[3, 3];
                for (int column = 0; column < 3; column++)
                {
                    int dof = column + 4;
                    UpperLimbJointAngles plus = rom.Clamp(
                        current.With(dof, current.Get(dof) + finiteDifferenceDeg), out _);
                    UpperLimbJointAngles minus = rom.Clamp(
                        current.With(dof, current.Get(dof) - finiteDifferenceDeg), out _);
                    float appliedDeg = plus.Get(dof) - minus.Get(dof);
                    if (Mathf.Abs(appliedDeg) < 0.0001f ||
                        !TryForward(geometry, plus, rom, out UpperLimbKinematicPose plusPose, out _) ||
                        !TryForward(geometry, minus, rom, out UpperLimbKinematicPose minusPose, out _))
                        continue;

                    Vector3 plusDelta = RotationVector(
                        plusPose.wristRotationBody * Quaternion.Inverse(currentPose.wristRotationBody));
                    Vector3 minusDelta = RotationVector(
                        minusPose.wristRotationBody * Quaternion.Inverse(currentPose.wristRotationBody));
                    float inverseDeltaRad = 1f / (appliedDeg * Mathf.Deg2Rad);
                    Vector3 derivative = (plusDelta - minusDelta) * inverseDeltaRad;
                    jacobian[0, column] = derivative.x;
                    jacobian[1, column] = derivative.y;
                    jacobian[2, column] = derivative.z;
                }

                double[] errorVector = { error.x, error.y, error.z };
                var normal = new double[3, 3];
                var rhs = new double[3];
                for (int row = 0; row < 3; row++)
                {
                    for (int column = 0; column < 3; column++)
                        for (int axis = 0; axis < 3; axis++)
                            normal[row, column] += jacobian[axis, row] * jacobian[axis, column];
                    normal[row, row] += damping * damping;
                    for (int axis = 0; axis < 3; axis++)
                        rhs[row] += jacobian[axis, row] * errorVector[axis];
                }

                if (!TrySolveLinear(normal, rhs, out double[] stepRad))
                {
                    damping *= 2f;
                    if (damping > 4f)
                        break;
                    continue;
                }

                bool improved = false;
                UpperLimbJointAngles bestCandidate = current;
                float currentError = error.magnitude;
                float bestError = currentError;
                for (int lineSearch = 0; lineSearch < 6; lineSearch++)
                {
                    float scale = Mathf.Pow(0.5f, lineSearch);
                    UpperLimbJointAngles candidate = current;
                    for (int dof = 4; dof <= 6; dof++)
                    {
                        float stepDeg = Mathf.Clamp(
                            (float)(stepRad[dof - 4] * Mathf.Rad2Deg), -maximumStepDeg, maximumStepDeg);
                        candidate = candidate.With(dof,
                            candidate.Get(dof) + stepDeg * scale);
                    }
                    candidate = rom.Clamp(candidate, out _);
                    if (candidate.ApproximatelyEquals(current, 0.00001f) ||
                        !TryForward(geometry, candidate, rom,
                            out UpperLimbKinematicPose candidatePose, out _))
                        continue;

                    Vector3 candidateError = RotationVector(
                        requestedWristRotationBody * Quaternion.Inverse(candidatePose.wristRotationBody));
                    if (candidateError.magnitude + 0.0000001f < bestError)
                    {
                        bestError = candidateError.magnitude;
                        bestCandidate = candidate;
                        improved = true;
                    }
                }

                if (!improved)
                {
                    damping *= 2f;
                    if (damping > 4f)
                        break;
                    continue;
                }

                current = bestCandidate;
                damping = Mathf.Max(0.01f, damping * 0.6f);
            }

            if (!TryForward(geometry, current, rom, out currentPose, out _))
                return invalid;
            float finalResidualDeg = RotationVector(
                requestedWristRotationBody * Quaternion.Inverse(currentPose.wristRotationBody)).magnitude *
                Mathf.Rad2Deg;
            return new UpperLimbWristOrientationMapResult
            {
                status = finalResidualDeg <= toleranceDeg
                    ? UpperLimbWristOrientationMapStatus.Converged
                    : UpperLimbWristOrientationMapStatus.BestEffort,
                jointAngles = current,
                orientationResidualDeg = finalResidualDeg,
                iterations = Math.Min(iterations + 1, maximumIterations)
            };
        }

        public static UpperLimbIkResult SolveInverse(
            UpperLimbArmGeometry geometry, UpperLimbRomProfile rom,
            UpperLimbJointAngles initial, Vector3 requestedWristBodyM,
            Quaternion requestedWristRotationBody, UpperLimbIkOptions options)
        {
            UpperLimbIkResult invalid = new UpperLimbIkResult
            {
                status = UpperLimbIkStatus.InvalidInput,
                jointAngles = initial,
                requestedWristBodyM = requestedWristBodyM,
                reachableWristBodyM = requestedWristBodyM
            };

            if (!geometry.IsValid || !rom.IsValid || !initial.IsFinite ||
                (!geometry.supportsClavicleArticulation && HasClavicleMotion(initial)) ||
                !IsFinite(requestedWristBodyM) || !IsRotation(requestedWristRotationBody) ||
                !options.IsValid)
                return invalid;

            initial = rom.Clamp(initial, out _);
            requestedWristRotationBody = requestedWristRotationBody.normalized;
            if (!UpperLimbKinematics.TryForward(geometry, initial, rom,
                    out UpperLimbKinematicPose initialPose, out _))
                return invalid;

            Vector3 previousElbow = initialPose.elbowPositionBodyM;
            Vector3 elbowPoleForSolve = geometry.stableElbowPoleBody;
            Vector3 ikShoulderPosition = initialPose.shoulderPositionBodyM;
            Vector3 targetReachAxis = requestedWristBodyM - ikShoulderPosition;
            Vector3 previousElbowRadial = Vector3.ProjectOnPlane(
                previousElbow - ikShoulderPosition, targetReachAxis);
            if (IsFinite(previousElbowRadial) && previousElbowRadial.sqrMagnitude > 0.000001f)
                elbowPoleForSolve = previousElbowRadial.normalized;
            if (!SeatedArmSolver.TrySolve(
                    ikShoulderPosition, requestedWristBodyM,
                    geometry.upperArmLengthM, geometry.forearmLengthM,
                    geometry.side, elbowPoleForSolve,
                    previousElbow, true, out SeatedArmSolver.Solution reach))
                return invalid;

            Vector3 solveTarget = reach.SolvedWristPositionMeters;
            float maximumReach = geometry.upperArmLengthM + geometry.forearmLengthM;
            bool lockElbowAtExtension = rom.elbowFlexion.minDeg <= 0f &&
                rom.elbowFlexion.maxDeg >= 0f &&
                maximumReach - reach.SolvedReachMeters <= SeatedArmSolver.ReachToleranceMeters;
            UpperLimbJointAngles current = initial;
            UpperLimbKinematicPose currentPose = initialPose;
            if (lockElbowAtExtension)
            {
                current = rom.Clamp(current.With(3, 0f), out _);
                if (!UpperLimbKinematics.TryForward(geometry, current, rom, out currentPose, out _))
                    return invalid;
            }
            float damping = options.damping;
            float requestedPoleWeight = options.elbowPoleWeight;
            int refinementStart = options.maxIterations - options.wristRefinementIterations;
            float goal = options.wristRefinementGoalM > 0f
                ? options.wristRefinementGoalM : options.positionToleranceM;
            int iterations = 0;

            for (; iterations < options.maxIterations; iterations++)
            {
                if (iterations == refinementStart)
                {
                    options.elbowPoleWeight = 0f;
                    damping = options.damping * 0.5f;
                }
                BuildError(geometry, reach, currentPose, solveTarget, requestedWristRotationBody,
                    options.orientationWeightM, options.elbowPoleWeight,
                    out double[] error, out float positionErrorM,
                    out float orientationErrorDeg, out float elbowPoleResidualM);
                bool elbowPoleSatisfied = options.elbowPoleWeight <= 0f ||
                    elbowPoleResidualM <= Mathf.Min(options.positionToleranceM,
                        ElbowPoleConvergenceToleranceMeters);
                if (positionErrorM <= goal &&
                    orientationErrorDeg <= options.orientationToleranceDeg &&
                    elbowPoleSatisfied)
                    break;

                var jacobian = new double[TaskDimension, DofCount];
                if (!BuildJacobian(geometry, rom, current, currentPose, reach, options, jacobian))
                    break;

                var normal = new double[TaskDimension, TaskDimension];
                for (int row = 0; row < TaskDimension; row++)
                {
                    for (int column = 0; column < TaskDimension; column++)
                    {
                        double sum = 0.0;
                        for (int dof = 0; dof < DofCount; dof++)
                            sum += jacobian[row, dof] * jacobian[column, dof];
                        normal[row, column] = sum;
                    }
                    normal[row, row] += damping * damping;
                }

                if (!TrySolveLinear(normal, error, out double[] taskStep))
                {
                    damping *= 2f;
                    if (damping > 2f)
                        break;
                    continue;
                }

                var dofSteps = new double[DofCount];
                double maximumStepRad = options.maximumStepDeg * Mathf.Deg2Rad;
                for (int dof = 0; dof < DofCount; dof++)
                {
                    double step = 0.0;
                    for (int row = 0; row < TaskDimension; row++)
                        step += jacobian[row, dof] * taskStep[row];
                    dofSteps[dof] = Math.Max(-maximumStepRad, Math.Min(maximumStepRad, step));
                }
                if (lockElbowAtExtension)
                    dofSteps[3] = 0.0;

                bool improved = false;
                UpperLimbJointAngles bestCandidate = current;
                UpperLimbKinematicPose bestCandidatePose = currentPose;
                float currentNorm = ErrorNorm(error);
                float bestNorm = currentNorm;
                for (int line = 0; line < 5; line++)
                {
                    float scale = Mathf.Pow(0.5f, line);
                    UpperLimbJointAngles candidate = current;
                    for (int dof = 0; dof < DofCount; dof++)
                    {
                        float next = candidate.Get(dof) +
                            (float)(dofSteps[dof] * scale * Mathf.Rad2Deg);
                        candidate = candidate.With(dof, next);
                    }
                    candidate = rom.Clamp(candidate, out _);
                    if (candidate.ApproximatelyEquals(current, 0.00001f) ||
                        !UpperLimbKinematics.TryForward(geometry, candidate, rom,
                            out UpperLimbKinematicPose candidatePose, out _))
                        continue;

                    BuildError(geometry, reach, candidatePose, solveTarget, requestedWristRotationBody,
                        options.orientationWeightM, options.elbowPoleWeight,
                        out double[] candidateError,
                        out _, out _, out _);
                    float candidateNorm = ErrorNorm(candidateError);
                    if (candidateNorm + 0.0000001f < bestNorm)
                    {
                        bestNorm = candidateNorm;
                        bestCandidate = candidate;
                        bestCandidatePose = candidatePose;
                        improved = true;
                    }
                }

                if (!improved)
                {
                    damping *= 2f;
                    if (damping > 2f && options.wristRefinementIterations > 0 && iterations < refinementStart)
                    {
                        refinementStart = iterations + 1;
                        options.maxIterations = refinementStart + options.wristRefinementIterations;
                        continue;
                    }
                    if (damping > 2f)
                        break;
                    continue;
                }

                current = bestCandidate;
                currentPose = bestCandidatePose;
                damping = Mathf.Max(options.damping * 0.5f, damping * 0.75f);
            }

            // Report the original objective even if the wrist-only step reached tolerance.
            options.elbowPoleWeight = requestedPoleWeight;
            BuildError(geometry, reach, currentPose, solveTarget, requestedWristRotationBody,
                options.orientationWeightM, options.elbowPoleWeight,
                out _, out float finalPositionError,
                out float finalOrientationError, out float finalElbowPoleResidual);
            bool finalElbowPoleSatisfied = options.elbowPoleWeight <= 0f ||
                finalElbowPoleResidual <= Mathf.Min(options.positionToleranceM,
                    ElbowPoleConvergenceToleranceMeters);
            bool converged = finalPositionError <= options.positionToleranceM &&
                             finalOrientationError <= options.orientationToleranceDeg &&
                             finalElbowPoleSatisfied;
            UpperLimbIkStatus status = reach.ReachStatus != SeatedArmReachStatus.Reachable
                ? UpperLimbIkStatus.PositionClamped
                : converged ? UpperLimbIkStatus.Converged : UpperLimbIkStatus.BestEffort;

            return new UpperLimbIkResult
            {
                status = status,
                jointAngles = current,
                pose = currentPose,
                analyticReach = reach,
                requestedWristBodyM = requestedWristBodyM,
                reachableWristBodyM = solveTarget,
                positionResidualM = finalPositionError,
                elbowPoleResidualM = finalElbowPoleResidual,
                orientationResidualDeg = finalOrientationError,
                iterations = Math.Min(iterations + 1, options.maxIterations)
            };
        }

        static UpperLimbKinematicPose ForwardUnchecked(
            UpperLimbArmGeometry geometry, UpperLimbJointAngles joints)
        {
            float sideSign = geometry.side == SeatedHandSide.Right ? 1f : -1f;
            Quaternion clavicleDelta = Quaternion.identity;
            Vector3 shoulderPosition = geometry.shoulderPositionBodyM;
            Quaternion clavicleRotation = Quaternion.identity;
            if (geometry.supportsClavicleArticulation)
            {
                Quaternion protraction = Quaternion.AngleAxis(
                    joints.clavicleProtractionDeg,
                    geometry.clavicleProtractionAxisBody.normalized);
                Quaternion elevation = Quaternion.AngleAxis(
                    joints.clavicleElevationDeg,
                    geometry.clavicleElevationAxisBody.normalized);
                Quaternion clavicleAxialRotation = Quaternion.AngleAxis(
                    joints.clavicleAxialRotationDeg,
                    geometry.clavicleAxialRotationAxisBody.normalized);
                clavicleDelta = (clavicleAxialRotation * elevation * protraction).normalized;
                shoulderPosition = geometry.claviclePivotPositionBodyM +
                    clavicleDelta * (geometry.shoulderPositionBodyM - geometry.claviclePivotPositionBodyM);
                clavicleRotation = clavicleDelta * geometry.neutralClavicleRotationBody.normalized;
            }
            Quaternion abduction = Quaternion.AngleAxis(
                joints.shoulderAbductionDeg, geometry.shoulderAbductionAxisBody.normalized);
            Quaternion flexion = Quaternion.AngleAxis(
                joints.shoulderFlexionDeg, geometry.shoulderFlexionAxisBody.normalized);
            Quaternion axialRotation = Quaternion.AngleAxis(
                joints.shoulderRotationDeg, geometry.shoulderRotationAxisBody.normalized);
            Quaternion shoulderRotation = (abduction * flexion * axialRotation).normalized;

            Quaternion elbowRotation = Quaternion.AngleAxis(
                joints.elbowFlexionDeg, geometry.elbowFlexionAxisBody.normalized);
            Quaternion upperRotation = clavicleDelta * shoulderRotation * geometry.neutralUpperRotationBody.normalized;
            Quaternion forearmRotation = clavicleDelta * shoulderRotation * elbowRotation *
                geometry.neutralForearmRotationBody.normalized * Quaternion.AngleAxis(
                    joints.forearmPronationDeg * sideSign, geometry.forearmLongAxisLocal.normalized);
            Vector3 elbow = shoulderPosition +
                upperRotation * geometry.upperArmSegmentVectorLocalM;
            Vector3 wrist = elbow + forearmRotation * geometry.forearmSegmentVectorLocalM;
            Quaternion wristRotation = forearmRotation * geometry.neutralHandRelativeRotation.normalized *
                Quaternion.AngleAxis(joints.wristFlexionDeg,
                    geometry.wristFlexionAxisLocal.normalized) *
                Quaternion.AngleAxis(joints.wristDeviationDeg,
                    geometry.wristDeviationAxisLocal.normalized);

            return new UpperLimbKinematicPose
            {
                shoulderPositionBodyM = shoulderPosition,
                clavicleRotationBody = clavicleRotation,
                elbowPositionBodyM = elbow,
                wristPositionBodyM = wrist,
                upperArmRotationBody = upperRotation.normalized,
                forearmRotationBody = forearmRotation.normalized,
                wristRotationBody = wristRotation.normalized
            };
        }

        static bool BuildJacobian(
            UpperLimbArmGeometry geometry, UpperLimbRomProfile rom,
            UpperLimbJointAngles joints, UpperLimbKinematicPose basePose,
            SeatedArmSolver.Solution reach, UpperLimbIkOptions options, double[,] jacobian)
        {
            float stepDeg = options.finiteDifferenceDeg;
            bool hasElbowPole = TryCreateElbowPoleReference(basePose.shoulderPositionBodyM, reach,
                out Vector3 poleAxis, out Vector3 poleRadialAxis,
                out Vector3 poleTangentAxis, out _);
            GetElbowPoleCoordinates(basePose, basePose.shoulderPositionBodyM, poleAxis, poleRadialAxis,
                poleTangentAxis, out float baseRadial, out float baseTangent);
            for (int dof = 0; dof < DofCount; dof++)
            {
                UpperLimbJointAngles plus = rom.Clamp(joints.With(dof, joints.Get(dof) + stepDeg), out _);
                float appliedDeg = plus.Get(dof) - joints.Get(dof);
                if (Mathf.Abs(appliedDeg) < stepDeg * 0.1f)
                {
                    plus = rom.Clamp(joints.With(dof, joints.Get(dof) - stepDeg), out _);
                    appliedDeg = plus.Get(dof) - joints.Get(dof);
                }
                if (Mathf.Abs(appliedDeg) < 0.0001f ||
                    !UpperLimbKinematics.TryForward(geometry, plus, rom,
                        out UpperLimbKinematicPose pose, out _))
                {
                    for (int row = 0; row < TaskDimension; row++)
                        jacobian[row, dof] = 0.0;
                    continue;
                }

                double deltaRad = appliedDeg * Mathf.Deg2Rad;
                Vector3 positionDelta = pose.wristPositionBodyM - basePose.wristPositionBodyM;
                jacobian[0, dof] = positionDelta.x / deltaRad;
                jacobian[1, dof] = positionDelta.y / deltaRad;
                jacobian[2, dof] = positionDelta.z / deltaRad;
                Vector3 rotationDelta = RotationVector(
                    pose.wristRotationBody * Quaternion.Inverse(basePose.wristRotationBody));
                jacobian[3, dof] = rotationDelta.x * options.orientationWeightM / deltaRad;
                jacobian[4, dof] = rotationDelta.y * options.orientationWeightM / deltaRad;
                jacobian[5, dof] = rotationDelta.z * options.orientationWeightM / deltaRad;
                if (hasElbowPole)
                {
                    GetElbowPoleCoordinates(pose, basePose.shoulderPositionBodyM, poleAxis, poleRadialAxis,
                        poleTangentAxis, out float radial, out float tangent);
                    jacobian[6, dof] = (radial - baseRadial) * options.elbowPoleWeight / deltaRad;
                    jacobian[7, dof] = (tangent - baseTangent) * options.elbowPoleWeight / deltaRad;
                }
            }
            return true;
        }

        static void BuildError(
            UpperLimbArmGeometry geometry, SeatedArmSolver.Solution reach,
            UpperLimbKinematicPose pose, Vector3 targetPosition, Quaternion targetRotation,
            float orientationWeightM, float elbowPoleWeight, out double[] error,
            out float positionErrorM, out float orientationErrorDeg,
            out float elbowPoleResidualM)
        {
            Vector3 position = targetPosition - pose.wristPositionBodyM;
            Vector3 rotation = RotationVector(targetRotation * Quaternion.Inverse(pose.wristRotationBody));
            error = new double[TaskDimension]
            {
                position.x, position.y, position.z,
                rotation.x * orientationWeightM,
                rotation.y * orientationWeightM,
                rotation.z * orientationWeightM,
                0.0, 0.0
            };
            positionErrorM = position.magnitude;
            orientationErrorDeg = rotation.magnitude * Mathf.Rad2Deg;
            elbowPoleResidualM = 0f;

            if (!TryCreateElbowPoleReference(pose.shoulderPositionBodyM, reach,
                    out Vector3 poleAxis, out Vector3 poleRadialAxis,
                    out Vector3 poleTangentAxis, out float targetRadius))
                return;

            GetElbowPoleCoordinates(pose, pose.shoulderPositionBodyM, poleAxis, poleRadialAxis,
                poleTangentAxis, out float radial, out float tangent);
            float radialError = targetRadius - radial;
            float tangentError = -tangent;
            error[6] = radialError * elbowPoleWeight;
            error[7] = tangentError * elbowPoleWeight;
            elbowPoleResidualM = Mathf.Sqrt(radialError * radialError + tangentError * tangentError);
        }

        /// <summary>
        /// Measures the current pose's elbow-pole error against the analytic reach branch.
        /// This is distinct from the residual measured at the IK solver's returned target pose.
        /// </summary>
        public static bool TryGetElbowPoleResidual(
            UpperLimbKinematicPose pose, SeatedArmSolver.Solution reach,
            out float residualM)
        {
            residualM = 0f;
            if (!IsFinite(pose.shoulderPositionBodyM) || !IsFinite(pose.elbowPositionBodyM) ||
                !TryCreateElbowPoleReference(pose.shoulderPositionBodyM,
                    reach, out Vector3 poleAxis, out Vector3 poleRadialAxis,
                    out Vector3 poleTangentAxis, out float targetRadius))
                return false;

            GetElbowPoleCoordinates(pose, pose.shoulderPositionBodyM,
                poleAxis, poleRadialAxis, poleTangentAxis, out float radial, out float tangent);
            float radialError = targetRadius - radial;
            residualM = Mathf.Sqrt(radialError * radialError + tangent * tangent);
            return IsFinite(residualM);
        }

        static bool TryCreateElbowPoleReference(
            Vector3 shoulderPositionBodyM, SeatedArmSolver.Solution reach,
            out Vector3 axis, out Vector3 radialAxis, out Vector3 tangentAxis,
            out float targetRadius)
        {
            axis = Vector3.zero;
            radialAxis = Vector3.zero;
            tangentAxis = Vector3.zero;
            targetRadius = 0f;
            Vector3 reachAxis = reach.SolvedWristPositionMeters - shoulderPositionBodyM;
            float reachDistance = reachAxis.magnitude;
            if (!IsFinite(reachDistance) || reachDistance <= 0.0001f)
                return false;

            axis = reachAxis / reachDistance;
            Vector3 targetRadial = Vector3.ProjectOnPlane(
                reach.ElbowPositionMeters - shoulderPositionBodyM, axis);
            if (!IsFinite(targetRadial) || targetRadial.sqrMagnitude <= 0.000001f)
                return false;

            targetRadius = targetRadial.magnitude;
            radialAxis = targetRadial / targetRadius;
            tangentAxis = Vector3.Cross(axis, radialAxis).normalized;
            return IsFinite(targetRadius) && targetRadius > 0.0001f &&
                   IsFinite(radialAxis) && IsFinite(tangentAxis) && tangentAxis.sqrMagnitude > 0.5f;
        }

        static void GetElbowPoleCoordinates(
            UpperLimbKinematicPose pose, Vector3 shoulderPositionBodyM,
            Vector3 axis, Vector3 radialAxis, Vector3 tangentAxis,
            out float radial, out float tangent)
        {
            radial = 0f;
            tangent = 0f;
            if (axis.sqrMagnitude <= 0.5f || radialAxis.sqrMagnitude <= 0.5f ||
                tangentAxis.sqrMagnitude <= 0.5f)
                return;

            Vector3 currentRadial = Vector3.ProjectOnPlane(
                pose.elbowPositionBodyM - shoulderPositionBodyM, axis);
            radial = Vector3.Dot(currentRadial, radialAxis);
            tangent = Vector3.Dot(currentRadial, tangentAxis);
        }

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

        static float ErrorNorm(double[] error)
        {
            double sum = 0.0;
            for (int i = 0; i < error.Length; i++)
                sum += error[i] * error[i];
            return (float)Math.Sqrt(sum);
        }

        static bool TrySolveLinear(double[,] matrix, double[] rhs, out double[] result)
        {
            int size = rhs.Length;
            result = new double[size];
            var augmented = new double[size, size + 1];
            for (int row = 0; row < size; row++)
            {
                for (int column = 0; column < size; column++)
                    augmented[row, column] = matrix[row, column];
                augmented[row, size] = rhs[row];
            }

            for (int pivot = 0; pivot < size; pivot++)
            {
                int bestRow = pivot;
                for (int row = pivot + 1; row < size; row++)
                    if (Math.Abs(augmented[row, pivot]) > Math.Abs(augmented[bestRow, pivot]))
                        bestRow = row;
                if (Math.Abs(augmented[bestRow, pivot]) < 1e-12)
                    return false;

                if (bestRow != pivot)
                    for (int column = pivot; column <= size; column++)
                    {
                        double swap = augmented[pivot, column];
                        augmented[pivot, column] = augmented[bestRow, column];
                        augmented[bestRow, column] = swap;
                    }

                double divisor = augmented[pivot, pivot];
                for (int column = pivot; column <= size; column++)
                    augmented[pivot, column] /= divisor;
                for (int row = 0; row < size; row++)
                {
                    if (row == pivot)
                        continue;
                    double factor = augmented[row, pivot];
                    for (int column = pivot; column <= size; column++)
                        augmented[row, column] -= factor * augmented[pivot, column];
                }
            }

            for (int row = 0; row < size; row++)
            {
                result[row] = augmented[row, size];
                if (double.IsNaN(result[row]) || double.IsInfinity(result[row]))
                    return false;
            }
            return true;
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsRotation(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool HasClavicleMotion(UpperLimbJointAngles joints) =>
            Mathf.Abs(joints.clavicleProtractionDeg) > 0.0001f ||
            Mathf.Abs(joints.clavicleElevationDeg) > 0.0001f ||
            Mathf.Abs(joints.clavicleAxialRotationDeg) > 0.0001f;
    }

    /// <summary>
    /// Per-joint acceleration and speed limited position planner with
    /// stopping-distance prediction. Its state is supplied by the owner so left
    /// and right trajectories remain independent.
    /// </summary>
    public static class UpperLimbMotionPlanner
    {
        public static UpperLimbJointAnglesRadians Step(
            UpperLimbJointAnglesRadians current, UpperLimbJointAnglesRadians target,
            ref UpperLimbJointAnglesRadians velocity, out UpperLimbJointAnglesRadians acceleration,
            float maximumSpeedRadPerSecond, float maximumAccelerationRadPerSecondSquared,
            float deltaTimeSeconds)
        {
            acceleration = default;
            if (!current.IsFinite || !target.IsFinite || !velocity.IsFinite ||
                !IsFinite(maximumSpeedRadPerSecond) || maximumSpeedRadPerSecond < 0f ||
                !IsFinite(maximumAccelerationRadPerSecondSquared) ||
                maximumAccelerationRadPerSecondSquared < 0f ||
                !IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
            {
                velocity = default;
                return current.IsFinite ? current : default;
            }

            UpperLimbJointAnglesRadians result = current;
            float maxSpeed = maximumSpeedRadPerSecond;
            float maxAcceleration = maximumAccelerationRadPerSecondSquared;
            for (int dof = 0; dof < 10; dof++)
            {
                float before = current.Get(dof);
                float previousVelocity = velocity.Get(dof);
                float delta = target.Get(dof) - before;
                float nextVelocity;
                float nextPosition;

                if (maxSpeed <= 0f || maxAcceleration <= 0f)
                {
                    nextVelocity = 0f;
                    nextPosition = before;
                }
                else
                {
                    float accelerationStep = maxAcceleration * deltaTimeSeconds;
                    // Solve the stopping-distance bound for the desired velocity.
                    // The extra accelerationStep term accounts for the next bounded
                    // deceleration interval, so braking starts before the target.
                    float brakingSpeed = Mathf.Max(0f,
                        Mathf.Sqrt(accelerationStep * accelerationStep +
                            2f * maxAcceleration * Mathf.Abs(delta)) - accelerationStep);
                    float desiredVelocity = Mathf.Sign(delta) * Mathf.Min(maxSpeed, brakingSpeed);
                    nextVelocity = Mathf.MoveTowards(previousVelocity, desiredVelocity,
                        maxAcceleration * deltaTimeSeconds);
                    nextPosition = before + nextVelocity * deltaTimeSeconds;

                    const float jointToleranceRad = 0.0000017453293f;
                    bool reachedTarget = Mathf.Abs(delta) <= jointToleranceRad &&
                        Mathf.Abs(nextVelocity) <= jointToleranceRad;
                    bool crossedTarget = Mathf.Abs(delta) > jointToleranceRad &&
                        Mathf.Sign(target.Get(dof) - nextPosition) != Mathf.Sign(delta);
                    if (reachedTarget || crossedTarget ||
                        Mathf.Abs(nextPosition - target.Get(dof)) <= jointToleranceRad)
                    {
                        nextPosition = target.Get(dof);
                        nextVelocity = 0f;
                    }
                }

                result = result.With(dof, nextPosition);
                velocity = velocity.With(dof, nextVelocity);
                acceleration = acceleration.With(dof,
                    (nextVelocity - previousVelocity) / deltaTimeSeconds);
            }
            return result;
        }

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
