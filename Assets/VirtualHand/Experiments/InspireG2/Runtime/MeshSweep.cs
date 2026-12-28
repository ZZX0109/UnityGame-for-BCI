using System;
using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    // Two-sided triangle surfaces, SI units. Both poses travel on a straight line
    // with shortest-arc rotation. Split turns >180 degrees into multiple queries.
    // A solid already entirely inside another surface has no boundary crossing.
    public sealed class MeshSweep
    {
        public struct Hit
        {
            public bool hit,converged;
            public float time,gap;               // normalized time; gap only valid on hit
            public Vector3 point,normal;         // world witnesses' midpoint; B -> A
            public int triangleA,triangleB,checks,iterations;
        }

        const float Roundoff=1e-7f;              // metre-scale workspace
        readonly Node root;

        struct Triangle
        {
            public Vector3 a,b,c;
            public Triangle(Vector3 a,Vector3 b,Vector3 c){this.a=a;this.b=b;this.c=c;}
            public Vector3 Center=>(a+b+c)/3;
            public Vector3 Cross=>Vector3.Cross(b-a,c-a);
            public Triangle At(Vector3 p,Quaternion q)=>new Triangle(p+q*a,p+q*b,p+q*c);
            public float MinDot(Vector3 n)=>Min(Vector3.Dot(a,n),Min(Vector3.Dot(b,n),Vector3.Dot(c,n)));
        }

        sealed class Node
        {
            public Vector3 lo,hi,center,half;
            public float radius;
            public Node left,right;
            public Triangle tri;
            public int id;
        }
        sealed class Order : IComparer<Node>
        {
            readonly int axis;
            public Order(int k){axis=k;}
            public int Compare(Node a,Node b)
            {
                int d=a.center[axis].CompareTo(b.center[axis]);
                return d!=0?d:a.id.CompareTo(b.id);
            }
        }
        static readonly Order[] Axes={new Order(0),new Order(1),new Order(2)};

        static Node Build(Node[] faces,int i,int count)
        {
            if(count==1)return faces[i];
            Vector3 lo=faces[i].lo,hi=faces[i].hi;
            float r=0;
            for(int j=i;j<i+count;j++)
            {
                lo=Vector3.Min(lo,faces[j].lo);hi=Vector3.Max(hi,faces[j].hi);
                r=Max(r,faces[j].radius);
            }
            var e=(hi-lo)*.5f;
            int k=e.x>e.y?0:1;
            Array.Sort(faces,i,count,Axes[e.z>e[k]?2:k]);
            int mid=count/2;
            return new Node{lo=lo,hi=hi,center=(lo+hi)*.5f,half=e,radius=r,id=faces[i].id,
                left=Build(faces,i,mid),right=Build(faces,i+mid,count-mid)};
        }
        public MeshSweep(Vector3[] vertices,int[] indices)
        {
            if(vertices==null||indices==null||indices.Length==0||indices.Length%3!=0)
                throw new ArgumentException("Expected indexed triangles");
            foreach(int index in indices)
                if((uint)index>=(uint)vertices.Length)throw new ArgumentOutOfRangeException(nameof(indices));
            var faces=new Node[indices.Length/3];
            for(int i=0;i<faces.Length;i++)
            {
                Vector3 a=vertices[indices[i*3]],b=vertices[indices[i*3+1]],c=vertices[indices[i*3+2]];
                var tri=new Triangle(a,b,c);
                float r=Max(a.magnitude,Max(b.magnitude,c.magnitude));
                if(!float.IsFinite(r)||!(tri.Cross.magnitude>1e-7f*(b-a).magnitude*(c-a).magnitude))
                    throw new ArgumentException("Invalid triangle "+i);
                var lo=Vector3.Min(a,Vector3.Min(b,c));var hi=Vector3.Max(a,Vector3.Max(b,c));
                faces[i]=new Node{lo=lo,hi=hi,center=(lo+hi)*.5f,half=(hi-lo)*.5f,radius=r,tri=tri,id=i};
            }
            root=Build(faces,0,faces.Length);
        }

        // For separated triangles the shortest segment joins a face and vertex
        // or two edges. Edge/face crossings also detect initial intersections.
        struct Pair
        {
            public Vector3 a,b;
            public float squared;
            void Update(Vector3 x,Vector3 y,bool reverse=false)
            {
                float d=(x-y).sqrMagnitude;
                if(d>=squared)return;
                squared=d;a=reverse?y:x;b=reverse?x:y;
            }
            static bool Inside(Vector3 p,Triangle f,Vector3 n)=>
                Vector3.Dot(Vector3.Cross(f.b-f.a,p-f.a),n)>=0&&
                Vector3.Dot(Vector3.Cross(f.c-f.b,p-f.b),n)>=0&&
                Vector3.Dot(Vector3.Cross(f.a-f.c,p-f.c),n)>=0;

            void Face(Vector3 x,Vector3 y,Triangle f,Vector3 n,bool reverse)
            {
                float a0=Vector3.Dot(x-f.a,n),a1=Vector3.Dot(y-f.a,n);
                if(a0*a0<squared)
                {
                    Vector3 p=x-n*a0;
                    if(Inside(p,f,n))Update(x,p,reverse);
                }
                if(a0*a1>=0)return;
                var v=x+(y-x)*(a0/(a0-a1));
                if(Inside(v,f,n))Update(v,v);
            }
            static double Dot(Vector3 x,Vector3 y)=>(double)x.x*y.x+(double)x.y*y.y+(double)x.z*y.z;
            static double Unit(double v)=>Math.Min(1,Math.Max(0,v));
            void Edges(Vector3 p,Vector3 u,Vector3 q,Vector3 v)
            {
                var w=p-q;
                double aa=Dot(u,u),bb=Dot(v,v),ab=Dot(u,v),aw=Dot(u,w),bw=Dot(v,w);
                double det=aa*bb-ab*ab;
                double s=det<=0?0:Unit((ab*bw-bb*aw)/det);
                double t=(ab*s+bw)/bb;
                if(t<0){t=0;s=Unit(-aw/aa);}
                else if(t>1){t=1;s=Unit((ab-aw)/aa);}
                Update(p+u*(float)s,q+v*(float)t);
            }
            void Row(Vector3 p,Vector3 u,Triangle f)
            {
                Edges(p,u,f.a,f.b-f.a);Edges(p,u,f.b,f.c-f.b);Edges(p,u,f.c,f.a-f.c);
            }
            void Project(Triangle x,Triangle y,bool reverse)
            {
                var n=y.Cross;n/=n.magnitude;
                Face(x.a,x.b,y,n,reverse);Face(x.b,x.c,y,n,reverse);Face(x.c,x.a,y,n,reverse);
            }
            public void Measure(Triangle x,Triangle y)
            {
                squared=float.PositiveInfinity;
                Project(x,y,false);Project(y,x,true);
                if(squared==0)return;
                Row(x.a,x.b-x.a,y);Row(x.b,x.c-x.b,y);Row(x.c,x.a-x.c,y);
            }
        }

        readonly struct Arc
        {
            readonly Quaternion start;
            readonly Vector3 axis;
            public readonly float omega;
            public Arc(Quaternion a,Quaternion b)
            {
                if(!(Abs(Quaternion.Dot(a,a)-1)<1e-4f&&Abs(Quaternion.Dot(b,b)-1)<1e-4f))
                    throw new ArgumentException("Expected unit rotations");
                start=a.normalized;
                var delta=b.normalized*Quaternion.Inverse(start);
                var v=new Vector3(delta.x,delta.y,delta.z);
                float m=v.magnitude;
                axis=m>0?v*(Sign(delta.w)/m):Vector3.up;
                omega=2*Atan2(m,Abs(delta.w));
            }
            public Quaternion At(float t)=>omega==0?start:Quaternion.AngleAxis(t*omega*Rad2Deg,axis)*start;
        }
        static Vector3 Abs3(Vector3 p)=>new Vector3(Abs(p.x),Abs(p.y),Abs(p.z));
        static Vector3 Extent(Vector3 half,Quaternion q)=>
            Abs3(q*Vector3.right)*half.x+Abs3(q*Vector3.up)*half.y+Abs3(q*Vector3.forward)*half.z;

        struct Query
        {
            public Arc turnA,turnB;
            public Vector3 origin,velocity,basePoint,baseVelocity;
            public Hit result;
            public float tolerance;

            // Clip the interval against moving AABB slabs. Each rotated box at
            // interval centre is inflated by the maximum angular travel of any
            // vertex it encloses. This also covers interior arc extrema.
            bool Clip(Node a,Node b,ref float l,ref float h)
            {
                h=Min(h,result.time);
                if(h<l)return false;
                float mid=(h+l)*.5f;
                var qa=turnA.At(mid);var qb=turnB.At(mid);
                var d=origin+qa*a.center-qb*b.center;
                float margin=tolerance+Roundoff+(turnA.omega*a.radius+turnB.omega*b.radius)*(h-l)*.5f;
                var size=Extent(a.half,qa)+Extent(b.half,qb)+Vector3.one*margin;
                for(int i=0;i<3;i++)
                {
                    if(velocity[i]==0){if(Abs(d[i])>size[i])return false;continue;}
                    float x=(-size[i]-d[i])/velocity[i],y=(size[i]-d[i])/velocity[i];
                    l=Max(l,Min(x,y));h=Min(h,Max(x,y));
                    if(h<l)return false;
                }
                return true;
            }
            public void Visit(Node a,Node b,float l,float h)
            {
                if(!Clip(a,b,ref l,ref h))return;
                if(a.left==null&&b.left==null){Advance(a,b,l,h);return;}
                // Shrink loose angular bounds before descending into tiny facets.
                float motion=(turnA.omega*a.radius+turnB.omega*b.radius)*(h-l);
                if(motion>Max(.0005f,a.half.magnitude+b.half.magnitude))
                {
                    float middle=(l+h)*.5f;
                    Visit(a,b,l,middle);Visit(a,b,middle,h);return;
                }
                bool splitA=b.left==null||a.left!=null&&a.half.sqrMagnitude>=b.half.sqrMagnitude;
                var first=splitA?a.left:b.left;var second=splitA?a.right:b.right;
                // Visit the child nearer the other box at interval entry first.
                var q=splitA?turnA.At(l):turnB.At(l);
                var v=origin+l*velocity;
                var center=splitA?turnB.At(l)*b.center-v:turnA.At(l)*a.center+v;
                if((q*first.center-center).sqrMagnitude>(q*second.center-center).sqrMagnitude)
                    (first,second)=(second,first);
                Visit(splitA?first:a,splitA?b:first,l,h);
                Visit(splitA?second:a,splitA?b:second,l,h);
            }

            void Advance(Node a,Node b,float t,float end)
            {
                result.checks++;
                float accel=a.radius*turnA.omega*turnA.omega+b.radius*turnB.omega*turnB.omega;
                var x1=a.tri.At(origin+end*velocity,turnA.At(end));
                var y1=b.tri.At(Vector3.zero,turnB.At(end));
                var pair=new Pair();
                for(int k=0;k<24;k++)
                {
                    result.iterations++;
                    var x=a.tri.At(origin+t*velocity,turnA.At(t));
                    var y=b.tri.At(Vector3.zero,turnB.At(t));
                    pair.Measure(x,y);
                    float gap=Sqrt(pair.squared);
                    Vector3 n;
                    if(gap>1e-9f)n=(pair.a-pair.b)/gap;
                    else
                    {
                        n=y.Cross;n/=n.magnitude;
                        if(Vector3.Dot(x.Center-y.Center,n)<0)n=-n;
                    }
                    if(gap<=tolerance+Roundoff)
                    {
                        if(!result.hit||t<result.time)
                        {
                            result.time=t;result.gap=gap;result.normal=n;
                            result.point=basePoint+t*baseVelocity+(pair.a+pair.b)*.5f;
                            result.hit=result.converged=true;result.triangleA=a.id;result.triangleB=b.id;
                        }
                        return;
                    }
                    if(t>=end)return;

                    // On this fixed separating axis each vertex's departure
                    // from its endpoint chord is <= accel * dt^2 * s(1-s)/2.
                    // The first root of the lower bound is a safe advance.
                    double span=end-t,curve=.5*accel*span*span;
                    double c=x.MinDot(n)+y.MinDot(-n)-tolerance;
                    double slope=x1.MinDot(n)+y1.MinDot(-n)-tolerance-c-curve;
                    double dt;
                    if(c>Roundoff*.25f)
                    {
                        double disc=slope*slope-4*curve*c;
                        if(slope>=0||disc<0)return;
                        dt=span*2*c/(-slope+Math.Sqrt(disc));
                    }
                    else
                    {
                        // Ill-conditioned witness direction. Fall back to the
                        // distance Lipschitz bound instead of crossing the gap.
                        float speed=velocity.magnitude+turnA.omega*a.radius+turnB.omega*b.radius;
                        if(speed==0)return;
                        dt=(gap-tolerance)/speed;
                    }
                    if(dt>span)return;
                    float next=(float)(t+dt);
                    if(!(next>t))break;
                    t=next;
                }
                // Split only the unresolved tail. A midpoint distance certificate
                // can exclude the whole interval by the rigid-motion speed bound.
                float mid=(t+end)*.5f;
                if(mid>t&&mid<end&&result.iterations<100000)
                {
                    pair.Measure(a.tri.At(origin+mid*velocity,turnA.At(mid)),b.tri.At(Vector3.zero,turnB.At(mid)));
                    float v=velocity.magnitude+turnA.omega*a.radius+turnB.omega*b.radius;
                    if(Sqrt(pair.squared)>tolerance+Roundoff+v*Max(mid-t,end-mid))return;
                    Visit(a,b,t,mid);Visit(a,b,mid,end);return;
                }
                // Never report an exhausted numeric budget as a clean miss.
                result.time=t;result.hit=result.converged=false;
                result.triangleA=a.id;result.triangleB=b.id;
            }
        }

        // If converged is false, stop at time and retry on a shorter interval.
        public Hit Cast(Vector3 p0,Quaternion q0,Vector3 p1,Quaternion q1,
            MeshSweep b,Vector3 bp0,Quaternion bq0,Vector3 bp1,Quaternion bq1,float tolerance=.00001f)
        {
            if(b==null||!(tolerance>0&&float.IsFinite(tolerance))||
                !float.IsFinite(p0.sqrMagnitude+p1.sqrMagnitude+bp0.sqrMagnitude+bp1.sqrMagnitude))
                throw new ArgumentException("Invalid sweep");
            var query=new Query{turnA=new Arc(q0,q1),turnB=new Arc(bq0,bq1),
                origin=p0-bp0,velocity=(p1-p0)-(bp1-bp0),basePoint=bp0,baseVelocity=bp1-bp0,
                result=new Hit{time=1,triangleA=-1,triangleB=-1,converged=true},tolerance=tolerance};
            query.Visit(root,b.root,0,1);
            return query.result;
        }
    }
}
