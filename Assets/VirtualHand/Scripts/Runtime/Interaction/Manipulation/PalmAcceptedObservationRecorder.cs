using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.Manipulation
{
    /// <summary>
    /// Read-only sink for palm/object poses paired with an exact Host-accepted
    /// hand observation. This component never drives a Transform, owns no replay
    /// lifecycle, and performs no visualization.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Neuralife/Virtual Hand/Palm Accepted Observation Recorder")]
    public sealed class PalmAcceptedObservationRecorder : MonoBehaviour
    {
        public const string SchemaVersion =
            "neuralife.palm-runtime-observation/1.0.0";

        public ElenaSkinContactSampler[] handSamplers =
            Array.Empty<ElenaSkinContactSampler>();
        public GraspGeometryTarget[] objects = Array.Empty<GraspGeometryTarget>();
        [Min(0f)] public double timestampToleranceS = 1e-6d;
        public string exportRelativePath;

        readonly PalmAcceptedObservationState _state =
            new PalmAcceptedObservationState();

        public IReadOnlyList<AcceptedRuntimeObservation> AcceptedRuntimeObservations =>
            _state.Observations;

        public bool TryRecordAcceptedRuntimeObservation(
            VirtualHandHost host,
            in RoutedHandObservationKey expectedHand,
            GraspGeometryTarget configuredTarget,
            in TimedObjectPoseObservation objectObservation,
            string trajectoryId,
            string sampleId,
            out AcceptedRuntimeObservation accepted,
            out string invalidReason) =>
            PalmAcceptedObservationPipeline.TryRecord(_state, host, expectedHand,
                configuredTarget, objectObservation, trajectoryId, sampleId,
                handSamplers, objects, timestampToleranceS, out accepted,
                out invalidReason);

        public void ClearAcceptedRuntimeObservations() => _state.Clear();

        public string BuildAcceptedRuntimeNdjson() =>
            PalmAcceptedObservationPipeline.BuildNdjson(_state);

        public string BuildNdjson() => BuildAcceptedRuntimeNdjson();

        public string Export(string absolutePath)
        {
            if (string.IsNullOrWhiteSpace(absolutePath))
                throw new ArgumentException("export path is required", nameof(absolutePath));
            string directory = Path.GetDirectoryName(absolutePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(absolutePath, BuildAcceptedRuntimeNdjson(),
                new UTF8Encoding(false));
            return absolutePath;
        }

        [ContextMenu("Export Accepted Palm Observations NDJSON")]
        public void ExportConfiguredPath()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            Export(Path.GetFullPath(Path.Combine(root, exportRelativePath)));
        }
    }

    /// <summary>
    /// Non-serialized state shared by the dedicated recorder and the legacy
    /// PalmManipulationRecorder compatibility facade.
    /// </summary>
    internal sealed class PalmAcceptedObservationState
    {
        internal readonly List<AcceptedRuntimeObservation> Observations =
            new List<AcceptedRuntimeObservation>();
        internal readonly HashSet<string> Keys = new HashSet<string>(
            StringComparer.Ordinal);

        internal void Clear()
        {
            Observations.Clear();
            Keys.Clear();
        }
    }

    /// <summary>
    /// Pure read/validate/serialize pipeline. Keeping this outside either
    /// MonoBehaviour prevents legacy API compatibility from reintroducing a
    /// replay Update loop or Transform writes into the accepted recorder.
    /// </summary>
    internal static class PalmAcceptedObservationPipeline
    {
        internal static bool TryRecord(
            PalmAcceptedObservationState state,
            VirtualHandHost host,
            in RoutedHandObservationKey expectedHand,
            GraspGeometryTarget configuredTarget,
            in TimedObjectPoseObservation objectObservation,
            string trajectoryId,
            string sampleId,
            ElenaSkinContactSampler[] handSamplers,
            GraspGeometryTarget[] objects,
            double timestampToleranceS,
            out AcceptedRuntimeObservation accepted,
            out string invalidReason)
        {
            accepted = default;
            invalidReason = string.Empty;
            if (state == null)
                return Failure("missing_recorder_state", out invalidReason);
            if (host == null)
                return Failure("missing_host", out invalidReason);
            if (string.IsNullOrWhiteSpace(trajectoryId))
                return Failure("missing_trajectory_id", out invalidReason);
            if (string.IsNullOrWhiteSpace(sampleId))
                return Failure("missing_sample_id", out invalidReason);
            if ((uint)expectedHand.Hand > (uint)FingerContactHand.Right)
                return Failure("hand_mismatch", out invalidReason);
            if (expectedHand.SourceEpoch <= 0)
                return Failure("hand_epoch_mismatch", out invalidReason);
            if (expectedHand.SourceRevision <= 0)
                return Failure("hand_revision_mismatch", out invalidReason);
            if (!PalmRelativePoseSample.IsFinite(expectedHand.SourceTimestampS) ||
                expectedHand.SourceTimestampS < 0d)
                return Failure("hand_source_timestamp_mismatch", out invalidReason);
            if (!PalmRelativePoseSample.IsFinite(timestampToleranceS) ||
                timestampToleranceS < 0d)
                return Failure("invalid_timestamp_tolerance", out invalidReason);

            SeatedHandSide side = expectedHand.Hand == FingerContactHand.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!host.TryGetContactFrame(side, out HandTrackingFrame frame,
                                         out long epoch, out long revision))
                return Failure("contact_frame_unavailable", out invalidReason);
            if (frame.side != side)
                return Failure("hand_mismatch", out invalidReason);
            if (epoch != expectedHand.SourceEpoch)
                return Failure("hand_epoch_mismatch", out invalidReason);
            if (revision != expectedHand.SourceRevision)
                return Failure("hand_revision_mismatch", out invalidReason);
            if (BitConverter.DoubleToInt64Bits(frame.timestamp) !=
                BitConverter.DoubleToInt64Bits(expectedHand.SourceTimestampS))
                return Failure("hand_source_timestamp_mismatch", out invalidReason);
            if (!string.Equals(frame.inputSource, "replay", StringComparison.Ordinal))
                return Failure("unsupported_runtime_source", out invalidReason);

            FingerContactHand expectedSide = expectedHand.Hand;
            ElenaSkinContactSampler sampler = handSamplers?.FirstOrDefault(value =>
                value != null && value.hand == expectedSide);
            if (sampler == null ||
                (!sampler.IsResolved && !sampler.TryResolve(out _)) ||
                sampler.PalmReference == null || host.GetHand(side) != sampler.handDriver)
                return Failure("hand_rig_mismatch", out invalidReason);
            if (configuredTarget == null || objects == null ||
                !objects.Contains(configuredTarget) || !configuredTarget.TryValidate(out _))
                return Failure("unconfigured_target", out invalidReason);
            if (configuredTarget.objectId != objectObservation.ObjectId)
                return Failure("object_id_mismatch", out invalidReason);
            if (!string.Equals(configuredTarget.targetId, objectObservation.TargetId,
                               StringComparison.Ordinal))
                return Failure("target_id_mismatch", out invalidReason);
            if (ShapeOf(configuredTarget) != objectObservation.ObjectShape)
                return Failure("object_shape_mismatch", out invalidReason);
            if (!PalmRelativePoseSample.IsFinite(objectObservation.WorldPose.TimestampS) ||
                objectObservation.WorldPose.TimestampS < 0d)
                return Failure("invalid_object_timestamp", out invalidReason);

            var palmPose = new TimedRigidPose(frame.timestamp,
                sampler.PalmReference.position, sampler.PalmReference.rotation);
            if (!PalmRelativePoseSample.TryCreate(trajectoryId, sampleId,
                    expectedHand.SourceEpoch, expectedHand.Hand,
                    objectObservation.ObjectId, objectObservation.ObjectShape,
                    palmPose, objectObservation.WorldPose, timestampToleranceS,
                    out PalmRelativePoseSample relative))
                return Failure(relative.InvalidReason, out invalidReason);

            string key = RuntimeKey(expectedHand, objectObservation);
            if (!state.Keys.Add(key))
                return Failure("duplicate_runtime_observation", out invalidReason);
            accepted = new AcceptedRuntimeObservation(expectedHand, objectObservation,
                relative, frame.inputSource, frame.trackingOriginId);
            state.Observations.Add(accepted);
            return true;
        }

        internal static string BuildNdjson(PalmAcceptedObservationState state)
        {
            if (state == null)
                return string.Empty;
            var builder = new StringBuilder(state.Observations.Count * 768);
            foreach (AcceptedRuntimeObservation value in state.Observations)
                builder.Append(Serialize(value)).Append('\n');
            return builder.ToString();
        }

        static bool Failure(string reason, out string invalidReason)
        {
            invalidReason = string.IsNullOrEmpty(reason) ? "unknown" : reason;
            return false;
        }

        static PalmObjectShape ShapeOf(GraspGeometryTarget target)
        {
            switch (target.shape)
            {
                case GraspGeometryTarget.SurfaceShape.Sphere: return PalmObjectShape.Sphere;
                case GraspGeometryTarget.SurfaceShape.Box: return PalmObjectShape.Cube;
                case GraspGeometryTarget.SurfaceShape.Cylinder: return PalmObjectShape.Cylinder;
                default: throw new InvalidOperationException(
                    "unsupported_manipulation_shape");
            }
        }

        static string RuntimeKey(in RoutedHandObservationKey hand,
                                 in TimedObjectPoseObservation value) =>
            ((int)hand.Hand).ToString(CultureInfo.InvariantCulture) + "\u001f" +
            hand.SourceEpoch.ToString(CultureInfo.InvariantCulture) + "\u001f" +
            hand.SourceRevision.ToString(CultureInfo.InvariantCulture) + "\u001f" +
            BitConverter.DoubleToInt64Bits(hand.SourceTimestampS).ToString("X16",
                CultureInfo.InvariantCulture) + "\u001f" +
            value.ObjectId.ToString(CultureInfo.InvariantCulture) + "\u001f" +
            value.TargetId + "\u001f" +
            BitConverter.DoubleToInt64Bits(value.WorldPose.TimestampS).ToString("X16",
                CultureInfo.InvariantCulture);

        static string Serialize(AcceptedRuntimeObservation value)
        {
            PalmRelativePoseSample pose = value.RelativePose;
            var b = new StringBuilder(768).Append('{');
            Field(b, "schema_version", PalmAcceptedObservationRecorder.SchemaVersion)
                .Append(',');
            Field(b, "trajectory_id", pose.TrajectoryId).Append(',');
            Field(b, "sample_id", pose.SampleId).Append(',');
            Field(b, "hand", value.HandKey.Hand.ToString().ToLowerInvariant()).Append(',');
            Number(b, "source_epoch", value.HandKey.SourceEpoch).Append(',');
            Number(b, "source_revision", value.HandKey.SourceRevision).Append(',');
            Number(b, "hand_source_timestamp_s", value.HandKey.SourceTimestampS).Append(',');
            Field(b, "input_source", value.InputSource).Append(',');
            Field(b, "tracking_origin_id", value.TrackingOriginId).Append(',');
            Number(b, "object_id", value.Object.ObjectId).Append(',');
            Field(b, "target_id", value.Object.TargetId).Append(',');
            Field(b, "object_shape", value.Object.ObjectShape.ToString().ToLowerInvariant())
                .Append(',');
            Number(b, "object_timestamp_s", value.Object.WorldPose.TimestampS).Append(',');
            Number(b, "pose_pair_skew_s", Math.Abs(value.HandKey.SourceTimestampS -
                value.Object.WorldPose.TimestampS)).Append(',');
            Vector(b, "palm_world_position_m", pose.PalmWorldPositionM).Append(',');
            QuaternionField(b, "palm_world_rotation_xyzw", pose.PalmWorldRotation).Append(',');
            Vector(b, "object_world_position_m", pose.ObjectWorldPositionM).Append(',');
            QuaternionField(b, "object_world_rotation_xyzw", pose.ObjectWorldRotation)
                .Append(',');
            Vector(b, "object_palm_local_position_m", pose.PalmRelativePositionM).Append(',');
            QuaternionField(b, "object_palm_local_rotation_xyzw", pose.PalmRelativeRotation)
                .Append(',');
            Field(b, "source_type", PalmRelativePoseSample.SourceReplay).Append(',');
            Bool(b, "validity", pose.Valid).Append(',');
            NullableField(b, "invalid_reason", pose.Valid ? null : pose.InvalidReason);
            return b.Append('}').ToString();
        }

        static StringBuilder Field(StringBuilder b, string name, string value) =>
            b.Append('"').Append(name).Append("\":\"").Append(Escape(value)).Append('"');
        static StringBuilder NullableField(StringBuilder b, string name, string value) =>
            value == null ? b.Append('"').Append(name).Append("\":null") :
            Field(b, name, value);
        static StringBuilder Number(StringBuilder b, string name, long value) =>
            b.Append('"').Append(name).Append("\":")
                .Append(value.ToString(CultureInfo.InvariantCulture));
        static StringBuilder Number(StringBuilder b, string name, double value) =>
            b.Append('"').Append(name).Append("\":").Append(F(value));
        static StringBuilder Bool(StringBuilder b, string name, bool value) =>
            b.Append('"').Append(name).Append("\":").Append(value ? "true" : "false");
        static StringBuilder Vector(StringBuilder b, string name, Vector3 value) =>
            b.Append('"').Append(name).Append("\":[").Append(F(value.x)).Append(',')
                .Append(F(value.y)).Append(',').Append(F(value.z)).Append(']');
        static StringBuilder QuaternionField(StringBuilder b, string name, Quaternion value) =>
            b.Append('"').Append(name).Append("\":[").Append(F(value.x)).Append(',')
                .Append(F(value.y)).Append(',').Append(F(value.z)).Append(',')
                .Append(F(value.w)).Append(']');
        static string F(float value) => PalmRelativePoseSample.IsFinite(value)
            ? value.ToString("R", CultureInfo.InvariantCulture) : "null";
        static string F(double value) => PalmRelativePoseSample.IsFinite(value)
            ? value.ToString("R", CultureInfo.InvariantCulture) : "null";
        static string Escape(string value) => (value ?? string.Empty)
            .Replace("\\", "\\\\").Replace("\"", "\\\"")
            .Replace("\r", "\\r").Replace("\n", "\\n");
    }
}
