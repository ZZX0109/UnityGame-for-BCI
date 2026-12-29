using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace GooseCove.Breakfast
{
    // Build in millimetres. Every prop, including its printed decoration, is one opaque mesh.
    // Rings ascend the outside, then turn inward over the rim. Vertex alpha controls sheen.
    internal sealed class BreakfastMeshes
    {
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<Color32> colors = new List<Color32>();
        readonly List<int> indices = new List<int>();
        readonly bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
        const float Tau = 2 * PI;

        int Point(Vector3 p, int hex, float sheen)
        {
            Color c = new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);
            if (linear) c = c.linear;
            c.a = sheen;
            colors.Add(c);
            vertices.Add(p * .001f);
            return vertices.Count - 1;
        }

        void Triangle(int a, int b, int c)
        {
            indices.Add(a);
            indices.Add(b);
            indices.Add(c);
        }

        public Mesh Build(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            mesh.UploadMeshData(true);
            return mesh;
        }

        public static Vector3[] Round(float width, float depth, float radius, float y)
        {
            const int steps = 8;
            var ring = new Vector3[4 * steps];
            for (int corner = 0; corner < 4; ++corner)
            {
                float x = (corner == 0 || corner == 3 ? 1 : -1) * (width / 2 - radius);
                float z = (corner < 2 ? 1 : -1) * (depth / 2 - radius);
                for (int i = 0; i < steps; ++i)
                {
                    float a = (corner + i / (steps - 1f)) * PI / 2;
                    ring[corner * steps + i] = new Vector3(x + radius * Cos(a), y, z + radius * Sin(a));
                }
            }
            return ring;
        }

        public void Loft(bool closeEnds, float sheen, params (Vector3[] loop, int tint)[] rings)
        {
            int count = rings[0].loop.Length;
            int start = vertices.Count;
            foreach (var (loop, tint) in rings)
            {
                int row = vertices.Count;
                foreach (Vector3 p in loop) Point(p, tint, sheen);
                if (row == start) continue;
                for (int i = 0; i < count; ++i)
                {
                    int a = row + i, b = row + (i + 1) % count;
                    Triangle(a - count, a, b - count);
                    Triangle(b - count, a, b);
                }
            }
            if (closeEnds)
            {
                Cap(rings[0].loop, rings[0].tint, sheen, false);
                Cap(rings[rings.Length - 1].loop, rings[rings.Length - 1].tint, sheen);
            }
        }

        public void Cap(Vector3[] loop, int tint, float sheen = 0, bool top = true)
        {
            Vector3 centre = Vector3.zero;
            foreach (Vector3 p in loop) centre += p;
            int c = Point(centre / loop.Length, tint, sheen);
            foreach (Vector3 p in loop) Point(p, tint, sheen);
            for (int i = 0; i < loop.Length; ++i)
            {
                int next = (i + 1) % loop.Length;
                if (loop[i] == loop[next]) continue; // A checked tile can end at a single point on the lid.
                int a = c + 1 + i, b = c + 1 + next;
                if (top) Triangle(c, b, a);
                else Triangle(c, a, b);
            }
        }

        public void Turn(float sheen, bool closed, params (float r, float y, int tint)[] profile)
        {
            var rings = new (Vector3[], int)[profile.Length];
            for (int i = 0; i < profile.Length; ++i)
            {
                var (r, y, tint) = profile[i];
                rings[i] = (Oval(new Vector3(0, y, 0), Vector3.right * r, Vector3.forward * r, 64), tint);
            }
            Loft(closed, sheen, rings);
        }

        public static Vector3[] Oval(Vector3 p, Vector3 u, Vector3 v, int segments = 24)
        {
            var loop = new Vector3[segments];
            for (int i = 0; i < loop.Length; ++i)
            {
                float a = i * Tau / segments;
                loop[i] = p + u * Cos(a) + v * Sin(a);
            }
            return loop;
        }

        public void Spot(float x, float y, float z, float rx, float rz, float angle, int tint, int steps = 24)
        {
            var q = Quaternion.Euler(0, angle, 0);
            Cap(Oval(new Vector3(x,y,z), q * Vector3.right * rx, q * Vector3.forward * rz, steps), tint);
        }

        public void Band(float width, float depth, float radius, float y, float stroke, int tint)
        {
            Loft(false, .5f, (Round(width, depth, radius, y), tint),
                (Round(width - 2 * stroke, depth - 2 * stroke, radius - stroke, y), tint));
        }

        // A front decal bent onto a cylinder. Strip columns avoid a flat chord cutting into the jar.
        public void Label(float radius, float x, float y, float rx, float ry, float angle, int tint)
        {
            var q = Quaternion.Euler(0, 0, angle);
            for (int i = 0; i <= 20; ++i)
            {
                float a = (i + .1f) * PI / 20.2f;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector3 p = new Vector3(x, y, 0) + q * new Vector3(-rx * Cos(a), sign * ry * Sin(a), 0);
                    p.z = -Sqrt(radius * radius - p.x * p.x);
                    Point(p, tint, .12f);
                }
                if (i == 0) continue;
                int k = vertices.Count - 4;
                Triangle(k, k+1, k+2);
                Triangle(k+2, k+1, k+3);
            }
        }
    }
}
