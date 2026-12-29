using UnityEngine;

namespace GooseCove.Sorting
{
    internal sealed class GooseView
    {
        // The table's local origin is the middle row, with the player seated along -Z.
        const int Sky = 0x4dbdb2, Deep = 0x105966, Ink = 0x103c4e, Lime = 0xe3ff80, Gold = 0xffc85c;
        const int BodyCount = GooseRound.Size;
        internal const int Undo = BodyCount, Hint = Undo + 1, New = Hint + 1, Mode = New + 1, Recenter = Mode + 1;
        internal readonly Transform Root;
        internal readonly Transform[] Pieces = new Transform[BodyCount];
        internal readonly Vector3[] Home = new Vector3[BodyCount];
        internal readonly BoxCollider Tray;
        internal float BodyRadius => scale * .302f;
        readonly Renderer[] circles = new Renderer[BodyCount];
        readonly Renderer[] stands = new Renderer[BodyCount];
        internal readonly BoxCollider Surface;
        readonly Renderer landing;
        readonly Collider[] targets = new Collider[Recenter + 1];
        readonly TextMesh[] buttonText = new TextMesh[Recenter + 1];
        readonly TextMesh title, status;
        readonly Transform[] dots = new Transform[7];
        readonly Renderer rim;
        readonly GooseArt art;
        readonly float scale;
        readonly Font font;
        readonly float trayZ;

        public GooseView(Transform parent, GooseArt palette, float size, float spacing)
        {
            art = palette;
            scale = size;
            Root = Child("Goose Cove", parent, Vector3.zero);
            trayZ = -spacing - .117f;
            font = Resources.Load<Font>("Fonts/NotoSansCJK_Subset");
            if (!font) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            float width = spacing * 6 + .09f;
            Surface = Block("Lagoon", Vector3.down * .023f, new Vector3(width, .042f, .64f), Sky)
                .GetComponent<BoxCollider>(); // Disabled geometry for W02 TablePush only.
            Block("Plinth", Vector3.down * .06f, new Vector3(width + .012f, .035f, .653f), Deep);
            for (int i = 0; i < 2; i++)
            {
                int side = i == 0 ? -1 : 1;
                Block("Riverbank", new Vector3(side * (width * .5f - .004f), -.005f, 0),
                      new Vector3(.012f, .018f, .64f), 0x238f8a);
                for (int j = 0; j < 3; j++)
                {
                    float x = side * (width * .5f - .037f);
                    Disc("Lily pad", new Vector3(x, -.001f, (j - 1) * spacing + .03f), .042f, 0x64da93);
                    Disc("Pearl", new Vector3(x + .006f, .001f, (j - 1) * spacing + .026f), .012f, 0xfff0a2);
                }
            }
            rim = Block("Tray", new Vector3(0, .004f, trayZ), new Vector3(.602f, .012f, .105f), Gold);
            for (int i = 0; i < GooseRound.Capacity; i++)
                Block("Slot", Slot(i) - Vector3.up * .006f, new Vector3(.076f, .006f, .088f), 0xcd863c);
            landing = Disc("Drop here", new Vector3(0, .011f, trayZ), .074f, Lime);
            Tray = Child("Drop volume", Root, new Vector3(0, .092f, trayZ)).gameObject.AddComponent<BoxCollider>();
            Tray.isTrigger = true;
            Tray.size = new Vector3(.60f, .166f, .105f);

            for (int i = 0; i < BodyCount; i++)
            {
                Home[i] = new Vector3((i % 6 - 2.5f) * spacing, .002f, (i / 6 - 1) * spacing);
                var bird = Pieces[i] = Child("Goose " + i, Root, Home[i]);
                bird.gameObject.AddComponent<MeshFilter>().sharedMesh = art.Flock[GooseRound.TypeOf(i)];
                bird.gameObject.AddComponent<MeshRenderer>().sharedMaterial = art.Paint(0xffffff);
                var body = bird.gameObject.AddComponent<SphereCollider>();
                body.isTrigger = true;
                body.center = new Vector3(0, .32f, .01f);
                body.radius = .302f;
                targets[i] = body;
                stands[i] = Block("Riser", Home[i], new Vector3(size * .9f, .001f, size * .9f), 0x238f8a);
                circles[i] = Disc("Contact shadow", Home[i] - Vector3.up * .002f, size * .99f, 0x259d99);
            }
            Block("Sign", new Vector3(0, .151f, .245f), new Vector3(.657f, .115f, .017f), Ink);
            title = Label("GOOSE COVE", new Vector3(0, .175f, .234f), .0048f, 0xffde88);
            status = Label("", new Vector3(0, .13f, .234f), .0038f, 0xebffff);
            string[] labels = { "UNDO", "HINT", "NEW", "MODE", "CENTER" };
            for (int i = 0; i < labels.Length; i++)
            {
                Vector3 pos = new Vector3((i - 2) * .13f, .058f, .224f);
                var btn = Block(labels[i], pos, new Vector3(.122f, .05f, .018f), i == 1 ? 0xa4582b : Deep, true);
                targets[Undo + i] = btn.GetComponent<BoxCollider>();
                buttonText[Undo + i] = Label(labels[i], pos - Vector3.forward * .011f, .0038f, 0xffffff);
            }
            for (int i = 0; i < dots.Length; i++)
            {
                dots[i] = Shape("Pointer " + i, PrimitiveType.Sphere, Vector3.zero, Vector3.one * .012f,
                                i == 0 || i == 3 || i == 4 ? 0xff8e4b : i == 2 ? 0xffffff : 0xc8fb62, false).transform;
                dots[i].gameObject.SetActive(false);
            }
        }

