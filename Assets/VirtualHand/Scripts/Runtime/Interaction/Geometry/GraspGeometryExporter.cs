using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Manipulation;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.Geometry
{
    /// <summary>
    /// Deterministic software-only geometry recorder.  It reads actual
    /// Elena skin samples and target surfaces but does not feed
    /// FingerContactStateMachine, BimanualGraspCoordinator, or the R14 preview
    /// command mapper.  Therefore an exported valid geometry sample is not a
    /// new contact/grasp authority decision.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GraspGeometryExporter : MonoBehaviour
    {
        public const string SchemaVersion = "neuralife.grasp-geometry/1.1.0";
        public const string ReplaySourceType = PalmRelativePoseSample.SourceReplay;

        public ElenaSkinContactSampler[] handSamplers = Array.Empty<ElenaSkinContactSampler>();
        public GraspGeometryTarget[] targets = Array.Empty<GraspGeometryTarget>();
        [Min(0.0001f)] public float maximumSurfaceDistanceM = 0.005f;
        [Min(1)] public long sourceEpoch = 1;
        [Min(0f)] public double timestampSeconds;
        public string exportRelativePath =
            "Assets/VirtualHand/Experiments/GraspGeometry/GraspGeometrySamples.ndjson";

        [Serializable]
        public sealed class Record
        {
            public string SchemaVersion;
            public int ObjectId;
            public string TargetId;
            public FingerContactHand Hand;
            public FingerContactFinger Finger;
            public string SampleId;
            public long SourceEpoch;
            public double Timestamp;
            public string CoordinateFrame;
            public string Unit;
            public string SourceType;
            public string Provenance;
            public string ShapeType;
            public string GeometryVersion;
            public Vector3 TargetDimensionsM;
            public Vector3 TargetLocalPositionM;
            public Quaternion TargetLocalRotation;
            public Matrix4x4 TargetLocalToWorld;
            public bool HasGeometry;
            public Vector3 ContactPosition;
            public Vector3 ContactNormal;
            public Vector3 ObjectLocalPosition;
            public Vector3 ObjectLocalNormal;
            public Vector3 PalmLocalPosition;
            public Vector3 HandSurfacePosition;
            public Vector3 HandSurfaceNormal;
            public float DistanceToSurface;
            public float SignedDistance;
            public bool SurfaceValidity;
            public bool Validity;
            public string InvalidReason;
            public string TipBonePath;
            public int SourceVertexIndex;
        }

        public IReadOnlyList<Record> CaptureRecords()
        {
            var output = new List<Record>();
            var orderedTargets = (targets ?? Array.Empty<GraspGeometryTarget>())
                .Where(target => target != null)
                .OrderBy(target => target.objectId)
                .ThenBy(target => target.targetId, StringComparer.Ordinal)
                .ToArray();
            var orderedHands = (handSamplers ?? Array.Empty<ElenaSkinContactSampler>())
                .Where(sampler => sampler != null)
                .OrderBy(sampler => (int)sampler.hand)
                .ToArray();

            int sequence = 0;
            foreach (GraspGeometryTarget target in orderedTargets)
            foreach (ElenaSkinContactSampler sampler in orderedHands)
            {
                ElenaSkinContactSampler.SkinSample[] batch = null;
                string batchError = string.Empty;
                if (sourceEpoch <= 0)
                    batchError = "invalid_source_epoch";
                else if (!IsFinite(timestampSeconds) || timestampSeconds < 0d)
                    batchError = "invalid_timestamp";
                else if (!IsFinite(maximumSurfaceDistanceM) || maximumSurfaceDistanceM <= 0f)
                    batchError = "invalid_surface_tolerance";
                else
                {
                    // A complete five-element batch can be partially invalid:
                    // preserve each finger's own reason instead of promoting
                    // Thumb's result to a hand-wide failure.
                    sampler.TrySampleAllClosestSurfaces(target, out batch);
                    if (batch == null || batch.Length != 5)
                        batchError = "skin_batch_failed";
                }

                for (int fingerIndex = 0; fingerIndex < 5; fingerIndex++)
                {
                    var finger = (FingerContactFinger)fingerIndex;
                    var record = NewRecord(++sequence, target, sampler.hand, finger);
                    if (!string.IsNullOrEmpty(batchError))
                    {
                        Invalidate(record, batchError);
                        output.Add(record);
                        continue;
                    }
                    var sample = batch[fingerIndex];
                    if (!sample.Valid)
                    {
                        Invalidate(record, sample.InvalidReason);
                        output.Add(record);
                        continue;
                    }

                    record.HasGeometry = true;
                    record.ContactPosition = sample.Surface.SurfaceWorldM;
                    record.ContactNormal = sample.Surface.SurfaceNormalWorld;
                    record.ObjectLocalPosition = sample.Surface.ObjectLocalPositionM;
                    record.ObjectLocalNormal = sample.Surface.ObjectLocalNormal;
                    record.HandSurfacePosition = sample.HandSurfaceWorldM;
                    record.HandSurfaceNormal = sample.HandSurfaceNormalWorld;
                    record.SignedDistance = sample.Surface.SignedDistanceM;
                    record.DistanceToSurface = Mathf.Abs(record.SignedDistance);
                    record.TipBonePath = sample.TipBonePath;
                    record.SourceVertexIndex = sample.SourceVertexIndex;

                    Transform palm = sampler.PalmReference;
                    if (palm == null)
                    {
                        Invalidate(record, "missing_palm_reference");
                        output.Add(record);
                        continue;
                    }
                    // Elena is imported beneath a scaled FBX hierarchy. Unity's
                    // worldToLocalMatrix would therefore express this value in
                    // model units, not metres. Keep the palm origin/orientation
                    // while deliberately excluding hierarchy scale so every
                    // exported position remains in SI metres.
                    record.PalmLocalPosition = PalmRelativePoseSample.WorldToPalmPoint(
                        new Pose(palm.position, palm.rotation), record.ContactPosition);
                    if (!IsFinite(record.PalmLocalPosition) ||
                        !IsFinite(record.ContactPosition) || !IsFinite(record.ContactNormal) ||
                        !IsFinite(record.ObjectLocalPosition) || !IsFinite(record.ObjectLocalNormal) ||
                        !IsFinite(record.DistanceToSurface) || !IsFinite(record.SignedDistance))
                    {
                        Invalidate(record, "non_finite_geometry");
                        output.Add(record);
                        continue;
                    }

                    record.SurfaceValidity = sample.Surface.GeometryValid;
                    record.Validity = record.SurfaceValidity &&
                                      record.DistanceToSurface <= maximumSurfaceDistanceM;
                    record.InvalidReason = record.Validity ? string.Empty : "surface_distance_exceeds_tolerance";
                    output.Add(record);
                }
            }
            return output;
        }

        public string BuildNdjson()
        {
            var sb = new StringBuilder();
            IReadOnlyList<Record> records = CaptureRecords();
            for (int i = 0; i < records.Count; i++)
                sb.Append(Serialize(records[i])).Append('\n');
            return sb.ToString();
        }

        public string Export(string absolutePath)
        {
            if (string.IsNullOrWhiteSpace(absolutePath))
                throw new ArgumentException("export path is required", nameof(absolutePath));
            string directory = Path.GetDirectoryName(absolutePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(absolutePath, BuildNdjson(), new UTF8Encoding(false));
            return absolutePath;
        }

        [ContextMenu("Export Deterministic Grasp Geometry")]
        public void ExportConfiguredPath()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string absolute = Path.GetFullPath(Path.Combine(projectRoot, exportRelativePath));
            Export(absolute);
            Debug.Log("[GraspGeometryExporter] wrote " + absolute);
        }

        Record NewRecord(int sequence, GraspGeometryTarget target,
                         FingerContactHand hand, FingerContactFinger finger)
        {
            return new Record
            {
                SchemaVersion = SchemaVersion,
                ObjectId = target.objectId,
                TargetId = target.targetId,
                Hand = hand,
                Finger = finger,
                SampleId = "GG-" + sequence.ToString("D4", CultureInfo.InvariantCulture),
                SourceEpoch = sourceEpoch,
                Timestamp = timestampSeconds,
                CoordinateFrame = "contact_position=unity_world; object_local=target; palm_local=elena_palm",
                Unit = "m",
                SourceType = ReplaySourceType,
                Provenance = "synthetic_scene_asset_readback",
                ShapeType = target.shape.ToString().ToLowerInvariant(),
                GeometryVersion = target.GeometryVersion,
                TargetDimensionsM = target.DimensionsM,
                TargetLocalPositionM = target.transform.localPosition,
                TargetLocalRotation = Canonicalize(target.transform.localRotation),
                TargetLocalToWorld = target.transform.localToWorldMatrix,
                InvalidReason = string.Empty,
                SourceVertexIndex = -1,
                DistanceToSurface = float.NaN,
                SignedDistance = float.NaN,
            };
        }

        static void Invalidate(Record record, string reason)
        {
            record.Validity = false;
            record.SurfaceValidity = false;
            record.InvalidReason = string.IsNullOrEmpty(reason) ? "unknown" : reason;
        }

        static string Serialize(Record record)
        {
            var sb = new StringBuilder(768);
            sb.Append('{');
            Field(sb, "schema_version", record.SchemaVersion).Append(',');
            NumberField(sb, "object_id", record.ObjectId).Append(',');
            Field(sb, "target_id", record.TargetId).Append(',');
            Field(sb, "hand", record.Hand.ToString().ToLowerInvariant()).Append(',');
            Field(sb, "finger", record.Finger.ToString().ToLowerInvariant()).Append(',');
            Field(sb, "sample_id", record.SampleId).Append(',');
            NumberField(sb, "source_epoch", record.SourceEpoch).Append(',');
            DoubleField(sb, "timestamp", record.Timestamp).Append(',');
            Field(sb, "coordinate_frame", record.CoordinateFrame).Append(',');
            Field(sb, "unit", record.Unit).Append(',');
            Field(sb, "source_type", record.SourceType).Append(',');
            Field(sb, "provenance", record.Provenance).Append(',');
            Field(sb, "shape_type", record.ShapeType).Append(',');
            Field(sb, "geometry_version", record.GeometryVersion).Append(',');
            VectorField(sb, "target_dimensions", record.TargetDimensionsM, true).Append(',');
            VectorField(sb, "target_local_position", record.TargetLocalPositionM, true).Append(',');
            QuaternionField(sb, "target_local_rotation", record.TargetLocalRotation).Append(',');
            MatrixField(sb, "target_local_to_world", record.TargetLocalToWorld).Append(',');
            VectorField(sb, "contact_position", record.ContactPosition, record.HasGeometry).Append(',');
            VectorField(sb, "contact_normal", record.ContactNormal, record.HasGeometry).Append(',');
            VectorField(sb, "object_local_position", record.ObjectLocalPosition, record.HasGeometry).Append(',');
            VectorField(sb, "object_local_normal", record.ObjectLocalNormal, record.HasGeometry).Append(',');
            VectorField(sb, "palm_local_position", record.PalmLocalPosition, record.HasGeometry).Append(',');
            VectorField(sb, "hand_surface_position", record.HandSurfacePosition, record.HasGeometry).Append(',');
            VectorField(sb, "hand_surface_normal", record.HandSurfaceNormal, record.HasGeometry).Append(',');
            NullableFloatField(sb, "surface_distance", record.DistanceToSurface,
                record.HasGeometry && IsFinite(record.DistanceToSurface)).Append(',');
            NullableFloatField(sb, "signed_distance", record.SignedDistance,
                record.HasGeometry && IsFinite(record.SignedDistance)).Append(',');
            BoolField(sb, "surface_validity", record.SurfaceValidity).Append(',');
            BoolField(sb, "contact_validity", record.Validity).Append(',');
            BoolField(sb, "validity", record.Validity).Append(',');
            NullableField(sb, "invalid_reason", record.Validity ? null : record.InvalidReason).Append(',');
            NullableField(sb, "tip_bone_path", record.HasGeometry ? record.TipBonePath : null).Append(',');
            NumberField(sb, "source_vertex_index", record.HasGeometry ? record.SourceVertexIndex : -1);
            return sb.Append('}').ToString();
        }

        static StringBuilder Field(StringBuilder sb, string name, string value) =>
            sb.Append('"').Append(name).Append("\":\"").Append(Escape(value)).Append('"');
        static StringBuilder NullableField(StringBuilder sb, string name, string value) =>
            value == null ? sb.Append('"').Append(name).Append("\":null") : Field(sb, name, value);
        static StringBuilder NumberField(StringBuilder sb, string name, long value) =>
            sb.Append('"').Append(name).Append("\":").Append(value.ToString(CultureInfo.InvariantCulture));
        static StringBuilder DoubleField(StringBuilder sb, string name, double value) =>
            sb.Append('"').Append(name).Append("\":").Append(value.ToString("R", CultureInfo.InvariantCulture));
        static StringBuilder BoolField(StringBuilder sb, string name, bool value) =>
            sb.Append('"').Append(name).Append("\":").Append(value ? "true" : "false");
        static StringBuilder NullableFloatField(StringBuilder sb, string name, float value, bool hasValue) =>
            hasValue
                ? sb.Append('"').Append(name).Append("\":").Append(F(value))
                : sb.Append('"').Append(name).Append("\":null");
        static StringBuilder VectorField(StringBuilder sb, string name, Vector3 value, bool hasValue)
        {
            sb.Append('"').Append(name).Append("\":");
            if (!hasValue)
                return sb.Append("null");
            return sb.Append('[').Append(F(value.x)).Append(',').Append(F(value.y)).Append(',')
                .Append(F(value.z)).Append(']');
        }

        static StringBuilder QuaternionField(StringBuilder sb, string name, Quaternion value) =>
            sb.Append('"').Append(name).Append("\":[")
                .Append(F(value.x)).Append(',').Append(F(value.y)).Append(',')
                .Append(F(value.z)).Append(',').Append(F(value.w)).Append(']');

        /// <summary>Writes a row-major matrix so external tools can reproduce world projection.</summary>
        static StringBuilder MatrixField(StringBuilder sb, string name, Matrix4x4 value)
        {
            sb.Append('"').Append(name).Append("\":[");
            for (int row = 0; row < 4; row++)
            for (int column = 0; column < 4; column++)
            {
                if (row != 0 || column != 0)
                    sb.Append(',');
                sb.Append(F(value[row, column]));
            }
            return sb.Append(']');
        }

        static Quaternion Canonicalize(Quaternion value)
        {
            value = Quaternion.Normalize(value);
            return value.w < 0f
                ? new Quaternion(-value.x, -value.y, -value.z, -value.w)
                : value;
        }

        static string Escape(string value) => (value ?? string.Empty)
            .Replace("\\", "\\\\").Replace("\"", "\\\"")
            .Replace("\r", "\\r").Replace("\n", "\\n");
        static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
    }
}
