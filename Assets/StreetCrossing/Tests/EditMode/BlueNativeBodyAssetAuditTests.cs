#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand.Body;

namespace StreetCrossing.Tests.EditMode
{
    /// <summary>
    /// Builds the delivered full-body assets in the isolated QA project and verifies
    /// that the Blue native-hand mesh restores the original hand triangles without
    /// reintroducing head triangles or changing the realistic body/source FBX.
    /// </summary>
    public sealed class BlueNativeBodyAssetAuditTests
    {
        const string SourceFbxPath = "Assets/VirtualHand/Models/FullBody/neutral_adult_avatar.fbx";
        const string FullBodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string BlueMeshPath = "Assets/StreetCrossing/Resources/ContinuousBlueBody.asset";
        const string BlueProfilePath = "Assets/StreetCrossing/Resources/ContinuousBlueBodyProfile.asset";

        [Test]
        public void BuilderCreatesIndependentBlueBodyWithNativeHandsAndPreservesSource()
        {
            string sourceFile = Path.Combine(Path.GetDirectoryName(Application.dataPath),
                SourceFbxPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.IsTrue(File.Exists(sourceFile), "The original avatar FBX is required for this audit.");
            string sourceFileHash = HashFile(sourceFile);

            GameObject sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourceFbxPath);
            Assert.IsNotNull(sourcePrefab, "The original avatar FBX must load as an imported prefab.");
            GameObject oldPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(oldPrefab, "The realistic full-body prefab must exist before building.");
            SkinnedMeshRenderer oldBodyRenderer = FindPrefabBody(oldPrefab);
            Assert.IsNotNull(oldBodyRenderer);
            Mesh oldRealisticBody = oldBodyRenderer.sharedMesh;
            MeshSnapshot realisticSnapshot = new MeshSnapshot(oldRealisticBody);
            string realisticMeshPath = AssetDatabase.GetAssetPath(oldRealisticBody);
            HashSet<TriangleKey> realisticTrianglesBeforeBuild = GetTriangleSet(oldRealisticBody);

            SkinnedMeshRenderer sourceBody = FindSourceBody(sourcePrefab, oldRealisticBody);
            Assert.IsNotNull(sourceBody, "The imported source renderer matching the delivered Body skin must be found by vertex/bindpose identity.");
            Mesh sourceMesh = sourceBody.sharedMesh;
            MeshSnapshot sourceSnapshot = new MeshSnapshot(sourceMesh);
            bool[] sourceHeadVertices = MakeVertexMask(sourceMesh, sourceBody.bones, IsHeadBone);
            bool[] sourceHandVertices = MakeVertexMask(sourceMesh, sourceBody.bones, IsHandBone);
            HashSet<TriangleKey> expectedBlueTriangles = new HashSet<TriangleKey>();
            HashSet<TriangleKey> expectedHeadTriangles = new HashSet<TriangleKey>();
            HashSet<TriangleKey> expectedHandTriangles = new HashSet<TriangleKey>();
            int expectedBodyTriangleCount = CollectExpectedBodyTriangles(sourceBody, oldBodyRenderer,
                sourceMesh, sourceHeadVertices, sourceHandVertices,
                expectedBlueTriangles, expectedHeadTriangles, expectedHandTriangles);
            Assert.Greater(expectedHandTriangles.Count, 0,
                "The source body mesh must contain fully hand-weighted triangles to restore.");
            Assert.Greater(expectedHeadTriangles.Count, 0,
                "The source body mesh must contain head triangles for the split check.");

            InvokeContinuousBlueBodyBuilder();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            GameObject rebuiltPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(rebuiltPrefab, "The builder must leave a loadable full-body prefab.");
            SkinnedMeshRenderer rebuiltBody = FindPrefabBody(rebuiltPrefab);
            Assert.IsNotNull(rebuiltBody, "The Realistic body renderer must remain in the prefab.");
            Assert.AreEqual(realisticMeshPath, AssetDatabase.GetAssetPath(rebuiltBody.sharedMesh),
                "The Realistic body must continue to use its original handless mesh asset.");
            realisticSnapshot.AssertMatches(rebuiltBody.sharedMesh, "Realistic body mesh changed during Blue generation.");
            CollectionAssert.AreEquivalent(realisticTrianglesBeforeBuild, GetTriangleSet(rebuiltBody.sharedMesh),
                "Blue generation changed the Realistic body's triangle set.");

            GameObject reloadedSourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourceFbxPath);
            Assert.IsNotNull(reloadedSourcePrefab);
            SkinnedMeshRenderer reloadedSourceBody = FindSourceBody(reloadedSourcePrefab, oldRealisticBody);
            Assert.IsNotNull(reloadedSourceBody);
            sourceSnapshot.AssertMatches(reloadedSourceBody.sharedMesh,
                "The imported source body mesh changed while building the Blue variant.");
            Assert.AreEqual(sourceFileHash, HashFile(sourceFile),
                "The source FBX file must remain byte-for-byte unchanged.");

