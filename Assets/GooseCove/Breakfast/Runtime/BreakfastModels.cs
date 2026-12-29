using System;
using System.Collections.Generic;
using UnityEngine;
using static GooseCove.Breakfast.BreakfastMeshes;
using static UnityEngine.Mathf;

namespace GooseCove.Breakfast
{
    /// <summary>Upright display models in table metres. The caller owns the returned transforms.</summary>
    public sealed class BreakfastModels : IDisposable
    {
        const int Cream = 0xfff5db, Teal = 0x149b94, Gold = 0xffc254;
        readonly Material glaze;
        readonly Dictionary<string, Mesh> shapes = new Dictionary<string, Mesh>();

        public BreakfastModels()
        {
            var shader = Resources.Load<Shader>("GooseBreakfast");
            if (!shader) throw new InvalidOperationException("Missing Resources/GooseBreakfast.shader");
            glaze = new Material(shader) { name = "Breakfast · glaze" };
            glaze.SetFloat("_Gloss", .17f);
        }

        public Transform Cup(Transform parent) => Create(parent, "Latte", Mug);
        public Transform Bread(Transform parent) => Create(parent, "Butter toast", Toast);
        public Transform Box(Transform parent) => Create(parent, "Tea tin", Tea);
        public Transform Jam(Transform parent) => Create(parent, "Strawberry jam", Preserves);
        public Transform Tray(Transform parent) => Create(parent, "Maple tray", Maple);

        Transform Create(Transform parent, string name, Action<BreakfastMeshes> draw)
        {
            if (!glaze) throw new ObjectDisposedException(nameof(BreakfastModels));
            if (!shapes.TryGetValue(name, out var mesh))
            {
                var b = new BreakfastMeshes();
                draw(b);
                mesh = b.Build(name);
                shapes.Add(name, mesh);
            }
            var prop = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            prop.transform.SetParent(parent, false);
            prop.GetComponent<MeshFilter>().sharedMesh = mesh;
            prop.GetComponent<MeshRenderer>().sharedMaterial = glaze;
            return prop.transform;
        }

        static void Release(UnityEngine.Object resource)
        {
            if (!resource) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(resource);
            else UnityEngine.Object.DestroyImmediate(resource);
        }

        public void Dispose()
        {
            foreach (var mesh in shapes.Values) Release(mesh);
            shapes.Clear();
            Release(glaze);
        }

        static void Mug(BreakfastMeshes b)
        {
            b.Turn(.8f, true, (30,0,0xad7656), (34,1,0xf0d5aa), (34,4,Cream), (37,5,0xe8ccab),
                (40,9,Cream), (42,16,Cream), (42,24,Cream), (42,24.35f,0x086964),
                (42,27,Teal), (42,58,Teal), (42,59,0x16847c), (42,59.35f,Cream),
                (42,64,Cream), (42,64.4f,Teal), (42,67,Teal), (42,67.4f,Cream), (42,91,Cream),
                (43,92,0x095855), (44,94,Teal), (43,96,0x3ac3ad), (41,97,0x157c75),
                (39,96,0x075856), (38,94,Cream), (38,90,0xefcf9b), (38,88,0x6a301c));

            var handle = new (Vector3[], int)[33];
            for (int i = 0; i < handle.Length; ++i)
            {
                float a = i * PI / (handle.Length - 1);
                var p = new Vector3(39 + 25 * Sin(a), 51 + 27 * Cos(a), 0);
                var normal = new Vector3(27 * Sin(a), 25 * Cos(a), 0).normalized;
                handle[i] = (Oval(p, normal * 6, Vector3.back * 7, 14), i < 2 || i > 30 ? 0xe2bf93 : Cream);
            }
            b.Loft(false, .8f, handle);
            b.Label(42.45f, -2, 39, 14, 6.5f, 0, Cream);
            b.Label(42.65f, 6, 44, 4.5f, 8, 9, Cream);
            b.Label(42.85f, 6, 49, 6, 5.5f, 0, Cream);
            b.Label(43.2f, 13, 48, 4, 2, 0, Gold);
            b.Label(43.2f, 7, 50, 1.1f, 1.1f, 0, 0x392725);
            b.Label(43.2f, -5, 40, 7.5f, 3.5f, -13, 0xf6d692);

            b.Turn(.6f, true, (38,88,0x652710), (38,89,0x85401c), (36,89,0xe2934f),
                (33,89,0xf2bb6f), (30,89,0xc2703b), (26,89,0xad5429));
            // Nested pours of cream and coffee form the tulip in the foam.
            for (int j = 0; j < 5; ++j)
            {
                var tulip = new Vector3[48];
                for (int i = 0; i < tulip.Length; ++i)
                {
                    float a = i * 2 * PI / tulip.Length;
                    float x = -Sin(a) * Sin(a) * Sin(a);
                    float z = 13 * Cos(a) - 5 * Cos(2*a) - 2 * Cos(3*a) - Cos(4*a);
                    tulip[i] = new Vector3(x * (23 - 3.6f*j), 89.18f + .16f*j,
                        z * (1.12f - .17f*j) - 5 + j * 4);
                }
                b.Cap(tulip, j % 2 == 0 ? Cream : 0xb85928);
            }
            b.Spot(0,90,-7,1.35f,18,0,Cream);
            b.Spot(-21,89.25f,18,2,1.5f,0,Cream);
            b.Spot(-17,89.25f,22,1,1,0,Cream);
            b.Spot(23,89.25f,-16,1.6f,1.6f,0,Cream);
        }

