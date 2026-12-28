using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    internal static class AttachedForearmSkin
    {
        internal static void Attach(SkinnedMeshRenderer graft, SkinnedMeshRenderer palm, bool left)
        {
            Mesh source = graft.sharedMesh;
            Mesh palmMesh = palm.sharedMesh;
            Transform[] palmBones = palm.bones;
            Transform[] graftBones = graft.bones;
            int palmIndex = Array.FindIndex(palmBones, bone => bone.name == "hand.R_02");
            int graftPalmIndex = palmIndex < 0 ? -1 : Array.IndexOf(graftBones, palmBones[palmIndex]);
            if (graftPalmIndex <= 0)
                throw new InvalidOperationException("The released forearm and hand do not share a palm bone.");

            // Retain the authored surface in the hand renderer's bind space.
            Matrix4x4 toPalm = palmMesh.bindposes[palmIndex].inverse * source.bindposes[graftPalmIndex];
            Matrix4x4 normalToPalm = toPalm.inverse.transpose;
            int[] boneMap = graftBones.Select(bone => Array.IndexOf(palmBones, bone)).ToArray();
            boneMap[0] = palmIndex;
            if (boneMap.Any(index => index < 0))
                throw new InvalidOperationException("A released wrist influence is missing from the hand rig.");

            var vertices = source.vertices.Select(point => toPalm.MultiplyPoint3x4(point)).ToList();
            var normals = source.normals.Select(normal => normalToPalm.MultiplyVector(normal).normalized).ToList();
            var colors = source.colors.ToList();
            var uv = source.uv.ToList();
            var uv2 = source.uv2.ToList();
            Vector2[] tags = source.uv3;
            var weights = source.boneWeights.Select(weight => Remap(weight, boneMap)).ToList();
            var palmPoints = palmMesh.vertices;
            var palmNormals = palmMesh.normals;
            var palmColors = palmMesh.colors;
            var palmUv = palmMesh.uv;
            var palmUv2 = palmMesh.uv2;
            var palmWeights = palmMesh.boneWeights;
            int[] palmIndices = palmMesh.triangles.Distinct().ToArray();
            int[] seam = Enumerable.Range(0, tags.Length).Where(index => tags[index] == Vector2.up).ToArray();
            if (seam.Length == 0)
                throw new InvalidOperationException("The released forearm has no palm rim.");
            foreach (int index in seam)
            {
                int match = FindNearest(palmPoints, palmIndices, vertices[index]);
                if (palm.transform.TransformVector(vertices[index] - palmPoints[match]).magnitude > 0.006f)
                    throw new InvalidOperationException("The released wrist rim does not match the hand in bind space.");
                // Both copies of the edge receive the exact same skinning and surface data.
                vertices[index] = palmPoints[match];
                normals[index] = palmNormals[match];
                weights[index] = palmWeights[match];
                colors[index] = palmColors[match];
                uv[index] = palmUv[match];
                uv2[index] = palmUv2[match];
            }

            var rim = ReadProximalRim(source.triangles, tags);
            var triangles = source.triangles.ToList();
            Vector3 center = rim.Aggregate(Vector3.zero, (sum, index) => sum + vertices[index]) / rim.Length;
            Vector3 palmCenter = seam.Aggregate(Vector3.zero, (sum, index) => sum + vertices[index]) / seam.Length;
            Vector3 outward = (center - palmCenter).normalized;
            var directionWorld = palm.transform.TransformVector(outward).normalized;
            int tip = vertices.Count;
            vertices.Add(center + palm.transform.InverseTransformVector(directionWorld * 0.004f));
            normals.Add(outward);
            colors.Add(colors[rim[0]]);
            uv.Add(uv[rim[0]]);
            uv2.Add(uv2[rim[0]]);
            weights.Add(new BoneWeight { boneIndex0 = palmIndex, weight0 = 1f });
            var markers = tags.ToList();
            markers.Add(Vector2.zero);
            for (int i = 0; i < rim.Length; i++)
            {
                triangles.Add(rim[(i + 1) % rim.Length]);
                triangles.Add(rim[i]);
                triangles.Add(tip);
            }
            if (toPalm.determinant < 0f)
                for (int i = 0; i < triangles.Count; i += 3)
                    (triangles[i], triangles[i + 1]) = (triangles[i + 1], triangles[i]);

            string name = left ? "AttachedForearm_L" : "AttachedForearm_R";
            string path = $"Assets/VirtualHand/Experiments/BareHandFreedom/{name}.asset";
            var skin = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool create = !skin;
            if (create) skin = new Mesh { name = name };
            skin.Clear();
            skin.SetVertices(vertices);
            skin.SetNormals(normals);
            skin.SetColors(colors);
            skin.SetUVs(0, uv);
            skin.SetUVs(1, uv2);
            skin.SetUVs(2, markers);
            skin.SetTriangles(triangles, 0);
            skin.bindposes = palmMesh.bindposes;
            skin.boneWeights = weights.ToArray();
            if (create) AssetDatabase.CreateAsset(skin, path);
            else EditorUtility.SetDirty(skin);

            var surface = new GameObject(graft.name).AddComponent<SkinnedMeshRenderer>();
            surface.transform.SetParent(palm.transform, false);
            surface.sharedMesh = skin;
            surface.sharedMaterial = palm.sharedMaterial;
            surface.bones = palmBones;
            surface.rootBone = palm.rootBone;
            surface.updateWhenOffscreen = true;
            surface.quality = palm.quality;
            surface.localBounds = skin.bounds;
        }

        static int[] ReadProximalRim(int[] triangles, Vector2[] tags)
        {
            var edges = new HashSet<(int from, int to)>();
            void Visit(int a, int b)
            {
                if (tags[a] == Vector2.right && tags[b] == Vector2.right && !edges.Remove((b, a)))
                    edges.Add((a, b));
            }
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Visit(triangles[i], triangles[i + 1]);
                Visit(triangles[i + 1], triangles[i + 2]);
                Visit(triangles[i + 2], triangles[i]);
            }

            var next = edges.ToDictionary(edge => edge.from, edge => edge.to);
            if (next.Count < 3)
                throw new InvalidOperationException("The released forearm has no proximal rim.");
            int start = next.Keys.Min();
            var rim = new int[next.Count];
            int vertex = start;
            for (int i = 0; i < rim.Length; i++)
            {
                rim[i] = vertex;
                if (!next.TryGetValue(vertex, out vertex) || (vertex == start && i != rim.Length - 1))
                    throw new InvalidOperationException("The released forearm rim is not one closed loop.");
            }
            return rim;
        }

        static int FindNearest(Vector3[] points, int[] indices, Vector3 target)
        {
            int match = -1;
            float best = float.PositiveInfinity;
            foreach (int index in indices)
            {
                float distance = (points[index] - target).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                match = index;
            }
            if (match < 0) throw new InvalidOperationException("The released palm has no active triangles.");
            return match;
        }

        static BoneWeight Remap(BoneWeight weight, int[] map) => new BoneWeight
        {
            boneIndex0 = map[weight.boneIndex0], weight0 = weight.weight0,
            boneIndex1 = map[weight.boneIndex1], weight1 = weight.weight1,
            boneIndex2 = map[weight.boneIndex2], weight2 = weight.weight2,
            boneIndex3 = map[weight.boneIndex3], weight3 = weight.weight3
        };
    }
}
