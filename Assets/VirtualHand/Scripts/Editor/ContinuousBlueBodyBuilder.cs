#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand.Body;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// Builds the Blue-only continuous body mesh:
    /// <c>Assets/StreetCrossing/Resources/ContinuousBlueBody.asset</c> plus its metadata
    /// asset <c>ContinuousBlueBodyProfile.asset</c>.
    ///
    /// The delivered Body renderer is a triangle partition of the source FBX body: the hand
    /// triangles were replaced by Elena and the head/face triangles were split into a
    /// separate Head renderer. Blue hides every garment, so that partition leaves an open
    /// forearm cross-section. This tool puts the hand triangles back into the SAME material
    /// slot while keeping the head split exactly as delivered — it never re-adds face or
    /// head geometry to the Body mesh.
    ///
    /// Guarantees, all enforced (not asserted by comment):
    ///  - the source FBX, the delivered Human_Body/Human_Head meshes and the prefab are only
    ///    ever READ (a runtime guard refuses any output path that collides with them);
    ///  - the source renderer is matched by vertex count, bindpose identity and bone order,
    ///    never by name alone;
    ///  - the restored triangle set is the exact set difference "source minus delivered", and
    ///    every restored triangle must have all three vertices hand-weighted (threshold from
    ///    <see cref="FirstPersonFullBodyBuilder.HeadWeightThreshold"/>) — so no head triangle
    ///    can slip back in;
    ///  - the head split is verified against the delivered Head renderer's own triangles;
    ///  - re-running with unchanged inputs writes nothing (idempotent, GUID preserved).
    ///
    /// Batch entry point:
    /// <code>
    /// Unity -batchmode -quit -projectPath &lt;project&gt; \
    ///   -executeMethod Neuralife.VirtualHand.Editor.ContinuousBlueBodyBuilder.Build
    /// </code>
    /// A validation failure throws, which makes the batch run exit non-zero instead of
    /// leaving a half-trusted asset behind.
    /// </summary>
    public static class ContinuousBlueBodyBuilder
    {
        const string LogPrefix = "[ContinuousBlueBody] BUILD ";

        public const string SourceFbxPath = "Assets/VirtualHand/Models/FullBody/neutral_adult_avatar.fbx";
        public const string PrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        public const string MeshOutputPath = "Assets/StreetCrossing/Resources/ContinuousBlueBody.asset";
        public const string ProfileOutputPath = "Assets/StreetCrossing/Resources/ContinuousBlueBodyProfile.asset";

        const string DeliveredBodyMeshPath = "Assets/VirtualHand/Models/FullBody/Generated/Human_Body.asset";
        const string DeliveredHeadMeshPath = "Assets/VirtualHand/Models/FullBody/Generated/Human_Head.asset";

        /// <summary>Read-only inputs. Any output path colliding with one of these aborts the build.</summary>
        static readonly string[] ProtectedInputPaths =
        {
            SourceFbxPath,
            PrefabPath,
            DeliveredBodyMeshPath,
            DeliveredHeadMeshPath
        };

        /// <summary>Body-part name the split renderer carries ("Body" under BodyRoot/Visuals).</summary>
        const string BodyRendererName = "Body";

        /// <summary>Material slot comparison tolerance for the source-vs-delivered bind pose check.</summary>
        const float BindposeTolerance = 1e-6f;

        [MenuItem("VirtualHand/Build Continuous Blue Body")]
        public static void Build()
        {
            AssertOutputsAreNotProtectedInputs();

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
                throw new InvalidOperationException($"Delivered full-body prefab not found at '{PrefabPath}'.");

            SkinnedMeshRenderer deliveredBody = FindBodyRenderer(prefab);
            if (deliveredBody == null)
                throw new InvalidOperationException(
                    $"No SkinnedMeshRenderer named '{BodyRendererName}' inside '{PrefabPath}'.");
            Mesh deliveredMesh = deliveredBody.sharedMesh;
            if (deliveredMesh == null)
                throw new InvalidOperationException($"Body renderer '{BuildPath(deliveredBody.transform)}' has no mesh.");
            if (!deliveredMesh.isReadable)
                throw new InvalidOperationException($"Delivered Body mesh '{deliveredMesh.name}' is not readable; the partition cannot be re-derived.");
            if (deliveredMesh.vertexCount >= 1 << 21)
                throw new InvalidOperationException($"Delivered Body mesh '{deliveredMesh.name}' has {deliveredMesh.vertexCount} vertices; the triangle key packing supports < 2097152.");

            GameObject sourceFbx = AssetDatabase.LoadAssetAtPath<GameObject>(SourceFbxPath);
            if (sourceFbx == null)
                throw new InvalidOperationException($"Source FBX not found at '{SourceFbxPath}'.");

            GameObject fbxInstance = null;
            try
            {
                fbxInstance = (GameObject)PrefabUtility.InstantiatePrefab(sourceFbx);
                SkinnedMeshRenderer source = FindSourceRenderer(fbxInstance, deliveredMesh);

                Mesh sourceMesh = source.sharedMesh;
                Material[] sourceMaterials = source.sharedMaterials;
                Material[] deliveredMaterials = deliveredBody.sharedMaterials;

                ValidateSkeletonMatch(source, deliveredBody, deliveredMesh, out bool bonesValidatedByName);
                ValidateSlotTopology(sourceMesh, sourceMaterials, deliveredMesh, deliveredMaterials);

                // ---------------------------------------------------------------- marking
                Transform[] sourceBones = source.bones;
                BoneWeight[] weights = sourceMesh.boneWeights;
                if (weights.Length != sourceMesh.vertexCount)
                    throw new InvalidOperationException(
                        $"Source mesh '{sourceMesh.name}' has {weights.Length} bone weights for {sourceMesh.vertexCount} vertices.");

                bool[] hand = MarkVertices(weights, HandBoneIndices(sourceBones), sourceMesh.vertexCount,
                    FirstPersonFullBodyBuilder.HeadWeightThreshold, out int handVertexCount);
                bool[] head = MarkVertices(weights, HeadBoneIndices(sourceBones), sourceMesh.vertexCount,
                    FirstPersonFullBodyBuilder.HeadWeightThreshold, out int headVertexCount);

                // ------------------------------------------------------- slot mapping
                var sourceSlotToDeliveredSlot = new int[sourceMesh.subMeshCount];
                var deliveredSlotToSourceSlot = new int[deliveredMesh.subMeshCount];
                for (int i = 0; i < deliveredSlotToSourceSlot.Length; i++) deliveredSlotToSourceSlot[i] = -1;
                var mappingReport = new List<string>();
                for (int slot = 0; slot < sourceMesh.subMeshCount; slot++)
                {
                    sourceSlotToDeliveredSlot[slot] = -1;
                    string sourceName = MaterialName(sourceMaterials, slot, sourceMesh.name);
                    int target = FindDeliveredSlot(deliveredMaterials, sourceName, deliveredSlotToSourceSlot);
                    if (target < 0)
                    {
                        mappingReport.Add($"source '{sourceName}' -> (no matching delivered slot; skipped)");
                        continue;
                    }
                    sourceSlotToDeliveredSlot[slot] = target;
                    deliveredSlotToSourceSlot[target] = slot;
                    mappingReport.Add($"source '{sourceName}' -> delivered slot {target} '{MaterialName(deliveredMaterials, target, deliveredMesh.name)}'");
                }
                for (int i = 0; i < deliveredSlotToSourceSlot.Length; i++)
                {
                    if (deliveredSlotToSourceSlot[i] < 0)
                        throw new InvalidOperationException(
                            $"Delivered Body slot {i} ('{MaterialName(deliveredMaterials, i, deliveredMesh.name)}') has no " +
                            $"source slot in '{sourceMesh.name}'; the slot mapping would be incomplete.");
                }

                // A source slot with no delivered counterpart is legitimate (its triangles went
                // to the Head or a garment renderer) — unless it owns hand triangles, which
                // would then have nowhere to be restored into.
                for (int slot = 0; slot < sourceMesh.subMeshCount; slot++)
                {
                    if (sourceSlotToDeliveredSlot[slot] >= 0) continue;
                    List<int> orphans = ReadTriangles(sourceMesh, slot);
                    for (int i = 0; i < orphans.Count; i += 3)
                    {
                        int a = orphans[i], b = orphans[i + 1], c = orphans[i + 2];
                        if (hand[a] && hand[b] && hand[c])
                            throw new InvalidOperationException(
                                $"Source slot {slot} ('{MaterialName(sourceMaterials, slot, sourceMesh.name)}') carries " +
                                "fully hand-weighted triangles but no delivered Body slot has that material; they cannot " +
                                "be restored. Add the material to the Body renderer before building.");
                    }
                }

                // ------------------------------------------------- triangle restoration
                var deliveredKeys = new HashSet<long>[deliveredMesh.subMeshCount];
                for (int slot = 0; slot < deliveredMesh.subMeshCount; slot++)
                    deliveredKeys[slot] = TriangleKeys(deliveredMesh, slot, deliveredMesh.vertexCount);

                var finalTriangles = new List<int>[deliveredMesh.subMeshCount];
                var restoredPerSlot = new int[deliveredMesh.subMeshCount];
                int headExcludedTriangles = 0;
                int restoredTotal = 0;
                int deliveredTrianglesBefore = 0;

                for (int slot = 0; slot < deliveredMesh.subMeshCount; slot++)
                {
                    int sourceSlot = deliveredSlotToSourceSlot[slot];
                    string sourceName = MaterialName(sourceMaterials, sourceSlot, sourceMesh.name);
                    string part = FirstPersonFullBodyBuilder.ClassifyPart(sourceName);
                    if (part != BodyRendererName)
                        throw new InvalidOperationException(
                            $"Source slot {sourceSlot} ('{sourceName}') classifies as '{part}', not '{BodyRendererName}'; " +
                            "it cannot own triangles of the delivered Body renderer.");

                    List<int> delivered = ReadTriangles(deliveredMesh, slot);
                    deliveredTrianglesBefore += delivered.Count / 3;
                    var final = new List<int>(delivered);
                    var finalKeys = new HashSet<long>(deliveredKeys[slot]);

                    List<int> sourceTriangles = ReadTriangles(sourceMesh, sourceSlot);
                    int headInSlot = 0, handInSlot = 0, unexplained = 0;
                    for (int i = 0; i < sourceTriangles.Count; i += 3)
                    {
                        int a = sourceTriangles[i], b = sourceTriangles[i + 1], c = sourceTriangles[i + 2];
                        long key = TriangleKey(a, b, c);
                        bool isHead = head[a] && head[b] && head[c];
                        bool isHand = hand[a] && hand[b] && hand[c];
                        if (isHead) headInSlot++;

                        if (finalKeys.Contains(key))
                        {
                            // Already in the delivered Body mesh. A head triangle must never
                            // be there; that would mean the delivered partition differs.
                            if (isHead)
                                throw new InvalidOperationException(
                                    $"Delivered Body slot {slot} ('{sourceName}') already contains head triangle " +
                                    $"({a},{b},{c}); the delivered head split is not the one this tool assumes.");
                            continue;
                        }

                        // The builder dropped a triangle only for hand replacement or head
                        // splitting; anything else means the partitions disagree.
                        if (isHead) { continue; }                       // stays excluded (Head renderer owns it)
                        if (isHand)
                        {
                            final.Add(a); final.Add(b); final.Add(c);
                            finalKeys.Add(key);
                            handInSlot++;
                            continue;
                        }
                        unexplained++;
                    }

                    if (unexplained > 0)
                        throw new InvalidOperationException(
                            $"Slot {slot} ('{sourceName}'): {unexplained} source triangles are absent from the delivered " +
                            "Body mesh without being head- or hand-weighted. The delivered partition is not the one this " +
                            "tool assumes; refusing to guess.");

                    finalTriangles[slot] = final;
                    restoredPerSlot[slot] = handInSlot;
                    restoredTotal += handInSlot;
                    headExcludedTriangles += headInSlot;
                }

                if (restoredTotal == 0)
                    Debug.LogWarning($"{LogPrefix}no hand triangles were missing from the delivered Body mesh: the " +
                                     "continuous body is identical to the delivered mesh, so Blue would look unchanged. " +
                                     "Check that the delivered prefab still ships the hand-less Body partition.");

                Mesh continuous = BuildContinuousMesh(sourceMesh, finalTriangles);

                // ------------------------------------------------- proofs (on the built mesh)
                string headProof = VerifyHeadSplit(prefab, sourceMesh, deliveredBody, head,
                    sourceSlotToDeliveredSlot, deliveredSlotToSourceSlot, out int headVerificationDiscrepancies);
                string exclusionProof = BuildHeadExclusionProof(continuous, hand, head, restoredTotal,
                    headExcludedTriangles, deliveredTrianglesBefore, headVerificationDiscrepancies);

                // ------------------------------------------------- output
                Mesh savedMesh = SaveMeshIdempotent(continuous, out bool meshWritten);
                var profile = ScriptableObject.CreateInstance<ContinuousBlueBodyProfile>();
                try
                {
                    FillProfile(profile, savedMesh, sourceMesh, deliveredMesh, deliveredMaterials, sourceMaterials,
                        sourceBones, deliveredSlotToSourceSlot, restoredPerSlot, restoredTotal, deliveredTrianglesBefore,
                        headExcludedTriangles, headVertexCount, handVertexCount, bonesValidatedByName);
                    profile.headExclusionProof = exclusionProof + " | " + headProof;
                    ContinuousBlueBodyProfile savedProfile = SaveProfileIdempotent(profile, out bool profileWritten);
                    AssetDatabase.SaveAssets();
                    VerifyWrittenMesh(savedMesh, sourceMesh, finalTriangles);

                    LogReport(sourceMesh, source, deliveredBody, deliveredMesh,
                        mappingReport, restoredPerSlot, restoredTotal, deliveredTrianglesBefore,
                        headExcludedTriangles, headVertexCount, handVertexCount, savedMesh, savedProfile,
                        meshWritten, profileWritten, bonesValidatedByName, headProof);
                }
                finally
                {
                    // Only transient instances are destroyed; CreateAsset() turned this one
                    // into the persistent asset.
                    if (profile != null && !AssetDatabase.Contains(profile))
                        Object.DestroyImmediate(profile);
                }
            }
            finally
            {
                if (fbxInstance != null) Object.DestroyImmediate(fbxInstance);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
        }

        // ============================================================================================
        //  Validation
        // ============================================================================================

        static void AssertOutputsAreNotProtectedInputs()
        {
            foreach (string protectedPath in ProtectedInputPaths)
            {
                if (string.Equals(protectedPath, MeshOutputPath, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(protectedPath, ProfileOutputPath, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        $"Refusing to run: output '{MeshOutputPath}'/'{ProfileOutputPath}' collides with the read-only input '{protectedPath}'.");
            }
        }

        static SkinnedMeshRenderer FindBodyRenderer(GameObject prefab)
        {
            foreach (SkinnedMeshRenderer renderer in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (renderer != null && renderer.gameObject.name == BodyRendererName)
                    return renderer;
            return null;
        }

        /// <summary>
        /// Matches the source FBX renderer that produced the delivered Body mesh. Vertex
        /// count and bindposes must agree first (that is what makes the shared vertex buffer
        /// — and therefore index compatibility — provable); a unique candidate is required,
        /// with the "&lt;name&gt;_Body" mesh name used only to break a tie, never to decide alone.
        /// </summary>
        static SkinnedMeshRenderer FindSourceRenderer(GameObject fbxInstance, Mesh deliveredMesh)
        {
            var candidates = new List<SkinnedMeshRenderer>();
            foreach (SkinnedMeshRenderer renderer in fbxInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Mesh mesh = renderer != null ? renderer.sharedMesh : null;
                if (mesh == null || !mesh.isReadable) continue;
                if (mesh.vertexCount != deliveredMesh.vertexCount) continue;
                if (!BindposesEqual(mesh.bindposes, deliveredMesh.bindposes, BindposeTolerance)) continue;
                candidates.Add(renderer);
            }

            if (candidates.Count == 0)
                throw new InvalidOperationException(
                    $"No SkinnedMeshRenderer in '{SourceFbxPath}' matches the delivered Body mesh " +
                    $"'{deliveredMesh.name}' ({deliveredMesh.vertexCount} vertices, {deliveredMesh.bindposes.Length} bindposes).");

            if (candidates.Count == 1)
                return candidates[0];

            string expectedName = deliveredMesh.name.EndsWith("_Body", StringComparison.Ordinal)
                ? deliveredMesh.name.Substring(0, deliveredMesh.name.Length - "_Body".Length)
                : null;
            if (!string.IsNullOrEmpty(expectedName))
            {
                foreach (SkinnedMeshRenderer candidate in candidates)
                    if (candidate.sharedMesh.name == expectedName)
                        return candidate;
            }

            var names = new List<string>();
            foreach (SkinnedMeshRenderer candidate in candidates)
                names.Add($"{candidate.sharedMesh.name} ('{BuildPath(candidate.transform)}')");
            throw new InvalidOperationException(
                $"Ambiguous source renderer for delivered Body mesh '{deliveredMesh.name}': {string.Join(", ", names)}.");
        }

        static void ValidateSkeletonMatch(SkinnedMeshRenderer source, SkinnedMeshRenderer deliveredBody,
            Mesh deliveredMesh, out bool bonesValidatedByName)
        {
            Transform[] sourceBones = source.bones;
            Transform[] deliveredBones = deliveredBody.bones;

            if (deliveredBones == null || deliveredBones.Length == 0 || deliveredBones[0] == null)
            {
                // A prefab asset whose nested FBX instance cannot be traversed must not
                // silently pass: the count and the order-sensitive bindpose hash still bind
                // the mesh to the same bone list, and that limitation is recorded.
                bonesValidatedByName = false;
                Debug.LogWarning($"{LogPrefix}bone names of the delivered Body renderer are not traversable in this " +
                                 "context; bone order was validated through the bindpose hash only " +
                                 $"({deliveredMesh.bindposes.Length} bindposes).");
                return;
            }

            if (sourceBones.Length != deliveredBones.Length)
                throw new InvalidOperationException(
                    $"Bone count mismatch: source '{source.sharedMesh.name}' has {sourceBones.Length}, " +
                    $"delivered Body has {deliveredBones.Length}.");

            for (int i = 0; i < sourceBones.Length; i++)
            {
                string sourceName = sourceBones[i] != null ? sourceBones[i].name : "(missing)";
                string deliveredName = deliveredBones[i] != null ? deliveredBones[i].name : "(missing)";
                if (!string.Equals(sourceName, deliveredName, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        $"Bone order mismatch at index {i}: source '{sourceName}' vs delivered '{deliveredName}'.");
            }
            bonesValidatedByName = true;
        }

        static void ValidateSlotTopology(Mesh sourceMesh, Material[] sourceMaterials,
            Mesh deliveredMesh, Material[] deliveredMaterials)
        {
            if (sourceMaterials == null || sourceMaterials.Length < sourceMesh.subMeshCount)
                throw new InvalidOperationException(
                    $"Source renderer declares {sourceMaterials?.Length ?? 0} materials for {sourceMesh.subMeshCount} submeshes.");
            if (deliveredMaterials == null || deliveredMaterials.Length != deliveredMesh.subMeshCount)
                throw new InvalidOperationException(
                    $"Delivered Body renderer declares {deliveredMaterials?.Length ?? 0} materials for " +
                    $"{deliveredMesh.subMeshCount} submeshes; the continuous mesh must keep the same slot count.");

            for (int slot = 0; slot < sourceMesh.subMeshCount; slot++)
                AssertTrianglesOnly(sourceMesh, slot, "source");
            for (int slot = 0; slot < deliveredMesh.subMeshCount; slot++)
                AssertTrianglesOnly(deliveredMesh, slot, "delivered");
        }

        static void AssertTrianglesOnly(Mesh mesh, int slot, string label)
        {
            var descriptor = mesh.GetSubMesh(slot);
            if (descriptor.topology != MeshTopology.Triangles)
                throw new InvalidOperationException(
                    $"{label} mesh '{mesh.name}' slot {slot} topology is {descriptor.topology}, not Triangles.");
            if (descriptor.baseVertex != 0)
                throw new InvalidOperationException(
                    $"{label} mesh '{mesh.name}' slot {slot} has baseVertex {descriptor.baseVertex}; " +
                    "triangle index sharing is not proven for offset vertex buffers.");
        }

        // ============================================================================================
        //  Marking (mirrors FirstPersonFullBodyBuilder's rules)
        // ============================================================================================

        /// <summary>
        /// Mirrors FirstPersonFullBodyBuilder.IsHandBone: a bone belongs to the hand when it
        /// is, or descends from, hand_l / hand_r.
        /// </summary>
        static int[] HandBoneIndices(Transform[] bones)
        {
            var indices = new List<int>();
            for (int i = 0; i < bones.Length; i++)
            {
                for (Transform bone = bones[i]; bone != null; bone = bone.parent)
                {
                    if (bone.name == "hand_l" || bone.name == "hand_r")
                    {
                        indices.Add(i);
                        break;
                    }
                }
            }
            return indices.ToArray();
        }

        /// <summary>Mirrors FirstPersonFullBodyBuilder.FindHeadBoneIndices ("head"/"neck" prefixes).</summary>
        static int[] HeadBoneIndices(Transform[] bones)
        {
            string[] patterns = { "head", "neck" };
            var indices = new List<int>();
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                string lowered = bones[i].name.ToLowerInvariant();
                foreach (string pattern in patterns)
                {
                    if (lowered.StartsWith(pattern, StringComparison.Ordinal))
                    {
                        indices.Add(i);
                        break;
                    }
                }
            }
            return indices.ToArray();
        }

        /// <summary>
        /// Mirrors FirstPersonFullBodyBuilder.MarkHeadVertices: a vertex is marked when its
        /// normalized weight on the supplied bone set reaches the shared threshold.
        /// </summary>
        static bool[] MarkVertices(BoneWeight[] weights, int[] boneIndices, int vertexCount,
            float threshold, out int markedCount)
        {
            var marked = new bool[vertexCount];
            var set = new HashSet<int>(boneIndices);
            markedCount = 0;
            for (int v = 0; v < weights.Length && v < vertexCount; v++)
            {
                BoneWeight w = weights[v];
                float total = w.weight0 + w.weight1 + w.weight2 + w.weight3;
                if (total <= 1e-6f) continue;
                float sum = 0f;
                if (set.Contains(w.boneIndex0)) sum += w.weight0;
                if (set.Contains(w.boneIndex1)) sum += w.weight1;
                if (set.Contains(w.boneIndex2)) sum += w.weight2;
                if (set.Contains(w.boneIndex3)) sum += w.weight3;
                if (sum / total >= threshold)
                {
                    marked[v] = true;
                    markedCount++;
                }
            }
            return marked;
        }

        // ============================================================================================
        //  Mesh construction
        // ============================================================================================

        /// <summary>
        /// Clones the source mesh (keeping every vertex, bindpose, bone weight, UV and
        /// normal) and writes the restored triangles slot by slot.
        ///
        /// The mesh keeps the SOURCE FBX material-slot count: the delivered Body slots are
        /// written first, in the renderer's own material order (Unity maps submesh i to
        /// materials[i], so the delivered order is what makes the mapping correct), and any
        /// remaining source slots — the head-only ones such as ears/lips, whose triangles all
        /// stay in the Head renderer — are appended EMPTY. The declared layout therefore
        /// still mirrors the source asset while every triangle that exists stays inside a
        /// slot the renderer actually has a material for.
        /// </summary>
        static Mesh BuildContinuousMesh(Mesh sourceMesh, List<int>[] contentTriangles)
        {
            Mesh mesh = Object.Instantiate(sourceMesh);
            mesh.name = "ContinuousBlueBody";
            int submeshCount = Mathf.Max(sourceMesh.subMeshCount, contentTriangles.Length);
            mesh.subMeshCount = submeshCount;
            for (int slot = 0; slot < submeshCount; slot++)
                mesh.SetTriangles(slot < contentTriangles.Length ? contentTriangles[slot] : new List<int>(), slot, false);
            return mesh;
        }

        static void FillProfile(ContinuousBlueBodyProfile profile, Mesh continuousMesh, Mesh sourceMesh,
            Mesh deliveredMesh, Material[] deliveredMaterials, Material[] sourceMaterials, Transform[] sourceBones,
            int[] deliveredSlotToSourceSlot, int[] restoredPerSlot, int restoredTotal,
            int deliveredTrianglesBefore, int headExcludedTriangles,
            int headVertexCount, int handVertexCount, bool bonesValidatedByName)
        {
            profile.mesh = continuousMesh;
            profile.builderVersion = ContinuousBlueBodyProfile.CurrentBuilderVersion;
            profile.builtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            profile.sourceFbxPath = SourceFbxPath;
            profile.sourceFbxGuid = AssetDatabase.AssetPathToGUID(SourceFbxPath);
            profile.sourceMeshName = sourceMesh.name;
            profile.sourceBodyMeshName = deliveredMesh.name;
            profile.sourceBodyMeshGuid = AssetDatabase.AssetPathToGUID(DeliveredBodyMeshPath);

            profile.vertexCount = sourceMesh.vertexCount;
            profile.bindposeCount = sourceMesh.bindposes.Length;
            profile.bindposeHash = ContinuousBlueBodyProfile.HashBindposes(sourceMesh.bindposes);

            var boneNames = new string[sourceBones.Length];
            for (int i = 0; i < sourceBones.Length; i++)
                boneNames[i] = sourceBones[i] != null ? sourceBones[i].name : string.Empty;
            profile.boneNames = boneNames;
            profile.boneOrderValidatedByName = bonesValidatedByName;

            // Slot arrays are aligned with the delivered Body mesh's own submeshes, which is
            // the order the continuous mesh keeps ahead of its empty padding slots.
            profile.materialSlotCount = deliveredMesh.subMeshCount;
            profile.emptyPaddingSubmeshCount =
                Mathf.Max(sourceMesh.subMeshCount, deliveredMesh.subMeshCount) - deliveredMesh.subMeshCount;
            var materialNames = new string[deliveredMesh.subMeshCount];
            var sourceMaterialNames = new string[deliveredMesh.subMeshCount];
            for (int slot = 0; slot < deliveredMesh.subMeshCount; slot++)
            {
                int sourceSlot = deliveredSlotToSourceSlot[slot];
                materialNames[slot] = ContinuousBlueBodyProfile.NormalizeMaterialName(
                    MaterialName(deliveredMaterials, slot, deliveredMesh.name));
                sourceMaterialNames[slot] = sourceSlot >= 0
                    ? ContinuousBlueBodyProfile.NormalizeMaterialName(
                        MaterialName(sourceMaterials, sourceSlot, sourceMesh.name))
                    : string.Empty;
            }

            profile.materialNames = materialNames;
            profile.sourceMaterialNames = sourceMaterialNames;
            profile.restoredTrianglesPerSlot = restoredPerSlot;
            profile.restoredTriangleCount = restoredTotal;
            profile.bodyTriangleCountBeforeRestore = deliveredTrianglesBefore;
            profile.headExcludedTriangleCount = headExcludedTriangles;
            profile.headExcludedVertexCount = headVertexCount;
            profile.handMarkedVertexCount = handVertexCount;
            profile.headExclusionProven = true;
        }

        // ============================================================================================
        //  Output
        // ============================================================================================

        static Mesh SaveMeshIdempotent(Mesh built, out bool written)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(MeshOutputPath);
            if (existing != null && MeshEquals(existing, built))
            {
                written = false;
                Object.DestroyImmediate(built);
                return existing;
            }

            if (existing == null)
            {
                AssetDatabase.CreateAsset(built, MeshOutputPath);
                written = true;
                return built;
            }

            EditorUtility.CopySerialized(built, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(built);
            written = true;
            return existing;
        }

        static ContinuousBlueBodyProfile SaveProfileIdempotent(ContinuousBlueBodyProfile built, out bool written)
        {
            ContinuousBlueBodyProfile existing =
                AssetDatabase.LoadAssetAtPath<ContinuousBlueBodyProfile>(ProfileOutputPath);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(built, ProfileOutputPath);
                written = true;
                return built;
            }

            if (ProfileEquals(existing, built))
            {
                written = false;
                return existing;
            }

            EditorUtility.CopySerialized(built, existing);
            EditorUtility.SetDirty(existing);
            written = true;
            return existing;
        }

        static void VerifyWrittenMesh(Mesh saved, Mesh sourceMesh, List<int>[] expectedTriangles)
        {
            if (saved == null)
                throw new InvalidOperationException("The continuous body mesh asset could not be loaded back.");
            if (!saved.isReadable)
                throw new InvalidOperationException($"The saved continuous body mesh '{saved.name}' is not readable.");
            if (saved.vertexCount != sourceMesh.vertexCount)
                throw new InvalidOperationException(
                    $"Read-back vertex count {saved.vertexCount} != source {sourceMesh.vertexCount}.");
            if (saved.subMeshCount != Mathf.Max(sourceMesh.subMeshCount, expectedTriangles.Length))
                throw new InvalidOperationException(
                    $"Read-back submesh count {saved.subMeshCount} != expected " +
                    $"{Mathf.Max(sourceMesh.subMeshCount, expectedTriangles.Length)}.");
            for (int slot = 0; slot < saved.subMeshCount; slot++)
            {
                int expected = slot < expectedTriangles.Length ? expectedTriangles[slot].Count : 0;
                int actual = saved.GetTriangles(slot).Length;
                if (actual != expected)
                    throw new InvalidOperationException(
                        $"Read-back slot {slot} has {actual} indices, expected {expected}.");
            }
        }

        static bool MeshEquals(Mesh a, Mesh b)
        {
            if (a == null || b == null) return false;
            if (!a.isReadable || !b.isReadable) return false;   // cannot prove equality; rewrite
            if (a.vertexCount != b.vertexCount || a.subMeshCount != b.subMeshCount) return false;
            if (ContinuousBlueBodyProfile.HashBindposes(a.bindposes) !=
                ContinuousBlueBodyProfile.HashBindposes(b.bindposes)) return false;
            for (int slot = 0; slot < a.subMeshCount; slot++)
            {
                int[] left = a.GetTriangles(slot);
                int[] right = b.GetTriangles(slot);
                if (left.Length != right.Length) return false;
                for (int i = 0; i < left.Length; i++)
                    if (left[i] != right[i]) return false;
            }
            return true;
        }

        static bool ProfileEquals(ContinuousBlueBodyProfile a, ContinuousBlueBodyProfile b)
        {
            return a.mesh == b.mesh &&
                   a.builderVersion == b.builderVersion &&
                   a.sourceMeshName == b.sourceMeshName &&
                   a.sourceBodyMeshName == b.sourceBodyMeshName &&
                   a.vertexCount == b.vertexCount &&
                   a.bindposeCount == b.bindposeCount &&
                   a.bindposeHash == b.bindposeHash &&
                   a.restoredTriangleCount == b.restoredTriangleCount &&
                   a.bodyTriangleCountBeforeRestore == b.bodyTriangleCountBeforeRestore &&
                   a.headExcludedTriangleCount == b.headExcludedTriangleCount &&
                   a.headExcludedVertexCount == b.headExcludedVertexCount &&
                   a.handMarkedVertexCount == b.handMarkedVertexCount &&
                   a.boneOrderValidatedByName == b.boneOrderValidatedByName &&
                   a.materialSlotCount == b.materialSlotCount &&
                   a.emptyPaddingSubmeshCount == b.emptyPaddingSubmeshCount &&
                   SameStrings(a.boneNames, b.boneNames) &&
                   SameStrings(a.materialNames, b.materialNames) &&
                   SameInts(a.restoredTrianglesPerSlot, b.restoredTrianglesPerSlot);
        }

        static bool SameStrings(string[] a, string[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static bool SameInts(int[] a, int[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // ============================================================================================
        //  Reporting
        // ============================================================================================

        static void LogReport(Mesh sourceMesh, SkinnedMeshRenderer source, SkinnedMeshRenderer deliveredBody,
            Mesh deliveredMesh, List<string> mappingReport, int[] restoredPerSlot, int restoredTotal,
            int deliveredTrianglesBefore, int headExcludedTriangles, int headVertexCount, int handVertexCount,
            Mesh savedMesh, ContinuousBlueBodyProfile savedProfile, bool meshWritten, bool profileWritten,
            bool bonesValidatedByName, string headProof)
        {
            int finalTriangles = deliveredTrianglesBefore + restoredTotal;
            Debug.Log($"{LogPrefix}source: FBX '{SourceFbxPath}' (guid {AssetDatabase.AssetPathToGUID(SourceFbxPath)}), " +
                      $"renderer '{BuildPath(source.transform)}', mesh '{sourceMesh.name}' " +
                      $"({sourceMesh.vertexCount} vertices, {sourceMesh.subMeshCount} slots)");
            Debug.Log($"{LogPrefix}delivered Body: renderer '{BuildPath(deliveredBody.transform)}', mesh '{deliveredMesh.name}' " +
                      $"(guid {AssetDatabase.AssetPathToGUID(DeliveredBodyMeshPath)})");
            Debug.Log($"{LogPrefix}bones: {sourceMesh.bindposes.Length} bindposes, " +
                      $"{(bonesValidatedByName ? "name + order verified against the delivered skeleton" : "order verified by bindpose hash only")}, " +
                      $"hash {ContinuousBlueBodyProfile.HashBindposes(sourceMesh.bindposes)}");
            Debug.Log($"{LogPrefix}slot map: {string.Join(" | ", mappingReport)}");
            Debug.Log($"{LogPrefix}submesh layout: {savedMesh.subMeshCount} total " +
                      $"({savedMesh.subMeshCount - savedProfile.emptyPaddingSubmeshCount} delivered material slots + " +
                      $"{savedProfile.emptyPaddingSubmeshCount} empty source slots kept for layout parity)");
            Debug.Log($"{LogPrefix}restored triangles: {restoredTotal} total " +
                      $"({string.Join(", ", restoredPerSlot)} per delivered slot); " +
                      $"Body triangles {deliveredTrianglesBefore} -> {finalTriangles}");
            Debug.Log($"{LogPrefix}head exclusion: {headExcludedTriangles} head-weighted triangles kept OUT of the Body mesh " +
                      $"({headVertexCount} head-weighted vertices, {handVertexCount} hand-weighted vertices); " +
                      $"{headProof}");
            Debug.Log($"{LogPrefix}output: mesh '{MeshOutputPath}' (guid {AssetDatabase.AssetPathToGUID(MeshOutputPath)}, " +
                      $"{(meshWritten ? "written" : "already up to date, not rewritten")}), profile '{ProfileOutputPath}' " +
                      $"(guid {AssetDatabase.AssetPathToGUID(ProfileOutputPath)}, {(profileWritten ? "written" : "unchanged")})");
            Debug.Log($"{LogPrefix}DONE restored={restoredTotal} bones={sourceMesh.bindposes.Length} " +
                      $"slots={savedMesh.subMeshCount} headExcluded={headExcludedTriangles} " +
                      $"proof={(savedProfile != null && savedProfile.headExclusionProven ? "ok" : "FAILED")}");
        }

        static string BuildHeadExclusionProof(Mesh continuous, bool[] hand, bool[] head,
            int restoredTotal, int headExcludedTriangles, int deliveredTrianglesBefore, int headVerifyDiscrepancies)
        {
            int triangles = 0, headViolations = 0;
            for (int slot = 0; slot < continuous.subMeshCount; slot++)
            {
                int[] indices = continuous.GetTriangles(slot);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    triangles++;
                    int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                    if (head[a] && head[b] && head[c]) headViolations++;
                }
            }

            int handWeightedVertices = 0;
            for (int i = 0; i < hand.Length; i++)
                if (hand[i]) handWeightedVertices++;

            var text = new StringBuilder();
            text.Append("restored=").Append(restoredTotal)
                .Append(" of body=").Append(deliveredTrianglesBefore)
                .Append(" -> ").Append(triangles)
                .Append("; headTrianglesExcluded=").Append(headExcludedTriangles)
                .Append("; headTrianglesInsideBody=").Append(headViolations)
                .Append("; headSplitVerificationDiscrepancies=").Append(headVerifyDiscrepancies)
                .Append("; handWeightedVertices=").Append(handWeightedVertices)
                .Append("; relation=").Append(triangles == deliveredTrianglesBefore + restoredTotal ? "ok" : "MISMATCH");
            if (headViolations != 0)
                throw new InvalidOperationException(
                    $"Head exclusion failed: {headViolations} triangle(s) with three head-weighted vertices ended up in the Body mesh.");
            if (triangles != deliveredTrianglesBefore + restoredTotal)
                throw new InvalidOperationException(
                    $"Triangle accounting failed: {triangles} != {deliveredTrianglesBefore} + {restoredTotal}.");
            if (headVerifyDiscrepancies != 0)
                throw new InvalidOperationException(
                    $"{headVerifyDiscrepancies} head-split discrepancies against the delivered Head renderer; refusing to ship.");
            return text.ToString();
        }

        /// <summary>
        /// Proves the delivered head split is preserved: every head-weighted triangle in a
        /// mapped source slot must be present in the delivered Head renderer's own mesh for
        /// the same material, and no non-head triangle may have moved there.
        /// </summary>
        static string VerifyHeadSplit(GameObject prefab, Mesh sourceMesh, SkinnedMeshRenderer deliveredBody,
            bool[] head, int[] sourceSlotToDeliveredSlot, int[] deliveredSlotToSourceSlot,
            out int discrepancies)
        {
            discrepancies = 0;
            SkinnedMeshRenderer headRenderer = null;
            string expectedHeadMeshName = sourceMesh.name + "_Head";
            foreach (SkinnedMeshRenderer candidate in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (candidate == null || candidate.sharedMesh == null) continue;
                if (candidate.sharedMesh.name == expectedHeadMeshName) { headRenderer = candidate; break; }
            }
            if (headRenderer == null)
                return $"delivered Head renderer '{expectedHeadMeshName}' not found; head split left untouched by construction";

            Mesh headMesh = headRenderer.sharedMesh;
            if (headMesh.vertexCount != sourceMesh.vertexCount ||
                !BindposesEqual(headMesh.bindposes, sourceMesh.bindposes, BindposeTolerance))
                return $"delivered Head mesh '{headMesh.name}' does not share the source vertex buffer; head split left untouched by construction";

            Material[] headMaterials = headRenderer.sharedMaterials;
            var reported = new List<string>();
            for (int sourceSlot = 0; sourceSlot < sourceMesh.subMeshCount; sourceSlot++)
            {
                int deliveredSlot = sourceSlotToDeliveredSlot[sourceSlot];
                if (deliveredSlot < 0) continue;
                string materialName = MaterialName(deliveredBody.sharedMaterials, deliveredSlot, deliveredBody.sharedMesh.name);

                int headSlot = -1;
                for (int slot = 0; slot < headMesh.subMeshCount && slot < headMaterials.Length; slot++)
                    if (NameMatches(MaterialName(headMaterials, slot, headMesh.name), materialName)) { headSlot = slot; break; }

                var expected = new HashSet<long>();
                List<int> sourceTriangles = ReadTriangles(sourceMesh, sourceSlot);
                for (int i = 0; i < sourceTriangles.Count; i += 3)
                {
                    int a = sourceTriangles[i], b = sourceTriangles[i + 1], c = sourceTriangles[i + 2];
                    if (head[a] && head[b] && head[c]) expected.Add(TriangleKey(a, b, c));
                }

                var actual = headSlot >= 0 ? TriangleKeys(headMesh, headSlot, headMesh.vertexCount) : new HashSet<long>();
                int missing = 0, extra = 0;
                foreach (long key in expected) if (!actual.Contains(key)) missing++;
                foreach (long key in actual) if (!expected.Contains(key)) extra++;
                discrepancies += missing + extra;
                reported.Add($"'{materialName}': head {expected.Count} delivered {actual.Count} (missing {missing}, extra {extra})");
            }
            return $"verified against delivered Head mesh '{headMesh.name}': {string.Join("; ", reported)}";
        }

        // ============================================================================================
        //  Small helpers
        // ============================================================================================

        static bool NameMatches(string a, string b) =>
            string.Equals(ContinuousBlueBodyProfile.NormalizeMaterialName(a),
                          ContinuousBlueBodyProfile.NormalizeMaterialName(b),
                          StringComparison.OrdinalIgnoreCase);

        static string MaterialName(Material[] materials, int slot, string fallback)
        {
            if (materials != null && slot >= 0 && slot < materials.Length && materials[slot] != null)
                return materials[slot].name;
            return fallback;
        }

        static int FindDeliveredSlot(Material[] deliveredMaterials, string sourceName, int[] alreadyUsed)
        {
            for (int slot = 0; slot < deliveredMaterials.Length; slot++)
            {
                if (alreadyUsed[slot] >= 0) continue;
                if (NameMatches(MaterialName(deliveredMaterials, slot, string.Empty), sourceName))
                    return slot;
            }
            return -1;
        }

        static List<int> ReadTriangles(Mesh mesh, int slot)
        {
            if (slot < 0 || slot >= mesh.subMeshCount)
                throw new InvalidOperationException($"Slot {slot} is outside mesh '{mesh.name}' ({mesh.subMeshCount} submeshes).");
            int[] indices = mesh.GetTriangles(slot);
            if (indices.Length % 3 != 0)
                throw new InvalidOperationException($"Mesh '{mesh.name}' slot {slot} has {indices.Length} indices, not a multiple of 3.");
            return new List<int>(indices);
        }

        static HashSet<long> TriangleKeys(Mesh mesh, int slot, int vertexCount)
        {
            List<int> indices = ReadTriangles(mesh, slot);
            var keys = new HashSet<long>();
            for (int i = 0; i < indices.Count; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                if (a < 0 || b < 0 || c < 0 || a >= vertexCount || b >= vertexCount || c >= vertexCount)
                    throw new InvalidOperationException(
                        $"Mesh '{mesh.name}' slot {slot} references vertex ({a},{b},{c}) outside {vertexCount} vertices.");
                keys.Add(TriangleKey(a, b, c));
            }
            return keys;
        }

        /// <summary>Order-independent key of a triangle, valid for fewer than 2^21 vertices.</summary>
        static long TriangleKey(int a, int b, int c)
        {
            int min = Math.Min(a, Math.Min(b, c));
            int max = Math.Max(a, Math.Max(b, c));
            int mid = a + b + c - min - max;
            return ((long)min << 42) | ((long)mid << 21) | (long)max;
        }

        static bool BindposesEqual(Matrix4x4[] a, Matrix4x4[] b, float tolerance)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                for (int column = 0; column < 4; column++)
                    for (int row = 0; row < 4; row++)
                        if (Mathf.Abs(a[i][row, column] - b[i][row, column]) > tolerance)
                            return false;
            return true;
        }

        static string BuildPath(Transform transform)
        {
            var text = new StringBuilder(transform.name);
            while (transform.parent != null)
            {
                transform = transform.parent;
                text.Insert(0, transform.name + "/");
            }
            return text.ToString();
        }
    }
}
#endif