        static Vector3[] Slice(float inset, float y)
        {
            var ring = new Vector3[80];
            float fullWidth = 0, crownHeight = 0;
            for (int i = 0; i < ring.Length; ++i)
            {
                float a = i * 2 * PI / ring.Length;
                float x = Sign(Cos(a)) * Pow(Abs(Cos(a)), .47f);
                float z = Sign(Sin(a)) * Pow(Abs(Sin(a)), .47f);
                float shoulder = .88f + .15f * Exp(-Pow((z - .54f) * 4, 2));
                float crown = z > .9f ? 1 - .05f * Exp(-x*x*25) : 1;
                ring[i] = new Vector3(x * shoulder, y, z * crown);
                fullWidth = Max(fullWidth, ring[i].x);
                crownHeight = Max(crownHeight, ring[i].z);
            }
            for (int i = 0; i < ring.Length; ++i)
            {
                ring[i].x *= (56 - inset) / fullWidth;
                ring[i].z *= (57 - inset) / (ring[i].z > 0 ? crownHeight : 1);
            }
            return ring;
        }

        static void Toast(BreakfastMeshes b)
        {
            b.Loft(true, .05f, (Slice(4,0),0x903709), (Slice(1,1),0xc96821),
                (Slice(0,4),0xe6882b), (Slice(0,23),0xe68420), (Slice(1,26),0xc65d16),
                (Slice(4,28),0xa53e0e), (Slice(7,28.5f),0xf2a43e), (Slice(13,29),0xffce72),
                (Slice(23,29),0xffdf91));
            foreach (var (x,z,r) in new[] { (-36,21,3), (-29,18,1), (-22,-32,2), (28,31,3),
                     (30,23,1), (23,-23,2), (-29,-16,2), (-21,33,2), (32,-7,1), (7,-34,1) })
                b.Spot(x,29.15f,z,r,r*.7f,17,0xe69c44,10);
            b.Spot(-2,29.2f,0,27,19,-18,0xffbd24);
            b.Spot(18,29.23f,6,10,7,0,0xffbd24);
            b.Spot(-19,29.23f,-12,11,6,-10,0xffbd24);
            Vector3[] Butter(float inset, float y)
            {
                var points = Round(36-inset, 29-inset, 4, y);
                var q = Quaternion.Euler(0,-18,0);
                for (int i = 0; i < points.Length; ++i) points[i] = q * points[i];
                return points;
            }
            b.Loft(true,.44f,(Butter(0,29.4f),0xe49216),(Butter(0,33),0xffdb4e),
                (Butter(2,34.5f),0xffee91),(Butter(4,34.8f),0xfff0a0));
            b.Spot(-11,35,6,3.5f,1,-18,0xffffdc);
        }

