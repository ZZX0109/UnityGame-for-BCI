using System;
using System.Collections.Generic;
using System.Linq;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.RehabGlove;
using UnityEngine;

namespace Neuralife.G2
{
    // Static pose audit. The open wrist is not a watertight volume: never turn
    // a two-sided gap into signed depth or infer pressure from skin proximity.
    public static class HandSyncFit
    {
        const float ProbeM = 1e-6f;

        [Serializable] sealed class Zone
        {
            public string name;
            public int vertices, edge_hits;
            public float min_mm, median_mm, p95_mm, max_mm;
        }

        [Serializable] sealed class Audit
        {
            public string hand, mesh;
            public string method = "baked_unsigned_skin_distance_and_edge_sweep";
            public string limits = "near hits include grazing; no signed depth, containment or self-intersection test";
            public float probe_mm = ProbeM * 1000;
            public int skin_triangles, garment_vertices, garment_edges, edge_hits;
            public Zone[] zones;
        }

        // AirWeave's fabric.py exports the five rail IDs as 32..160 in
        // alpha. The grip lining has its own swatch, separate from the cuff.
        static int ZoneId(Color32 c)
        {
            if (c.a % 32 != 0 || c.a > 160) throw new InvalidOperationException("Unknown AirWeave zone");
            if (c.a != 0) return c.a / 32;
            return c.r == 32 && c.g == 33 && c.b == 40 ? 0 : -1;
        }

        public static string Sample(HandRigDriver driver, SkinnedMeshRenderer garment)
        {
            var skin = GloveVisualBinder.Body(driver);
            if (!skin || !garment || !garment.sharedMesh || !skin.bones.SequenceEqual(garment.bones))
                throw new InvalidOperationException("Fit requires the matching mounted Elena and AirWeave skins");

            var scratch = new Mesh();
            try
            {
                // Same renderer-local readback as the glove contact atlas.
                skin.BakeMesh(scratch, true);
                var surface = TriangleSurface.FromMesh(scratch, skin.transform.localToWorldMatrix);
                garment.BakeMesh(scratch, true);
                var vertices = scratch.vertices;
                var colors = garment.sharedMesh.colors32;
                if (colors.Length != vertices.Length) throw new InvalidOperationException("AirWeave zone mismatch");
                var audit = new Audit {
                    hand = driver.IsMirrored ? "left" : "right", mesh = garment.sharedMesh.name,
                    skin_triangles = surface.TriangleCount, garment_vertices = vertices.Length,
                    zones = new[] { "grip_pads", "thumb", "index", "middle", "ring", "little" }
                        .Select(name => new Zone { name = name }).ToArray()
                };
                var gaps = audit.zones.Select(_ => new List<float>()).ToArray();
                var nearest = new SurfaceHit[1];
                for (int i = 0; i < vertices.Length; ++i)
                {
                    var point = vertices[i] = garment.transform.TransformPoint(vertices[i]);
                    int id = ZoneId(colors[i]);
                    if (id < 0) continue;
                    // Expand the BVH search until it contains the nearest face.
                    float range = .001f;
                    while (surface.Contacts(point, ProbeM, range, nearest) == 0)
                    {
                        range *= 2;
                        if (range > 1) throw new InvalidOperationException("No adjacent Elena surface within hand scale");
                    }
                    gaps[id].Add((nearest[0].gap + ProbeM) * 1000);
                }
                for (int i = 0; i < gaps.Length; ++i)
                {
                    var zone = audit.zones[i];
                    var g = gaps[i];
                    if (g.Count == 0) throw new InvalidOperationException("Missing AirWeave zone " + zone.name);
                    g.Sort();
                    zone.vertices = g.Count;
                    zone.min_mm = g[0];
                    zone.median_mm = .5f * (g[(g.Count - 1) / 2] + g[g.Count / 2]);
                    zone.p95_mm = g[Mathf.CeilToInt(g.Count * .95f) - 1];
                    zone.max_mm = g[g.Count - 1];
                }

                // Test each indexed garment edge once, including the wrist,
                // tube and housing. Vertex distances alone can miss crossings.
                var seen = new HashSet<(int, int)>();
                var indices = scratch.triangles;
                for (int i = 0; i < indices.Length; ++i)
                {
                    int a = indices[i], b = indices[i % 3 == 2 ? i - 2 : i + 1];
                    if (!seen.Add(a < b ? (a,b) : (b,a))) continue;
                    if (!surface.Sweep(vertices[a], vertices[b], ProbeM, out _, out _, out _)) continue;
                    ++audit.edge_hits;
                    int id = ZoneId(colors[a]);
                    if (id >= 0 && id == ZoneId(colors[b])) ++audit.zones[id].edge_hits;
                }
                audit.garment_edges = seen.Count;
                return JsonUtility.ToJson(audit);
            }
            finally { UnityEngine.Object.DestroyImmediate(scratch); }
        }
    }
}
