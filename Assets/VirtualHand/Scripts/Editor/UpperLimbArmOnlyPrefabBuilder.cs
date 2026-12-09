using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    public static class UpperLimbArmOnlyPrefabBuilder
    {
        const string SourcePrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string OutputPrefabPath = "Assets/StreetCrossing/Resources/UpperLimbArmOnly.prefab";
        const string OutputMeshPath = "Assets/VirtualHand/Models/FullBody/Generated/Human_Body_UpperLimbArmOnly.asset";
        const float MinimumAverageArmWeight = 0.12f;

        public static void BuildGame03ArmOnlyPrefab()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(OutputPrefabPath) ||
                AssetDatabase.LoadAssetAtPath<Mesh>(OutputMeshPath))
                throw new InvalidOperationException("Arm-only output already exists; inspect it before rebuilding.");

            GameObject sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
            if (!sourcePrefab)
                throw new InvalidOperationException("Saved Game03 rig prefab was not found.");

            string outputDirectory = Path.GetDirectoryName(OutputMeshPath);
            if (!Directory.Exists(outputDirectory))
                Directory.CreateDirectory(outputDirectory);

            GameObject contents = PrefabUtility.LoadPrefabContents(SourcePrefabPath);
            try
            {
                Transform bodyTransform = contents.transform.Find("BodyRoot/Visuals/Body");
                SkinnedMeshRenderer bodyRenderer = bodyTransform
                    ? bodyTransform.GetComponent<SkinnedMeshRenderer>() : null;
                if (!bodyRenderer || !bodyRenderer.sharedMesh)
                    throw new InvalidOperationException("The saved rig's skinned body mesh was not found.");

                Mesh sourceMesh = bodyRenderer.sharedMesh;
                Mesh armMesh = CreateArmOnlyMesh(sourceMesh, bodyRenderer.bones,
                    out int removedTriangleCount, out int keptTriangleCount);
                armMesh.name = "Human_Body_UpperLimbArmOnly";
                AssetDatabase.CreateAsset(armMesh, OutputMeshPath);
                bodyRenderer.sharedMesh = armMesh;

                Renderer[] renderers = contents.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                    renderers[i].enabled = renderers[i] == bodyRenderer;

                Animator[] animators = contents.GetComponentsInChildren<Animator>(true);
                for (int i = 0; i < animators.Length; i++)
                    animators[i].enabled = false;

                LowerBodyPoseController[] lowerBodyControllers =
                    contents.GetComponentsInChildren<LowerBodyPoseController>(true);
                for (int i = 0; i < lowerBodyControllers.Length; i++)
                    lowerBodyControllers[i].enabled = false;

                WalkCycleDriver[] walkCycleDrivers =
                    contents.GetComponentsInChildren<WalkCycleDriver>(true);
                for (int i = 0; i < walkCycleDrivers.Length; i++)
                    walkCycleDrivers[i].enabled = false;

                bool saved = false;
                PrefabUtility.SaveAsPrefabAsset(contents, OutputPrefabPath, out saved);
                if (!saved)
                    throw new InvalidOperationException("Unity could not save the arm-only development prefab.");
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                Debug.LogFormat("Built Game03 arm-only development prefab. Removed {0} non-arm triangles and " +
                    "kept {1} shoulder-to-hand triangles. Non-arm renderers, Animators, lower-body pose, and " +
                    "gait components are disabled; the original body mesh and rig are unchanged.",
                    removedTriangleCount, keptTriangleCount);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        public static void CaptureGame03ArmOnlyPreview()
        {
            const int width = 1440;
            const int height = 900;
            const string outputPath = "evidence/GAME03-ARM-ONLY-R1/game03-arm-only-preview.png";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(OutputPrefabPath);
            if (!prefab)
                throw new InvalidOperationException("Build the arm-only development prefab first.");

            GameObject avatar = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            GameObject cameraObject = new GameObject("Game03ArmOnlyPreviewCamera");
            GameObject lightObject = new GameObject("Game03ArmOnlyPreviewLight");
            Camera camera = null;
            RenderTexture target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture previousTarget = RenderTexture.active;
            try
            {
                FullBodyPoseController body = avatar.GetComponentInChildren<FullBodyPoseController>(true);
                if (!body)
                    throw new InvalidOperationException("The arm-only prefab lost its existing bone writer.");

                var left = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 20f,
                    shoulderAbductionDeg = 36f,
                    elbowFlexionDeg = 30f,
                    wristFlexionDeg = 4f
                };
                var right = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 20f,
                    shoulderAbductionDeg = -36f,
                    elbowFlexionDeg = 30f,
                    wristFlexionDeg = 4f
                };
                if (!body.TryApplyUpperLimbJointAngles(SeatedHandSide.Left, left,
                        UpperLimbRomProfile.LabDefault, out _, out _) ||
                    !body.TryApplyUpperLimbJointAngles(SeatedHandSide.Right, right,
                        UpperLimbRomProfile.LabDefault, out _, out _))
                    throw new InvalidOperationException("The arm-only preview pose could not be applied.");

                Transform space = body.bodySpace ? body.bodySpace : body.transform;
                Vector3[] points =
                {
                    body.leftUpperArm.position, body.leftElbow.position, body.leftWrist.position,
                    body.rightUpperArm.position, body.rightElbow.position, body.rightWrist.position
                };
                Vector3 center = Vector3.zero;
                for (int i = 0; i < points.Length; i++) center += points[i];
                center /= points.Length;
                float halfWidth = 0f;
                float halfHeight = 0f;
                for (int i = 0; i < points.Length; i++)
                {
                    Vector3 offset = points[i] - center;
                    halfWidth = Mathf.Max(halfWidth, Mathf.Abs(Vector3.Dot(offset, space.right)));
                    halfHeight = Mathf.Max(halfHeight, Mathf.Abs(Vector3.Dot(offset, space.up)));
                }

                camera = cameraObject.AddComponent<Camera>();
                camera.orthographic = true;
                camera.aspect = (float)width / height;
                camera.orthographicSize = Mathf.Max(halfHeight * 1.3f, halfWidth * 1.3f / camera.aspect, 0.2f);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.94f, 0.96f, 0.98f, 1f);
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 8f;
                camera.targetTexture = target;
                camera.transform.position = center + space.forward * 3f;
                camera.transform.rotation = Quaternion.LookRotation(-space.forward, space.up);

                Light light = lightObject.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.15f;
                light.transform.rotation = Quaternion.LookRotation(-space.forward + space.up * 0.5f, space.up);

                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                string absoluteOutputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outputPath));
                Directory.CreateDirectory(Path.GetDirectoryName(absoluteOutputPath));
                File.WriteAllBytes(absoluteOutputPath, image.EncodeToPNG());
                Debug.LogFormat("Saved arm-only preview to {0}.", absoluteOutputPath);
            }
            finally
            {
                RenderTexture.active = previousTarget;
                if (camera) camera.targetTexture = null;
                target.Release();
                UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(lightObject);
                UnityEngine.Object.DestroyImmediate(avatar);
            }
        }

        static Mesh CreateArmOnlyMesh(
            Mesh source, Transform[] bones, out int removedTriangleCount, out int keptTriangleCount)
        {
            BoneWeight[] weights = source.boneWeights;
            if (weights.Length != source.vertexCount)
                throw new InvalidOperationException("The source body mesh has no readable skin weights.");

            var armBoneMask = new bool[bones.Length];
            int armBoneCount = 0;
            for (int i = 0; i < bones.Length; i++)
            {
                if (!bones[i] || !IsArmBone(bones[i].name))
                    continue;
                armBoneMask[i] = true;
                armBoneCount++;
            }
            if (armBoneCount == 0)
                throw new InvalidOperationException("The source rig has no shoulder-to-hand bones.");

            Mesh trimmed = UnityEngine.Object.Instantiate(source);
            var usedVertices = new bool[source.vertexCount];
            var vertices = source.vertices;
            removedTriangleCount = 0;
            keptTriangleCount = 0;
            bool hasBounds = false;
            Bounds visibleBounds = default;

            for (int submesh = 0; submesh < source.subMeshCount; submesh++)
            {
                int[] sourceTriangles = source.GetTriangles(submesh);
                var kept = new List<int>(sourceTriangles.Length);
                for (int i = 0; i + 2 < sourceTriangles.Length; i += 3)
                {
                    int a = sourceTriangles[i];
                    int b = sourceTriangles[i + 1];
                    int c = sourceTriangles[i + 2];
                    float averageArmWeight = (ArmWeight(weights[a], armBoneMask) +
                        ArmWeight(weights[b], armBoneMask) + ArmWeight(weights[c], armBoneMask)) / 3f;
                    if (averageArmWeight < MinimumAverageArmWeight)
                    {
                        removedTriangleCount++;
                        continue;
                    }

                    kept.Add(a);
                    kept.Add(b);
                    kept.Add(c);
                    keptTriangleCount++;
                    IncludeVertex(a, vertices, usedVertices, ref hasBounds, ref visibleBounds);
                    IncludeVertex(b, vertices, usedVertices, ref hasBounds, ref visibleBounds);
                    IncludeVertex(c, vertices, usedVertices, ref hasBounds, ref visibleBounds);
                }
                trimmed.SetTriangles(kept, submesh, false);
            }

            if (keptTriangleCount == 0 || !hasBounds)
                throw new InvalidOperationException("The arm-only filter removed all renderable geometry.");
            trimmed.bounds = visibleBounds;
            return trimmed;
        }

        static bool IsArmBone(string name)
        {
            return name.IndexOf("clavicle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("shoulder", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("upperarm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("lowerarm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("forearm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("wrist", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("finger", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("thumb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("index", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("middle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("pinky", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static float ArmWeight(BoneWeight weight, bool[] armBoneMask)
        {
            float total = 0f;
            if (IsArmBoneIndex(weight.boneIndex0, armBoneMask)) total += weight.weight0;
            if (IsArmBoneIndex(weight.boneIndex1, armBoneMask)) total += weight.weight1;
            if (IsArmBoneIndex(weight.boneIndex2, armBoneMask)) total += weight.weight2;
            if (IsArmBoneIndex(weight.boneIndex3, armBoneMask)) total += weight.weight3;
            return total;
        }

        static bool IsArmBoneIndex(int index, bool[] mask)
        {
            return index >= 0 && index < mask.Length && mask[index];
        }

        static void IncludeVertex(
            int index, Vector3[] vertices, bool[] used, ref bool hasBounds, ref Bounds bounds)
        {
            if (used[index]) return;
            used[index] = true;
            if (!hasBounds)
            {
                bounds = new Bounds(vertices[index], Vector3.zero);
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(vertices[index]);
            }
        }
    }
}