        internal void Arrange(GooseCourse course, bool practice)
        {
            for (int i = Undo; i <= Hint; i++)
            {
                targets[i].gameObject.SetActive(practice);
                buttonText[i].gameObject.SetActive(practice);
            }
            for (int i = 0; i < course.Count; i++)
            {
                Home[i] = new Vector3(course.X(i), course.Y(i), course.Z(i));
                circles[i].transform.localPosition = Home[i] - Vector3.up * .002f;
                float h = course.Y(i);
                stands[i].transform.localPosition = Home[i] - Vector3.up * (.002f + h * .5f);
                stands[i].transform.localScale = new Vector3(scale * .9f, h, scale * .9f);
            }
            landing.transform.localPosition = new Vector3(course.TrayX, .011f, trayZ);
            landing.gameObject.SetActive(course.Level != 0);
            Tray.transform.localPosition = new Vector3(course.TrayX, .092f, trayZ);
            Tray.size = new Vector3(course.Level == 0 ? .60f : .14f, .166f, .105f);
        }

        Vector3 Slot(int i) => new Vector3((i - 3) * .084f, .017f, trayZ);
        internal Vector3 Center(int id) => ((SphereCollider)targets[id]).bounds.center;
        internal float Bottom(int id) => targets[id].bounds.min.y;

        internal void Point(int i, bool show, Vector3 at)
        {
            dots[i].gameObject.SetActive(show);
            if (show) dots[i].position = at;
        }

        internal void Caption(GooseSession s, string message)
        {
            string name = s.Course == null || s.Course.Level == 0 ? "GOOSE COVE" : $"L{s.Course.Level} {s.Course.Side}";
            string mode = s.Practice ? "PRAC" : "TEST";
            title.text = $"{mode}  {name}   {s.Input}   {s.Board.Groups}/{s.Board.Goal}";
            status.text = message;
        }

        internal void Highlight(int cell)
        {
            for (int i = 0; i < BodyCount; i++)
                circles[i].sharedMaterial = art.Paint(cell == i ? Lime : 0x259d99);
        }

        internal void GuideTray(bool inside) => rim.sharedMaterial = art.Paint(inside ? Lime : Gold);

        internal void Refresh(GooseSession s, int[] cells, bool blocked = false)
        {
            for (int i = 0; i < BodyCount; i++)
            {
                var bird = Pieces[i];
                var state = blocked ? GoosePlace.Hidden : s.Board.Place(i);
                bird.gameObject.SetActive(state != GoosePlace.Cleared && state != GoosePlace.Hidden);
                targets[i].enabled = state == GoosePlace.Table;
                circles[cells[i]].gameObject.SetActive(state == GoosePlace.Table);
                stands[cells[i]].gameObject.SetActive(state == GoosePlace.Table && Home[cells[i]].y > .003f);
                if (state == GoosePlace.Table)
                {
                    bird.localRotation = Quaternion.identity;
                    bird.localScale = Vector3.one * scale;
                    bird.localPosition = Home[cells[i]];
                }
            }
            for (int i = 0; i < s.Board.SlotCount; i++)
            {
                var bird = Pieces[s.Board.Slot(i)];
                bird.localScale = Vector3.one * .065f;
                bird.localRotation = Quaternion.identity;
                bird.localPosition = Slot(i);
            }
            Highlight(-1);
            GuideTray(false);
            Physics.SyncTransforms();
        }

        internal bool Inside(Vector3 center)
        {
            Vector3 d = Tray.transform.InverseTransformPoint(center) - Tray.center;
            Vector3 half = Tray.size * .5f;
            return Mathf.Abs(d.x) <= half.x && Mathf.Abs(d.y) <= half.y && Mathf.Abs(d.z) <= half.z;
        }

        internal int RayTarget(Ray ray, out Vector3 point)
        {
            point = ray.GetPoint(.6f);
            float distance = 2;
            int chosen = -1;
            for (int i = 0; i < targets.Length; i++)
            {
                var c = targets[i];
                if (!c.enabled || !c.gameObject.activeInHierarchy ||
                    !c.Raycast(ray, out var hit, distance)) continue;
                distance = hit.distance;
                chosen = i;
                point = hit.point;
            }
            return chosen;
        }

        static Transform Child(string name, Transform parent, Vector3 offset)
        {
            Transform tr = new GameObject(name).transform;
            tr.SetParent(parent, false);
            tr.localPosition = offset;
            return tr;
        }

        TextMesh Label(string text, Vector3 pos, float size, int rgb)
        {
            var label = Child("Text", Root, pos).gameObject.AddComponent<TextMesh>();
            label.font = font;
            label.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            label.fontSize = 56;
            label.characterSize = size;
            label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center;
            label.color = GooseArt.Tone(rgb);
            label.text = text;
            return label;
        }

        Renderer Block(string name, Vector3 pos, Vector3 size, int rgb, bool interact = false)
            => Shape(name, PrimitiveType.Cube, pos, size, rgb, interact);

        Renderer Disc(string name, Vector3 pos, float diameter, int rgb)
            => Shape(name, PrimitiveType.Sphere, pos, new Vector3(diameter, .003f, diameter), rgb, false);

        Renderer Shape(string name, PrimitiveType type, Vector3 pos, Vector3 size, int rgb, bool interact)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var c = go.GetComponent<Collider>();
            c.isTrigger = true;
            c.enabled = interact;
            go.transform.SetParent(Root, false);
            go.transform.localPosition = pos;
            go.transform.localScale = size;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = art.Paint(rgb);
            return renderer;
        }
    }
}
