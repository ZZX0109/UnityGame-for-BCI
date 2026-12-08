using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>Clips a saved skin mesh in its assembled rest pose while retaining the input bone layout.</summary>
    sealed class SkinMeshSlice
    {
        public readonly struct Edge
        {
            public readonly int A, B;
            public Edge(int a, int b) { A = a; B = b; }
        }

        readonly struct Interpolation
        {
            public readonly int A, B;
            public readonly float T;
            public Interpolation(int a, int b, float t) { A = a; B = b; T = t; }
        }

        readonly Mesh source;
        readonly List<Vector3> originalPoints;
        readonly BoneWeight[] originalWeights;
        readonly List<Interpolation> intersections = new List<Interpolation>();
        readonly List<int>[] triangles;
        public readonly List<Vector3> WorldPoints;
        public readonly List<Vector3> WorldNormals;
        public readonly List<Vector2> SkinUv;

        public SkinMeshSlice(SkinnedMeshRenderer renderer, Mesh mesh)
        {
            source = mesh;
            if (mesh.blendShapeCount != 0 || mesh.normals.Length != mesh.vertexCount ||
                mesh.boneWeights.Length != mesh.vertexCount || mesh.uv.Length != mesh.vertexCount)
                throw new InvalidOperationException("Unexpected channels on source skin " + mesh.name);

            originalPoints = new List<Vector3>(mesh.vertices);
            originalWeights = mesh.boneWeights;
            SkinUv = new List<Vector2>(mesh.uv);
            triangles = Enumerable.Range(0, mesh.subMeshCount)
                .Select(slot => new List<int>(mesh.GetTriangles(slot))).ToArray();
            var baked = new Mesh();
            try
            {
                renderer.sharedMesh = mesh;
                renderer.BakeMesh(baked, true);
                var normalToWorld = renderer.worldToLocalMatrix.transpose;
                WorldPoints = baked.vertices.Select(renderer.transform.TransformPoint).ToList();
                WorldNormals = baked.normals.Select(n => normalToWorld.MultiplyVector(n).normalized).ToList();
            }
            finally { UnityEngine.Object.DestroyImmediate(baked); }
        }

        public List<Edge> Section(Plane plane) => Trace(plane, false, false, null);

        public List<Edge> CutBoundary(int originalVertexCount)
        {
            var edges = new List<Edge>();
            foreach (var slot in triangles)
                for (int i = 0; i < slot.Count; i += 3)
                    for (int k = 0; k < 3; k++)
                    {
                        int a = slot[i+k], b = slot[i+(k+1)%3];
                        if (a >= originalVertexCount && b >= originalVertexCount) edges.Add(new Edge(a,b));
                    }
            return edges;
        }

        public Vector3 BindVertex(int index)
        {
            if (index < originalPoints.Count) return originalPoints[index];
            var split = intersections[index - originalPoints.Count];
            return Vector3.Lerp(BindVertex(split.A), BindVertex(split.B), split.T);
        }

        public BoneWeight WeightAt(int index)
        {
            if (index < originalWeights.Length) return originalWeights[index];
            var split = intersections[index - originalWeights.Length];
            return InterpolateWeights(WeightAt(split.A), WeightAt(split.B), split.T);
        }

        public List<Edge> Cut(Plane plane, bool keepPositive, Predicate<Vector3> region = null) =>
            Trace(plane, keepPositive, true, region);

        List<Edge> Trace(Plane plane, bool keepPositive, bool trim, Predicate<Vector3> region)
        {
            var distances = WorldPoints.Select(plane.GetDistanceToPoint).ToArray();
            var splitEdges = new Dictionary<(int, int), int>();
            var rim = new List<Edge>();
            for (int slot = 0; slot < triangles.Length; slot++)
            {
                List<int> input = triangles[slot];
                var output = new List<int>(input.Count);
                var vertices = new int[3];
                var polygon = new int[4];
                var cut = new int[2];
                for (int i = 0; i < input.Count; i += 3)
                {
                    vertices[0] = input[i];
                    vertices[1] = input[i+1];
                    vertices[2] = input[i+2];
                    if (region != null && !region((WorldPoints[vertices[0]] +
                        WorldPoints[vertices[1]] + WorldPoints[vertices[2]]) / 3f))
                    {
                        if (trim) output.AddRange(vertices);
                        continue;
                    }
                    int count = 0, cutCount = 0;
                    for (int side = 0; side < 3; side++)
                    {
                        int a = vertices[side], b = vertices[(side + 1) % 3];
                        bool aInside = (distances[a] >= 0f) == keepPositive;
                        bool bInside = (distances[b] >= 0f) == keepPositive;
                        if (aInside) polygon[count++] = a;
                        if (aInside == bInside) continue;

                        var key = (Math.Min(a,b), Math.Max(a,b));
                        if (!splitEdges.TryGetValue(key, out int point))
                        {
                            float t = distances[a] / (distances[a] - distances[b]);
                            if (t <= 1e-6f) point = a;
                            else if (t >= 1f - 1e-6f) point = b;
                            else
                            {
                                point = WorldPoints.Count;
                                intersections.Add(new Interpolation(a,b,t));
                                WorldPoints.Add(Vector3.Lerp(WorldPoints[a], WorldPoints[b], t));
                                WorldNormals.Add(Vector3.Lerp(WorldNormals[a], WorldNormals[b], t).normalized);
                                SkinUv.Add(Vector2.Lerp(SkinUv[a], SkinUv[b], t));
                            }
                            splitEdges.Add(key, point);
                        }
                        polygon[count++] = point;
                        cut[cutCount++] = point;
                    }

                    for (int j = 1; trim && j < count - 1; j++)
                    {
                        int a = polygon[0], b = polygon[j], c = polygon[j+1];
                        if (a == b || b == c || c == a) continue;
                        output.Add(a);
                        output.Add(b);
                        output.Add(c);
                    }
                    if (cutCount == 2 && cut[0] != cut[1]) rim.Add(new Edge(cut[0], cut[1]));
                }
                if (trim) triangles[slot] = output;
            }
            return rim;
        }

        public void WriteMesh(Mesh result)
        {
            // Keep the original indices, including vertices outside the clipped index buffers.
            // The existing hand geometry samplers address the Elena source by vertex index.
            var points = Expand(new List<Vector3>(originalPoints), Vector3.Lerp);
            result.indexFormat = points.Count > ushort.MaxValue ? IndexFormat.UInt32 : source.indexFormat;
            result.SetVertices(points);
            result.SetNormals(Expand(new List<Vector3>(source.normals), (a,b,t) => Vector3.Lerp(a,b,t).normalized));
            var tangents = new List<Vector4>(source.tangents);
            if (tangents.Count > 0) result.SetTangents(Expand(tangents, (a,b,t) =>
            {
                Vector3 tangent = Vector3.Lerp(a,b,t).normalized;
                return new Vector4(tangent.x,tangent.y,tangent.z,t < .5f ? a.w : b.w);
            }));
            for (int channel = 0; channel < 8; channel++)
            {
                var uv = new List<Vector4>();
                source.GetUVs(channel, uv);
                if (uv.Count == 0) continue;
                var expanded = Expand(uv, Vector4.Lerp);
                if (source.GetVertexAttributeDimension(VertexAttribute.TexCoord0 + channel) == 2)
                    result.SetUVs(channel, expanded.Select(p => new Vector2(p.x,p.y)).ToList());
                else result.SetUVs(channel, expanded);
            }
            var colors = new List<Color>(source.colors);
            if (colors.Count > 0) result.SetColors(Expand(colors, Color.Lerp));
            result.bindposes = source.bindposes;
            result.boneWeights = Expand(new List<BoneWeight>(source.boneWeights), InterpolateWeights).ToArray();
            result.subMeshCount = triangles.Length;
            for (int slot = 0; slot < triangles.Length; slot++) result.SetTriangles(triangles[slot], slot, false);
            result.bounds = source.bounds;
        }

        List<T> Expand<T>(List<T> data, Func<T,T,float,T> lerp)
        {
            foreach (var i in intersections) data.Add(lerp(data[i.A], data[i.B], i.T));
            return data;
        }

        public static BoneWeight InterpolateWeights(BoneWeight a, BoneWeight b, float t)
        {
            if (t <= 0) return a;
            if (t >= 1) return b;
            var weights = new Dictionary<int,float>(8);
            void Add(int index, float value)
            {
                if (value <= 0) return;
                weights.TryGetValue(index, out float prior);
                weights[index] = prior + value;
            }
            void AddBone(BoneWeight w, float amount)
            {
                Add(w.boneIndex0, w.weight0 * amount);
                Add(w.boneIndex1, w.weight1 * amount);
                Add(w.boneIndex2, w.weight2 * amount);
                Add(w.boneIndex3, w.weight3 * amount);
            }
            AddBone(a, 1f-t);
            AddBone(b, t);
            var top = weights.OrderByDescending(x => x.Value).ThenBy(x => x.Key).Take(4).ToArray();
            float sum = top.Sum(x => x.Value);
            return new BoneWeight
            {
                boneIndex0 = top[0].Key, weight0 = top[0].Value / sum,
                boneIndex1 = top.Length > 1 ? top[1].Key : 0, weight1 = top.Length > 1 ? top[1].Value / sum : 0,
                boneIndex2 = top.Length > 2 ? top[2].Key : 0, weight2 = top.Length > 2 ? top[2].Value / sum : 0,
                boneIndex3 = top.Length > 3 ? top[3].Key : 0, weight3 = top.Length > 3 ? top[3].Value / sum : 0
            };
        }
    }
}