            HashSet<TriangleKey> realisticTriangles = GetTriangleSet(rebuiltBody.sharedMesh);
            Assert.IsFalse(realisticTriangles.Overlaps(expectedHandTriangles),
                "The Realistic body mesh should stay handless so its Elena hands remain the visible hands.");

            Mesh blueBody = AssetDatabase.LoadAssetAtPath<Mesh>(BlueMeshPath);
            ContinuousBlueBodyProfile profile = AssetDatabase.LoadAssetAtPath<ContinuousBlueBodyProfile>(BlueProfilePath);
            Assert.IsNotNull(blueBody, "The editor builder must persist the Blue-only native-hand mesh at its exact output path.");
            Assert.IsNotNull(profile, "The editor builder must persist its compatibility/provenance profile.");
            Assert.AreSame(blueBody, profile.mesh, "The profile must reference the generated mesh asset.");
            string bluePath = AssetDatabase.GetAssetPath(blueBody);
            Assert.IsNotEmpty(bluePath, "The Blue body must be a persisted mesh asset, not an untracked runtime clone.");
            Assert.AreNotEqual(SourceFbxPath, bluePath, "The Blue body must not point at the original FBX asset.");
            Assert.AreNotSame(sourceMesh, blueBody, "The Blue body must be an independent mesh asset.");
            Assert.AreNotSame(rebuiltBody.sharedMesh, blueBody,
                "The Realistic and Blue body meshes must remain independent assets.");

            HashSet<TriangleKey> blueTriangles = GetTriangleSet(blueBody);
            CollectionAssert.AreEquivalent(expectedBlueTriangles, blueTriangles,
                "The Blue variant must retain every non-head triangle from the source body mesh.");
            CollectionAssert.IsSubsetOf(realisticTriangles, blueTriangles,
                "The Blue variant must retain the existing Realistic body surface.");
            CollectionAssert.IsSubsetOf(expectedHandTriangles, blueTriangles,
                "The Blue variant must restore every source triangle fully weighted to a hand chain.");
            Assert.IsFalse(blueTriangles.Overlaps(expectedHeadTriangles),
                "The Blue body must keep the independent head split and contain no all-head triangles.");

            Assert.AreEqual(sourceMesh.vertexCount, blueBody.vertexCount,
                "The Blue mesh should preserve source vertex indexing so the original weights remain valid.");
            Assert.AreEqual(rebuiltBody.sharedMesh.subMeshCount, blueBody.subMeshCount,
                "The Blue mesh must preserve the delivered Body material-slot layout.");
            Assert.AreEqual(53, sourceBody.bones.Length, "The source rig should expose all 53 body bones.");
            Assert.AreEqual(53, rebuiltBody.bones.Length, "The Realistic body must preserve all 53 bone bindings.");
            Assert.AreEqual(53, sourceMesh.bindposes.Length, "The source skin should contain 53 bind poses.");
            Assert.AreEqual(sourceMesh.bindposes.Length, blueBody.bindposes.Length,
                "The Blue mesh bind poses must match the source rig.");
            AssertBoneWeightsMatch(sourceMesh, blueBody);
            AssertBindPosesMatch(sourceMesh.bindposes, blueBody.bindposes);

