using System;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Bounded options for wrist-pose prediction. Prediction is an inferred
    /// target and never changes the provenance of its source samples.
    /// </summary>
    [Serializable]
    public struct UpperLimbWristPosePredictionOptions
    {
        public float predictionLeadSeconds;
        public float maximumExtrapolationSeconds;
        public float maximumSampleAgeSeconds;
        public float maximumSampleGapSeconds;
        public float maximumLinearSpeedMetersPerSecond;
        public float maximumAngularSpeedDegreesPerSecond;

        public static UpperLimbWristPosePredictionOptions Default => new UpperLimbWristPosePredictionOptions
        {
            predictionLeadSeconds = 0.016f,
            maximumExtrapolationSeconds = 0.03f,
            maximumSampleAgeSeconds = 0.1f,
            maximumSampleGapSeconds = 0.1f,
            maximumLinearSpeedMetersPerSecond = 1f,
            maximumAngularSpeedDegreesPerSecond = 720f
        };

        public bool IsValid => IsFinite(predictionLeadSeconds) && predictionLeadSeconds >= 0f &&
            IsFinite(maximumExtrapolationSeconds) && maximumExtrapolationSeconds >= predictionLeadSeconds &&
            maximumExtrapolationSeconds <= 0.05f &&
            IsFinite(maximumSampleAgeSeconds) && maximumSampleAgeSeconds >= 0.001f &&
            maximumSampleAgeSeconds <= 0.2f &&
            IsFinite(maximumSampleGapSeconds) && maximumSampleGapSeconds >= 0.002f &&
            maximumSampleGapSeconds <= 0.2f &&
            IsFinite(maximumLinearSpeedMetersPerSecond) &&
            maximumLinearSpeedMetersPerSecond > 0f && maximumLinearSpeedMetersPerSecond <= 10f &&
            IsFinite(maximumAngularSpeedDegreesPerSecond) &&
            maximumAngularSpeedDegreesPerSecond > 0f && maximumAngularSpeedDegreesPerSecond <= 1440f;

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>
    /// A predicted wrist endpoint. provenance is always KinematicInference;
    /// originalProvenance and originalSourceId describe the latest input sample.
    /// </summary>
    [Serializable]
    public struct UpperLimbWristPosePrediction
    {
        public bool isValid;
        public Vector3 positionReferenceM;
        public Quaternion rotationReference;
        public UpperLimbInputProvenance provenance;
        public UpperLimbInputProvenance originalProvenance;
        public string originalSourceId;
        public string sourceClockId;
        public float sourceAgeSeconds;
        public float extrapolationHorizonSeconds;
    }

    /// <summary>
    /// Per-side linear/angular wrist extrapolator. It accepts only monotonic
    /// samples in the caller's stable reference frame and resets at source,
    /// provenance, or long-gap boundaries. It does not own a rig or write bones.
    /// </summary>
    public sealed class UpperLimbWristPosePredictor
    {
        struct Sample
        {
            public Vector3 position;
            public Quaternion rotation;
            public double timestamp;
            public string clockId;
            public UpperLimbInputProvenance provenance;
            public string sourceId;
        }

        sealed class SideState
        {
            public bool hasPrevious;
            public Sample previous;
            public bool hasLatest;
            public Sample latest;
        }

        const float MinimumSampleIntervalSeconds = 0.001f;
        readonly SideState _left = new SideState();
        readonly SideState _right = new SideState();

        public bool TryAddSample(
            SeatedHandSide side, Vector3 positionReferenceM,
            Quaternion rotationReference, double timestampSeconds,
            string clockId, UpperLimbInputProvenance provenance, string sourceId,
            UpperLimbWristPosePredictionOptions options)
        {
            if (!options.IsValid || !IsSupportedSide(side) ||
                !IsFinite(positionReferenceM) || !TryNormalize(rotationReference, out Quaternion normalized) ||
                !IsFinite(timestampSeconds) || string.IsNullOrWhiteSpace(clockId) ||
                string.IsNullOrWhiteSpace(sourceId) ||
                (provenance != UpperLimbInputProvenance.SensorMeasured &&
                 provenance != UpperLimbInputProvenance.DeviceEstimate))
                return false;

            SideState state = GetState(side);
            string normalizedClockId = clockId.Trim();
            string normalizedSourceId = sourceId.Trim();
            var sample = new Sample
            {
                position = positionReferenceM,
                rotation = normalized,
                timestamp = timestampSeconds,
                clockId = normalizedClockId,
                provenance = provenance,
                sourceId = normalizedSourceId
            };

            if (!state.hasLatest ||
                !string.Equals(state.latest.sourceId, normalizedSourceId, StringComparison.Ordinal) ||
                !string.Equals(state.latest.clockId, normalizedClockId, StringComparison.Ordinal) ||
                state.latest.provenance != provenance)
            {
                state.hasPrevious = false;
                state.previous = default;
                state.latest = sample;
                state.hasLatest = true;
                return true;
            }

            if (timestampSeconds <= state.latest.timestamp)
                return false;

            double sampleGap = timestampSeconds - state.latest.timestamp;
            if (sampleGap > options.maximumSampleGapSeconds ||
                sampleGap < MinimumSampleIntervalSeconds)
            {
                state.hasPrevious = false;
                state.previous = default;
            }
            else
            {
                state.previous = state.latest;
                state.hasPrevious = true;
            }
            state.latest = sample;
            return true;
        }

        public bool TryPredict(
            SeatedHandSide side, double nowSeconds,
            UpperLimbWristPosePredictionOptions options,
            out UpperLimbWristPosePrediction prediction)
        {
            prediction = default;
            if (!options.IsValid || !IsSupportedSide(side) || !IsFinite(nowSeconds))
                return false;

            SideState state = GetState(side);
            if (!state.hasPrevious || !state.hasLatest)
                return false;

            Sample previous = state.previous;
            Sample latest = state.latest;
            double sampleInterval = latest.timestamp - previous.timestamp;
            double sampleAge = nowSeconds - latest.timestamp;
            if (sampleInterval < MinimumSampleIntervalSeconds ||
                sampleInterval > options.maximumSampleGapSeconds ||
                sampleAge < 0d || sampleAge > options.maximumSampleAgeSeconds ||
                latest.provenance != UpperLimbInputProvenance.SensorMeasured &&
                latest.provenance != UpperLimbInputProvenance.DeviceEstimate)
                return false;

            float horizon = Mathf.Min(
                options.predictionLeadSeconds + (float)sampleAge,
                options.maximumExtrapolationSeconds);
            if (!(horizon > 0f) || !IsFinite(horizon))
                return false;

            Vector3 velocity = (latest.position - previous.position) / (float)sampleInterval;
            velocity = ClampMagnitude(velocity, options.maximumLinearSpeedMetersPerSecond);
            Vector3 predictedPosition = latest.position + velocity * horizon;
            Quaternion predictedRotation = ExtrapolateRotation(
                previous.rotation, latest.rotation, (float)sampleInterval,
                horizon, options.maximumAngularSpeedDegreesPerSecond);
            if (!IsFinite(predictedPosition) || !TryNormalize(predictedRotation, out predictedRotation))
                return false;

            prediction = new UpperLimbWristPosePrediction
            {
                isValid = true,
                positionReferenceM = predictedPosition,
                rotationReference = predictedRotation,
                provenance = UpperLimbInputProvenance.KinematicInference,
                originalProvenance = latest.provenance,
                originalSourceId = latest.sourceId,
                sourceClockId = latest.clockId,
                sourceAgeSeconds = (float)sampleAge,
                extrapolationHorizonSeconds = horizon
            };
            return true;
        }

        public bool TryGetLatest(
            SeatedHandSide side, out Vector3 positionReferenceM,
            out Quaternion rotationReference)
        {
            positionReferenceM = default;
            rotationReference = Quaternion.identity;
            if (!IsSupportedSide(side))
                return false;
            SideState state = GetState(side);
            if (!state.hasLatest)
                return false;
            positionReferenceM = state.latest.position;
            rotationReference = state.latest.rotation;
            return true;
        }

        public void Reset(SeatedHandSide side)
        {
            if (!IsSupportedSide(side))
                return;
            SideState state = GetState(side);
            state.hasPrevious = false;
            state.previous = default;
            state.hasLatest = false;
            state.latest = default;
        }

        public void ResetAll()
        {
            Reset(SeatedHandSide.Left);
            Reset(SeatedHandSide.Right);
        }

        static Quaternion ExtrapolateRotation(
            Quaternion previous, Quaternion latest, float sampleInterval,
            float horizon, float maximumAngularSpeedDegreesPerSecond)
        {
            if (Quaternion.Dot(previous, latest) < 0f)
                latest = Negate(latest);

            Quaternion delta = latest * Quaternion.Inverse(previous);
            if (!TryNormalize(delta, out delta))
                return latest;

            delta.ToAngleAxis(out float angleDegrees, out Vector3 axis);
            if (angleDegrees > 180f)
                angleDegrees -= 360f;
            if (Mathf.Abs(angleDegrees) < 0.0001f || axis.sqrMagnitude < 0.000001f)
                return latest;

            float angularVelocity = Mathf.Clamp(
                angleDegrees / sampleInterval,
                -maximumAngularSpeedDegreesPerSecond,
                maximumAngularSpeedDegreesPerSecond);
            float predictedAngle = angularVelocity * horizon;
            return Quaternion.AngleAxis(predictedAngle, axis.normalized) * latest;
        }

        static Vector3 ClampMagnitude(Vector3 value, float maximumMagnitude)
        {
            float magnitude = value.magnitude;
            return magnitude > maximumMagnitude && magnitude > 0f
                ? value * (maximumMagnitude / magnitude)
                : value;
        }

        static Quaternion Negate(Quaternion value) =>
            new Quaternion(-value.x, -value.y, -value.z, -value.w);

        static bool TryNormalize(Quaternion value, out Quaternion normalized)
        {
            normalized = Quaternion.identity;
            float magnitudeSquared = value.x * value.x + value.y * value.y +
                value.z * value.z + value.w * value.w;
            if (!IsFinite(value) || magnitudeSquared < 0.000001f)
                return false;
            normalized = value.normalized;
            return IsFinite(normalized);
        }

        static bool IsSupportedSide(SeatedHandSide side) =>
            side == SeatedHandSide.Left || side == SeatedHandSide.Right;

        SideState GetState(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _left : _right;

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);

        static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
