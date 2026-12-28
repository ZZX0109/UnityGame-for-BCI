using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed partial class PracticeStage
    {
        readonly Camera camera;
        readonly HandRigDriver[] hands;
        internal readonly GloveVisualBinder[] wear = new GloveVisualBinder[2];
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
                skin[i].skinRenderer = GloveVisualBinder.Body(h);
                skin[i].handDriver = h; skin[i].hand = (FingerContactHand)i;
                if(!skin[i].TryResolve(out string reason))throw new System.InvalidOperationException(reason);
                wear[i] = GloveVisualBinder.Mount(h, wrists[i]);
                readers[i]=new SkinReader(skin[i],wrists[i]);
                unconstrained[i]=new SkinReader(skin[i],wrists[i]);
                Debug.Log($"Rig {h.name} parent {h.transform.parent.name} wrist {wrists[i].name} skin {reason}");
            }
            camera = Object.FindObjectOfType<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.88f, .91f, .94f);
            camera.nearClipPlane = .008f;
            camera.farClipPlane = 6;
            camera.fieldOfView = 50;
            QualitySettings.antiAliasing=4;
            QualitySettings.shadowDistance=2f;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.32f, .34f, .40f);
            var light = Object.FindObjectOfType<Light>();
            light.transform.rotation = Quaternion.Euler(56, -34, 0);
            light.intensity = .55f; light.shadowStrength = .32f; light.shadows = LightShadows.Soft; light.shadowBias = .008f; light.shadowNormalBias = .1f;
            var fill = new GameObject("Bounce").AddComponent<Light>();
            fill.type = LightType.Directional; fill.transform.rotation = Quaternion.Euler(35, 145, 0); fill.intensity = .16f;
            var desk = Part("Ash", PrimitiveType.Cube, new Vector3(3, .05f, 3), new Color(1, .97f, .915f));
            desk.position = Vector3.down * .119f;
            var mat = Part("Training mat", PrimitiveType.Cylinder, new Vector3(.63f, .002f, .52f), new Color(.74f, .81f, .84f));
            Rounded(mat); mat.position = new Vector3(0, -.092f, .03f);
            var disc = Part("Inset", PrimitiveType.Cylinder, new Vector3(.622f, .001f, .512f), new Color(.88f, .94f, .94f));
            Rounded(disc); disc.position = mat.position + Vector3.up * .002f;
            target = new GameObject("Training surface").AddComponent<GraspGeometryTarget>();
            ball = Object.Instantiate(Resources.Load<GameObject>("NeuralifePractice/Foam")).transform;
            var foam = ball.GetComponent<Renderer>().material;
            var texture = new Texture2D(256, 256);
            var noise = new System.Random(21);
            for (int i = 0; i < 65536; i++) texture.SetPixel(i % 256, i / 256, Color.Lerp(Color.white, Color.gray, (float)noise.NextDouble() * .26f));
            texture.Apply(); foam.mainTexture = texture; foam.mainTextureScale = new Vector2(3, 2);
            soft=new FoamVisual(ball);CreateMount();
            cup = new GameObject("Cup").transform;
            void Band(float y, float r, float h, Color tint)
            {
                var t = Part("Ceramic", PrimitiveType.Cylinder, new Vector3(r, h * .5f, r), tint);
                Rounded(t);t.SetParent(cup, false); t.localPosition = Vector3.up * y;
            }
            Band(0, .056f, .096f, new Color(.08f, .56f, .58f));
            Band(.047f, .058f, .004f, Color.white);
            Band(.0491f, .051f, .0003f, new Color(.025f, .2f, .26f));
            var lip=Part("Glazed lip",PrimitiveType.Cylinder,Vector3.one,new Color(.79f,.91f,.93f));
            lip.SetParent(cup,false);
            lip.GetComponent<MeshFilter>().sharedMesh=Revolve("Rim",new Vector2(.028f,.042f),new Vector2(.029f,.048f),
                new Vector2(.0285f,.0504f),new Vector2(.027f,.051f),new Vector2(.025f,.05f),new Vector2(.0247f,.046f));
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
            var renderer = skin[side].skinRenderer;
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
            task = info.task; generation++;fixedContact=info.contact && (task==Exercise.Ball||task==Exercise.Opposition);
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
            target.sphereRadiusM = task == Exercise.Opposition ? .016f : .036f;
            var w = wrists[side];
            target.transform.position = w.TransformPoint(task == Exercise.Opposition ? new Vector3((side == 1 ? -1 : 1) * .033f, -.068f, .144f) :
                task == Exercise.Cup ? new Vector3((side == 1 ? 1 : -1) * .021f, -.071f, .090f) : BallPoint());
            target.transform.rotation = cup.rotation = w.rotation * Quaternion.Euler(0, 0, side == 1 ? -90 : 90);
            ball.position = cup.position = target.transform.position;
            ball.localScale=Vector3.one*(2*target.sphereRadiusM);
            soft.Reset(!fixedContact);PlaceMount();
            Contact = "虚拟动作示意"; sampleAt = 0;
            BakeGuide(0);
            PositionCamera();
        }
        public void View() { view = (view + 1) % 3; PositionCamera(); }
        void PositionCamera()
        {
            var center = new Vector3(0, .018f, .09f);
            if(fixedContact && task==Exercise.Opposition && view==0)center.z+=.036f;
            var angle = view == 1 ? new Vector3(side==1?-.36f:.36f, .13f, -.055f) : view == 2 ? new Vector3(0, .2f, -.36f) :
                new Vector3(.102f, .35f, -.162f);
            camera.transform.position = center + angle * (both ? 1.32f : 1);
            camera.transform.LookAt(center);
            camera.transform.position -= camera.transform.right * (both ? .097f : .071f);
        }
    }
}