            SkinnedMeshRenderer headRenderer = FindPrefabHead(rebuiltPrefab, sourceMesh.name + "_Head");
            Assert.IsNotNull(headRenderer, "The delivered independent Head skin renderer must remain present.");
            CollectionAssert.IsSubsetOf(expectedHeadTriangles, GetTriangleSet(headRenderer.sharedMesh),
                "The head split must still own every head-weighted source triangle.");
            Assert.IsTrue(profile.headExclusionProven,
                "The persisted builder profile must record a successful head-exclusion proof.");
            Assert.IsNotEmpty(profile.headExclusionProof,
                "The persisted profile must include the head split/exclusion evidence.");
            StringAssert.Contains("verified against delivered Head mesh", profile.headExclusionProof,
                "The build must have compared the original head split to the delivered Head renderer.");
            Assert.AreEqual(expectedHandTriangles.Count, profile.restoredTriangleCount,
                "The profile's restored-hand count must match the independently derived source triangle set.");
            Assert.AreEqual(expectedHeadTriangles.Count, profile.headExcludedTriangleCount,
                "The profile's excluded-head count must match the independently derived source triangle set.");
            Assert.AreEqual(expectedBodyTriangleCount, blueTriangles.Count,
                "The generated Blue mesh must contain exactly the mapped non-head body triangles.");

            Assert.AreEqual(ContinuousBlueBodyProfile.CurrentBuilderVersion, profile.builderVersion);
            Assert.AreEqual(sourceMesh.vertexCount, profile.vertexCount);
            Assert.AreEqual(53, profile.bindposeCount);
            Assert.AreEqual(ContinuousBlueBodyProfile.HashBindposes(sourceMesh.bindposes), profile.bindposeHash);
            Assert.IsTrue(profile.boneOrderValidatedByName,
                "The builder must validate the source and delivered 53-bone order by name.");
            CollectionAssert.AreEqual(sourceBody.bones.Select(bone => bone.name).ToArray(), profile.boneNames,
                "The profile's ordered bone contract must match the source rig.");
            CollectionAssert.AreEqual(rebuiltBody.bones.Select(bone => bone.name).ToArray(), profile.boneNames,
                "The Blue mesh must remain compatible with the delivered Body's ordered skeleton.");
            Assert.AreEqual(rebuiltBody.sharedMaterials.Length, profile.materialNames.Length);
            Assert.AreEqual(rebuiltBody.sharedMaterials.Length, profile.sourceMaterialNames.Length);

            string[] nativeFingers = sourceBody.bones.Select(bone => bone.name).Where(IsNativeFingerBone).ToArray();
            Assert.AreEqual(30, nativeFingers.Length,
                "The retained 53-bone body skeleton must expose all 30 named native finger phalanges.");

            TestContext.WriteLine("Blue body asset: {0}; source vertices={1}; submeshes={2}; bindposes={3}; bones={4}; " +
                                  "source triangles={5}; hand triangles restored={6}; head triangles excluded={7}; " +
                                  "head proof={8}",
                bluePath, blueBody.vertexCount, blueBody.subMeshCount, blueBody.bindposes.Length,
                rebuiltBody.bones.Length, sourceTrianglesCount(sourceMesh), profile.restoredTriangleCount,
                profile.headExcludedTriangleCount, profile.headExclusionProof);
        }

