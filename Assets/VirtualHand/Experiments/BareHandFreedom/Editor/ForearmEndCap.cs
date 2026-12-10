using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    internal static class ForearmEndCap
    {
        internal static void Attach(SkinnedMeshRenderer forearm, Transform elbow, bool left)
        {
            Mesh source = forearm.sharedMesh;
            Vector3[] points = source.vertices;
            Vector2[] tags = source.uv3;
            var rim = ReadProximalRim(source.triangles, tags);
            var weights = source.boneWeights;
            if (!rim.All(index => weights[index].boneIndex0 == 0 && weights[index].weight0 > 0.9999f))
                throw new InvalidOperationException("The released forearm end is not rigid on its elbow bone.");

            var toElbow = source.bindposes[0];
            var vertices = rim.Select(index => toElbow.MultiplyPoint3x4(points[index])).ToList();
            Vector3 center = vertices.Aggregate(Vector3.zero, (sum, point) => sum + point) / rim.Length;
            Vector3 palm = tags.Select((tag, index) => (tag, index)).Where(item => item.tag == Vector2.up)
                .Select(item => toElbow.MultiplyPoint3x4(points[item.index]))
                .Aggregate(Vector3.zero, (sum, point) => sum + point);
            int palmSamples = tags.Count(tag => tag == Vector2.up);
            if (palmSamples == 0)
                throw new InvalidOperationException("The released forearm has no palm rim.");
            Vector3 outward = elbow.TransformVector(center - palm / palmSamples).normalized;
            vertices.Add(center + elbow.InverseTransformVector(outward * 0.004f));

            var triangles = new int[rim.Length * 3];
            for (int i = 0; i < rim.Length; i++)
            {
                triangles[3 * i] = (i + 1) % rim.Length;
                triangles[3 * i + 1] = i;
                triangles[3 * i + 2] = rim.Length;
            }
            if (toElbow.determinant < 0f)
                for (int i = 0; i < triangles.Length; i += 3)
                    (triangles[i], triangles[i + 1]) = (triangles[i + 1], triangles[i]);

            string name = left ? "ReleasedForearmEnd_L" : "ReleasedForearmEnd_R";
            string path = $"Assets/VirtualHand/Experiments/BareHandFreedom/{name}.asset";
            var cap = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool create = !cap;
            if (create) cap = new Mesh { name = name };
            cap.Clear();
            cap.SetVertices(vertices);
            cap.SetUVs(0, CopyRim(source.uv, rim));
            cap.SetUVs(1, CopyRim(source.uv2, rim));
            cap.SetColors(CopyRim(source.colors, rim));
            cap.SetTriangles(triangles, 0);
            cap.RecalculateNormals();
            if (create) AssetDatabase.CreateAsset(cap, path);
            else EditorUtility.SetDirty(cap);

            var end = new GameObject("Forearm end cap", typeof(MeshFilter), typeof(MeshRenderer));
            end.transform.SetParent(elbow, false);
            end.GetComponent<MeshFilter>().sharedMesh = cap;
            end.GetComponent<MeshRenderer>().sharedMaterial = forearm.sharedMaterial;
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

        static List<T> CopyRim<T>(T[] source, int[] rim)
        {
            var values = rim.Select(index => source[index]).ToList();
            values.Add(values[0]);
            return values;
        }
    }
}
