using System;
using Neuralife.VirtualHand.Body;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Additive finger-channel source registered into Game03's existing
    /// HandInputRouter. It is per-side and dormant until explicit controls arrive.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Hand Pose Provider")]
    [DisallowMultipleComponent]
    public sealed class UpperLimbHandPoseProvider : MonoBehaviour, IHandPoseProvider
    {
        [Serializable]
        public struct Sample
        {
            public SeatedHandSide side;
            public string sourceCategory;
            public string sourceId;
            public UpperLimbInputProvenance provenance;
            public long epoch;
            public long revision;
            public double timestampS;
            public bool isValid;
            public bool isCancelled;
            public string cancellationReason;
            public bool hasWrist;
            public Vector3 wristPositionWorld;
            public Quaternion wristRotationWorld;
            public float[] controls20;
        }

        sealed class SideState
        {
            public float[] controls;
            public Sample sample;
            public long flushThroughFrame = -1;
        }

        readonly SideState _left = new SideState();
        readonly SideState _right = new SideState();
        string _sourceCategory = "manual";

        public string ProviderName => "Neuralife Upper Limb";
        public string SourceCategory => _sourceCategory;
        public bool IsActive => isActiveAndEnabled &&
            (IsAvailable(_left) || IsAvailable(_right));

        public float[] GetPose(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left) return GetPose(_left);
            if (side == SeatedHandSide.Right) return GetPose(_right);
            return null;
        }

        public bool TryGetSample(SeatedHandSide side, out Sample sample)
        {
            SideState state = side == SeatedHandSide.Left ? _left :
                side == SeatedHandSide.Right ? _right : null;
            if (state == null || (!state.sample.isValid && !state.sample.isCancelled))
            {
                sample = default;
                return false;
            }
            sample = CloneSample(state.sample);
            return true;
        }

        /// <summary>Publishes one validated 20-channel frame for exactly one hand.</summary>
        public bool TryPublish(
            SeatedHandSide side, float[] controls20, string sourceId,
            UpperLimbInputProvenance provenance, long epoch, long revision,
            double timestampS, Vector3 wristPositionWorld, Quaternion wristRotationWorld)
        {
            SideState state = side == SeatedHandSide.Left ? _left :
                side == SeatedHandSide.Right ? _right : null;
            string category = GetCategory(provenance);
            if (state == null || !isActiveAndEnabled ||
                !BilateralUpperLimbController.IsValidHandControls(controls20) ||
                string.IsNullOrWhiteSpace(sourceId) ||
                (provenance != UpperLimbInputProvenance.Preset &&
                 provenance != UpperLimbInputProvenance.Simulated &&
                 provenance != UpperLimbInputProvenance.Replay &&
                 provenance != UpperLimbInputProvenance.DeviceEstimate &&
                 provenance != UpperLimbInputProvenance.SensorMeasured &&
                 provenance != UpperLimbInputProvenance.KinematicInference) ||
                epoch < 1 || revision < 1 || !IsFinite(timestampS) || timestampS <= 0d ||
                !IsFinite(wristPositionWorld) || !IsValidRotation(wristRotationWorld))
                return false;

            Sample previous = state.sample;
            if (previous.isValid && epoch < previous.epoch)
                return false;
            if (previous.isValid && epoch == previous.epoch &&
                (revision <= previous.revision || timestampS <= previous.timestampS))
                return false;

            if (state.controls == null || state.controls.Length != 20)
                state.controls = new float[20];
            Array.Copy(controls20, state.controls, 20);
            state.sample = new Sample
            {
                side = side,
                sourceCategory = category,
                sourceId = sourceId.Trim(),
                provenance = provenance,
                epoch = epoch,
                revision = revision,
                timestampS = timestampS,
                isValid = true,
                isCancelled = false,
                cancellationReason = string.Empty,
                hasWrist = true,
                wristPositionWorld = wristPositionWorld,
                wristRotationWorld = wristRotationWorld.normalized,
                controls20 = state.controls
            };
            state.flushThroughFrame = -1;
            _sourceCategory = category;
            return true;
        }

        /// <summary>
        /// Cancels one side and supplies a neutral open-hand frame briefly, allowing
        /// the existing router to release held finger poses before another source wins.
        /// </summary>
        public void Cancel(SeatedHandSide side, string reason)
        {
            if (side == SeatedHandSide.Left) Cancel(_left, side, reason);
            else if (side == SeatedHandSide.Right) Cancel(_right, side, reason);
        }

        public void CancelAll(string reason)
        {
            Cancel(_left, SeatedHandSide.Left, reason);
            Cancel(_right, SeatedHandSide.Right, reason);
        }

        public bool TryGetWrist(SeatedHandSide side, out Vector3 worldPosition, out Quaternion worldRotation)
        {
            SideState state = side == SeatedHandSide.Left ? _left :
                side == SeatedHandSide.Right ? _right : null;
            if (state != null && state.sample.isValid && state.sample.hasWrist)
            {
                worldPosition = state.sample.wristPositionWorld;
                worldRotation = state.sample.wristRotationWorld;
                return true;
            }
            worldPosition = Vector3.zero;
            worldRotation = Quaternion.identity;
            return false;
        }

        float[] GetPose(SideState state)
        {
            if (!isActiveAndEnabled)
                return null;
            if (state.sample.isValid)
                return state.controls;
            if (Time.frameCount <= state.flushThroughFrame)
                return CreateNeutralControls();
            return null;
        }

        bool IsAvailable(SideState state) =>
            state.sample.isValid || Time.frameCount <= state.flushThroughFrame;

        static void Cancel(SideState state, SeatedHandSide side, string reason)
        {
            Sample previous = state.sample;
            state.controls = CreateNeutralControls();
            state.sample = new Sample
            {
                side = side,
                sourceCategory = previous.sourceCategory ?? string.Empty,
                sourceId = previous.sourceId ?? string.Empty,
                provenance = previous.provenance,
                epoch = previous.epoch,
                revision = previous.revision,
                timestampS = previous.timestampS,
                isValid = false,
                isCancelled = true,
                cancellationReason = reason ?? string.Empty,
                hasWrist = false,
                wristPositionWorld = Vector3.zero,
                wristRotationWorld = Quaternion.identity,
                controls20 = (float[])state.controls.Clone()
            };
            state.flushThroughFrame = Time.frameCount + 1;
        }

        static Sample CloneSample(Sample sample)
        {
            if (sample.controls20 != null)
                sample.controls20 = (float[])sample.controls20.Clone();
            return sample;
        }

        static float[] CreateNeutralControls()
        {
            var controls = new float[20];
            controls[3] = controls[7] = controls[11] = controls[15] = controls[19] = 0.5f;
            return controls;
        }

        static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        static string GetCategory(UpperLimbInputProvenance provenance)
        {
            switch (provenance)
            {
                // Preserve the established software-provider category; the provenance enum
                // carries the finer preset/simulated distinction.
                case UpperLimbInputProvenance.Preset: return "manual";
                case UpperLimbInputProvenance.Simulated: return "manual";
                case UpperLimbInputProvenance.Replay: return "replay";
                case UpperLimbInputProvenance.DeviceEstimate: return "device_estimate";
                case UpperLimbInputProvenance.SensorMeasured: return "device_measured";
                case UpperLimbInputProvenance.KinematicInference: return "inference";
                default: return "unknown";
            }
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        static bool IsValidRotation(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