        static void InvokeContinuousBlueBodyBuilder()
        {
            Type builder = AppDomain.CurrentDomain.GetAssemblies()
                .SelectMany(GetLoadableTypes)
                .FirstOrDefault(type => type.FullName == "Neuralife.VirtualHand.Editor.ContinuousBlueBodyBuilder");
            Assert.IsNotNull(builder, "The delivered ContinuousBlueBody editor builder must be loaded in QA.");
            MethodInfo build = builder.GetMethod("Build", BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(build, "The Blue body editor builder must expose its Build entry point.");
            try
            {
                build.Invoke(null, null);
            }
            catch (TargetInvocationException exception)
            {
                throw exception.InnerException ?? exception;
            }
        }

        static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException exception) { return exception.Types.Where(type => type != null); }
        }

        static SkinnedMeshRenderer FindSourceBody(GameObject sourcePrefab, Mesh deliveredBodyMesh)
        {
            var candidates = new List<SkinnedMeshRenderer>();
            foreach (SkinnedMeshRenderer renderer in sourcePrefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!renderer || !renderer.sharedMesh)
                    continue;
                Mesh mesh = renderer.sharedMesh;
                if (mesh.vertexCount != deliveredBodyMesh.vertexCount ||
                    !BindposesEqual(mesh.bindposes, deliveredBodyMesh.bindposes, 1e-6f))
                    continue;
                candidates.Add(renderer);
            }

            if (candidates.Count == 1)
                return candidates[0];
            string expectedName = deliveredBodyMesh.name.EndsWith("_Body", StringComparison.Ordinal)
                ? deliveredBodyMesh.name.Substring(0, deliveredBodyMesh.name.Length - "_Body".Length)
                : null;
            if (!string.IsNullOrEmpty(expectedName))
                return candidates.FirstOrDefault(candidate => candidate.sharedMesh.name == expectedName);
            return null;
        }

        static SkinnedMeshRenderer FindPrefabBody(GameObject prefab)
        {
            foreach (SkinnedMeshRenderer renderer in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (renderer && renderer.name == "Body")
                    return renderer;
            return null;
        }

        static SkinnedMeshRenderer FindPrefabHead(GameObject prefab, string expectedMeshName)
        {
            return prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(renderer => renderer && renderer.sharedMesh && renderer.sharedMesh.name == expectedMeshName);
        }

        static int CollectExpectedBodyTriangles(SkinnedMeshRenderer sourceRenderer,
            SkinnedMeshRenderer deliveredBodyRenderer, Mesh sourceMesh, bool[] headMask, bool[] handMask,
            HashSet<TriangleKey> expectedBody, HashSet<TriangleKey> expectedHead,
            HashSet<TriangleKey> expectedHand)
        {
            Material[] sourceMaterials = sourceRenderer.sharedMaterials;
            Material[] deliveredMaterials = deliveredBodyRenderer.sharedMaterials;
            Assert.GreaterOrEqual(sourceMaterials.Length, sourceMesh.subMeshCount,
                "The source FBX must expose a material for every source mesh submesh.");
            Assert.AreEqual(deliveredMaterials.Length, deliveredBodyRenderer.sharedMesh.subMeshCount,
                "The delivered Body must preserve its material slots.");

            for (int sourceSlot = 0; sourceSlot < sourceMesh.subMeshCount; sourceSlot++)
            {
                string sourceMaterial = sourceMaterials[sourceSlot]
                    ? ContinuousBlueBodyProfile.NormalizeMaterialName(sourceMaterials[sourceSlot].name)
                    : string.Empty;
                bool mapped = deliveredMaterials.Any(material => material &&
                    string.Equals(sourceMaterial, ContinuousBlueBodyProfile.NormalizeMaterialName(material.name),
                        StringComparison.OrdinalIgnoreCase));
                if (sourceMesh.GetTopology(sourceSlot) != MeshTopology.Triangles)
                    continue;

                int[] indices = sourceMesh.GetTriangles(sourceSlot, true);
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    var triangle = new TriangleKey(indices[i], indices[i + 1], indices[i + 2]);
                    bool allHead = AllVerticesMatch(headMask, triangle);
                    bool allHand = AllVerticesMatch(handMask, triangle);
                    if (allHead)
                    {
                        if (mapped)
                            expectedHead.Add(triangle);
                    }
                    else
                    {
                        // The continuous Blue body restores every hand triangle. Some source
                        // hand slots (notably fingernails) do not exist in the delivered
                        // handless Body renderer, so they must be routed into a Blue skin
                        // slot instead of being silently omitted.
                        if (mapped || allHand)
                            expectedBody.Add(triangle);
                        if (allHand)
                            expectedHand.Add(triangle);
                    }
                }
            }
            return expectedBody.Count;
        }

        static bool BindposesEqual(Matrix4x4[] first, Matrix4x4[] second, float tolerance)
        {
            if (first == null || second == null || first.Length != second.Length)
                return false;
            for (int i = 0; i < first.Length; i++)
                for (int column = 0; column < 4; column++)
                    for (int row = 0; row < 4; row++)
                        if (Mathf.Abs(first[i][row, column] - second[i][row, column]) > tolerance)
                            return false;
            return true;
        }

        static bool IsNativeFingerBone(string name)
        {
            string[] digits = { "thumb", "index", "middle", "ring", "pinky" };
            string[] sides = { "_l", "_r" };
            foreach (string digit in digits)
                for (int segment = 1; segment <= 3; segment++)
                    foreach (string side in sides)
                        if (string.Equals(name, digit + "_0" + segment + side, StringComparison.Ordinal))
                            return true;
            return false;
        }

        static int sourceTrianglesCount(Mesh mesh)
        {
            int count = 0;
            for (int slot = 0; slot < mesh.subMeshCount; slot++)
                if (mesh.GetTopology(slot) == MeshTopology.Triangles)
                    count += mesh.GetTriangles(slot, true).Length / 3;
            return count;
        }

        static bool[] MakeVertexMask(Mesh mesh, Transform[] bones, Func<Transform, bool> bonePredicate)
        {
            BoneWeight[] weights = mesh.boneWeights;
            Assert.AreEqual(mesh.vertexCount, weights.Length, "The audited source must expose legacy four-bone weights.");
            var selected = new bool[bones.Length];
            for (int i = 0; i < bones.Length; i++)
                selected[i] = bones[i] && bonePredicate(bones[i]);

            var mask = new bool[mesh.vertexCount];
            for (int i = 0; i < weights.Length; i++)
            {
                BoneWeight weight = weights[i];
                float total = weight.weight0 + weight.weight1 + weight.weight2 + weight.weight3;
                if (total <= 1e-6f)
                    continue;
                float selectedWeight =
                    (IsSelected(selected, weight.boneIndex0) ? weight.weight0 : 0f) +
                    (IsSelected(selected, weight.boneIndex1) ? weight.weight1 : 0f) +
                    (IsSelected(selected, weight.boneIndex2) ? weight.weight2 : 0f) +
                    (IsSelected(selected, weight.boneIndex3) ? weight.weight3 : 0f);
                mask[i] = selectedWeight / total >= 0.5f;
            }
            return mask;
        }

        static bool IsSelected(bool[] selection, int index) =>
            index >= 0 && index < selection.Length && selection[index];

        static bool IsHeadBone(Transform bone) =>
            bone && (bone.name.StartsWith("head", StringComparison.OrdinalIgnoreCase) ||
                     bone.name.StartsWith("neck", StringComparison.OrdinalIgnoreCase));

        static bool IsHandBone(Transform bone)
        {
            for (; bone; bone = bone.parent)
                if (bone.name == "hand_l" || bone.name == "hand_r")
                    return true;
            return false;
        }

        static HashSet<TriangleKey> GetTriangleSet(Mesh mesh)
        {
            var triangles = new HashSet<TriangleKey>();
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                if (mesh.GetTopology(submesh) != MeshTopology.Triangles)
                    continue;
                int[] indices = mesh.GetTriangles(submesh, true);
                for (int i = 0; i + 2 < indices.Length; i += 3)
                    triangles.Add(new TriangleKey(indices[i], indices[i + 1], indices[i + 2]));
            }
            return triangles;
        }

        static bool AllVerticesMatch(bool[] mask, TriangleKey triangle) =>
            mask[triangle.a] && mask[triangle.b] && mask[triangle.c];

        static void AssertBoneWeightsMatch(Mesh source, Mesh blue)
        {
            BoneWeight[] sourceWeights = source.boneWeights;
            BoneWeight[] blueWeights = blue.boneWeights;
            Assert.AreEqual(sourceWeights.Length, blueWeights.Length);
            for (int i = 0; i < sourceWeights.Length; i++)
            {
                Assert.AreEqual(sourceWeights[i].boneIndex0, blueWeights[i].boneIndex0, "boneIndex0 at vertex " + i);
                Assert.AreEqual(sourceWeights[i].boneIndex1, blueWeights[i].boneIndex1, "boneIndex1 at vertex " + i);
                Assert.AreEqual(sourceWeights[i].boneIndex2, blueWeights[i].boneIndex2, "boneIndex2 at vertex " + i);
                Assert.AreEqual(sourceWeights[i].boneIndex3, blueWeights[i].boneIndex3, "boneIndex3 at vertex " + i);
                Assert.AreEqual(sourceWeights[i].weight0, blueWeights[i].weight0, 1e-6f, "weight0 at vertex " + i);
                Assert.AreEqual(sourceWeights[i].weight1, blueWeights[i].weight1, 1e-6f, "weight1 at vertex " + i);
                Assert.AreEqual(sourceWeights[i].weight2, blueWeights[i].weight2, 1e-6f, "weight2 at vertex " + i);
                Assert.AreEqual(sourceWeights[i].weight3, blueWeights[i].weight3, 1e-6f, "weight3 at vertex " + i);
            }
        }

        static void AssertBindPosesMatch(Matrix4x4[] source, Matrix4x4[] blue)
        {
            Assert.AreEqual(source.Length, blue.Length);
            for (int i = 0; i < source.Length; i++)
                for (int column = 0; column < 4; column++)
                    Assert.Less((source[i].GetColumn(column) - blue[i].GetColumn(column)).magnitude, 1e-6f,
                        "bindpose " + i + " column " + column);
        }

        static string HashFile(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream));
        }

        sealed class MeshSnapshot
        {
            readonly Vector3[] vertices;
            readonly Matrix4x4[] bindposes;
            readonly BoneWeight[] weights;
            readonly int[][] triangles;

            public MeshSnapshot(Mesh mesh)
            {
                vertices = mesh.vertices;
                bindposes = mesh.bindposes;
                weights = mesh.boneWeights;
                triangles = new int[mesh.subMeshCount][];
                for (int i = 0; i < mesh.subMeshCount; i++)
                    triangles[i] = mesh.GetTopology(i) == MeshTopology.Triangles
                        ? mesh.GetTriangles(i, true)
                        : Array.Empty<int>();
            }

            public void AssertMatches(Mesh mesh, string message)
            {
                CollectionAssert.AreEqual(vertices, mesh.vertices, message + " vertices");
                CollectionAssert.AreEqual(bindposes, mesh.bindposes, message + " bindposes");
                Assert.AreEqual(weights.Length, mesh.boneWeights.Length, message + " weight count");
                Assert.AreEqual(triangles.Length, mesh.subMeshCount, message + " submesh count");
                for (int i = 0; i < triangles.Length; i++)
                    CollectionAssert.AreEqual(triangles[i], mesh.GetTopology(i) == MeshTopology.Triangles
                        ? mesh.GetTriangles(i, true)
                        : Array.Empty<int>(), message + " triangle indices at submesh " + i);
            }
        }

        struct TriangleKey : IEquatable<TriangleKey>
        {
            public readonly int a, b, c;

            public TriangleKey(int i0, int i1, int i2)
            {
                if (i0 <= i1 && i0 <= i2) { a = i0; b = Math.Min(i1, i2); c = Math.Max(i1, i2); }
                else if (i1 <= i0 && i1 <= i2) { a = i1; b = Math.Min(i0, i2); c = Math.Max(i0, i2); }
                else { a = i2; b = Math.Min(i0, i1); c = Math.Max(i0, i1); }
            }

            public bool Equals(TriangleKey other) => a == other.a && b == other.b && c == other.c;
            public override bool Equals(object obj) => obj is TriangleKey other && Equals(other);
            public override int GetHashCode() => unchecked(((a * 397) ^ b) * 397 ^ c);
        }
    }
}
#endif
