using System;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    // A tabletop food press with two guided cross-sections. The same planes
    // define the visual seams, mesh end caps, collision hulls and stroke test.
    internal sealed class SliceTask : IDailyTask
    {
        const float BoardTop = .016f;
        static readonly Vector3 BoardCenter = new Vector3(-.05f,BoardTop,0);
        static readonly Color Gold = new Color(.96f,.62f,.18f);
        static readonly Color Teal = new Color(.03f,.63f,.65f);
        static readonly float[] Planes = { .038f, -.012f };
        const float SlotHalfWidth = .005f;
        static readonly Mesh[] Sections = new Mesh[3];
        Rigidbody potato, press;
        readonly Rigidbody[] pieces = new Rigidbody[2];
        readonly FixedJoint[] joints = new FixedJoint[2];
        readonly GameObject[] guides = new GameObject[2];
        readonly Stroke stroke = new Stroke();
        int cuts;
        float rest;
        bool done;

        // Position of the working edge in the target section frame. Touching
        // the surface, entering from below or jumping across a gap never cuts.
        internal sealed class Stroke
        {
            internal bool Active { get; private set; }
            internal float Travel { get; private set; }
            float previous, highestStart;
            int downwardSamples;
            internal bool Step(Vector3 local, bool valid, bool unsafeContact)
            {
                if (!valid || unsafeContact || Mathf.Abs(local.x)>.005f ||
                    Mathf.Abs(local.z)>.014f || local.y<-.039f ||
                    (Active && (Mathf.Abs(previous-local.y)>.024f ||
                                local.y>highestStart-Travel+.005f)))
                {
                    Active = false;
                    Travel = 0;
                    return false;
                }
                if (local.y>=.034f)
                {
                    Active = true;
                    highestStart = previous = local.y;
                    downwardSamples = 0;
                    Travel = 0;
                    return false;
                }
                if (!Active) return false;
                if (local.y < previous-.0001f) downwardSamples++;
                previous = local.y;
                Travel = Mathf.Max(Travel,highestStart-local.y);
                if (local.y>-.027f || downwardSamples<3) return false;
                Active = false;
                return true;
            }
        }

        // Sample a closed ellipsoid between two planes. Four axial bands and
        // 16-sided rings keep each convex cooking hull below the Unity limit.
        internal static Mesh Section(float from, float to)
        {
            const int n = 16, bands = 4;
            int left = (bands+1)*n, right = left+1;
            var vertices = new Vector3[left+2];
            var triangles = new int[(bands+1)*6*n];
            var tex = new Vector2[vertices.Length];
            int t = 0;
            for (int i=0; i<=bands; i++)
            {
                float x = Mathf.Lerp(from,to,i/(float)bands);
                float radius = Mathf.Sqrt(Mathf.Max(0,1f-x*x/(.092f*.092f)));
                for (int j=0; j<n; ++j)
                {
                    float angle = j*2f*Mathf.PI/n;
                    int a = i*n+j, b = i*n+(j+1)%n;
                    vertices[a] = new Vector3(x, Mathf.Max(-.031f,.034f*radius*Mathf.Cos(angle)),
                                             .041f*radius*Mathf.Sin(angle));
                    tex[a] = new Vector2(x/.184f+.5f,j/(float)n);
                    if (i==0)
                    {
                        triangles[t++]=left; triangles[t++]=b; triangles[t++]=a;
                        triangles[t++]=right; triangles[t++]=a+bands*n; triangles[t++]=b+bands*n;
                    }
                    if (i==bands) continue;
                    triangles[t++]=a; triangles[t++]=b; triangles[t++]=a+n;
                    triangles[t++]=a+n; triangles[t++]=b; triangles[t++]=b+n;
                }
            }
            vertices[left] = Vector3.right*from;
            vertices[right] = Vector3.right*to;
            var mesh = new Mesh { name="Potato section",vertices=vertices,triangles=triangles,uv=tex };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static MeshCollider AddSection(DailyWorld w, Rigidbody body, int index, float from, float to)
        {
            var part = w.Part(body.transform,PrimitiveType.Cube,"Potato section",Vector3.zero,Vector3.one,Gold,false);
            if (!Sections[index]) Sections[index] = Section(from,to);
            var mesh = Sections[index];
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            var col = part.AddComponent<MeshCollider>();
            col.convex = true;
            col.sharedMesh = mesh;
            col.contactOffset = .0006f;
            return col;
        }

        public void Build(DailyWorld w)
        {
            var board = w.Part(w.Root,PrimitiveType.Cube,"Board", BoardCenter-Vector3.up*(BoardTop*.5f),
                new Vector3(.395f,BoardTop,.20f),new Color(.58f,.30f,.17f));
            board.GetComponent<Collider>().contactOffset = .0006f;
            Vector3 origin = BoardCenter+Vector3.up*.032f;
            potato = w.Body(1,"Potato",origin,.104f);
            w.Grip(1,AddSection(w,potato,2,-.087f,Planes[1]-SlotHalfWidth));
            for (int i=0; i<2; i++)
            {
                var piece = pieces[i] = w.Body(3+i,"Slice "+(i+1),origin,.05f);
                AddSection(w,piece,i,Planes[i]+SlotHalfWidth,i==0 ? .087f : Planes[0]-SlotHalfWidth);
                joints[i] = piece.gameObject.AddComponent<FixedJoint>();
                joints[i].connectedBody = potato;
                var guide = guides[i] = w.Part(potato.transform, PrimitiveType.Cylinder, "Guide "+(i+1),
                    Vector3.right*Planes[i],new Vector3(i==0?.061f:.065f,SlotHalfWidth*2+.001f,
                                                        i==0?.074f:.080f),new Color(1f,.87f,.40f),false);
                guide.transform.localRotation = Quaternion.Euler(0,0,90);
            }
            // Feet keep the paddle upright on the table and outside the food.
            press = w.Body(2,"Food press",new Vector3(.212f,.002f,0),.105f);
            var handle = w.Part(press.transform, PrimitiveType.Cylinder,"Grip",Vector3.up*.093f,
                new Vector3(.03f,.14f,.03f),Teal);
            handle.transform.localRotation = Quaternion.Euler(90,0,0);
            w.Grip(2,handle.GetComponent<Collider>());
            var edge = w.Part(press.transform, PrimitiveType.Cube,"Press plate",Vector3.up*.042f,
                new Vector3(.0016f,.084f,.124f),new Color(.56f,.88f,.85f));
            edge.GetComponent<Collider>().contactOffset=.0005f;
            for (int i=-1;i<=1;i+=2)
                w.Part(press.transform, PrimitiveType.Cube,"Foot",new Vector3(0,.005f,i*.065f),
                    new Vector3(.046f,.01f,.01f),Teal).GetComponent<Collider>().contactOffset=.0005f;
        }

        public TaskResult Tick(DailyWorld w, float dt)
        {
            Vector3 p = w.Root.InverseTransformPoint(potato.position)-BoardCenter;
            bool stable = Mathf.Abs(p.x)<.105f && Mathf.Abs(p.z)<.051f && Mathf.Abs(p.y-.031f)<.008f &&
                potato.velocity.magnitude<.07f && potato.angularVelocity.magnitude<.8f &&
                Vector3.Dot(potato.transform.up,Vector3.up)>.98f;
            bool hazard = false;
            foreach (var tip in w.Tips)
            {
                var offset = press.transform.InverseTransformPoint(tip);
                offset.z -= Mathf.Clamp(offset.z,-.062f,.062f);
                if (offset.sqrMagnitude < .015f*.015f) hazard = true;
            }
            int index = Mathf.Min(cuts,1);
            Vector3 local = potato.transform.InverseTransformPoint(press.position)-Vector3.right*Planes[index];
            float normal = Mathf.Abs(Vector3.Dot(press.transform.right,potato.transform.right));
            bool aligned = normal>.994f && Vector3.Dot(press.transform.up,potato.transform.up)>.995f;
            if (cuts<2 && stroke.Step(local,w.BothHeld && stable && aligned,hazard))
            {
                ObjectDestroy(joints[cuts]);
                guides[cuts].SetActive(false);
                pieces[cuts].AddForce(potato.transform.right*.08f,ForceMode.VelocityChange);
                cuts++;
            }
            bool separated = cuts==2 && !joints[0] && !joints[1] &&
                             pieces[0].worldCenterOfMass.y>=w.Root.position.y &&
                             pieces[1].worldCenterOfMass.y>=w.Root.position.y;
            bool placed = separated && !w.Held(2) && w.Released(2) &&
                press.velocity.sqrMagnitude<.001f && press.angularVelocity.sqrMagnitude<.04f &&
                Mathf.Abs(press.position.y-w.Root.position.y)<.024f;
            rest = placed ? rest+dt : 0;
            done |= rest>.3f;
            string metrics = FormattableString.Invariant($"cuts={cuts},separated={separated},stable={stable},guard={hazard},guide_x_mm={Planes[index]*1000:F1},offset_mm={local.x*1000:F1},edge_y_mm={local.y*1000:F1},travel_mm={stroke.Travel*1000:F1}");
            if (done) return new TaskResult("complete","完成两片切分",metrics,true);
            if (hazard) return new TaskResult("guard","指尖离开压片区，抬起后重试",metrics);
            if (cuts==2) return new TaskResult("place","把压切器放回桌面并松手",metrics);
            if (!w.BothHeld) return new TaskResult("hold","一手稳住左端，另一手握住青色手柄",metrics);
            if (!stable) return new TaskResult("steady","把土豆平放在板上并保持稳定",metrics);
            return stroke.Active ? new TaskResult("stroke","沿浅色槽向下压到底",metrics) :
                new TaskResult("align",$"抬起压切器，对准最右侧浅色槽  {cuts}/2",metrics);
        }

        static void ObjectDestroy(UnityEngine.Object obj)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
