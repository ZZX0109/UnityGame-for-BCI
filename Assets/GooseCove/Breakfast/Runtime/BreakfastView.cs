using System;
using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;
using static GooseCove.Breakfast.BreakfastMeshes;

namespace GooseCove.Breakfast
{
    // All generated objects live below the scene root. The rules never depend on a raycast hit
    // against another scene, a GUI repaint or the transform of a real grasped object.
    internal sealed class BreakfastView : IDisposable
    {
        readonly Transform root, cup, toast, box, jam, tray, cupMat, breadMat, aim, guide;
        readonly Transform cupShade, toastShade, boxShade;
        readonly BreakfastModels food = new BreakfastModels();
        readonly Material paint, shade;
        readonly List<Mesh> disposable = new List<Mesh>();
        public Camera Eye { get; }
        public static Vector3 V(Point p) => new Vector3(p.X,p.Y,p.Z)*.001f;
        static Vector3 Mm(float x, float y, float z) => new Vector3(x,y,z)*.001f;

        public BreakfastView(Transform root, Camera existing)
        {
            this.root = root;
            paint = new Material(Resources.Load<Shader>("GooseBreakfast"));
            shade = new Material(Resources.Load<Shader>("BreakfastShade"));
            if (existing) Eye = existing;
            else
            {
                Eye = Child("Breakfast camera").gameObject.AddComponent<Camera>();
                Eye.orthographic = true;
                Eye.nearClipPlane = .01f;
                Eye.farClipPlane = 5;
                Eye.clearFlags = CameraClearFlags.SolidColor;
                Eye.backgroundColor = new Color32(251,220,176,255);
                Eye.transform.localRotation = Quaternion.Euler(42,0,0);
                Eye.transform.localPosition = -(Eye.transform.localRotation * Vector3.forward) * 1.8f;
                Eye.gameObject.AddComponent<AudioListener>();
                var sun = Child("Morning light").gameObject.AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.transform.localRotation = Quaternion.LookRotation(new Vector3(.5f,-.91f,.45f));
                sun.shadows = LightShadows.Soft;
                sun.shadowBias = .02f;
                sun.shadowNormalBias = .15f;
                sun.shadowStrength = .74f;
                sun.shadowCustomResolution = 2048;
                Fit();
                Cafe();
            }
            tray = food.Tray(root);
            cup = food.Cup(root);
            toast = food.Bread(root);
            jam = food.Jam(root);
            box = food.Box(root);
            cupShade = Shadow(161,149);
            toastShade = Shadow(211,188);
            boxShade = Shadow(295,188);
            var j = Shadow(151,146);
            j.SetParent(jam,false);
            j.localPosition = Mm(6,1,1);
            var t = Shadow(560,355);
            t.SetParent(tray,false);
            t.localPosition = Mm(6,.8f,-6);
            cupMat = Mat(false);
            breadMat = Mat(true);
            var ring = new BreakfastMeshes();
            ring.Band(85,85,42,0,3,0x167f68);
            ring.Band(90,90,44,.1f,2,0xfffdd7);
            aim = Shape("Landing guide",ring);
            var arrow = new BreakfastMeshes();
            for (int i=0;i<3;i++)
            {
                int x = i*28;
                int c = i == 0 ? 0x126b69 : i == 1 ? 0x348b78 : 0x79ad81;
                foreach (int d in new[]{-1,1})
                    arrow.Cap(new[]{new Vector3(x,0,17*d), new Vector3(x+11,0,17*d),
                        new Vector3(x+28,0,0), new Vector3(x+17,0,0)}, c,0,d<0);
            }
            guide = Shape("Push direction",arrow);
        }

        public void Fit() => Eye.orthographicSize = Max(.314f, .557f / Eye.aspect);

        Transform Child(string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(root,false);
            return t;
        }

        Transform Shape(string name, BreakfastMeshes b)
        {
            var t = Child(name);
            var mesh = b.Build(name);
            disposable.Add(mesh);
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = t.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = paint;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return t;
        }

        Transform Shadow(int w,int h)
        {
            var t = GameObject.CreatePrimitive(PrimitiveType.Quad).transform;
            t.SetParent(root,false);
            t.name = "Contact";
            UnityEngine.Object.Destroy(t.GetComponent<Collider>());
            t.localScale = Mm(w,h,1);
            t.localRotation = Quaternion.Euler(90,0,0);
            t.GetComponent<Renderer>().sharedMaterial = shade;
            return t;
        }

