using System;
using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    // Immutable two-sided surface in SI physics coordinates. No convexification,
    // automatic hole filling or inside/outside classification. Rigid poses transform the query. Rebuild only for topology or scale changes.
    public sealed class TriangleSurface
    {
        const float Epsilon=2e-7f;
        const int LeafSize=6;
        readonly Vector3[] points;
        readonly Face[] faces;
        readonly Node root;
        readonly List<int>[] vertexLinks;
        readonly Dictionary<(int,int),List<int>> edges=new Dictionary<(int,int),List<int>>();
        public int TriangleCount=>faces.Length;

        struct Face
        {
            public int a,b,c,id;
            public Vector3 n,centroid;
        }

        sealed class Node
        {
            public Vector3 min,max;
            public int first,count;
            public Node left,right;
        }

        sealed class ByCenter : IComparer<Face>
        {
            readonly int axis;
            public ByCenter(int axis){this.axis=axis;}
            public int Compare(Face l,Face r)
            {
                int order=l.centroid[axis].CompareTo(r.centroid[axis]);
                return order==0?l.id.CompareTo(r.id):order;
            }
        }
        static readonly ByCenter[] Order={new ByCenter(0),new ByCenter(1),new ByCenter(2)};

        static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        static (int,int) Key(int a,int b)=>a<b?(a,b):(b,a);
        void Connect(int a,int b,int c)
        {
            // At a vertex, only immediate neighbours can invalidate its Voronoi region.
            var links=vertexLinks[a]??(vertexLinks[a]=new List<int>());
            links.Add(b);links.Add(c);
            var edge=Key(a,b);
            if(!edges.TryGetValue(edge,out var list))edges.Add(edge,list=new List<int>(2));
            list.Add(c);
        }

        // Explicit transform includes any required scale, axis and handedness change.
        public static TriangleSurface FromMesh(Mesh mesh,Matrix4x4 localToPhysics)
        {
            if(!mesh)throw new ArgumentNullException(nameof(mesh));
            if(!mesh.isReadable)throw new ArgumentException("Mesh needs CPU read access");
            for(int i=0;i<16;i++)
                if(!float.IsFinite(localToPhysics[i]))throw new ArgumentException("Nonfinite transform");
            if(localToPhysics.m30!=0||localToPhysics.m31!=0||localToPhysics.m32!=0||localToPhysics.m33!=1)
                throw new ArgumentException("Expected an affine transform");
            for(int i=0;i<mesh.subMeshCount;i++)
                if(mesh.GetTopology(i)!=MeshTopology.Triangles)throw new ArgumentException("Expected triangle topology");
            var v=mesh.vertices;
            for(int i=0;i<v.Length;i++)v[i]=localToPhysics.MultiplyPoint3x4(v[i]);
            return new TriangleSurface(v,mesh.triangles);
        }

        public TriangleSurface(Vector3[] vertices,int[] indices)
        {
            if(vertices==null||indices==null)throw new ArgumentNullException(vertices==null?nameof(vertices):nameof(indices));
            if(indices.Length==0||indices.Length%3!=0)throw new ArgumentException("Expected complete triangles");
            points=(Vector3[])vertices.Clone();
            vertexLinks=new List<int>[points.Length];
            // Exact positional weld only for adjacency (UV/normal splits). Never merge a narrow slot.
            var weld=new Dictionary<Vector3,int>();
            var canonical=new int[points.Length];
            for(int i=0;i<points.Length;i++)
            {
                if(!Finite(points[i]))throw new ArgumentException("Nonfinite vertex");
                if(!weld.TryGetValue(points[i],out int j))weld.Add(points[i],j=i);
                canonical[i]=j;
            }
            faces=new Face[indices.Length/3];
            for(int i=0;i<indices.Length;i++)
                if((uint)indices[i]>=(uint)points.Length)throw new ArgumentOutOfRangeException(nameof(indices));
            for(int i=0;i<faces.Length;i++)
            {
                int a=canonical[indices[i*3]],b=canonical[indices[i*3+1]],c=canonical[indices[i*3+2]];
                var u=points[b]-points[a];var v=points[c]-points[a];
                var normal=Vector3.Cross(u,v);
                float size=normal.magnitude;
                if(!float.IsFinite(size)||size<=1e-7f*u.magnitude*v.magnitude)
                    throw new ArgumentException("Degenerate triangle "+i);
                faces[i]=new Face{a=a,b=b,c=c,id=i,n=normal/size,centroid=points[a]+(u+v)/3};
                Connect(a,b,c);Connect(b,c,a);Connect(c,a,b);
            }
            root=Build(0,faces.Length);
        }

        Node Build(int start,int count)
        {
            Vector3 lo=points[faces[start].a],hi=lo;
            Vector3 min=faces[start].centroid,max=min;
            for(int i=start;i<start+count;i++)
            {
                var f=faces[i];
                lo=Vector3.Min(lo,Vector3.Min(points[f.a],Vector3.Min(points[f.b],points[f.c])));
                hi=Vector3.Max(hi,Vector3.Max(points[f.a],Vector3.Max(points[f.b],points[f.c])));
                min=Vector3.Min(min,f.centroid);max=Vector3.Max(max,f.centroid);
            }
            var node=new Node{min=lo,max=hi,first=start,count=count};
            if(count<=LeafSize)return node;
            var d=max-min;
            int axis=d.x>=d.y&&d.x>=d.z?0:d.y>=d.z?1:2;
            Array.Sort(faces,start,count,Order[axis]);
            int n=count/2;
            node.left=Build(start,n);node.right=Build(start+n,count-n);
            return node;
        }

        void Edge(Vector3 p,int a,int b,ref float best,ref Vector3 nearest,ref int ia,ref int ib)
        {
            var dir=points[b]-points[a];
            float t=Clamp01(Vector3.Dot(p-points[a],dir)/dir.sqrMagnitude);
            Vector3 v=points[a]+t*dir;
            float d=(v-p).sqrMagnitude;
            if(d>=best)return;
            best=d;nearest=v;ia=t==1?b:a;ib=t==0?a:b;
        }

        // Prevent artificial tangential impulses at tessellation seams. An edge or
        // vertex cannot be a closest feature if the surface continues toward the centre.
        bool LocalMinimum(Vector3 nearest,Vector3 delta,int a,int b)
        {
            var list=a==b?vertexLinks[a]:edges[Key(a,b)];
            for(int i=0;i<list.Count;i++)
            {
                Vector3 span=points[list[i]]-nearest;
                if(Vector3.Dot(span,delta)>Epsilon*span.magnitude)return false;
            }
            return true;
        }

        bool Hit(Face face,Vector3 p,float r,float limit,out SurfaceHit hit,out bool local)
        {
            hit=default;local=true;
            var a=points[face.a];var b=points[face.b];var c=points[face.c];var n=face.n;
            float h=Vector3.Dot(n,p-a);
            if(Abs(h)>limit)return false;
            float distance=Abs(h);
            if(Vector3.Dot(Vector3.Cross(b-a,p-a),n)<0||
               Vector3.Dot(Vector3.Cross(c-b,p-b),n)<0||
               Vector3.Dot(Vector3.Cross(a-c,p-c),n)<0)
            {
                float best=float.PositiveInfinity;
                Vector3 nearest=default;int u=0,v=0;
                Edge(p,face.a,face.b,ref best,ref nearest,ref u,ref v);
                Edge(p,face.b,face.c,ref best,ref nearest,ref u,ref v);
                Edge(p,face.c,face.a,ref best,ref nearest,ref u,ref v);
                if(best>limit*limit)return false;
                local=LocalMinimum(nearest,p-nearest,u,v);
                distance=Sqrt(best);
                if(distance>1e-9f)n=(p-nearest)/distance;
                else if(h<0)n=-n;
            }
            else if(h<0)n=-n;
            hit.gap=distance-r;
            hit.normal=n;
            hit.point=p-(r+.5f*hit.gap)*n;
            return true;
        }

        // Keep the deepest patch in each distinct normal direction, then the
        // four deepest patches overall. No allocations or mutable traversal cache.
        static void Insert(SurfaceHit[] dst,ref int n,SurfaceHit h)
        {
            int cap=Min(dst.Length,4);
            for(int i=0;i<n;i++)
            {
                if(Vector3.Dot(h.normal,dst[i].normal)<.99995f)continue;
                if(h.gap>=dst[i].gap)return;
                for(int j=i;j<n-1;j++)dst[j]=dst[j+1];
                n--;break;
            }
            if(n==cap&&h.gap>=dst[n-1].gap)return;
            int k=Min(n,cap-1);
            while(k>0&&h.gap<dst[k-1].gap){dst[k]=dst[k-1];k--;}
            dst[k]=h;n=Min(n+1,cap);
        }

        void Visit(Node node,Vector3 p,float r,float limit,SurfaceHit[] dst,ref int n,ref int tested,ref SurfaceHit closest)
        {
            Vector3 outside=Vector3.Max(node.min-p,Vector3.Max(p-node.max,Vector3.zero));
            if(outside.sqrMagnitude>limit*limit)return;
            if(node.left!=null)
            {
                Visit(node.left,p,r,limit,dst,ref n,ref tested,ref closest);
                Visit(node.right,p,r,limit,dst,ref n,ref tested,ref closest);
                return;
            }
            tested+=node.count;
            for(int i=node.first;i<node.first+node.count;i++)
                if(Hit(faces[i],p,r,limit,out var h,out var local))
                {
                    if(h.gap<closest.gap)closest=h;
                    if(local)Insert(dst,ref n,h);
                }
        }

        // A linearly moving sphere intersects a triangle's radius offset at a
        // face, finite edge cylinder or vertex sphere. Coordinates, including
        // the whole segment, must be in one rigid local frame. No temporal sampling.
        struct PadPath
        {
            public Vector3 start,end;
            public float radius;
            public double best;
            public SurfaceHit hit;
            public int tests;

            // Solve |p + t*v|² = r². Use the stable entering root and retain
            // tangencies. Double intermediates keep long, fast casts accurate.
            double Entry(double x,double y,double z,double u,double v,double w)
            {
                double c=x*x+y*y+z*z-(double)radius*radius;
                if(c<=0)return 0;
                double b=x*u+y*v+z*w;
                if(b>=0)return double.PositiveInfinity;
                double a=u*u+v*v+w*w,disc=b*b-a*c;
                if(disc < -2e-15*b*b)return double.PositiveInfinity;
                return c/(-b+Math.Sqrt(Math.Max(0,disc)));
            }

            Vector3 At(double t)=>new Vector3(
                (float)(start.x+t*((double)end.x-start.x)),
                (float)(start.y+t*((double)end.y-start.y)),
                (float)(start.z+t*((double)end.z-start.z)));

            void Record(double t,Vector3 point,Vector3 fallback)
            {
                var offset=At(t)-point;
                float distance=offset.magnitude;
                float gap=t==0?Min(0,distance-radius):0;
                if(t>best||t==best&&gap>=hit.gap)return;
                best=t;
                hit=new SurfaceHit{point=point,gap=gap,normal=distance>1e-10f?offset/distance:fallback};
            }

            void Side(Vector3 a,Vector3 b,Vector3 normal)
            {
                double x=(double)start.x-a.x,y=(double)start.y-a.y,z=(double)start.z-a.z;
                double u=(double)end.x-start.x,v=(double)end.y-start.y,w=(double)end.z-start.z;
                double t=Entry(x,y,z,u,v,w);
                if(t<=best)Record(t,a,normal);
                double i=(double)b.x-a.x,j=(double)b.y-a.y,k=(double)b.z-a.z;
                double inv=1/(i*i+j*j+k*k),s=(x*i+y*j+z*k)*inv,ds=(u*i+v*j+w*k)*inv;
                // Reject projection intervals entirely outside the finite edge.
                if(Math.Max(s,s+ds*best)<0||Math.Min(s,s+ds*best)>1)return;
                t=Entry(x-i*s,y-j*s,z-k*s,u-i*ds,v-j*ds,w-k*ds);
                if(t>best)return;
                double alpha=s+t*ds;
                if(alpha>=0&&alpha<=1)Record(t,a+(b-a)*(float)alpha,normal);
            }

            static double Height(Vector3 p,Vector3 a,Vector3 n)=>
                ((double)p.x-a.x)*n.x+((double)p.y-a.y)*n.y+((double)p.z-a.z)*n.z;

            public void Triangle(Vector3 a,Vector3 b,Vector3 c,Vector3 n)
            {
                double h=Height(start,a,n),speed=Height(end,start,n);
                double t=0;
                if(Math.Abs(h)>radius)
                {
                    if(h*speed>=0)return;
                    t=((h<0?-radius:radius)-h)/speed;
                    if(t>best)return;
                }
                Vector3 p=At(t);
                if(Vector3.Dot(Vector3.Cross(b-a,p-a),n)>=0&&
                   Vector3.Dot(Vector3.Cross(c-b,p-b),n)>=0&&
                   Vector3.Dot(Vector3.Cross(a-c,p-c),n)>=0)
                {
                    float gap=t==0?(float)Math.Abs(h)-radius:0;
                    if(t<best||gap<hit.gap)
                    {
                        best=t;
                        hit=new SurfaceHit{point=p-n*Vector3.Dot(p-a,n),gap=gap,
                            normal=h<0||h==0&&speed>0?-n:n};
                    }
                    return;
                }
                Side(a,b,n);Side(b,c,n);Side(c,a,n);
            }

            // Slabs of an expanded box conservatively enclose its rounded offset.
            bool Clip(double a,double b,double lo,double hi,ref double enter,ref double exit)
            {
                lo-=radius+Epsilon;hi+=radius+Epsilon;
                if(b==a)return a>=lo&&a<=hi;
                double u=(lo-a)/(b-a),v=(hi-a)/(b-a);
                enter=Math.Max(enter,Math.Min(u,v));exit=Math.Min(exit,Math.Max(u,v));
                return enter<=exit;
            }

            public bool Overlaps(Vector3 lo,Vector3 hi)
            {
                double t=0,e=best;
                return Clip(start.x,end.x,lo.x,hi.x,ref t,ref e)&&
                       Clip(start.y,end.y,lo.y,hi.y,ref t,ref e)&&
                       Clip(start.z,end.z,lo.z,hi.z,ref t,ref e);
            }
        }

        void SweepNode(Node node,ref PadPath cast)
        {
            if(!cast.Overlaps(node.min,node.max))return;
            if(node.left!=null)
            {
                SweepNode(node.left,ref cast);
                SweepNode(node.right,ref cast);
                return;
            }
            cast.tests+=node.count;
            for(int i=node.first;i<node.first+node.count;i++)
            {
                var f=faces[i];
                cast.Triangle(points[f.a],points[f.b],points[f.c],f.n);
            }
        }

        // Earliest fraction in [0,1]. Initial overlap reports the deepest
        // penetration at t=0. The point is on the mesh, the normal toward the pad.
        public bool Sweep(Vector3 start,Vector3 end,float radius,out float fraction,out SurfaceHit hit,out int tested)
        {
            if(!Finite(start)||!Finite(end)||!(radius>0&&float.IsFinite(radius)))
                throw new ArgumentException("Invalid pad sweep");
            var cast=new PadPath{start=start,end=end,radius=radius,best=1,
                hit=new SurfaceHit{gap=float.PositiveInfinity}};
            SweepNode(root,ref cast);
            fraction=(float)cast.best;tested=cast.tests;hit=cast.hit;
            if(float.IsFinite(hit.gap))return true;
            hit=default;return false;
        }

        public int Contacts(Vector3 center,float radius,float margin,SurfaceHit[] dst)=>
            Contacts(center,radius,margin,dst,out _);

        public int Contacts(Vector3 center,float radius,float margin,SurfaceHit[] dst,out int testedTriangles)
        {
            testedTriangles=0;
            if(!Finite(center)||!(radius>0&&margin>=0&&float.IsFinite(radius+margin)))
                throw new ArgumentException("Invalid sphere or margin");
            if(dst==null||dst.Length==0)return 0;
            int n=0;
            var nearest=new SurfaceHit{gap=float.PositiveInfinity};
            Visit(root,center,radius,radius+margin+Epsilon,dst,ref n,ref testedTriangles,ref nearest);
            // At a near-tie on a vertex, float rounding can veto every adjacent
            // edge. The minimum over all queried triangles is always on the surface.
            if(n==0&&float.IsFinite(nearest.gap)){dst[0]=nearest;return 1;}
            return n;
        }
    }
}
