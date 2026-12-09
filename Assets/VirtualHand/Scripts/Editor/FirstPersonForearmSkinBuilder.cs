using System;
using System.Collections.Generic;
using System.Linq;
using Neuralife.VirtualHand.Body;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>Derives the hand-only rigs' forearm skin from the released lab rig.</summary>
    public static class FirstPersonForearmSkinBuilder
    {
        const string LabFolder = "Assets/VirtualHand/Experiments/UpperLimbCore/";
        const string SkinFolder = "Assets/VirtualHand/Models/ElenaFF/Generated/BareForearms/";
        const string PalmBoneName = "hand.R_02";
        const string ForearmObjectName = "Bare forearm skin";

        [MenuItem("Neuralife/VirtualHand/Build First Person Forearm Meshes")]
        public static void BuildMeshes()
        {
            var rig = AssetDatabase.LoadAssetAtPath<GameObject>(LabFolder + "UpperLimbBareArmLabRig.prefab");
            if (!rig || !rig.TryGetComponent(out FullBodyPoseController body))
                throw new InvalidOperationException("The released bare-arm rig is missing.");

            BuildSide(rig, body.leftWrist, true);
            BuildSide(rig, body.rightWrist, false);
            AssetDatabase.SaveAssets();
        }

        public static void Attach(HandRigDriver hand, bool left)
        {
            var palm = hand.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath(left));
            var palmMesh = AssetDatabase.LoadAssetAtPath<Mesh>(SkinFolder + "ElenaPalms.asset");
            var skin = AssetDatabase.LoadAssetAtPath<Material>(LabFolder + "UpperLimbReviewSkin.mat");
            if (!palm || !palm.sharedMesh || !mesh || !palmMesh || !skin ||
                palm.bones.Length != mesh.bindposes.Length ||
                !palm.sharedMesh.bindposes.SequenceEqual(palmMesh.bindposes) ||
                !mesh.bindposes.SequenceEqual(palmMesh.bindposes))
                throw new InvalidOperationException("No compatible Elena forearm and palm assets for " + hand.name);

            palm.sharedMesh = palmMesh;
            palm.sharedMaterial = skin;

            Transform existing = palm.transform.Find(ForearmObjectName);
            var forearm = existing ? existing.GetComponent<SkinnedMeshRenderer>() : null;
            if (!forearm)
            {
                var surface = new GameObject(ForearmObjectName);
                // Keep tracking visibility and native palm lookup on the existing hand hierarchy.
                surface.transform.SetParent(palm.transform, false);
                forearm = surface.AddComponent<SkinnedMeshRenderer>();
            }
            forearm.sharedMesh = mesh;
            forearm.sharedMaterial = skin;
            forearm.bones = palm.bones;
            forearm.rootBone = palm.rootBone;
            forearm.quality = SkinQuality.Bone4;
            forearm.updateWhenOffscreen = true;
            forearm.localBounds = mesh.bounds;
        }

        static string MeshPath(bool left) => SkinFolder + (left ? "FirstPersonForearm_L.asset" : "FirstPersonForearm_R.asset");

        static void BuildSide(GameObject rig, Transform wrist, bool left)
        {
            var graft = rig.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Single(renderer => renderer.name == (left ? "Bare forearm skin L" : "Bare forearm skin R"));
            var hand = wrist.GetComponentInChildren<HandRigDriver>(true);
            var palm = hand.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var mesh = BuildForearm(graft, palm);
            string path = MeshPath(left);
            mesh.name = System.IO.Path.GetFileNameWithoutExtension(path);
            var previous = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (previous)
            {
                EditorUtility.CopySerialized(mesh, previous);
                UnityEngine.Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(previous);
            }
            else
                AssetDatabase.CreateAsset(mesh, path);
        }

        static Mesh BuildForearm(SkinnedMeshRenderer graft, SkinnedMeshRenderer palm)
        {
            var source = graft.sharedMesh;
            var palmBones = palm.bones;
            int palmIndex = Array.FindIndex(palmBones, bone => bone && bone.name == PalmBoneName);
            int graftPalmIndex = palmIndex < 0 ? -1 : Array.IndexOf(graft.bones, palmBones[palmIndex]);
            if (graftPalmIndex <= 0)
                throw new InvalidOperationException("The released wrist and palm are missing their shared bone.");

            // These rigs receive wrist and finger poses. Use the palm's bind space for
            // the forearm while retaining the original finger influences at the seam.
            var bindPoses = palm.sharedMesh.bindposes;
            var toPalm = bindPoses[palmIndex].inverse * source.bindposes[graftPalmIndex];
            var normalToPalm = toPalm.inverse.transpose;
            int[] boneMap = graft.bones.Select(bone => Array.IndexOf(palmBones, bone)).ToArray();
            boneMap[0] = palmIndex;
            if (boneMap.Any(index => index < 0))
                throw new InvalidOperationException("A released wrist joint is absent from the native hand.");

            Vector3[] points = source.vertices;
            Vector3[] sourceNormals = source.normals;
            Color[] sourceColors = source.colors;
            Vector2[] sourceUv = source.uv;
            Vector2[] sourceUv2 = source.uv2;
            Vector2[] tags = source.uv3;
            BoneWeight[] sourceWeights = source.boneWeights;
            var vertices = new List<Vector3>(points.Length);
            var normals = new List<Vector3>(points.Length);
            var colors = new List<Color>(points.Length);
            var uv = new List<Vector2>(points.Length);
            var uv2 = new List<Vector2>(points.Length);
            var seams = new List<Vector2>(points.Length);
            var weights = new List<BoneWeight>(points.Length);
            var triangles = new List<int>(source.triangles);

            int AddVertex(Vector3 point, Vector3 normal, int paintIndex, BoneWeight weight, Vector2 seam)
            {
                int index = vertices.Count;
                vertices.Add(toPalm.MultiplyPoint3x4(point));
                normals.Add(normalToPalm.MultiplyVector(normal).normalized);
                colors.Add(sourceColors[paintIndex]);
                uv.Add(sourceUv[paintIndex]);
                uv2.Add(sourceUv2[paintIndex]);
                seams.Add(seam);
                weights.Add(weight);
                return index;
            }

            for (int i = 0; i < points.Length; i++)
                AddVertex(points[i], sourceNormals[i], i, Remap(sourceWeights[i], boneMap), tags[i]);

            int[] rim = ProximalRim(source.triangles, tags);
            Vector3 center = Center(rim.Select(index => points[index]));
            Vector3 palmCenter = Center(points.Where((_, index) => tags[index] == Vector2.up));
            Vector3 axis = (center - palmCenter).normalized;
            var rigid = new BoneWeight { boneIndex0 = palmIndex, weight0 = 1f };
            int[] previous = rim;

            void Extend(float distance, float radiusScale, float rounding)
            {
                var next = new int[rim.Length];
                for (int i = 0; i < rim.Length; i++)
                {
                    Vector3 offset = points[rim[i]] - center;
                    Vector3 point = center + axis * distance + offset * radiusScale;
                    Vector3 radial = Vector3.ProjectOnPlane(offset, axis).normalized;
                    Vector3 normal = Vector3.Slerp(radial, axis, rounding);
                    next[i] = AddVertex(point, normal, rim[i], rigid, Vector2.zero);
                }
                for (int i = 0; i < rim.Length; i++)
                {
                    int j = (i + 1) % rim.Length;
                    triangles.Add(previous[j]); triangles.Add(previous[i]); triangles.Add(next[i]);
                    triangles.Add(previous[j]); triangles.Add(next[i]); triangles.Add(next[j]);
                }
                previous = next;
            }

            // Continue the proximal rim in metres and round off the end of the forearm.
            Extend(.028f, 1.16f, 0f);
            Extend(.065f, 1.30f, .12f);
            Extend(.080f, 1.20f, .46f);
            Extend(.087f, .62f, .78f);
            int cap = AddVertex(center + axis * .09f, axis, rim[0], rigid, Vector2.zero);
            for (int i = 0; i < rim.Length; i++)
            {
                triangles.Add(previous[(i + 1) % rim.Length]);
                triangles.Add(previous[i]);
                triangles.Add(cap);
            }
            if (toPalm.determinant < 0f)
                for (int i = 0; i < triangles.Count; i += 3)
                    (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);

            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uv);
            mesh.SetUVs(1, uv2);
            mesh.SetUVs(2, seams);
            mesh.SetTriangles(triangles, 0);
            mesh.bindposes = bindPoses;
            mesh.boneWeights = weights.ToArray();
            return mesh;
        }

        static BoneWeight Remap(BoneWeight weight, int[] map) => new BoneWeight
        {
            boneIndex0 = map[weight.boneIndex0], weight0 = weight.weight0,
            boneIndex1 = map[weight.boneIndex1], weight1 = weight.weight1,
            boneIndex2 = map[weight.boneIndex2], weight2 = weight.weight2,
            boneIndex3 = map[weight.boneIndex3], weight3 = weight.weight3
        };

        static Vector3 Center(IEnumerable<Vector3> points)
        {
            Vector3 sum = Vector3.zero;
            int count = 0;
            foreach (Vector3 point in points) { sum += point; count++; }
            if (count < 3) throw new InvalidOperationException("The released skin is missing a wrist seam.");
            return sum / count;
        }

        static int[] ProximalRim(int[] triangles, Vector2[] tags)
        {
            // Each outer edge occurs once. Inner edges occur twice with opposite winding.
            var edges = new HashSet<(int from, int to)>();
            void Visit(int from, int to)
            {
                if (tags[from] == Vector2.right && tags[to] == Vector2.right && !edges.Remove((to, from)))
                    edges.Add((from, to));
            }
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Visit(triangles[i], triangles[i + 1]);
                Visit(triangles[i + 1], triangles[i + 2]);
                Visit(triangles[i + 2], triangles[i]);
            }

            var successors = edges.ToDictionary(edge => edge.from, edge => edge.to);
            if (successors.Count < 3) throw new InvalidOperationException("The forearm's proximal rim is missing.");
            var rim = new int[successors.Count];
            int start = successors.Keys.Min(), vertex = start;
            for (int i = 0; i < rim.Length; i++)
            {
                rim[i] = vertex;
                if (!successors.TryGetValue(vertex, out vertex) || (vertex == start && i != rim.Length - 1))
                    throw new InvalidOperationException("The forearm's proximal rim is not a single loop.");
            }
            if (vertex != start) throw new InvalidOperationException("The forearm's proximal rim is not closed.");
            return rim;
        }
    }
}
