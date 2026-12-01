using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// Deterministic, read-only Elena skeleton and skinning export.
    ///
    /// This is an extension of <see cref="ElenaBindPoseInventoryExporter"/>, not
    /// a second runtime rig.  It records the complete prefab hierarchy and the
    /// original Mesh bones/bindposes/boneWeights arrays so Python and Unity can
    /// independently reproduce the imported asset state.
    /// </summary>
    public static class ElenaSkeletonExporter
    {
        public const string ToolVersion = "elena-skeleton-export/v2";
        public const string LeftPrefabPath = ElenaBindPoseInventoryExporter.LeftPrefabPath;
        public const string RightPrefabPath = ElenaBindPoseInventoryExporter.RightPrefabPath;
        public const string OutputFolder = "Assets/VirtualHand/Exports/ElenaSkeleton";

        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        [Serializable]
        public sealed class BoneRecord
        {
            public string HandSide;
            public int BoneIndex;
            public string BoneName;
            public string FullPath;
            public string ParentPath;
            public Vector3 LocalPosition;
            public Quaternion LocalRotation;
            public Vector3 LocalScale;
            public Vector3 WorldPosition;
            public Quaternion WorldRotation;
            public Matrix4x4 LocalToWorldMatrix;
            public int Depth;
            public bool ActiveState;
            public bool ActiveSelf;
        }

        [Serializable]
        public sealed class BindPoseRecord
        {
            public int BoneIndex;
            public string BonePath;
            public int SkeletonIndex;
            public Matrix4x4 RawBindPose;
            public Matrix4x4 BoneCurrentLocalToWorld;
            public Matrix4x4 BoneCurrentWorldToLocal;
            public Matrix4x4 RendererCurrentLocalToWorld;
            public Matrix4x4 ReferenceBindPose;
            public float ReferenceMaxAbsError;
            public float ReferenceLinearMaxAbsError;
            public float ReferenceTranslationMaxAbsError;
            public Vector3 RawLinearScale;
            public Vector3 ReferenceLinearScale;
            public string ReferenceStatus;
            public string DivergenceClassification;
            public string DivergenceReason;
            public string RawMatrixSha256;
        }

        [Serializable]
        public sealed class WeightRecord
        {
            public int VertexIndex;
            public BoneWeight Value;
        }

        [Serializable]
        public sealed class RendererRecord
        {
            public string HandSide;
            public string RendererPath;
            public string MeshAssetPath;
            public string MeshAssetGuid;
            public string MeshName;
            public int MeshVertexCount;
            public int BoneCount;
            public string RootBonePath;
            public string[] Bones;
            public BindPoseRecord[] Bindposes;
            public WeightRecord[] BoneWeights;
            public Bounds Bounds;
            public Bounds LocalBounds;
        }

        [Serializable]
        public sealed class HandRecord
        {
            public string HandSide;
            public string PrefabPath;
            public string PrefabGuid;
            public string PrefabDependencyHash;
            public string ProfilePath;
            public string ProfileGuid;
            public List<BoneRecord> Bones = new List<BoneRecord>();
            public List<RendererRecord> Renderers = new List<RendererRecord>();
            public ElenaNativeRigProfile Profile;
        }

        public sealed class ExportBundle
        {
            public HandRecord Left;
            public HandRecord Right;
        }

        public sealed class OutputBundle
        {
            public ExportBundle Data;
            public SortedDictionary<string, string> Files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        }

        [MenuItem("Tools/Neuralife/Export Elena Skeleton")]
        public static void ExportAll()
        {
            OutputBundle output = BuildOutputs();
            string root = ProjectRoot();
            string outputDirectory = Path.Combine(root, OutputFolder.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(outputDirectory);

            foreach (KeyValuePair<string, string> file in output.Files)
                File.WriteAllText(Path.Combine(outputDirectory, file.Key), NormalizeNewlines(file.Value), Utf8NoBom);

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("[ElenaSkeletonExporter] wrote " + output.Files.Count.ToString(CultureInfo.InvariantCulture) +
                      " deterministic files to " + OutputFolder + ".");
        }

        /// <summary>Batchmode alias, intentionally free of Editor UI.</summary>
        public static void ExportFromCommandLine()
        {
            ExportAll();
        }

        public static OutputBundle BuildOutputs()
        {
            ExportBundle data = BuildBundle();
            var output = new OutputBundle { Data = data };
            output.Files["Elena_Left_Skeleton.json"] = WriteSkeletonJson(data.Left);
            output.Files["Elena_Right_Skeleton.json"] = WriteSkeletonJson(data.Right);
            output.Files["Elena_SkinningBindings.json"] = WriteSkinningJson(data);
            output.Files["Elena_Rig_Mapping.csv"] = WriteMappingCsv(data);
            output.Files["Elena_ExportSummary.md"] = WriteSummary(data);
            output.Files["BindPose-Divergence-Review.md"] = WriteBindPoseDivergenceReview(data);
            output.Files["README.md"] = WriteReadme();
            output.Files["RedundancyAudit.md"] = WriteRedundancyAudit();
            output.Files["Elena_AssetManifest.json"] = WriteManifest(data, output.Files);
            return output;
        }

        public static ExportBundle BuildBundle()
        {
            HandRecord left = CaptureHand("Left", LeftPrefabPath);
            HandRecord right = CaptureHand("Right", RightPrefabPath);
            return new ExportBundle { Left = left, Right = right };
        }

        static HandRecord CaptureHand(string side, string prefabPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                throw new InvalidOperationException("Elena prefab is missing: " + prefabPath);

            GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if (instance == null)
                instance = UnityEngine.Object.Instantiate(prefab);
            if (instance == null)
                throw new InvalidOperationException("Could not instantiate Elena prefab: " + prefabPath);

            try
            {
                var hand = new HandRecord
                {
                    HandSide = side,
                    PrefabPath = prefabPath,
                    PrefabGuid = AssetDatabase.AssetPathToGUID(prefabPath),
                    PrefabDependencyHash = AssetDatabase.GetAssetDependencyHash(prefabPath).ToString()
                };

                HandRigDriver driver = instance.GetComponentInChildren<HandRigDriver>(true);
                if (driver == null || driver.nativeProfile == null)
                    throw new InvalidOperationException(side + " Elena prefab has no native rig profile.");
                hand.Profile = driver.nativeProfile;
                hand.ProfilePath = AssetDatabase.GetAssetPath(driver.nativeProfile);
                hand.ProfileGuid = AssetDatabase.AssetPathToGUID(hand.ProfilePath);

                CaptureHierarchy(instance.transform, hand);
                CaptureRenderers(instance.transform, hand);
                return hand;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        static void CaptureHierarchy(Transform root, HandRecord hand)
        {
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            Array.Sort(all, (a, b) => string.CompareOrdinal(RelativePath(root, a), RelativePath(root, b)));
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                string path = RelativePath(root, t);
                hand.Bones.Add(new BoneRecord
                {
                    HandSide = hand.HandSide,
                    BoneIndex = i,
                    BoneName = t.name,
                    FullPath = path,
                    ParentPath = t == root ? null : RelativePath(root, t.parent),
                    LocalPosition = t.localPosition,
                    LocalRotation = t.localRotation,
                    LocalScale = t.localScale,
                    WorldPosition = t.position,
                    WorldRotation = t.rotation,
                    LocalToWorldMatrix = t.localToWorldMatrix,
                    Depth = DepthFromRoot(root, t),
                    ActiveState = t.gameObject.activeInHierarchy,
                    ActiveSelf = t.gameObject.activeSelf
                });
            }
        }

        static void CaptureRenderers(Transform root, HandRecord hand)
        {
            SkinnedMeshRenderer[] renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Array.Sort(renderers, (a, b) => string.CompareOrdinal(RelativePath(root, a.transform), RelativePath(root, b.transform)));
            if (renderers.Length == 0)
                throw new InvalidOperationException(hand.HandSide + " Elena prefab has no SkinnedMeshRenderer.");

            var skeletonIndex = hand.Bones.ToDictionary(b => b.FullPath, b => b.BoneIndex, StringComparer.Ordinal);
            foreach (SkinnedMeshRenderer renderer in renderers)
            {
                Mesh mesh = renderer.sharedMesh;
                if (mesh == null)
                    throw new InvalidOperationException("Renderer has no mesh: " + RelativePath(root, renderer.transform));
                Transform[] bones = renderer.bones;
                Matrix4x4[] bindposes = mesh.bindposes;
                if (bones.Length != bindposes.Length)
                    throw new InvalidDataException("Bones/Bindposes mismatch for " + RelativePath(root, renderer.transform) +
                                                   ": " + bones.Length + "/" + bindposes.Length);

                string[] bonePaths = new string[bones.Length];
                var bindings = new BindPoseRecord[bindposes.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    if (bones[i] == null)
                        throw new InvalidDataException("Null renderer bone at index " + i + ".");
                    string bonePath = RelativePath(root, bones[i]);
                    if (!skeletonIndex.TryGetValue(bonePath, out int hierarchyIndex))
                        throw new InvalidDataException("Renderer bone is outside exported hierarchy: " + bonePath);
                    Matrix4x4 reference = bones[i].worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                    float error = MaxAbsDifference(bindposes[i], reference);
                    float linearError = LinearMaxAbsDifference(bindposes[i], reference);
                    float translationError = TranslationMaxAbsDifference(bindposes[i], reference);
                    Vector3 rawScale = LinearScale(bindposes[i]);
                    Vector3 referenceScale = LinearScale(reference);
                    ClassifyBindPose(error, linearError, translationError, rawScale, referenceScale,
                                     out string classification, out string reason);
                    bonePaths[i] = bonePath;
                    bindings[i] = new BindPoseRecord
                    {
                        BoneIndex = i,
                        BonePath = bonePath,
                        SkeletonIndex = hierarchyIndex,
                        RawBindPose = bindposes[i],
                        BoneCurrentLocalToWorld = bones[i].localToWorldMatrix,
                        BoneCurrentWorldToLocal = bones[i].worldToLocalMatrix,
                        RendererCurrentLocalToWorld = renderer.transform.localToWorldMatrix,
                        ReferenceBindPose = reference,
                        ReferenceMaxAbsError = error,
                        ReferenceLinearMaxAbsError = linearError,
                        ReferenceTranslationMaxAbsError = translationError,
                        RawLinearScale = rawScale,
                        ReferenceLinearScale = referenceScale,
                        ReferenceStatus = error <= 1e-5f ? "MATCH" : "DIVERGED",
                        DivergenceClassification = classification,
                        DivergenceReason = reason,
                        RawMatrixSha256 = Sha256(MatrixCanonicalText(bindposes[i]))
                    };
                }

                BoneWeight[] weights = mesh.boneWeights;
                if (weights.Length != mesh.vertexCount)
                    throw new InvalidDataException("Legacy BoneWeights do not cover every mesh vertex for " +
                                                   RelativePath(root, renderer.transform) + ": " +
                                                   weights.Length + "/" + mesh.vertexCount);
                var weightRecords = new WeightRecord[weights.Length];
                for (int i = 0; i < weights.Length; i++)
                {
                    ValidateWeightedBoneIndex(weights[i].boneIndex0, weights[i].weight0, bones.Length, i, 0);
                    ValidateWeightedBoneIndex(weights[i].boneIndex1, weights[i].weight1, bones.Length, i, 1);
                    ValidateWeightedBoneIndex(weights[i].boneIndex2, weights[i].weight2, bones.Length, i, 2);
                    ValidateWeightedBoneIndex(weights[i].boneIndex3, weights[i].weight3, bones.Length, i, 3);
                    weightRecords[i] = new WeightRecord { VertexIndex = i, Value = weights[i] };
                }

                string meshPath = AssetDatabase.GetAssetPath(mesh);
                hand.Renderers.Add(new RendererRecord
                {
                    HandSide = hand.HandSide,
                    RendererPath = RelativePath(root, renderer.transform),
                    MeshAssetPath = meshPath,
                    MeshAssetGuid = AssetDatabase.AssetPathToGUID(meshPath),
                    MeshName = mesh.name,
                    MeshVertexCount = mesh.vertexCount,
                    BoneCount = bones.Length,
                    RootBonePath = renderer.rootBone == null ? null : RelativePath(root, renderer.rootBone),
                    Bones = bonePaths,
                    Bindposes = bindings,
                    BoneWeights = weightRecords,
                    Bounds = renderer.bounds,
                    LocalBounds = renderer.localBounds
                });
            }
        }

        static void ValidateWeightedBoneIndex(int index, float weight, int boneCount, int vertexIndex, int slot)
        {
            if (weight <= 0f) return;
            if (index < 0 || index >= boneCount)
                throw new InvalidDataException("Vertex " + vertexIndex + " influence " + slot +
                                               " has invalid bone index " + index +
                                               " for renderer bone count " + boneCount + ".");
        }

        public static string RelativePath(Transform root, Transform target)
        {
            if (root == null || target == null) return null;
            if (target == root) return ".";
            var segments = new Stack<string>();
            Transform current = target;
            while (current != null && current != root)
            {
                segments.Push(current.name);
                current = current.parent;
            }
            if (current != root)
                throw new InvalidDataException("Transform is outside the Elena prefab root: " + target.name);
            return string.Join("/", segments.ToArray());
        }

        static int DepthFromRoot(Transform root, Transform target)
        {
            int depth = 0;
            Transform current = target;
            while (current != root)
            {
                if (current == null) throw new InvalidDataException("Transform is outside hierarchy.");
                current = current.parent;
                depth++;
            }
            return depth;
        }

        static float MaxAbsDifference(Matrix4x4 a, Matrix4x4 b)
        {
            float maximum = 0f;
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                    maximum = Mathf.Max(maximum, Mathf.Abs(a[row, column] - b[row, column]));
            return maximum;
        }

        static float LinearMaxAbsDifference(Matrix4x4 a, Matrix4x4 b)
        {
            float maximum = 0f;
            for (int row = 0; row < 3; row++)
                for (int column = 0; column < 3; column++)
                    maximum = Mathf.Max(maximum, Mathf.Abs(a[row, column] - b[row, column]));
            return maximum;
        }

        static float TranslationMaxAbsDifference(Matrix4x4 a, Matrix4x4 b)
        {
            return Mathf.Max(Mathf.Abs(a.m03 - b.m03),
                   Mathf.Max(Mathf.Abs(a.m13 - b.m13), Mathf.Abs(a.m23 - b.m23)));
        }

        static Vector3 LinearScale(Matrix4x4 matrix)
        {
            return new Vector3(
                new Vector3(matrix.m00, matrix.m10, matrix.m20).magnitude,
                new Vector3(matrix.m01, matrix.m11, matrix.m21).magnitude,
                new Vector3(matrix.m02, matrix.m12, matrix.m22).magnitude);
        }

        static void ClassifyBindPose(
            float maximumError,
            float linearError,
            float translationError,
            Vector3 rawScale,
            Vector3 referenceScale,
            out string classification,
            out string reason)
        {
            if (maximumError <= 1e-5f)
            {
                classification = "MATCH_CURRENT_PREFAB_REFERENCE";
                reason = "Raw Mesh.bindposes[i] matches bone.worldToLocalMatrix * renderer.localToWorldMatrix in the current prefab instance.";
                return;
            }

            float scaleDelta = Mathf.Max(Mathf.Abs(rawScale.x - referenceScale.x),
                               Mathf.Max(Mathf.Abs(rawScale.y - referenceScale.y),
                                         Mathf.Abs(rawScale.z - referenceScale.z)));
            if (scaleDelta > 1e-3f)
            {
                classification = "BASIS_SCALE_RESIDUAL";
                reason = "Column norms differ between the raw bind and current prefab reference. This residual does not identify which authoring or import operation caused it.";
                return;
            }

            bool linearBasis = linearError > 1e-5f;
            bool translation = translationError > 1e-5f;
            classification = linearBasis && translation
                ? "LINEAR_AND_TRANSLATION_RESIDUAL"
                : linearBasis
                    ? "LINEAR_BASIS_RESIDUAL"
                    : "TRANSLATION_RESIDUAL";
            reason = "Raw bind and current prefab reference differ in the components indicated by the category. The linear residual can include rotation or shear.";
        }

        static string WriteSkeletonJson(HandRecord hand)
        {
            var sb = new StringBuilder(64 * 1024);
            sb.Append("{\n  \"schema\": \"elena-skeleton/v1\",\n");
            Property(sb, 2, "hand_side", hand.HandSide, true);
            Property(sb, 2, "prefab_path", hand.PrefabPath, true);
            Property(sb, 2, "prefab_guid", hand.PrefabGuid, true);
            Property(sb, 2, "prefab_dependency_hash", hand.PrefabDependencyHash, true);
            sb.Append("  \"bones\": [\n");
            for (int i = 0; i < hand.Bones.Count; i++)
            {
                BoneRecord bone = hand.Bones[i];
                sb.Append("    {\n");
                Property(sb, 6, "HandSide", bone.HandSide, true);
                NumberProperty(sb, 6, "BoneIndex", bone.BoneIndex, true);
                Property(sb, 6, "BoneName", bone.BoneName, true);
                Property(sb, 6, "FullPath", bone.FullPath, true);
                NullableProperty(sb, 6, "ParentPath", bone.ParentPath, true);
                VectorProperty(sb, 6, "LocalPosition", bone.LocalPosition, true);
                QuaternionProperty(sb, 6, "LocalRotation", bone.LocalRotation, true);
                VectorProperty(sb, 6, "LocalScale", bone.LocalScale, true);
                VectorProperty(sb, 6, "WorldPosition", bone.WorldPosition, true);
                QuaternionProperty(sb, 6, "WorldRotation", bone.WorldRotation, true);
                MatrixProperty(sb, 6, "LocalToWorldMatrix", bone.LocalToWorldMatrix, true);
                NumberProperty(sb, 6, "Depth", bone.Depth, true);
                BoolProperty(sb, 6, "ActiveState", bone.ActiveState, true);
                BoolProperty(sb, 6, "ActiveSelf", bone.ActiveSelf, false);
                sb.Append("    }");
                if (i + 1 < hand.Bones.Count) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append("  ]\n}\n");
            return sb.ToString();
        }

        static string WriteSkinningJson(ExportBundle data)
        {
            var sb = new StringBuilder(1024 * 1024);
            sb.Append("{\n  \"schema\": \"elena-skinning-bindings/v2\",\n");
            sb.Append("  \"matrix_serialization\": \"explicit row-major field order m00..m33; no transpose\",\n");
            sb.Append("  \"bindpose_semantics\": \"raw Mesh.bindposes[i]; reference=bone.worldToLocalMatrix*renderer.localToWorldMatrix\",\n");
            sb.Append("  \"hands\": [\n");
            WriteHandSkinning(sb, data.Left, true);
            WriteHandSkinning(sb, data.Right, false);
            sb.Append("  ]\n}\n");
            return sb.ToString();
        }

        static void WriteHandSkinning(StringBuilder sb, HandRecord hand, bool comma)
        {
            sb.Append("    {\n");
            Property(sb, 6, "hand_side", hand.HandSide, true);
            sb.Append("      \"renderers\": [\n");
            for (int r = 0; r < hand.Renderers.Count; r++)
            {
                RendererRecord renderer = hand.Renderers[r];
                sb.Append("        {\n");
                Property(sb, 10, "RendererPath", renderer.RendererPath, true);
                Property(sb, 10, "MeshAssetPath", renderer.MeshAssetPath, true);
                Property(sb, 10, "MeshAssetGuid", renderer.MeshAssetGuid, true);
                Property(sb, 10, "MeshName", renderer.MeshName, true);
                NumberProperty(sb, 10, "MeshVertexCount", renderer.MeshVertexCount, true);
                NumberProperty(sb, 10, "BoneCount", renderer.BoneCount, true);
                NullableProperty(sb, 10, "RootBonePath", renderer.RootBonePath, true);
                BoundsProperty(sb, 10, "Bounds", renderer.Bounds, true);
                BoundsProperty(sb, 10, "LocalBounds", renderer.LocalBounds, true);
                sb.Append("          \"Bones\": [");
                for (int i = 0; i < renderer.Bones.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    String(sb, renderer.Bones[i]);
                }
                sb.Append("],\n          \"Bindposes\": [\n");
                for (int i = 0; i < renderer.Bindposes.Length; i++)
                {
                    BindPoseRecord binding = renderer.Bindposes[i];
                    sb.Append("            {\n");
                    NumberProperty(sb, 14, "BoneIndex", binding.BoneIndex, true);
                    Property(sb, 14, "BonePath", binding.BonePath, true);
                    NumberProperty(sb, 14, "SkeletonIndex", binding.SkeletonIndex, true);
                    MatrixProperty(sb, 14, "RawBindPose", binding.RawBindPose, true);
                    Property(sb, 14, "RawMatrixSha256", binding.RawMatrixSha256, true);
                    MatrixProperty(sb, 14, "BoneCurrentLocalToWorld", binding.BoneCurrentLocalToWorld, true);
                    MatrixProperty(sb, 14, "BoneCurrentWorldToLocal", binding.BoneCurrentWorldToLocal, true);
                    MatrixProperty(sb, 14, "RendererCurrentLocalToWorld", binding.RendererCurrentLocalToWorld, true);
                    MatrixProperty(sb, 14, "ReferenceBindPose", binding.ReferenceBindPose, true);
                    FloatProperty(sb, 14, "ReferenceMaxAbsError", binding.ReferenceMaxAbsError, true);
                    FloatProperty(sb, 14, "ReferenceLinearMaxAbsError", binding.ReferenceLinearMaxAbsError, true);
                    FloatProperty(sb, 14, "ReferenceTranslationMaxAbsError", binding.ReferenceTranslationMaxAbsError, true);
                    VectorProperty(sb, 14, "RawLinearScale", binding.RawLinearScale, true);
                    VectorProperty(sb, 14, "ReferenceLinearScale", binding.ReferenceLinearScale, true);
                    Property(sb, 14, "ReferenceStatus", binding.ReferenceStatus, true);
                    Property(sb, 14, "DivergenceClassification", binding.DivergenceClassification, true);
                    Property(sb, 14, "DivergenceReason", binding.DivergenceReason, false);
                    sb.Append("            }");
                    if (i + 1 < renderer.Bindposes.Length) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append("          ],\n          \"BoneWeights\": [\n");
                for (int i = 0; i < renderer.BoneWeights.Length; i++)
                {
                    WeightRecord weight = renderer.BoneWeights[i];
                    BoneWeight w = weight.Value;
                    sb.Append("            {\"VertexIndex\": ").Append(weight.VertexIndex.ToString(CultureInfo.InvariantCulture));
                    sb.Append(", \"BoneIndices\": [").Append(w.boneIndex0).Append(", ").Append(w.boneIndex1).Append(", ").Append(w.boneIndex2).Append(", ").Append(w.boneIndex3).Append(']');
                    sb.Append(", \"Weights\": [").Append(Float(w.weight0)).Append(", ").Append(Float(w.weight1)).Append(", ").Append(Float(w.weight2)).Append(", ").Append(Float(w.weight3)).Append("]}");
                    if (i + 1 < renderer.BoneWeights.Length) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append("          ]\n        }");
                if (r + 1 < hand.Renderers.Count) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append("      ]\n    }");
            if (comma) sb.Append(',');
            sb.Append('\n');
        }

        static string WriteMappingCsv(ExportBundle data)
        {
            var sb = new StringBuilder();
            sb.Append("HandSide,JointId,ControlChannel,BonePath,ParentPath,BindPoseIndex,RendererPath,ConfidenceOrStatus\n");
            AppendMappings(sb, data.Left);
            AppendMappings(sb, data.Right);
            return sb.ToString();
        }

        static void AppendMappings(StringBuilder sb, HandRecord hand)
        {
            var byName = hand.Bones.GroupBy(b => b.BoneName, StringComparer.Ordinal)
                                   .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            var bindingsByPath = hand.Profile.bindings.Where(b => b != null)
                .GroupBy(b => b.bonePath, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.control).ToList(), StringComparer.Ordinal);
            var usedProfilePaths = new HashSet<string>(StringComparer.Ordinal);

            for (int id = HandJointRetargeter.FirstRealJointId; id <= HandJointRetargeter.LastRealJointId; id++)
            {
                TrackedJoint joint = (TrackedJoint)id;
                string explicitName = HandJointRetargeter.ElenaBoneName(joint);
                if (string.IsNullOrEmpty(explicitName) || !byName.TryGetValue(explicitName, out List<BoneRecord> matches) || matches.Count != 1)
                {
                    CsvRow(sb, hand.HandSide, id + ":" + joint, string.Empty, string.Empty,
                           string.Empty, string.Empty, string.Empty, "UNMAPPED");
                    continue;
                }

                BoneRecord bone = matches[0];
                List<ElenaNativeRigProfile.ControlBinding> controls;
                if (!bindingsByPath.TryGetValue(bone.FullPath, out controls))
                    controls = new List<ElenaNativeRigProfile.ControlBinding> { null };
                else
                    usedProfilePaths.Add(bone.FullPath);

                List<Tuple<RendererRecord, BindPoseRecord>> skinBindings = new List<Tuple<RendererRecord, BindPoseRecord>>();
                foreach (RendererRecord renderer in hand.Renderers)
                    foreach (BindPoseRecord bindpose in renderer.Bindposes)
                        if (bindpose.BonePath == bone.FullPath)
                            skinBindings.Add(Tuple.Create(renderer, bindpose));
                if (skinBindings.Count == 0)
                    skinBindings.Add(null);

                foreach (ElenaNativeRigProfile.ControlBinding control in controls)
                    foreach (Tuple<RendererRecord, BindPoseRecord> skin in skinBindings)
                        CsvRow(sb, hand.HandSide, id + ":" + joint,
                               control == null ? string.Empty : control.control.ToString(CultureInfo.InvariantCulture),
                               bone.FullPath, bone.ParentPath,
                               skin == null ? string.Empty : skin.Item2.BoneIndex.ToString(CultureInfo.InvariantCulture),
                               skin == null ? string.Empty : skin.Item1.RendererPath,
                               control == null ? "VERIFIED_EXPLICIT_JOINT_TABLE;NO_CONTROL_BINDING" :
                                                 "VERIFIED_EXPLICIT_JOINT_TABLE;PROFILE_CONTROL_BINDING");
            }

            foreach (ElenaNativeRigProfile.ControlBinding control in hand.Profile.bindings.Where(b => b != null)
                         .OrderBy(b => b.control).ThenBy(b => b.bonePath, StringComparer.Ordinal))
            {
                if (usedProfilePaths.Contains(control.bonePath)) continue;
                BoneRecord bone = hand.Bones.FirstOrDefault(b => b.FullPath == control.bonePath);
                CsvRow(sb, hand.HandSide, string.Empty, control.control.ToString(CultureInfo.InvariantCulture),
                       control.bonePath, bone == null ? string.Empty : bone.ParentPath,
                       string.Empty, string.Empty, "CONTROL_ONLY;UNMAPPED_TO_PUBLIC_JOINT");
            }
        }

        static void CsvRow(StringBuilder sb, params object[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0) sb.Append(',');
                string value = values[i] == null ? string.Empty : Convert.ToString(values[i], CultureInfo.InvariantCulture);
                sb.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
            }
            sb.Append('\n');
        }

        static string WriteSummary(ExportBundle data)
        {
            int leftBindings = data.Left.Renderers.Sum(r => r.Bindposes.Length);
            int rightBindings = data.Right.Renderers.Sum(r => r.Bindposes.Length);
            int divergences = data.Left.Renderers.Concat(data.Right.Renderers)
                .Sum(r => r.Bindposes.Count(b => b.ReferenceStatus != "MATCH"));
            bool sameProfile = data.Left.ProfileGuid == data.Right.ProfileGuid;
            bool sameMeshes = data.Left.Renderers.Select(r => r.MeshAssetGuid + ":" + r.MeshName)
                .SequenceEqual(data.Right.Renderers.Select(r => r.MeshAssetGuid + ":" + r.MeshName));
            return "# Elena Skeleton Export Summary\n\n" +
                   "- Tool: `" + ToolVersion + "`\n" +
                   "- Unity: `" + Application.unityVersion + "`\n" +
                   "- Left prefab GUID: `" + data.Left.PrefabGuid + "`\n" +
                   "- Right prefab GUID: `" + data.Right.PrefabGuid + "`\n" +
                   "- Prefabs are distinct assets: **" + (data.Left.PrefabGuid != data.Right.PrefabGuid ? "YES" : "NO") + "**\n" +
                   "- Native rig profile shared by both prefabs: **" + (sameProfile ? "YES" : "NO") + "** (`" + data.Left.ProfileGuid + "`)\n" +
                   "- Mesh asset/name sequences identical: **" + (sameMeshes ? "YES" : "NO") + "**\n" +
                   "- Left hierarchy records: **" + data.Left.Bones.Count + "**; renderer bindings: **" + leftBindings + "**\n" +
                   "- Right hierarchy records: **" + data.Right.Bones.Count + "**; renderer bindings: **" + rightBindings + "**\n" +
                   "- Reference bind-pose divergences (>1e-5): **" + divergences + "**\n\n" +
                   "The left prefab is a separately authored prefab with a mirrored root, but currently references the same native profile and mesh subasset sequence as the right prefab. The exporter records both independently and does not infer mirror equivalence.\n";
        }

        static string WriteBindPoseDivergenceReview(ExportBundle data)
        {
            List<Tuple<HandRecord, RendererRecord, BindPoseRecord>> rows = data.Left.Renderers
                .SelectMany(renderer => renderer.Bindposes.Select(binding => Tuple.Create(data.Left, renderer, binding)))
                .Concat(data.Right.Renderers.SelectMany(renderer =>
                    renderer.Bindposes.Select(binding => Tuple.Create(data.Right, renderer, binding))))
                .OrderBy(row => row.Item1.HandSide, StringComparer.Ordinal)
                .ThenBy(row => row.Item2.RendererPath, StringComparer.Ordinal)
                .ThenBy(row => row.Item3.BoneIndex)
                .ToList();

            var sb = new StringBuilder();
            sb.Append("# Elena BindPose Divergence Review\n\n");
            sb.Append("This review preserves `Mesh.bindposes[i]` as the read-only source of truth. The comparison matrix is recomputed from the current instantiated prefab as `bones[i].worldToLocalMatrix * renderer.localToWorldMatrix`; it is not assumed to be the original import bind pose.\n\n");
            sb.Append("Residual categories describe matrix differences. To check the authored bind context independently, run `python Tools/verify_elena_bindposes.py` from the Unity project root. This compares the indexed source GLB inverse binds with the raw Unity export and checks closure using the GLB default node hierarchy.\n\n");
            sb.Append("- Total renderer bind pairs: **").Append(rows.Count).Append("**\n");
            sb.Append("- Exact current-reference matches (<= 1e-5): **")
              .Append(rows.Count(row => row.Item3.ReferenceStatus == "MATCH")).Append("**\n");
            sb.Append("- Divergences: **")
              .Append(rows.Count(row => row.Item3.ReferenceStatus != "MATCH")).Append("**\n");
            foreach (IGrouping<string, Tuple<HandRecord, RendererRecord, BindPoseRecord>> group in
                     rows.GroupBy(row => row.Item3.DivergenceClassification, StringComparer.Ordinal)
                         .OrderBy(group => group.Key, StringComparer.Ordinal))
                sb.Append("- `").Append(group.Key).Append("`: **").Append(group.Count()).Append("**\n");

            sb.Append("\nThe full raw matrix, current bone matrices, current renderer matrix, recomputed reference, scale vectors, errors, SHA-256, paths and indices are stored per record in `Elena_SkinningBindings.json`. No prefab, mesh, bind pose or bone array is modified.\n\n");
            sb.Append("| Hand | Renderer | BoneIndex | Bone | Max error | Linear error | Translation error | Classification | Reason |\n");
            sb.Append("|---|---|---:|---|---:|---:|---:|---|---|\n");
            foreach (Tuple<HandRecord, RendererRecord, BindPoseRecord> row in rows)
            {
                BindPoseRecord binding = row.Item3;
                sb.Append('|').Append(row.Item1.HandSide)
                  .Append('|').Append(Markdown(row.Item2.RendererPath))
                  .Append('|').Append(binding.BoneIndex.ToString(CultureInfo.InvariantCulture))
                  .Append('|').Append(Markdown(binding.BonePath))
                  .Append('|').Append(Float(binding.ReferenceMaxAbsError))
                  .Append('|').Append(Float(binding.ReferenceLinearMaxAbsError))
                  .Append('|').Append(Float(binding.ReferenceTranslationMaxAbsError))
                  .Append('|').Append(binding.DivergenceClassification)
                  .Append('|').Append(Markdown(binding.DivergenceReason)).Append("|\n");
            }
            return sb.ToString();
        }

        static string Markdown(string value)
        {
            return (value ?? string.Empty).Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
        }

        static string WriteManifest(ExportBundle data, SortedDictionary<string, string> files)
        {
            var sources = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                [data.Left.PrefabPath] = data.Left.PrefabGuid,
                [data.Right.PrefabPath] = data.Right.PrefabGuid,
                [data.Left.ProfilePath] = data.Left.ProfileGuid
            };
            foreach (RendererRecord renderer in data.Left.Renderers.Concat(data.Right.Renderers))
                if (!sources.ContainsKey(renderer.MeshAssetPath)) sources[renderer.MeshAssetPath] = renderer.MeshAssetGuid;

            var sb = new StringBuilder();
            sb.Append("{\n");
            Property(sb, 2, "schema", "elena-asset-manifest/v1", true);
            Property(sb, 2, "exporter_version", ToolVersion, true);
            Property(sb, 2, "unity_version", Application.unityVersion, true);
            Property(sb, 2, "units", "Unity world units; project convention 1 unit = 1 metre. LocalPosition remains parent-local Unity units.", true);
            Property(sb, 2, "coordinates", "Unity left-handed world convention: +X right, +Y up, +Z forward; each hand exported in its own prefab transform state.", true);
            Property(sb, 2, "quaternion_order", "x,y,z,w; original Unity value retained; q and -q are compared by abs(dot), never component sign rewriting.", true);
            Property(sb, 2, "matrix_order", "JSON arrays are explicit row-major field order m00,m01,...,m33. Unity Matrix4x4 values are not transposed.", true);
            Property(sb, 2, "bindpose_semantics", "Raw Mesh.bindposes[i] mapping mesh vertices into bones[i] space; separately checked against bone.worldToLocalMatrix * renderer.localToWorldMatrix.", true);
            Property(sb, 2, "float_precision", "Invariant-culture IEEE-754 single values formatted with R (round-trip).", true);
            Property(sb, 2, "manifest_hash_scope", "output_sha256 excludes this manifest to avoid a self-referential hash.", true);
            sb.Append("  \"source_assets\": [\n");
            int sourceIndex = 0;
            foreach (KeyValuePair<string, string> source in sources)
            {
                sb.Append("    {\"path\": "); String(sb, source.Key);
                sb.Append(", \"guid\": "); String(sb, source.Value);
                sb.Append(", \"sha256\": "); String(sb, AssetFileSha256(source.Key));
                sb.Append('}');
                if (++sourceIndex < sources.Count) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append("  ],\n  \"output_sha256\": {\n");
            int fileIndex = 0;
            foreach (KeyValuePair<string, string> file in files)
            {
                sb.Append("    "); String(sb, file.Key); sb.Append(": "); String(sb, Sha256(NormalizeNewlines(file.Value)));
                if (++fileIndex < files.Count) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append("  }\n}\n");
            return sb.ToString();
        }

        static string WriteReadme()
        {
            return "# Elena skeleton export\n\n" +
                   "Run **Tools > Neuralife > Export Elena Skeleton** or batch method `Neuralife.VirtualHand.Editor.ElenaSkeletonExporter.ExportFromCommandLine`. " +
                   "The exporter only reads prefabs, meshes, profiles and imported transforms. It never saves or mutates a source asset.\n\n" +
                   "`Elena_Left_Skeleton.json` and `Elena_Right_Skeleton.json` contain the complete Transform trees. `Elena_SkinningBindings.json` preserves each renderer's original bones, bindposes and legacy four-influence BoneWeight array. `BindPose-Divergence-Review.md` classifies every raw/current-reference pair without treating the current prefab pose as the import bind pose. `Elena_Rig_Mapping.csv` joins the frozen 26-joint table and native 20-control profile without guessed mappings.\n\n" +
                   "A path of `.` denotes the prefab root. Other paths are root-relative and can be resolved with `root.Find(path)`.\n";
        }

        static string WriteRedundancyAudit()
        {
            return "# Redundancy audit\n\n" +
                   "- Reuses `ElenaNativeRigProfile`, `HandJointRetargeter.ElenaBoneName`, Unity `SkinnedMeshRenderer`, `Mesh` and the accepted `ElenaBindPoseInventoryExporter` evidence lineage.\n" +
                   "- Adds no runtime component, manager, FK/IK implementation, bone cache or tracking arbitration.\n" +
                   "- Does not modify `HandRigDriver`, `HandInputRouter`, the public 26-joint contract, prefabs, meshes or bindposes.\n" +
                   "- The R17 Astra geometry runtime is a separate consumer. This exporter only supplies asset evidence and does not duplicate its contact sampler, surface projector or recorder.\n";
        }

        static string AssetFileSha256(string assetPath)
        {
            string full = Path.Combine(ProjectRoot(), assetPath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(full) ? Sha256(File.ReadAllBytes(full)) : "SUBASSET_OR_VIRTUAL_ASSET_NO_STANDALONE_FILE";
        }

        static string ProjectRoot()
        {
            return Directory.GetParent(Application.dataPath).FullName;
        }

        static string NormalizeNewlines(string value)
        {
            return (value ?? string.Empty).Replace("\r\n", "\n").Replace("\r", "\n");
        }

        static string MatrixCanonicalText(Matrix4x4 matrix)
        {
            var sb = new StringBuilder();
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                {
                    if (sb.Length > 0) sb.Append(',');
                    sb.Append(Float(matrix[row, column]));
                }
            return sb.ToString();
        }

        static string Sha256(string text)
        {
            return Sha256(Utf8NoBom.GetBytes(text));
        }

        static string Sha256(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(bytes);
                var sb = new StringBuilder(digest.Length * 2);
                foreach (byte value in digest) sb.Append(value.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        static string Float(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new InvalidDataException("Non-finite value cannot be exported.");
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        static void String(StringBuilder sb, string value)
        {
            sb.Append('"');
            foreach (char ch in value ?? string.Empty)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 32) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
        }

        static void Property(StringBuilder sb, int indent, string name, string value, bool comma)
        {
            sb.Append(' ', indent); String(sb, name); sb.Append(": "); String(sb, value); if (comma) sb.Append(','); sb.Append('\n');
        }

        static void NullableProperty(StringBuilder sb, int indent, string name, string value, bool comma)
        {
            sb.Append(' ', indent); String(sb, name); sb.Append(": "); if (value == null) sb.Append("null"); else String(sb, value); if (comma) sb.Append(','); sb.Append('\n');
        }

        static void NumberProperty(StringBuilder sb, int indent, string name, int value, bool comma)
        {
            sb.Append(' ', indent); String(sb, name); sb.Append(": ").Append(value.ToString(CultureInfo.InvariantCulture)); if (comma) sb.Append(','); sb.Append('\n');
        }

        static void FloatProperty(StringBuilder sb, int indent, string name, float value, bool comma)
        {
            sb.Append(' ', indent); String(sb, name); sb.Append(": ").Append(Float(value)); if (comma) sb.Append(','); sb.Append('\n');
        }

        static void BoolProperty(StringBuilder sb, int indent, string name, bool value, bool comma)
        {
            sb.Append(' ', indent); String(sb, name); sb.Append(": ").Append(value ? "true" : "false"); if (comma) sb.Append(','); sb.Append('\n');
        }

        static void VectorProperty(StringBuilder sb, int indent, string name, Vector3 value, bool comma)
        {
            sb.Append(' ', indent); String(sb, name); sb.Append(": [").Append(Float(value.x)).Append(", ").Append(Float(value.y)).Append(", ").Append(Float(value.z)).Append(']'); if (comma) sb.Append(','); sb.Append('\n');
        }

        static void QuaternionProperty(StringBuilder sb, int indent, string name, Quaternion value, bool comma)
        {
            sb.Append(' ', indent); String(sb, name); sb.Append(": [").Append(Float(value.x)).Append(", ").Append(Float(value.y)).Append(", ").Append(Float(value.z)).Append(", ").Append(Float(value.w)).Append(']'); if (comma) sb.Append(','); sb.Append('\n');
        }

        static void MatrixProperty(StringBuilder sb, int indent, string name, Matrix4x4 value, bool comma)
        {
            sb.Append(' ', indent); String(sb, name); sb.Append(": [");
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                {
                    if (row != 0 || column != 0) sb.Append(", ");
                    sb.Append(Float(value[row, column]));
                }
            sb.Append(']'); if (comma) sb.Append(','); sb.Append('\n');
        }

        static void BoundsProperty(StringBuilder sb, int indent, string name, Bounds value, bool comma)
        {
            sb.Append(' ', indent); String(sb, name); sb.Append(": {\"center\": [")
              .Append(Float(value.center.x)).Append(", ").Append(Float(value.center.y)).Append(", ").Append(Float(value.center.z))
              .Append("], \"size\": [").Append(Float(value.size.x)).Append(", ").Append(Float(value.size.y)).Append(", ").Append(Float(value.size.z)).Append("]}");
            if (comma) sb.Append(','); sb.Append('\n');
        }
    }
}