        void Cafe()
        {
            var cloth = new BreakfastMeshes();
            const int size=50;
            for (int x=-1200;x<1200;x+=size)
            for (int z=-900;z<900;z+=size)
            {
                int check = ((x/size)&1) + ((z/size)&1);
                cloth.Cap(new[]{new Vector3(x,-43,z),new Vector3(x+size,-43,z),
                    new Vector3(x+size,-43,z+size),new Vector3(x,-43,z+size)},
                    check==0 ? 0xfff5db : check==1 ? 0xf5c5a4 : 0xe99777);
            }
            Shape("Gingham linen",cloth);
            var b = new BreakfastMeshes();
            b.Loft(true,0,(Round(1012,552,66,-43),0x8f4e2b),(Round(1030,572,76,-34),0xb56834),
                (Round(1030,572,76,-17),0xcd7e42),(Round(1027,569,75,-11),0xeda661),
                (Round(1017,559,71,-4),0xffd895),(Round(1001,543,63,-.5f),0xf3b876),
                (Round(984,526,54,-.1f),0xffda9e));
            var rng = new System.Random(328);
            for (int i=0;i<218;i++)
            {
                int x = rng.Next(-443,444), z = rng.Next(-246,247);
                b.Spot(x,0,z,rng.Next(7,Min(133,465-Abs(x))),rng.Next(2,14)*.11f,
                    rng.Next(-2,3)*.24f, i%3==0 ? 0xffe2ab : 0xf8cc90,12);
            }
            for (int k=-2;k<=2;k++)
            {
                float z = k*103+17;
                b.Spot(0,.06f,z,468,.8f,0,0xf3c185);
                b.Spot(0,.06f,z+1.6f,468,.9f,0,0xffe6ae);
            }
            b.Band(978,520,50,.18f,2,0xd79457);
            b.Band(970,512,46,.2f,1.7f,0xffeabd);
            for(int i=0;i<4;i++)
            {
                int x=(i%2==0?1:-1)*449,z=(i<2?1:-1)*218;
                b.Spot(x,.3f,z,9,9,0,0xd99c5a);
                b.Spot(x,.4f,z,7,7,0,0xf6be70);
                b.Spot(x-2,.45f,z+2,3,2,0,0xffe0a3);
            }
            Shape("Honey maple",b);
            // A paper doily with a double-stitched edge under the serving tray.
            var mat = new BreakfastMeshes();
            mat.Cap(Round(413,270,53,.25f),0x508e78);
            mat.Cap(Round(408,265,51,.4f),0x98c4a0);
            mat.Band(395,252,45,.55f,2,0xfff2ca);
            for(int k=-8;k<=8;k++)
                foreach (int s in new[]{-1,1}) mat.Spot(k*18,.65f,s*118,5,1.2f,0,0xe9efd0,8);
            Shape("Sage cloth",mat).localPosition=Mm(244,0,-61);

            // Sprigs around the board are decorative and have no pick geometry.
            for(int s=-1;s<=1;s+=2)
            {
                var stem = new BreakfastMeshes();
                for (int i=0;i<8;i++)
                {
                    float x = i * 15, z = i * 9;
                    stem.Spot(x,i*.5f,z,31,11,i%2==0 ? -57 : 4,i%2==0 ? 0x417b52 : 0x74a35a);
                    stem.Spot(x,i*.5f+.1f,z,21,.9f,i%2==0 ? -57 : 4,0xa8c778);
                }
                for(int j=0;j<2;j++)
                {
                    int x=33+j*51,z=37-j*22;
                    for (int i=0;i<8;i++)
                        stem.Spot(x+13*Cos(i*PI/4),5,z+13*Sin(i*PI/4),13,7,-45*i,0xfff7e5);
                    stem.Spot(x,5.3f,z,10,10,0,0xffb42b);
                }
                var leaves=Shape("Daisies", stem);
                leaves.localPosition=Mm(506*s,8,212*s);
                leaves.localRotation=Quaternion.Euler(0,s>0?195:15,0);
            }
        }

