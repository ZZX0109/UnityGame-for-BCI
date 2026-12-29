using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    // One vertex-painted mesh per moving assembly. All dimensions are in metres.
    // A ring profile revolves around an axis or lofts through superelliptic sections.
    internal sealed partial class E50ModelMesh
    {
        readonly List<Vector3> points = new List<Vector3>();
        internal int VertexCount => points.Count;
        readonly List<int> triangles = new List<int>();
        readonly List<Color32> colours = new List<Color32>();
        readonly List<Vector2> circle = new List<Vector2>(48);

        public struct Ring
        {
            public readonly float offset, x, z, shift, wrap;
            public Ring(float offset, float x, float z, float shift = 0, float wrap = 0)
            {
                this.offset = offset;
                this.x = x;
                this.z = z;
                this.shift = shift;
                this.wrap = wrap;
            }
            public Ring(float offset, float radius) : this(offset, radius, radius) {}
        }

        void Point(Vector3 pos, Color32 paint)
        {
            points.Add(pos);
            colours.Add(paint);
        }

        void Tri(int a, int b, int c)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }

        void Cap(int start, int count, bool top, Vector3 centre, Color32 paint)
        {
            int index = points.Count;
            Point(centre, paint);
            // Duplicate the boundary so the hub faces keep their own normals.
            for(int j = 0; j < count; j++) Point(points[start+j],paint);
            for(int j = 0; j < count; j++)
            {
                int a = index+1+j, b = index+1+(j+1)%count;
                Tri(index, top ? a : b, top ? b : a);
            }
        }

        static float Super(float v, float e)
        {
            if (Mathf.Abs(v) < .00001f) return 0f;
            return Mathf.Sign(v)*Mathf.Pow(Mathf.Abs(v), e);
        }

        void Skin(Vector3 origin, Vector3 axis, Vector3 u, Vector3 v, Color32 paint,
            bool hollow, int count, float exponent, Ring[] rings)
        {
            int first = points.Count;
            circle.Clear();
            for(int j = 0; j < count; j++)
            {
                float theta = 2*Mathf.PI*j/count;
                float x = Mathf.Cos(theta), z = Mathf.Sin(theta);
                if(exponent != 1) { x = Super(x,exponent); z = Super(z,exponent); }
                circle.Add(new Vector2(x,z));
            }
            foreach(Ring r in rings)
            {
                Vector3 c = origin+axis*r.offset-v*r.shift;
                foreach(var p in circle)
                {
                    Point(c+u*(p.x*r.x)+v*(p.y*r.z-r.wrap*p.x*p.x), paint);
                }
            }
            int RingStart(int layer) => first+layer*count;
            for(int layer = 0; layer < rings.Length-(hollow ? 0 : 1); layer++)
            {
                int a = RingStart(layer), b = RingStart((layer+1)%rings.Length);
                for(int j = 0; j < count; j++)
                {
                    int k = (j+1)%count;
                    Tri(a+j,a+k,b+k);
                    Tri(a+j,b+k,b+j);
                }
            }
            if(!hollow)
            {
                int hi = rings.Length-1;
                Vector3 Centre(Ring r) => origin+axis*r.offset-v*r.shift;
                Cap(first,count,false,Centre(rings[0]),paint);
                Cap(RingStart(hi),count,true,Centre(rings[hi]),paint);
            }
        }

        public void Turn(Vector3 centre, Vector3 direction, Color32 paint, int count,
            bool hollow, params Ring[] rings)
        {
            Vector3 n = direction.normalized;
            Vector3 guide = Mathf.Abs(n.y)<.92f ? Vector3.up : Vector3.forward;
            Vector3 u = Vector3.Cross(n,guide).normalized;
            Skin(centre,n,u,Vector3.Cross(n,u),paint,hollow,count,1,rings);
        }

        public void Rod(Vector3 a, Vector3 b, float radius, Color32 paint, int sides=12)
        {
            Vector3 segment=b-a;
            if(segment.sqrMagnitude<1e-10f)return;
            Turn(a,segment,paint,sides,false,new Ring(0,radius),new Ring(segment.magnitude,radius));
        }

        public void Loft(Vector3 centre, Color32 paint, float exponent, params Ring[] rows)
        {
            Skin(centre,Vector3.up,Vector3.right,Vector3.back,paint,false,28,exponent,rows);
        }

        public void Panel(Vector3 centre, Vector3 size, Color32 paint, float bevel=.004f,
            Quaternion? rotation=null, int count=12)
        {
            var q=rotation??Quaternion.identity;
            Vector3 h=size*.5f;
            float b=Mathf.Min(bevel,.87f*Mathf.Min(h.x,Mathf.Min(h.y,h.z)));
            var rows = new[] {
                new Ring(-h.y,h.x-b,h.z-b), new Ring(-h.y+b,h.x,h.z),
                new Ring(h.y-b,h.x,h.z), new Ring(h.y,h.x-b,h.z-b)
            };
            Skin(centre,q*Vector3.up,q*Vector3.right,q*Vector3.back,paint,false,count,.30f,rows);
        }

        public Mesh Finish(Transform owner, Material material)
        {
            var m = new Mesh { name="E50 " + owner.name };
            if(points.Count>65535) m.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(points);
            m.SetColors(colours);
            m.SetTriangles(triangles,0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            owner.gameObject.AddComponent<MeshFilter>().sharedMesh=m;
            var mr=owner.gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial=material;
            mr.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows=true;
            mr.lightProbeUsage=UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage=UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return m;
        }
    }
}
