using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed class PracticeStage
    {
        readonly Camera camera;
        readonly HandRigDriver[] hands;
        readonly Transform[] wrists = new Transform[2];
        readonly ElenaSkinContactSampler[] skin = new ElenaSkinContactSampler[2];
        readonly Transform ball, cup;
        readonly GraspGeometryTarget target;
        readonly GameObject guide;
        readonly Mesh shape = new Mesh();
        readonly GloveRehabRuntime owner;
        public string Contact { get; private set; } = "";
        public bool Guide;
        int view, side;
        bool both;
        Exercise task;
        float sampleAt;
        readonly float[] sampled = new float[5];

        public PracticeStage(GloveRehabRuntime runtime)
        {
            owner = runtime;
            hands = new[] { runtime.leftDriver, runtime.rightDriver };
            for (int i = 0; i < 2; i++)
            {
                var h = hands[i];
                var wrist = h.transform;
                while (wrist.parent && !wrist.name.ToLowerInvariant().Contains("wrist")) wrist = wrist.parent;
                wrists[i] = wrist.parent ? wrist : h.transform;
                skin[i] = h.gameObject.AddComponent<ElenaSkinContactSampler>();
                skin[i].handDriver = h; skin[i].hand = (FingerContactHand)i;
                skin[i].TryResolve(out string reason);
                Debug.Log($"Rig {h.name} parent {h.transform.parent.name} wrist {wrists[i].name} skin {reason}");
            }
            camera = Object.FindObjectOfType<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.88f, .91f, .94f);
            camera.nearClipPlane = .008f;
            camera.farClipPlane = 6;
            camera.fieldOfView = 50;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.32f, .34f, .40f);
            var light = Object.FindObjectOfType<Light>();
            light.transform.rotation = Quaternion.Euler(56, -34, 0);
            light.intensity = .55f; light.shadowStrength = .44f; light.shadows = LightShadows.Soft; light.shadowBias = .008f; light.shadowNormalBias = .1f;
            var fill = new GameObject("Bounce").AddComponent<Light>();
            fill.type = LightType.Directional; fill.transform.rotation = Quaternion.Euler(35, 145, 0); fill.intensity = .16f;
            var desk = Part("Ash", PrimitiveType.Cube, new Vector3(3, .05f, 3), new Color(1, .97f, .915f));
            desk.position = Vector3.down * .119f;
            var mat = Part("Training mat", PrimitiveType.Cylinder, new Vector3(.63f, .002f, .52f), new Color(.74f, .81f, .84f));
            mat.position = new Vector3(0, -.092f, .03f);
            var disc = Part("Inset", PrimitiveType.Cylinder, new Vector3(.622f, .001f, .512f), new Color(.88f, .94f, .94f));
            disc.position = mat.position + Vector3.up * .002f;
            target = new GameObject("Training surface").AddComponent<GraspGeometryTarget>();
            ball = Object.Instantiate(Resources.Load<GameObject>("NeuralifePractice/Foam")).transform;
            var foam = ball.GetComponent<Renderer>().material;
            var texture = new Texture2D(256, 256);
            var noise = new System.Random(21);
            for (int i = 0; i < 65536; i++) texture.SetPixel(i % 256, i / 256, Color.Lerp(Color.white, Color.gray, (float)noise.NextDouble() * .26f));
            texture.Apply(); foam.mainTexture = texture; foam.mainTextureScale = new Vector2(3, 2);
            cup = new GameObject("Cup").transform;
            void Band(float y, float r, float h, Color tint)
            {
                var t = Part("Ceramic", PrimitiveType.Cylinder, new Vector3(r, h * .5f, r), tint);
                t.SetParent(cup, false); t.localPosition = Vector3.up * y;
            }
            Band(0, .056f, .096f, new Color(.08f, .56f, .58f));
            Band(.047f, .058f, .004f, Color.white);
            Band(.0491f, .051f, .0003f, new Color(.025f, .2f, .26f));
            Band(-.046f, .057f, .003f, Color.white);
            for (int i = -2; i <= 2; i++) Band(i * .005f, .0566f, .0012f, new Color(.32f, .79f, .76f));
            guide = new GameObject("Target silhouette", typeof(MeshFilter), typeof(MeshRenderer));
            guide.GetComponent<MeshFilter>().sharedMesh = shape;
            var ghost = guide.GetComponent<MeshRenderer>();
            ghost.sharedMaterial = new Material(Resources.Load<Shader>("NeuralifePractice/Guide"));
            ghost.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            guide.SetActive(false);
        }

        // Bake the reference once in setup, before input resumes. No second live rig or scoring source.
        public void BakeGuide(int finger)
        {
            var driver = hands[side];
            var renderer = driver.GetComponentInChildren<SkinnedMeshRenderer>();
            guide.transform.SetParent(renderer.transform, false);
            var saved = (float[])owner.Channels(side).Clone();
            var goal = new GloveFrame { Hand = side == 1 ? SeatedHandSide.Right : SeatedHandSide.Left };
            for (int i = 0; i < 5; i++)
                goal.Bend[i] = task == Exercise.Finger ? (i == finger ? 1 : 0) : task == Exercise.Opposition && i > 1 ? 0 : task == Exercise.Cup ? .66f : 1;
            owner.PoseChannels(goal);
            renderer.BakeMesh(shape, true);
            shape.RecalculateBounds();
            System.Array.Copy(saved, owner.Channels(side), 20);
            driver.SetControls(saved);
        }
        static Transform Part(string name, PrimitiveType type, Vector3 scale, Color color)
        {
            var part = GameObject.CreatePrimitive(type); part.name = name;
            Object.Destroy(part.GetComponent<Collider>());
            part.transform.localScale = scale;
            var m = part.GetComponent<Renderer>().material;
            m.color = color; m.SetFloat("_Glossiness", .19f);
            return part.transform;
        }
        public void Setup(SessionInfo info)
        {
            side = info.hand == SeatedHandSide.Right ? 1 : 0;
            both = info.task == Exercise.Both || info.kind == InputKind.Mirror;
            task = info.task;
            for (int i = 0; i < 2; i++)
            {
                float sign = i == 0 ? -1 : 1;
                wrists[i].gameObject.SetActive(both || side == i);
                wrists[i].position = new Vector3(both ? sign * .12f : 0, 0, 0);
                wrists[i].rotation = Quaternion.Euler(0, -sign * 11, sign * 148);
            }
            ball.gameObject.SetActive(task == Exercise.Ball || task == Exercise.Opposition);
            cup.gameObject.SetActive(task == Exercise.Cup);
            target.shape = task == Exercise.Cup ? GraspGeometryTarget.SurfaceShape.Cylinder : GraspGeometryTarget.SurfaceShape.Sphere;
            target.cylinderHeightM = .096f; target.cylinderRadiusM = .028f;
            target.sphereRadiusM = task == Exercise.Opposition ? .014f : .036f;
            var w = wrists[side];
            target.transform.position = w.TransformPoint(task == Exercise.Opposition ? new Vector3((side == 1 ? -1 : 1) * .031f, -.068f, .146f) :
                task == Exercise.Cup ? new Vector3((side == 1 ? 1 : -1) * .021f, -.071f, .090f) : FoamCenter(side, 0));
            target.transform.rotation = cup.rotation = w.rotation * Quaternion.Euler(0, 0, side == 1 ? -90 : 90);
            ball.position = cup.position = target.transform.position;
            Contact = "虚拟动作示意"; sampleAt = 0;
            BakeGuide(0);
            PositionCamera();
        }
        public void View() { view = (view + 1) % 3; PositionCamera(); }
        void PositionCamera()
        {
            var center = new Vector3(0, .018f, .09f);
            var angle = view == 1 ? new Vector3(.38f, .15f, -.025f) : view == 2 ? new Vector3(0, .2f, -.36f) :
                new Vector3(.102f, .35f, -.162f);
            camera.transform.position = center + angle * (both ? 1.32f : 1);
            camera.transform.LookAt(center);
            camera.transform.position -= camera.transform.right * (both ? .097f : .071f);
        }
        // Wrist-local support measured on the open-to-flexed Elena palm. This is
        // a foam visual model only. It never writes to the wrist or to the score.
        static Vector3 FoamCenter(int side, float bend) => new Vector3(
            side == 1 ? .005f : -.005f, -.0611f - .0036f * bend * bend, .090f + .0022f * bend);

        public void Draw(float[] pose)
        {
            float compression = Mathf.Max(pose);
            if (task == Exercise.Ball)
                ball.position = target.transform.position = wrists[side].TransformPoint(FoamCenter(side, compression));
            target.sphereRadiusM = task == Exercise.Opposition ? .014f : .036f - .004f * compression;
            ball.localScale = 2 * target.sphereRadiusM * Vector3.one;
            if (guide.activeSelf != Guide) guide.SetActive(Guide);
            if (Time.unscaledTime < sampleAt) return;
            bool changed = sampleAt == 0;
            for (int i = 0; i < 5; i++) changed |= Mathf.Abs(sampled[i] - pose[i]) > .00005f;
            if (!changed) return;
            System.Array.Copy(pose, sampled, 5);
            sampleAt = Time.unscaledTime + .10f;
            if (!ball.gameObject.activeSelf && !cup.gameObject.activeSelf) { Contact = "手型估算"; return; }
            if (skin[side].TrySampleAllClosestSurfaces(target, out var samples))
            {
                float a = samples[0].Surface.SignedDistanceM * 1000, b = samples[1].Surface.SignedDistanceM * 1000;
                Contact = $"虚拟表面间距   拇指 {a:F1}   食指 {b:F1} mm";
            }
            else Contact = "表面接触待验证";
        }
    }
}