        Transform Mat(bool bread)
        {
            var b = new BreakfastMeshes();
            if (bread)
            {
                b.Cap(Round(134,138,22,0),0xfff0c7);
                b.Band(127,131,19,.25f,3,0xc8813c);
                b.Cap(Round(66,73,10,.4f),0xedb86f);
                b.Spot(0,.5f,20,40,23,0,0xedb86f);
                b.Spot(0,.6f,0,16,16,20,0xffeba6,4);
            }
            else
            {
                b.Spot(0,0,0,67,67,0,0xe8f8e0,64);
                b.Band(128,128,63,.3f,3,0x2f917f);
                b.Spot(25,.4f,0,18,15,0,0x59af98);
                b.Spot(25,.5f,0,12,8,0,0xe8f8e0);
                b.Spot(-6,.6f,0,32,32,0,0x59af98,48);
                b.Spot(-6,.7f,0,24,24,0,0xe8f8e0,48);
                b.Spot(-6,.8f,0,20,20,0,0x59af98,48);
            }
            return Shape(bread?"Toast slot":"Coffee slot",b);
        }

        public void Draw(BreakfastOrder g,bool hints)
        {
            tray.localPosition = V(g.Tray);
            box.localPosition = V(g.Box);
            jam.localPosition = V(g.Jam);
            bool hasCup = g.Count > 0;
            cup.localPosition = V(g.Target == Food.Cup ? g.Position : g.Area(Food.Cup));
            toast.localPosition = V(g.Target == Food.Bread ? g.Position : g.Bread);
            cupMat.localPosition = V(g.Area(Food.Cup)) + Vector3.up*.001f;
            breadMat.localPosition = V(g.Area(Food.Bread)) + Vector3.up*.001f;
            cupMat.gameObject.SetActive(!hasCup || g.Level == 0);
            breadMat.gameObject.SetActive(g.Level == 3 && g.Count < 2);
            ShadowAt(cupShade,cup);
            ShadowAt(toastShade,toast);
            ShadowAt(boxShade,box);
            bool marked = g.State == Step.Holding && g.Lifted && hints;
            aim.gameObject.SetActive(marked);
            if (marked) aim.localPosition = Floor(V(g.Position)) + Vector3.up*.003f;
            guide.gameObject.SetActive(hints && g.Blocked && !g.Terminal);
            guide.localPosition = V(g.Box.Right(95).Up(2));
        }

        Vector3 Floor(Vector3 v)
        {
            var t=tray.localPosition;
            v.y = Abs(v.x-t.x)<.17f && Abs(v.z-t.z)<.10f ? .0145f : .0015f;
            return v;
        }
        void ShadowAt(Transform sh,Transform item) =>
            sh.localPosition = Floor(item.localPosition) + Mm(4,0,-3);

        Ray LocalRay(Vector2 mouse)
        {
            Ray r=Eye.ScreenPointToRay(mouse);
            return new Ray(root.InverseTransformPoint(r.origin),root.InverseTransformDirection(r.direction));
        }
        public Vector3 Pointer(Vector2 mouse, float y)
        {
            Ray r=LocalRay(mouse);
            return Abs(r.direction.y)<.001f ? Vector3.one*5 : r.GetPoint((y-r.origin.y)/r.direction.y);
        }

        public Food Pick(Vector2 mouse)
        {
            Ray ray=LocalRay(mouse);
            float min=100;
            Food choice=Food.None;
            void Test(Transform t, Food item, Vector3 offset, Vector3 size, float radius=0)
            {
                var c=t.localPosition+offset;
                if (!new Bounds(c,size).IntersectRay(ray,out float d) || d>=min) return;
                if (radius>0)
                {
                    // Closest point of ray within the cap heights of this upright cylinder.
                    var p = ray.GetPoint(d) - c;
                    var v = ray.direction;
                    float k = Clamp(-(p.x*v.x+p.z*v.z)/Max(.00001f,v.x*v.x+v.z*v.z),0,
                        size.y/Max(.00001f,Abs(v.y)));
                    p += v*k;
                    if (Abs(p.y)>size.y*.5f+.0001f || p.x*p.x+p.z*p.z>radius*radius) return;
                }
                min=d;
                choice=item;
            }
            Test(box,Food.Box,Mm(0,49,0),Mm(156,98,88));
            Test(cup,Food.Cup,Mm(0,48.5f,0),Mm(88,97,88),.044f);
            Test(cup,Food.Cup,Mm(54,48,0),Mm(27,51,15));
            Test(toast,Food.Bread,Mm(0,17,0),Mm(112,35,114));
            Test(jam,Food.Jam,Mm(0,45,0),Mm(80,90,80),.04f);
            return choice;
        }

        public void Dispose()
        {
            food.Dispose();
            foreach (var m in disposable) UnityEngine.Object.Destroy(m);
            UnityEngine.Object.Destroy(paint);
            UnityEngine.Object.Destroy(shade);
        }
    }
}
