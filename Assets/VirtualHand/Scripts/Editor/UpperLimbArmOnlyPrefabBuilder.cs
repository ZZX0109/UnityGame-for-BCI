using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>Builds an arm-only Game04 review fixture from the saved rig without editing production assets.</summary>
    public static class UpperLimbArmOnlyPrefabBuilder
    {
        const string SourcePrefabPath = "Assets/VirtualHand/Prefabs/FirstPersonFullBody.prefab";
        const string OutputPrefabPath = "Assets/VirtualHand/Experiments/UpperLimbCore/UpperLimbArmOnlyShoulderCut.prefab";
        const string OutputMeshPath = "Assets/VirtualHand/Models/FullBody/Generated/Human_Body_UpperLimbArmOnlyShoulderCut.asset";
        const float MinimumAverageArmWeight = 0.12f;
        const float MaximumArmSurfaceDistanceToUpperArmRatio = 0.52f;
        const float MaximumProximalOverlapRatio = 0.25f;
        const float MaximumShoulderCapRadiusRatio = 0.72f;

        public static void BuildAndCaptureGame04ArmOnlyPrefab()
        {
            BuildGame04ArmOnlyPrefab();
            CaptureGame04ArmOnlyPreview();
        }

        public static void BuildGame04ArmOnlyPrefab()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(OutputPrefabPath) ||
                AssetDatabase.LoadAssetAtPath<Mesh>(OutputMeshPath))
                throw new InvalidOperationException("Arm-only output already exists; inspect it before rebuilding.");

            GameObject sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
            if (!sourcePrefab)
                throw new InvalidOperationException("Saved Game04 FirstPersonFullBody prefab was not found.");

            Directory.CreateDirectory(Path.GetDirectoryName(OutputMeshPath));
            Directory.CreateDirectory(Path.GetDirectoryName(OutputPrefabPath));
            GameObject contents = PrefabUtility.LoadPrefabContents(SourcePrefabPath);
            try
            {
                Transform bodyTransform = contents.transform.Find("BodyRoot/Visuals/Body");
                SkinnedMeshRenderer bodyRenderer = bodyTransform
                    ? bodyTransform.GetComponent<SkinnedMeshRenderer>() : null;
                if (!bodyRenderer || !bodyRenderer.sharedMesh)
                    throw new InvalidOperationException("The saved Game04 skin mesh was not found.");

                Mesh sourceMesh = bodyRenderer.sharedMesh;
                Mesh armMesh = CreateArmOnlyMesh(bodyRenderer,
                    out int removedTriangleCount, out int keptTriangleCount);
                armMesh.name = "Human_Body_UpperLimbArmOnly";
                AssetDatabase.CreateAsset(armMesh, OutputMeshPath);
                bodyRenderer.sharedMesh = armMesh;

                Renderer[] renderers = contents.GetComponentsInChildren<Renderer>(true);
                int enabledRendererCount = 0;
                for (int i = 0; i < renderers.Length; i++)
                {
                    renderers[i].enabled = renderers[i] == bodyRenderer || IsElenaHandRenderer(renderers[i].transform);
                    if (renderers[i].enabled) enabledRendererCount++;
                }

                Animator[] animators = contents.GetComponentsInChildren<Animator>(true);
                for (int i = 0; i < animators.Length; i++) animators[i].enabled = false;
                DisableIfPresent(contents, "WalkCycleDriver");
                DisableIfPresent(contents, "LowerBodyPoseController");
                DisableIfPresent(contents, "FullBodyAppearanceController");
                DisableIfPresent(contents, "FirstPersonVisibility");
                DisableIfPresent(contents, "BilateralUpperLimbController");

                bool saved = false;
                PrefabUtility.SaveAsPrefabAsset(contents, OutputPrefabPath, out saved);
                if (!saved) throw new InvalidOperationException("Unity could not save the arm-only Game04 prefab.");
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                Debug.LogFormat("Built Game04 arm-only review fixture: retained {0} skin triangles and removed {1}; " +
                    "enabled renderers={2} (bare arm skin plus Elena hands); source mesh and production prefab are unchanged.",
                    keptTriangleCount, removedTriangleCount, enabledRendererCount);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        public static void CaptureGame04ArmOnlyPreview()
        {
            const int width = 1440;
            const int height = 900;
            const string outputPath = "evidence/ARM-ONLY-R3/game04-arm-only-shoulder-cut-preview.png";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(OutputPrefabPath);
            if (!prefab) throw new InvalidOperationException("Build the Game04 arm-only prefab first.");

            GameObject avatar = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            GameObject cameraObject = new GameObject("Game04ArmOnlyPreviewCamera");
            GameObject lightObject = new GameObject("Game04ArmOnlyPreviewLight");
            RenderTexture target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture previousTarget = RenderTexture.active;
            Camera camera = null;
            try
            {
                FullBodyPoseController body = avatar.GetComponentInChildren<FullBodyPoseController>(true);
                if (!body) throw new InvalidOperationException("Arm-only prefab lost its existing Game04 bone writer.");
                UpperLimbJointAngles left = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 20f, shoulderAbductionDeg = 36f,
                    elbowFlexionDeg = 30f, wristFlexionDeg = 4f
                };
                UpperLimbJointAngles right = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 20f, shoulderAbductionDeg = -36f,
                    elbowFlexionDeg = 30f, wristFlexionDeg = 4f
                };
                if (!body.TryApplyUpperLimbJointAngles(SeatedHandSide.Left, left,
                        UpperLimbRomProfile.LabDefault, out _, out _) ||
                    !body.TryApplyUpperLimbJointAngles(SeatedHandSide.Right, right,
                        UpperLimbRomProfile.LabDefault, out _, out _))
                    throw new InvalidOperationException("Could not apply the bilateral arm-only preview pose.");

                Transform space = body.bodySpace ? body.bodySpace : body.transform;
                Vector3[] points =
                {
                    body.leftUpperArm.parent.position, body.leftUpperArm.position, body.leftElbow.position, body.leftWrist.position,
                    body.rightUpperArm.parent.position, body.rightUpperArm.position, body.rightElbow.position, body.rightWrist.position
                };
                Vector3 center = Vector3.zero;
                for (int i = 0; i < points.Length; i++) center += points[i];
                center /= points.Length;
                float halfWidth = 0f, halfHeight = 0f;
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
                Debug.LogFormat("Saved bare arm-only Game04 preview to {0}.", absoluteOutputPath);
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

        static Mesh CreateArmOnlyMesh(SkinnedMeshRenderer sourceRenderer,
            out int removedTriangleCount, out int keptTriangleCount)
        {
            Mesh source = sourceRenderer.sharedMesh;
            Transform[] bones = sourceRenderer.bones;
            BoneWeight[] weights = source.boneWeights;
            if (weights.Length != source.vertexCount)
                throw new InvalidOperationException("The Game04 body mesh has no readable skin weights.");

            bool[] armBoneMask = new bool[bones.Length];
            bool[] leftArmBoneMask = new bool[bones.Length];
            bool[] rightArmBoneMask = new bool[bones.Length];
            int armBoneCount = 0;
            for (int i = 0; i < bones.Length; i++)
            {
                if (!bones[i] || !IsArmBone(bones[i].name)) continue;
                armBoneMask[i] = true;
                leftArmBoneMask[i] = IsLeftArmBone(bones[i].name);
                rightArmBoneMask[i] = IsRightArmBone(bones[i].name);
                armBoneCount++;
            }
            if (armBoneCount == 0) throw new InvalidOperationException("The Game04 rig has no shoulder-to-hand bones.");
            Matrix4x4[] bindPoses = source.bindposes;
            ArmSurfaceRegion leftRegion = BuildArmSurfaceRegion(bones, "l");
            ArmSurfaceRegion rightRegion = BuildArmSurfaceRegion(bones, "r");

            Mesh trimmed = UnityEngine.Object.Instantiate(source);
            Vector3[] vertices = source.vertices;
            bool hasBounds = false;
            Bounds bounds = default;
            removedTriangleCount = 0;
            keptTriangleCount = 0;
            for (int submesh = 0; submesh < source.subMeshCount; submesh++)
            {
                int[] triangles = source.GetTriangles(submesh);
                List<int> kept = new List<int>(triangles.Length);
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                    float averageArmWeight = (ArmWeight(weights[a], armBoneMask) +
                        ArmWeight(weights[b], armBoneMask) + ArmWeight(weights[c], armBoneMask)) / 3f;
                    float averageLeftArmWeight = (ArmWeight(weights[a], leftArmBoneMask) +
                        ArmWeight(weights[b], leftArmBoneMask) + ArmWeight(weights[c], leftArmBoneMask)) / 3f;
                    float averageRightArmWeight = (ArmWeight(weights[a], rightArmBoneMask) +
                        ArmWeight(weights[b], rightArmBoneMask) + ArmWeight(weights[c], rightArmBoneMask)) / 3f;
                    Vector3 triangleCenterWorld = (SkinnedVertexWorldPosition(vertices, weights, bindPoses, bones, a) +
                        SkinnedVertexWorldPosition(vertices, weights, bindPoses, bones, b) +
                        SkinnedVertexWorldPosition(vertices, weights, bindPoses, bones, c)) / 3f;
                    if (averageArmWeight < MinimumAverageArmWeight ||
                        !IsInsideArmSurfaceRegion(triangleCenterWorld,
                            averageLeftArmWeight >= averageRightArmWeight ? leftRegion : rightRegion))
                    {
                        removedTriangleCount++;
                        continue;
                    }
                    kept.Add(a); kept.Add(b); kept.Add(c);
                    keptTriangleCount++;
                    IncludeVertex(vertices[a], ref hasBounds, ref bounds);
                    IncludeVertex(vertices[b], ref hasBounds, ref bounds);
                    IncludeVertex(vertices[c], ref hasBounds, ref bounds);
                }
                trimmed.SetTriangles(kept, submesh, false);
            }
            if (keptTriangleCount == 0 || !hasBounds)
                throw new InvalidOperationException("The arm-only filter removed all Game04 skin triangles.");
            trimmed.bounds = bounds;
            return trimmed;
        }

        static ArmSurfaceRegion BuildArmSurfaceRegion(Transform[] bones, string side)
        {
            Transform upper = FindBone(bones, "upperarm_" + side);
            Transform elbow = FindBone(bones, "lowerarm_" + side);
            Transform wrist = FindBone(bones, "hand_" + side);
            Transform oppositeUpper = FindBone(bones, "upperarm_" + (side == "l" ? "r" : "l"));
            if (!upper || !elbow || !wrist || !oppositeUpper)
                throw new InvalidOperationException("The Game04 arm surface has an incomplete " + side + " arm chain.");
            Vector3 shoulderMidline = (upper.position + oppositeUpper.position) * 0.5f;
            Vector3 outward = (upper.position - shoulderMidline).normalized;
            float upperArmLength = Vector3.Distance(upper.position, elbow.position);
            if (outward.sqrMagnitude < 0.5f || upperArmLength <= 1e-6f)
                throw new InvalidOperationException("The Game04 " + side + " shoulder frame is invalid.");
            return new ArmSurfaceRegion
            {
                shoulder = upper.position,
                outwardAxis = outward,
                upperArmLength = upperArmLength,
                segments = new List<BoneSegment>
                {
                    new BoneSegment { start = upper.position, end = elbow.position },
                    new BoneSegment { start = elbow.position, end = wrist.position }
                }
            };
        }

        static bool IsInsideArmSurfaceRegion(Vector3 point, ArmSurfaceRegion region)
        {
            float lateralDistance = Vector3.Dot(point - region.shoulder, region.outwardAxis);
            if (lateralDistance < -region.upperArmLength * MaximumProximalOverlapRatio) return false;
            if (DistanceToArmSegments(point, region.segments) <=
                region.upperArmLength * MaximumArmSurfaceDistanceToUpperArmRatio) return true;
            return Vector3.Distance(point, region.shoulder) <=
                region.upperArmLength * MaximumShoulderCapRadiusRatio;
        }

        static Vector3 SkinnedVertexWorldPosition(
            Vector3[] vertices, BoneWeight[] weights, Matrix4x4[] bindPoses,
            Transform[] bones, int vertexIndex)
        {
            BoneWeight weight = weights[vertexIndex];
            Vector3 source = vertices[vertexIndex];
            Vector3 result = Vector3.zero;
            float totalWeight = 0f;
            AddSkinnedInfluence(weight.boneIndex0, weight.weight0, source, bindPoses, bones, ref result, ref totalWeight);
            AddSkinnedInfluence(weight.boneIndex1, weight.weight1, source, bindPoses, bones, ref result, ref totalWeight);
            AddSkinnedInfluence(weight.boneIndex2, weight.weight2, source, bindPoses, bones, ref result, ref totalWeight);
            AddSkinnedInfluence(weight.boneIndex3, weight.weight3, source, bindPoses, bones, ref result, ref totalWeight);
            if (totalWeight <= 1e-6f)
                throw new InvalidOperationException("Game04 arm mesh contains an unweighted vertex.");
            return result / totalWeight;
        }

        static void AddSkinnedInfluence(int boneIndex, float weight, Vector3 vertex,
            Matrix4x4[] bindPoses, Transform[] bones, ref Vector3 result, ref float totalWeight)
        {
            if (weight <= 0f) return;
            if (boneIndex < 0 || boneIndex >= bones.Length || boneIndex >= bindPoses.Length || !bones[boneIndex])
                throw new InvalidOperationException("Game04 arm mesh contains an invalid bone influence.");
            Matrix4x4 skinMatrix = bones[boneIndex].localToWorldMatrix * bindPoses[boneIndex];
            result += skinMatrix.MultiplyPoint3x4(vertex) * weight;
            totalWeight += weight;
        }

        static Transform FindBone(Transform[] bones, string name)
        {
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] && bones[i].name == name) return bones[i];
            return null;
        }

        static float DistanceToArmSegments(Vector3 point, List<BoneSegment> segments)
        {
            float minDistance = float.PositiveInfinity;
            for (int i = 0; i < segments.Count; i++)
            {
                Vector3 delta = segments[i].end - segments[i].start;
                float t = delta.sqrMagnitude > 1e-8f
                    ? Mathf.Clamp01(Vector3.Dot(point - segments[i].start, delta) / delta.sqrMagnitude)
                    : 0f;
                minDistance = Mathf.Min(minDistance,
                    Vector3.Distance(point, segments[i].start + delta * t));
            }
            return minDistance;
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

        static bool IsLeftArmBone(string name) =>
            IsArmBone(name) && name.EndsWith("_l", StringComparison.OrdinalIgnoreCase);

        static bool IsRightArmBone(string name) =>
            IsArmBone(name) && name.EndsWith("_r", StringComparison.OrdinalIgnoreCase);

        static float ArmWeight(BoneWeight weight, bool[] mask)
        {
            float total = 0f;
            if (weight.boneIndex0 >= 0 && weight.boneIndex0 < mask.Length && mask[weight.boneIndex0]) total += weight.weight0;
            if (weight.boneIndex1 >= 0 && weight.boneIndex1 < mask.Length && mask[weight.boneIndex1]) total += weight.weight1;
            if (weight.boneIndex2 >= 0 && weight.boneIndex2 < mask.Length && mask[weight.boneIndex2]) total += weight.weight2;
            if (weight.boneIndex3 >= 0 && weight.boneIndex3 < mask.Length && mask[weight.boneIndex3]) total += weight.weight3;
            return total;
        }

        static void IncludeVertex(Vector3 vertex, ref bool hasBounds, ref Bounds bounds)
        {
            if (!hasBounds)
            {
                bounds = new Bounds(vertex, Vector3.zero);
                hasBounds = true;
            }
            else bounds.Encapsulate(vertex);
        }

        static bool IsElenaHandRenderer(Transform rendererTransform)
        {
            for (Transform current = rendererTransform; current != null; current = current.parent)
                if (current.name == "ElenaHand_L" || current.name == "ElenaHand_R") return true;
            return false;
        }

        static void DisableIfPresent(GameObject root, string typeName)
        {
            MonoBehaviour[] behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
                if (behaviours[i] && behaviours[i].GetType().Name == typeName)
                    behaviours[i].enabled = false;
        }

        struct BoneSegment
        {
            public Vector3 start;
            public Vector3 end;
        }

        struct ArmSurfaceRegion
        {
            public Vector3 shoulder;
            public Vector3 outwardAxis;
            public float upperArmLength;
            public List<BoneSegment> segments;
        }
    }
}
