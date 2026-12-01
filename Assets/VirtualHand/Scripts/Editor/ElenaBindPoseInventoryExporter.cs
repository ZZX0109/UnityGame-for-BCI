using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// GLM-H01-151: walks the Elena hand prefabs' actual Transform hierarchies
    /// and SkinnedMeshRenderer bone arrays, and writes the deterministic
    /// bind-pose inventory JSON (schema bind-pose-inventory/v1). Asset evidence
    /// only: everything exported derives from the imported assets, tagged
    /// asset-derived, separate from sensor or live-anatomy data.
    ///
    /// Per the contract, a bind matrix is attached per bone path; when two
    /// renderers disagree on a directly matched bone the disagreement is
    /// reported as a typed conflict (renderer names), never silently folded.
    /// JSON is written by a dependency-free deterministic writer so two runs
    /// over the same imported assets are byte-identical (no package installs).
    /// </summary>
    public static class ElenaBindPoseInventoryExporter
    {
        public const string Schema = "bind-pose-inventory/v2";
        public const string LeftPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        public const string RightPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        public const string OutputPath = "evidence/GLM-H01-151/bind-pose-inventory.json";

        /// <summary>One bone row of the inventory (spec data contract).</summary>
        public sealed class BoneRecord
        {
            public string Path;
            public string ParentPath; // null for direct children of the side root
            public float[] LocalPositionParentUnits;
            public float[] LocalRotationXyzw;
            public float[] LocalScale;
            public float[] LocalMatrixRowMajor;
            public float[] WorldMatrixRowMajor;
            public float[] BindPoseRowMajor; // null when no renderer bone matches
            public int? BindPoseRendererIndex;
            public string BindPoseRendererPath;
        }

        /// <summary>One lossless SMR bones[i] to bindposes[i] association.</summary>
        public sealed class RendererBindingRecord
        {
            public string RendererPath;
            public string MeshAssetPath;
            public string MeshGuid;
            public string MeshName;
            public int BoneIndex;
            public string BonePath;
            public float[] BindPoseRowMajor;
        }

        /// <summary>One hand side of the inventory.</summary>
        public sealed class HandRecord
        {
            public string Side;
            public string PrefabPath;
            public string AssetGuid;
            public string DependencyHash;
            public string UnityVersion;
            public List<BoneRecord> Bones = new List<BoneRecord>();
            public List<RendererBindingRecord> RendererBindings = new List<RendererBindingRecord>();
        }

        /// <summary>Export result: inventory plus typed diagnostics.</summary>
        public sealed class ExportResult
        {
            public string Schema = ElenaBindPoseInventoryExporter.Schema;
            public string Asset = "ElenaFF hands";
            public string Source = "asset-derived";
            public List<HandRecord> Hands = new List<HandRecord>();
            public List<string> Diagnostics = new List<string>();
        }

        /// <summary>Batchmode entry point: exports both hands to evidence/GLM-H01-151/bind-pose-inventory.json.</summary>
        public static void ExportInventory()
        {
            ExportResult result = ExportFromPrefabs(LeftPrefabPath, RightPrefabPath);
            string full = Path.GetFullPath(Path.Combine("Assets", "..", OutputPath));
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, ToDeterministicJson(result));
            Debug.Log($"[ElenaBindPoseInventoryExporter] wrote {OutputPath} ({result.Hands.Count} hands).");
        }

        /// <summary>Production path over the two real prefab assets (read-only).</summary>
        public static ExportResult ExportFromPrefabs(string leftPrefabPath, string rightPrefabPath)
        {
            var result = new ExportResult();
            AppendHand(result, "left", leftPrefabPath);
            AppendHand(result, "right", rightPrefabPath);
            return result;
        }

        private static void AppendHand(ExportResult result, string side, string prefabPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                throw new InvalidOperationException($"[ElenaBindPoseInventoryExporter] prefab missing: {prefabPath}");

            var hand = new HandRecord { Side = side, PrefabPath = prefabPath,
                                        AssetGuid = AssetDatabase.AssetPathToGUID(prefabPath),
                                        DependencyHash = AssetDatabase.GetAssetDependencyHash(prefabPath).ToString(),
                                        UnityVersion = Application.unityVersion };
            GameObject instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                CollectHierarchy(instance.transform, hand, result.Diagnostics);
                CollectRendererMatrices(instance, side, hand, result.Diagnostics);
                hand.Bones.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
            result.Hands.Add(hand);
        }

        /// <summary>Walks the actual transform hierarchy capturing local TRS per bone.</summary>
        private static void CollectHierarchy(Transform root, HandRecord hand, List<string> diagnostics)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == root) continue;
                var record = new BoneRecord
                {
                    Path = BonePath(root, t),
                    ParentPath = t.parent == root ? null : BonePath(root, t.parent),
                    LocalPositionParentUnits = new[] { t.localPosition.x, t.localPosition.y, t.localPosition.z },
                    LocalRotationXyzw = CanonicalQuaternion(t.localRotation),
                    LocalScale = new[] { t.localScale.x, t.localScale.y, t.localScale.z },
                    LocalMatrixRowMajor = ToRowMajor(Matrix4x4.TRS(
                        t.localPosition, t.localRotation, t.localScale)),
                    WorldMatrixRowMajor = ToRowMajor(t.localToWorldMatrix),
                    BindPoseRowMajor = null,
                    BindPoseRendererIndex = null,
                    BindPoseRendererPath = null
                };
                hand.Bones.Add(record);
            }
        }

        /// <summary>
        /// Matches each renderer's bones[i] with sharedMesh.bindposes[i] by
        /// actual transform reference, keyed by root-relative path. First
        /// writer wins; a second renderer disagreeing on the same bone is a
        /// typed CONFLICT diagnostic naming both renderers.
        /// </summary>
        private static void CollectRendererMatrices(GameObject instance, string side,
                                                    HandRecord hand, List<string> diagnostics)
        {
            SkinnedMeshRenderer[] renderers = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (renderers.Length == 0)
                throw new InvalidOperationException(
                    $"[ElenaBindPoseInventoryExporter] no SkinnedMeshRenderer under {side} hand prefab");

            var matrices = new Dictionary<string, Matrix4x4>();
            var owners = new Dictionary<string, string>();
            var indices = new Dictionary<string, int>();
            Transform root = instance.transform;

            foreach (SkinnedMeshRenderer renderer in renderers)
            {
                string rendererPath = BonePath(root, renderer.transform);
                if (string.IsNullOrEmpty(rendererPath)) rendererPath = "<root>";
                Mesh mesh = renderer.sharedMesh;
                if (mesh == null)
                {
                    diagnostics.Add($"{side}:renderer '{renderer.name}' has a null sharedMesh; skipped");
                    continue;
                }
                Transform[] bones = renderer.bones;
                if (bones.Length != mesh.bindposes.Length)
                    diagnostics.Add($"{side}:renderer '{renderer.name}' bones={bones.Length} " +
                                    $"but bindposes={mesh.bindposes.Length}");

                int count = Mathf.Min(bones.Length, mesh.bindposes.Length);
                for (int i = 0; i < count; i++)
                {
                    if (bones[i] == null)
                    {
                        diagnostics.Add($"{side}:renderer '{renderer.name}' bone index {i} is null; skipped");
                        continue;
                    }
                    string key = BonePath(root, bones[i]);
                    string meshPath = AssetDatabase.GetAssetPath(mesh);
                    hand.RendererBindings.Add(new RendererBindingRecord
                    {
                        RendererPath = rendererPath,
                        MeshAssetPath = meshPath,
                        MeshGuid = string.IsNullOrEmpty(meshPath) ? string.Empty :
                            AssetDatabase.AssetPathToGUID(meshPath),
                        MeshName = mesh.name,
                        BoneIndex = i,
                        BonePath = key,
                        BindPoseRowMajor = ToRowMajor(mesh.bindposes[i])
                    });
                    if (owners.TryGetValue(key, out string owner))
                    {
                        if (!Approximately(matrices[key], mesh.bindposes[i]))
                        {
                            diagnostics.Add($"{side}:CONFLICT bone '{bones[i].name}': renderers " +
                                            $"'{owner}' and '{rendererPath}' disagree on the bind matrix");
                        }
                        continue;
                    }
                    matrices[key] = mesh.bindposes[i];
                    owners[key] = rendererPath;
                    indices[key] = i;
                }
            }

            foreach (BoneRecord record in hand.Bones)
            {
                if (matrices.TryGetValue(record.Path, out Matrix4x4 m))
                {
                    record.BindPoseRowMajor = ToRowMajor(m);
                    record.BindPoseRendererIndex = indices[record.Path];
                    record.BindPoseRendererPath = owners[record.Path];
                }
            }
            hand.RendererBindings.Sort((a, b) =>
            {
                int byRenderer = string.CompareOrdinal(a.RendererPath, b.RendererPath);
                return byRenderer != 0 ? byRenderer : a.BoneIndex.CompareTo(b.BoneIndex);
            });
        }

        /// <summary>
        /// Builds the inventory rows for an arbitrary pre-built rig: the test
        /// fixture path used by the missing-bone and altered-bind cases.
        /// Does not instantiate or destroy anything.
        /// </summary>
        public static void CollectFromExternalRig(Transform root, string side, HandRecord hand,
                                                  List<string> diagnostics)
        {
            CollectHierarchy(root, hand, diagnostics);
            CollectRendererMatrices(root.gameObject, side, hand, diagnostics);
            hand.Bones.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        }

        private static float[] ToRowMajor(Matrix4x4 m)
        {
            return new[]
            {
                m.m00, m.m01, m.m02, m.m03,
                m.m10, m.m11, m.m12, m.m13,
                m.m20, m.m21, m.m22, m.m23,
                m.m30, m.m31, m.m32, m.m33
            };
        }

        private static float[] CanonicalQuaternion(Quaternion value)
        {
            float magnitude = Mathf.Sqrt(Quaternion.Dot(value, value));
            if (float.IsNaN(magnitude) || float.IsInfinity(magnitude) || magnitude < 1e-8f)
                throw new InvalidDataException("transform quaternion must be finite and non-zero");
            value = new Quaternion(value.x / magnitude, value.y / magnitude,
                value.z / magnitude, value.w / magnitude);
            bool negate = value.w < 0f || value.w == 0f &&
                (value.x < 0f || value.x == 0f &&
                 (value.y < 0f || value.y == 0f && value.z < 0f));
            if (negate)
                value = new Quaternion(-value.x, -value.y, -value.z, -value.w);
            return new[] { value.x, value.y, value.z, value.w };
        }

        private static bool Approximately(Matrix4x4 a, Matrix4x4 b)
        {
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    if (Mathf.Abs(a[r, c] - b[r, c]) > 1e-6f)
                        return false;
            return true;
        }

        private static string BonePath(Transform root, Transform t)
        {
            var segments = new Stack<string>();
            Transform current = t;
            while (current != null && current != root)
            {
                segments.Push(current.name);
                current = current.parent;
            }
            return string.Join("/", segments.ToArray());
        }

        // ------------------------------------------------------------------
        // Dependency-free deterministic JSON (schema bind-pose-inventory/v1)
        // ------------------------------------------------------------------

        /// <summary>
        /// Deterministic serialization: invariant-culture round-trip floats,
        /// stable sort order already applied, byte-identical across runs.
        /// </summary>
        public static string ToDeterministicJson(ExportResult result)
        {
            var sb = new StringWriter(CultureInfo.InvariantCulture);
            sb.Write("{\n  \"schema\": ");
            WriteString(sb, result.Schema);
            sb.Write(",\n  \"asset\": ");
            WriteString(sb, result.Asset);
            sb.Write(",\n  \"source\": ");
            WriteString(sb, result.Source);
            sb.Write(",\n  \"hands\": [\n");
            for (int h = 0; h < result.Hands.Count; h++)
            {
                HandRecord hand = result.Hands[h];
                sb.Write("    {\n      \"side\": ");
                WriteString(sb, hand.Side);
                sb.Write(",\n      \"prefab_path\": ");
                WriteString(sb, hand.PrefabPath);
                sb.Write(",\n      \"asset_guid\": ");
                WriteString(sb, hand.AssetGuid);
                sb.Write(",\n      \"asset_dependency_hash\": ");
                WriteString(sb, hand.DependencyHash);
                sb.Write(",\n      \"unity_version\": ");
                WriteString(sb, hand.UnityVersion);
                sb.Write(",\n      \"bones\": [\n");
                for (int b = 0; b < hand.Bones.Count; b++)
                {
                    BoneRecord bone = hand.Bones[b];
                    sb.Write("        {\"path\": ");
                    WriteString(sb, bone.Path);
                    sb.Write(", \"parent_path\": ");
                    WriteNullableString(sb, bone.ParentPath);
                    sb.Write(", \"local_position_parent_units\": ");
                    WriteFloatArray(sb, bone.LocalPositionParentUnits);
                    sb.Write(", \"local_rotation_xyzw\": ");
                    WriteFloatArray(sb, bone.LocalRotationXyzw);
                    sb.Write(", \"local_scale\": ");
                    WriteFloatArray(sb, bone.LocalScale);
                    sb.Write(", \"local_matrix_row_major\": ");
                    WriteFloatArray(sb, bone.LocalMatrixRowMajor);
                    sb.Write(", \"world_matrix_row_major\": ");
                    WriteFloatArray(sb, bone.WorldMatrixRowMajor);
                    sb.Write(", \"bind_pose_row_major\": ");
                    WriteNullableFloatArray(sb, bone.BindPoseRowMajor);
                    sb.Write(", \"bind_pose_renderer_index\": ");
                    WriteNullableInt(sb, bone.BindPoseRendererIndex);
                    sb.Write(", \"bind_pose_renderer_path\": ");
                    WriteNullableString(sb, bone.BindPoseRendererPath);
                    sb.Write("}");
                    if (b < hand.Bones.Count - 1) sb.Write(",");
                    sb.Write("\n");
                }
                sb.Write("      ],\n      \"renderer_bindings\": [\n");
                for (int i = 0; i < hand.RendererBindings.Count; i++)
                {
                    RendererBindingRecord binding = hand.RendererBindings[i];
                    sb.Write("        {\"renderer_path\": "); WriteString(sb, binding.RendererPath);
                    sb.Write(", \"mesh_asset_path\": "); WriteString(sb, binding.MeshAssetPath);
                    sb.Write(", \"mesh_guid\": "); WriteString(sb, binding.MeshGuid);
                    sb.Write(", \"mesh_name\": "); WriteString(sb, binding.MeshName);
                    sb.Write(", \"bone_index\": "); sb.Write(binding.BoneIndex.ToString(CultureInfo.InvariantCulture));
                    sb.Write(", \"bone_path\": "); WriteString(sb, binding.BonePath);
                    sb.Write(", \"bind_pose_row_major\": "); WriteFloatArray(sb, binding.BindPoseRowMajor);
                    sb.Write("}");
                    if (i < hand.RendererBindings.Count - 1) sb.Write(",");
                    sb.Write("\n");
                }
                sb.Write("      ]\n    }");
                if (h < result.Hands.Count - 1) sb.Write(",");
                sb.Write("\n");
            }
            sb.Write("  ]\n}");
            return sb.ToString();
        }

        private static void WriteString(StringWriter sb, string value)
        {
            sb.Write('"');
            foreach (char ch in value ?? string.Empty)
            {
                switch (ch)
                {
                    case '"': sb.Write("\\\""); break;
                    case '\\': sb.Write("\\\\"); break;
                    case '\n': sb.Write("\\n"); break;
                    case '\r': sb.Write("\\r"); break;
                    case '\t': sb.Write("\\t"); break;
                    default:
                        if (ch < 32) sb.Write("\\u{0:x4}".FormatWith((int)ch));
                        else sb.Write(ch);
                        break;
                }
            }
            sb.Write('"');
        }

        private static void WriteNullableString(StringWriter sb, string value)
        {
            if (value == null) sb.Write("null");
            else WriteString(sb, value);
        }

        private static void WriteFloatArray(StringWriter sb, float[] values)
        {
            sb.Write('[');
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0) sb.Write(", ");
                sb.Write(Float(values[i]));
            }
            sb.Write(']');
        }

        private static void WriteNullableFloatArray(StringWriter sb, float[] values)
        {
            if (values == null) sb.Write("null");
            else WriteFloatArray(sb, values);
        }

        private static void WriteNullableInt(StringWriter sb, int? value)
        {
            if (value.HasValue) sb.Write(value.Value.ToString(CultureInfo.InvariantCulture));
            else sb.Write("null");
        }

        /// <summary>Round-trip float formatting ("R"), invariant culture, no silent unit conversion.</summary>
        private static string Float(float value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }
    }

    internal static class FormatExtensions
    {
        public static string FormatWith(this string format, object arg)
        {
            return string.Format(CultureInfo.InvariantCulture, format, arg);
        }
    }
}
