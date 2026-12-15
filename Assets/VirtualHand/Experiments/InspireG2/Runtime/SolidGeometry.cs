using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    public enum SolidShape { Ball, Box, Drum, Mesh }
    [Serializable] public struct SolidPose
    {
        public SolidShape shape;
        public Vector3 p,half; // metres. Drum: radius X, half-length Y, axis local Y.
        public Quaternion q;
    }
    [Serializable] public struct SurfaceHit
    {
        public Vector3 point,normal; // midpoint, B to A (impulse on A)
        public float gap; // negative when penetrating
    }

    // Snapshot narrow phase, in the unreflected right-handed hand frame.
    // Sphere queries are analytical. For drum vs box, exact support radii on a
    // finite set of SAT axes; the tilted rim/edge axes and cap clip use 64 sectors.
    // The cylindrical side rolling on a plane is smooth, independent of spin.
    public static class SolidGeometry
    {
        const int Sectors=64;
        const float Epsilon=2e-7f;
        static readonly Vector3[] Ring=Circle();
        static Vector3[] Circle()
        {
            var v=new Vector3[Sectors];
            for(int i=0;i<Sectors;i++)
            {
                float theta=i*(2*PI/Sectors);
                v[i]=new Vector3(Cos(theta),0,Sin(theta));
            }
            return v;
        }

        struct Frame
        {
            public SolidPose s;
            public Vector3 x,y,z;
            public Frame(SolidPose pose)
            {
                s=pose;
                x=s.q*Vector3.right;y=s.q*Vector3.up;z=s.q*Vector3.forward;
            }
            public Vector3 Axis(int i)=>i==0?x:i==1?y:z;
            public float Radius(Vector3 n)
            {
                float a=Vector3.Dot(x,n),b=Vector3.Dot(y,n),c=Vector3.Dot(z,n);
                return s.half.y*Abs(b)+(s.shape==SolidShape.Drum?
                    s.half.x*Sqrt(a*a+c*c):s.half.x*Abs(a)+s.half.z*Abs(c));
            }
            public int Major(Vector3 n)
            {
                float a=Abs(Vector3.Dot(x,n)),b=Abs(Vector3.Dot(y,n)),c=Abs(Vector3.Dot(z,n));
                return a>=b&&a>=c?0:b>=c?1:2;
            }
        }

        static SurfaceHit Sphere(SolidPose a,SolidPose b)
        {
            var delta=a.p-b.p;
            float len=delta.magnitude;
            Vector3 n=len>1e-9f?delta/len:Vector3.right;
            float gap=len-b.half.x-a.half.x;
            if(b.shape!=SolidShape.Ball)
            {
                // The pose stores a unit quaternion. Its conjugate maps into body space.
                var v=new Quaternion(-b.q.x,-b.q.y,-b.q.z,b.q.w)*delta;
                var h=b.half;
                Vector3 edge;
                if(b.shape==SolidShape.Box)
                    edge=new Vector3(Clamp(v.x,-h.x,h.x),Clamp(v.y,-h.y,h.y),Clamp(v.z,-h.z,h.z));
                else
                {
                    float radial=Sqrt(v.x*v.x+v.z*v.z);
                    float k=radial>h.x?h.x/radial:1;
                    edge=new Vector3(v.x*k,Clamp(v.y,-h.y,h.y),v.z*k);
                }
                var d=v-edge;len=d.magnitude;
                if(len>1e-9f)n=b.q*(d/len);
                else if(b.shape==SolidShape.Box)
                {
                    var q=new Vector3(Abs(v.x),Abs(v.y),Abs(v.z))-h;
                    int i=q.x>=q.y&&q.x>=q.z?0:q.y>=q.z?1:2;
                    var local=Vector3.zero;local[i]=Sign(v[i]);
                    n=b.q*local;len=q[i];
                }
                else
                {
                    Vector3 radial=new Vector3(v.x,0,v.z);
                    float r=radial.magnitude;
                    if(r-h.x>Abs(v.y)-h.y)
                    {
                        n=b.q*(r>1e-9f?radial/r:Vector3.right);
                        len=r-h.x;
                    }
                    else {n=b.q*(Sign(v.y)*Vector3.up);len=Abs(v.y)-h.y;}
                }
                gap=len-a.half.x;
            }
            return new SurfaceHit{point=a.p-n*(a.half.x+.5f*gap),normal=n,gap=gap};
        }

        struct Sat
        {
            public Frame a,b;
            public float margin,gap;
            public int feature;
            public Vector3 n;
            public bool Test(Vector3 v,int id)
            {
                float m=v.sqrMagnitude;
                if(m<1e-10f)return true;
                v/=Sqrt(m);
                float d=Vector3.Dot(a.s.p-b.s.p,v);
                float g=Abs(d)-a.Radius(v)-b.Radius(v);
                if(g>margin+Epsilon)return false;
                // Prefer a face manifold for numerically indistinguishable axes.
                if(g>gap+Epsilon){n=d<0?-v:v;gap=g;feature=id;}
                return true;
            }
            public bool Overlap()
            {
                gap=float.NegativeInfinity;
                for(int i=0;i<3;i++)if(!Test(b.Axis(i),i))return false;
                int j=(feature+1)%3,k=(feature+2)%3;
                bool Inside(int i,Frame body,Frame wall,float clearance)
                {
                    var v=wall.Axis(i);
                    return Abs(Vector3.Dot(body.s.p-wall.s.p,v))+body.Radius(v)+clearance<=wall.s.half[i];
                }
                // The infinite-plane shortcut is safe only if resolving along the
                // face is shorter than reaching a side or passing through the wall.
                float depth=Max(0,-gap);
                if(depth<=b.s.half[feature]&&Inside(j,a,b,depth)&&Inside(k,a,b,depth))return true;
                if(a.s.shape==SolidShape.Box)
                {
                    for(int i=0;i<3;i++)if(!Test(a.Axis(i),3+i))return false;
                    for(int i=0;i<3;i++)for(int e=0;e<3;e++)
                        if(!Test(Vector3.Cross(a.Axis(i),b.Axis(e)),6+i*3+e))return false;
                }
                else
                {
                    if(!Test(a.y,4))return false;
                    for(int i=0;i<3;i++)if(!Test(Vector3.Cross(a.y,b.Axis(i)),9+i))return false;
                    // The nearest side at any box vertex is exact, even between sectors.
                    for(int i=0;i<8;i++)
                    {
                        var v=b.s.p-a.s.p;
                        for(int l=0;l<3;l++)v+=b.Axis(l)*(((i>>l&1)==0?-1:1)*b.s.half[l]);
                        if(!Test(v-Vector3.Dot(v,a.y)*a.y,15))return false;
                    }
                    for(int i=0;i<Sectors/2;i++)
                    {
                        var t=a.s.q*Ring[i];
                        for(int l=0;l<3;l++)
                            if(!Test(Vector3.Cross(t,b.Axis(l)),15))return false;
                    }
                }
                return true;
            }
        }

        // Clip the incident face against the reference rectangle. Scratch is per
        // calling thread, allocated only on the first polygon query.
        sealed class Scratch
        {
            public Vector3[] src=new Vector3[Sectors+8],dst=new Vector3[Sectors+8];
            public SurfaceHit[] hits=new SurfaceHit[Sectors+8];
            public int count;
            public void Clip(Vector3 origin,Vector3 dir,float extent)
            {
                if(count==0)return;
                int size=0;
                Vector3 p=src[count-1];
                float d=Vector3.Dot(p-origin,dir)-extent;
                for(int i=0;i<count;i++)
                {
                    Vector3 q=src[i];float e=Vector3.Dot(q-origin,dir)-extent;
                    if((d>0)!=(e>0))dst[size++]=Vector3.LerpUnclamped(p,q,d/(d-e));
                    if(e<=0)dst[size++]=q;
                    p=q;d=e;
                }
                count=size;var tmp=src;src=dst;dst=tmp;
            }
            public int Select(SurfaceHit[] output,int n)
            {
                int size=0;
                while(size<n&&size<4&&size<output.Length)
                {
                    float best=float.NegativeInfinity;
                    int chosen=-1;
                    for(int i=0;i<n;i++)
                    {
                        var h=hits[i];
                        float score=-h.gap;
                        if(size>0)
                        {
                            score=float.PositiveInfinity;
                            for(int k=0;k<size;k++)
                                score=Min(score,(h.point-output[k].point).sqrMagnitude);
                            if(score<1e-12f)continue;
                        }
                        if(score>best){best=score;chosen=i;}
                    }
                    if(chosen<0)break;
                    output[size++]=hits[chosen];
                }
                return size;
            }
        }
        [ThreadStatic] static Scratch buffer;
        static int Face(Sat s,SurfaceHit[] output,bool tryRim=false)
        {
            bool fromB=s.feature<3;
            Frame wall=fromB?s.b:s.a,body=fromB?s.a:s.b;
            Vector3 n=fromB?s.n:-s.n;
            int face=s.feature%3;
            Vector3 origin=wall.s.p+n*wall.s.half[face];
            var scratch=buffer??(buffer=new Scratch());
            var poly=scratch.src;
            if(body.s.shape==SolidShape.Drum)
            {
                float y=Vector3.Dot(body.y,n);
                if(tryRim||Abs(y)>.9999f)
                {
                    var hub=body.s.p-body.y*(Sign(y)*body.s.half.y);
                    for(int i=0;i<Sectors;i++)poly[i]=hub+body.s.q*Ring[i]*body.s.half.x;
                    scratch.count=Sectors;
                }
                else
                {
                    Vector3 radial=(n-body.y*y).normalized;
                    var side=body.s.p-radial*body.s.half.x;
                    poly[0]=side-body.y*body.s.half.y;
                    poly[1]=side+body.y*body.s.half.y;
                    scratch.count=2;
                }
            }
            else
            {
                int f=body.Major(n);
                Vector3 front=body.Axis(f);
                Vector3 mid=body.s.p-front*(Sign(Vector3.Dot(front,n))*body.s.half[f]);
                int j=(f+1)%3,k=(f+2)%3;
                Vector3 u=body.Axis(j)*body.s.half[j],v=body.Axis(k)*body.s.half[k];
                poly[0]=mid-u-v;poly[1]=mid+u-v;poly[2]=mid+u+v;poly[3]=mid-u+v;
                scratch.count=4;
            }
            if(wall.s.shape==SolidShape.Drum)
            {
                for(int i=0;i<Sectors;i++)
                    scratch.Clip(origin,wall.s.q*Ring[i],wall.s.half.x);
            }
            else
            {
                for(int i=0;i<3;i++)if(i!=face)
                {
                    Vector3 x=wall.Axis(i);
                    scratch.Clip(origin,x,wall.s.half[i]);
                    scratch.Clip(origin,-x,wall.s.half[i]);
                }
            }
            int count=0;
            for(int i=0;i<scratch.count;i++)
            {
                Vector3 p=scratch.src[i];
                float gap=Vector3.Dot(p-origin,n);
                if(gap<=s.margin+Epsilon)
                    scratch.hits[count++]=new SurfaceHit{gap=gap,normal=s.n,point=p-n*(gap*.5f)};
            }
            // Near an edge, the deepest generator may pass just outside the
            // rectangle while a neighbouring arc of the tilted cap overlaps.
            if(count==0&&!tryRim&&body.s.shape==SolidShape.Drum)
                return Face(s,output,true);
            return scratch.Select(output,count);
        }

        static Vector3 Edge(Frame f,int i,Vector3 dir)
        {
            if(f.s.shape==SolidShape.Drum)
                return f.s.p+f.s.half.x*Vector3.ProjectOnPlane(dir,f.y).normalized;
            var p=f.s.p;
            for(int k=0;k<3;k++)if(k!=i)
            {
                var v=f.Axis(k);
                p+=v*(f.s.half[k]*Sign(Vector3.Dot(v,dir)));
            }
            return p;
        }

        static Vector3 EdgeMidpoint(Sat s)
        {
            int i=(s.feature-6)/3,j=(s.feature-6)%3;
            var a=Edge(s.a,i,-s.n);var b=Edge(s.b,j,s.n);
            var u=s.a.Axis(i);var v=s.b.Axis(j);
            float ha=s.a.s.half[i],hb=s.b.s.half[j];
            float c=Vector3.Dot(u,v),du=Vector3.Dot(u,b-a),dv=Vector3.Dot(v,b-a);
            float t=Clamp((du-c*dv)/Max(1-c*c,1e-8f),-ha,ha);
            float w=Clamp(c*t-dv,-hb,hb);
            t=Clamp(du+c*w,-ha,ha);
            return (a+u*t+b+v*w)*.5f;
        }

        // Smooth support for rim vs edge, or the nearest point on a generator
        // to a corner when the separating axis is perpendicular to the drum.
        static Vector3 RimMidpoint(Sat s)
        {
            float y=Vector3.Dot(s.n,s.a.y);
            var v=s.n-s.a.y*y;
            float h=s.a.s.half.y;
            float t=-Sign(y)*h;
            if(Abs(y)<1e-5f)
            {
                Vector3 vertex=s.b.s.p;
                for(int i=0;i<3;i++)
                {
                    Vector3 e=s.b.Axis(i);
                    vertex+=e*(s.b.s.half[i]*Sign(Vector3.Dot(e,s.n)));
                }
                t=Clamp(Vector3.Dot(vertex-s.a.s.p,s.a.y),-h,h);
            }
            return s.a.s.p+s.a.y*t-s.a.s.half.x*v.normalized-s.n*(.5f*s.gap);
        }

        public static int Contacts(SolidPose a,SolidPose b,float margin,SurfaceHit[] dst)
        {
            if(dst==null||dst.Length==0)return 0;
            if(a.shape==SolidShape.Mesh||b.shape==SolidShape.Mesh)throw new ArgumentException("Use TriangleSurface for meshes");
            if(a.shape==SolidShape.Ball||b.shape==SolidShape.Ball)
            {
                bool swap=a.shape!=SolidShape.Ball;
                SurfaceHit hit=swap?Sphere(b,a):Sphere(a,b);
                if(hit.gap>margin+Epsilon)return 0;
                if(swap)hit.normal=-hit.normal;
                dst[0]=hit;
                return 1;
            }
            if(b.shape==SolidShape.Drum)
            {
                if(a.shape==SolidShape.Drum)throw new NotSupportedException("Drum pair");
                int k=Contacts(b,a,margin,dst);
                for(int i=0;i<k;i++)dst[i].normal=-dst[i].normal;
                return k;
            }
            var sat=new Sat{a=new Frame(a),b=new Frame(b),margin=margin};
            if(!sat.Overlap())return 0;
            if(sat.feature<6)
            {
                int n=Face(sat,dst);
                if(n>0||sat.a.s.shape!=SolidShape.Drum||sat.feature>=3)return n;
                // A contact thinner than the cap polygon's sagitta still has
                // an analytic support point on the continuous cylinder.
                dst[0]=new SurfaceHit{normal=sat.n,gap=sat.gap,point=RimMidpoint(sat)};
                return 1;
            }
            dst[0]=new SurfaceHit{normal=sat.n,gap=sat.gap,
                point=sat.feature<15?EdgeMidpoint(sat):RimMidpoint(sat)};
            return 1;
        }
    }
}
