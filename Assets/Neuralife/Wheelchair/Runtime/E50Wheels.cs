using UnityEngine;
using Ring = Neuralife.Wheelchair.E50ModelMesh.Ring;

namespace Neuralife.Wheelchair
{
    public sealed partial class E50Model
    {
        static readonly Color32 WheelBlack = new Color32(30,31,33,65);
        static readonly Color32 Pocket = new Color32(19,20,22,65);
        static readonly Color32 Gunmetal = new Color32(52,54,56,138);
        static readonly Color32 Lathed = new Color32(83,85,86,175);
        static readonly Color32 Badge = new Color32(151,153,154,175);

        // Position every section relative to its own axle. Axial distances are
        // measured outwards so the visible faces mirror without negative scales.
        void DriveWheel(WheelchairProfile p, int side, Transform anchor)
        {
            var m = new E50ModelMesh();
            float r = p.radius, w = (p.width - p.track) * .5f;
            var n = side * X;
            Ring Profile(float x, float y) => new Ring(w * x, r * y);

            // Rounded shoulder, convex sidewall and recessed bead seat.
            m.Turn(Vector3.zero, n, Tyre, 56, true,
                Profile(-.76f,.668f), Profile(-.91f,.69f), Profile(-.99f,.77f),
                Profile(-1,.826f), Profile(-.963f,.88f), Profile(-.816f,.94f),
                Profile(-.61f,.964f), Profile(-.25f,.98f), Profile(.25f,.98f),
                Profile(.61f,.964f), Profile(.816f,.94f), Profile(.963f,.88f),
                Profile(1,.826f), Profile(.99f,.77f), Profile(.91f,.69f), Profile(.76f,.668f));
            m.Turn(Vector3.zero, n, Tread, 56, true,
                Profile(.956f,.736f), Profile(.971f,.756f), Profile(.989f,.755f), Profile(.98f,.738f));
            m.Turn(Vector3.zero, n, Tread, 56, true,
                Profile(.937f,.887f), Profile(.907f,.903f), Profile(.927f,.903f), Profile(.953f,.887f));

            // Offset pairs of swept shoulder blocks leave open diagonal channels.
            // Both shoulders pitch down to follow the crown rather than sticking
            // upright at the outer edge of the tyre.
            for (int k = 0; k < 36; k++)
            {
                var q = Quaternion.AngleAxis(k * 10, X);
                m.Panel(q * Y * (r * .9845f), V(.395f*w,.027f*r,.129f*r),
                    Tread, .0013f, q * Quaternion.AngleAxis(k % 2 == 0 ? 8 : -8, Y), 8);
                for (int shoulder = -1; shoulder <= 1; shoulder += 2)
                {
                    var shift = q * Quaternion.AngleAxis(shoulder * 2.35f, X);
                    var tilt = Quaternion.AngleAxis(-shoulder * 14, Z);
                    var sweep = Quaternion.AngleAxis(shoulder * 22, Y);
                    var c = shift * V(shoulder * .5f*w, .964f*r, 0);
                    m.Panel(c, V(.476f*w,.035f*r,.115f*r), Tread, .0015f, shift*tilt*sweep, 8);
                }
            }

            // Powder-coated dish, a slim turned lip and a separate valve stem.
            m.Turn(Vector3.zero, n, WheelBlack, 48, true,
                Profile(-.85f,.58f), Profile(-.86f,.68f), Profile(-.82f,.695f),
                Profile(.84f,.695f), Profile(.90f,.672f), Profile(.89f,.59f), Profile(.78f,.568f));
            m.Turn(Vector3.zero, n, Gunmetal, 48, true,
                Profile(.826f,.63f), Profile(.85f,.686f), Profile(.909f,.686f),
                Profile(.923f,.671f), Profile(.91f,.653f));
            m.Turn(Vector3.zero, n, Lathed, 48, true,
                Profile(.899f,.588f), Profile(.886f,.61f), Profile(.904f,.61f), Profile(.911f,.588f));
            var stem = Quaternion.AngleAxis(30, X) * Y;
            m.Rod(stem*(.58f*r)+n*(.64f*w), stem*(.505f*r)+n*(.78f*w), .003f, Tyre, 8);
            m.Rod(stem*(.523f*r)+n*(.75f*w), stem*(.493f*r)+n*(.80f*w), .0036f, Gunmetal, 8);

            // The inset backing plate sits behind the swept relief of the spokes.
            m.Turn(Vector3.zero, n, WheelBlack, 48, true,
                Profile(.21f,.28f), Profile(.19f,.585f), Profile(.49f,.58f),
                Profile(.39f,.49f), Profile(.40f,.34f), Profile(.52f,.274f));
            for (int k = 0; k < 6; k++)
            {
                var q = Quaternion.AngleAxis(k * 60, X);
                for (int fork = -1; fork <= 1; fork += 2)
                {
                    Vector3 a = q*V(0,.297f*r, fork*.028f*r);
                    float angle = 16 + fork*9;
                    Vector3 b = q * Quaternion.AngleAxis(angle, X) * Y * (.592f*r);
                    WheelRib(m, n, a, b, w*.62f, fork == 1 ? .021f : .014f, .018f);
                }
            }
            WheelHub(m, n, r*.333f, w, 6);
            Finish(m, anchor);
        }

        static void WheelRib(E50ModelMesh m, Vector3 n, Vector3 a, Vector3 b,
            float offset, float width, float depth)
        {
            var direction = Quaternion.LookRotation(b-a,n);
            var c = (a+b)*.5f + n*offset;
            float span = Vector3.Distance(a,b);
            m.Panel(c, V(width,depth,span), WheelBlack, .003f, direction, 8);
            m.Panel(c+n*(depth*.497f), V(width*.65f,.002f,span*.99f), Gunmetal, .0007f, direction, 8);
        }