        static void Tea(BreakfastMeshes b)
        {
            b.Loft(true, .67f, (Round(147,79,9,0),0x104278), (Round(153,85,12,3),0x1f72c0),
                (Round(153,85,12,6),Gold), (Round(153,85,12,7),0x258cce),
                (Round(153,85,12,72),0x4dc2f6), (Round(153,85,12,77),0x10488e),
                (Round(153,85,12,78),0x174178), (Round(156,88,13,79),0xd4781b),
                (Round(156,88,13,82),Gold), (Round(156,88,13,83),0x196dbf),
                (Round(156,88,13,94),0x238de1), (Round(154,86,12,96.5f),0x66ccff),
                (Round(149,81,10,97.4f),0x37a9f2));
            b.Band(143,75,9,97.6f,2,0xffdb83);
            b.Band(134,66,6,97.6f,.8f,Cream);
            // Tea leaves on the lid. A broad contrasting arrow marks the pushing direction.
            b.Spot(-10,97.7f,-3,17,8,33,Cream);
            b.Spot(10,97.7f,3,22,10,-43,Cream);
            b.Spot(11,98,3,15,1.5f,-43,Teal);
            b.Spot(-10,98,-3,12,1,33,Teal);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                b.Spot(47*sign,97.7f,0,3,8,0,Gold,4);
                b.Spot(38*sign,97.7f,-9,2,2,0,Cream,10);
                b.Spot(54*sign,97.7f,7,2,2,0,Cream,10);
            }
            Vector3 F(float x, float y) => new Vector3(x,y,-42.8f);
            b.Cap(new[] { F(-38,35), F(14,35), F(14,50), F(-38,50) }, 0xffffff);
            b.Cap(new[] { F(13,17), F(44,42.5f), F(13,68) }, 0xffffff);
            foreach (int x in new[] { -58, 58 })
                b.Cap(new[] { F(x-1,8), F(x+1,8), F(x+1,73), F(x-1,73) }, 0xffdb83);
        }

        static void Preserves(BreakfastMeshes b)
        {
            b.Turn(1,true,(31,0,0x62151f),(36,1,0xad4040),(39,5,0xf5ac77),(39,8,0xa83036),
                (39,16,0xb51131),(39,17,Gold),(39,19,Cream),(39,53,Cream),(39,55,Gold),
                (39,56,0xb2152d),(39,63,0xe93540),(38,67,0xff6762),(33,71,0xb62333),
                (33,75,0x761521),(39,76,0x8f1420),(40,78,0xe12835),(40,86,0xdf1c31),
                (38,89,0xff6255),(35,89.6f,0xb0192c));
            b.Label(39.5f,-4,35,9,11,25,0xe5253b);
            b.Label(39.7f,4,35,9,11,-25,0xed2c40);
            b.Label(40,5,44,8,3,17,0x26774c);
            b.Label(40,-5,44,8,3,-17,0x26774c);
            b.Label(40,0,46,3,6,-18,0x459e50);
            foreach (int x in new[] { -6, 0, 6 }) b.Label(40,x,36,1,1.6f,0,Gold);
            b.Label(40,-3,30,1,1.4f,0,Gold);
            b.Label(40,3,30,1,1.4f,0,Gold);

            // Gingham clipped at the rolled rim. Sample the two outside edges of each strip.
            float Limit(int x) => Sqrt(34*34-x*x);
            Vector3 G(int x, int z) => new Vector3(x,90,Clamp(z,-Limit(x),Limit(x)));
            for (int x = -34; x < 34; x += 2)
            for (int z = -40; z < 40; z += 10)
            {
                int bands = ((x+40)/10 % 2) + ((z+40)/10 % 2);
                if (bands == 0) continue;
                if (Max(Limit(x),Limit(x+2)) <= Max(z,-z-10)) continue;
                b.Cap(new[] { G(x,z), G(x+2,z), G(x+2,z+10), G(x,z+10) },
                    bands == 1 ? 0xff8582 : 0xfff2d9, .4f);
            }
        }

        static void Maple(BreakfastMeshes b)
        {
            b.Loft(true,.29f,(Round(328,193,24,0),0x853c19),(Round(336,201,28,2),0xb76229),
                (Round(342,207,31,9),0xdb8647),(Round(342,207,31,21),0xdd8641),
                (Round(340,205,30,24),0xf4a755),(Round(336,201,28,24.8f),0xffc57c),
                (Round(322,187,21,24.8f),0xffc679),(Round(318,183,19,24),0xd88b48),
                (Round(315,180,18,16),0xab511b),(Round(312,177,16,13),0xc26e28),
                (Round(304,169,13,12),0xedac62),(Round(296,161,9,12),0xffdb96),
                (Round(289,154,7,12),0xffdfaa));
            b.Band(332,197,26,25,1.4f,0xb96630);
        }
    }
}