        static void WheelHub(E50ModelMesh m, Vector3 n, float radius, float w, int lugs)
        {
            Ring Section(float x, float y) => new Ring(x*w,y*radius);
            m.Turn(Vector3.zero, n, WheelBlack, 32, false,
                Section(-1,.84f), Section(-.88f,.92f), Section(.45f,.92f),
                Section(.58f,1), Section(.82f,1), Section(.88f,.93f));
            m.Turn(Vector3.zero, n, Gunmetal, 32, true,
                Section(.865f,.8f), Section(.84f,.965f), Section(.884f,.956f), Section(.90f,.868f));
            m.Turn(Vector3.zero, n, Gunmetal, 28, false,
                Section(.85f,.48f), Section(.94f,.45f), Section(.986f,.405f));
            m.Rod(n*(w*.98f), n*(w*.999f), radius*.34f, WheelBlack, 24);
            for (int k = 0; k < lugs; k++)
            {
                var c = Quaternion.AngleAxis(360f*k/lugs,X) * Y * (.689f*radius);
                m.Rod(c+n*(.87f*w), c+n*(.90f*w), .0057f, Tyre, 10);
                m.Rod(c+n*(.896f*w), c+n*(.949f*w), .0044f, Lathed, 6);
                m.Rod(c+n*(.947f*w), c+n*(.953f*w), .0023f, Tyre, 6);
            }
        }

        void OmniWheel(float r, int side, Transform anchor)
        {
            var m = new E50ModelMesh();
            var n = X * side;
            const float w = .042f;
            float pitchRadius = r - .020f;
            float pinHeight = pitchRadius / Mathf.Cos(Mathf.PI / 12);
            float halfPitch = pitchRadius * Mathf.Tan(Mathf.PI / 12);
            float half = halfPitch - .005f;

            // Two staggered rows of tangent-axis barrels, 12 bearings per row.
            // Pin centres lie on the polygon vertices, not inside the roller
            // surfaces. Only the whole carrier spins in the preview dynamics.
            for (int i = 0; i < 24; i++)
            {
                var q = Quaternion.AngleAxis(i * 15, X);
                var axis = q * Z;
                float lane = i % 2 == 0 ? .021f : -.021f;
                var c = q * Y * pitchRadius + n * lane;
                m.Rod(c-axis*halfPitch, c+axis*halfPitch, .0051f, Gunmetal, 8);
                m.Turn(c, axis, Tyre, 12, false,
                    new Ring(-half,.0124f), new Ring(-half*.92f,.0154f),
                    new Ring(-half*.72f,.01765f), new Ring(-half*.41f,.0193f),
                    new Ring(0,.020f), new Ring(half*.41f,.0193f),
                    new Ring(half*.72f,.01765f), new Ring(half*.92f,.0154f),
                    new Ring(half,.0124f));
                for (int end = -1; end <= 1; end += 2)
                {
                    var shoulder = axis * end * half;
                    m.Rod(c+shoulder, c+shoulder+axis*(end*.001f), .009f, Tread, 8);
                }
                var lug = q * Quaternion.AngleAxis(15,X);
                var pin = lug * Y * pinHeight + n * lane;
                float root = r*.66f;
                m.Panel(n*lane + lug*Y*((root+pinHeight)*.5f), V(.022f,pinHeight-root+.011f,.0062f),
                    WheelBlack, .002f, lug, 8);
                m.Rod(pin-n*.0115f, pin+n*.0115f, .0047f, Gunmetal, 8);
                m.Rod(pin+n*.0112f, pin+n*.0122f, .00255f, Tyre, 6);
            }

            // A shallow moulded hub cover hides the spokes on the outer face.
            // Five dark pockets between the badge and the rounded edge retain
            // the full roller sweep outside the carrier.
            m.Turn(Vector3.zero, n, WheelBlack, 56, false,
                new Ring(-w,r*.23f), new Ring(-.031f,r*.30f), new Ring(-.028f,r*.63f),
                new Ring(-.029f,r*.70f), new Ring(-.024f,r*.726f), new Ring(.025f,r*.726f),
                new Ring(.031f,r*.719f), new Ring(.035f,r*.703f), new Ring(.037f,r*.683f),
                new Ring(.038f,r*.636f), new Ring(.0385f,r*.57f));
            m.Turn(Vector3.zero, n, Gunmetal, 48, true,
                new Ring(.0345f,r*.688f), new Ring(.033f,r*.71f),
                new Ring(.035f,r*.709f), new Ring(.0369f,r*.693f));
            for (int i = 0; i < 5; i++)
            {
                var radial = Quaternion.AngleAxis(72*i + 15, X) * Y;
                var q = Quaternion.LookRotation(radial,n);
                var centre = radial*(r*.48f);
                m.Panel(centre+n*.0381f, V(.024f,.0014f,r*.29f), Gunmetal,.0006f,q,12);
                m.Panel(centre+n*.0387f, V(.021f,.0005f,r*.267f), Pocket,.0002f,q,12);
            }
            m.Turn(Vector3.zero, n, WheelBlack, 36, false,
                new Ring(.038f,.040f), new Ring(.0395f,.036f), new Ring(.040f,.029f));
            m.Rod(n*.0398f, n*.041f, .013f, Gunmetal, 24);
            m.Rod(n*.0409f, n*(w-.0001f), .0095f, Badge, 24);
            Finish(m, anchor);
        }
    }
}
