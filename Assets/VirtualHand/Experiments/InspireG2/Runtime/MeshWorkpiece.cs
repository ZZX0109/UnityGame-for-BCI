using System;
using UnityEngine;

namespace Neuralife.G2
{
    // A through-bored, flanged spool. SI units, right-handed local Z axis.
    // The render mesh, triangle queries, support points and inertia use the same vertices.
    public sealed class MeshWorkpiece
    {
        public const float Waist=.01875f, Bore=.007f, Rim=.022f, HalfHeight=.016f;
        const int Sectors=64, Quarter=4, HalfRings=4*(Quarter+1), Rings=2*HalfRings;
        public readonly Vector3[] vertices;
        public readonly int[] indices;
        readonly float bound=.028f;
        public readonly Vector3 inertia; // diagonal of I / mass (m^2), about the centre of mass
        public readonly float volume;    // m^3

        public const float BeadHalfHeight=.0183f, BeadBore=.0035f;
        public MeshWorkpiece(bool bead=false)
        {
            vertices=new Vector3[Rings*Sectors];indices=new int[Rings*Sectors*6];
            // Four 1 mm fillets per end, joined by straight runs. Reversing the
            // profile at the opposite end closes both the bore and the waist.
            int ring=0;
            void Fillet(double radius,double height,int from,int to)
            {
                for(int i=0;i<=Quarter;i++)
                {
                    double a=(from+(to-from)*(double)i/Quarter)*(Math.PI/180);
                    double r=.001*(radius+Math.Cos(a)),z=.001*(height+Math.Sin(a));
                    for(int j=0;j<Sectors;j++)
                    {
                        double theta=j*(2*Math.PI/Sectors);
                        var v=new Vector3((float)(r*Math.Cos(theta)),(float)(r*Math.Sin(theta)),(float)z);
                        vertices[ring*Sectors+j]=v;
                        vertices[(Rings-1-ring)*Sectors+j]=new Vector3(v.x,v.y,-v.z);
                    }
                    ring++;
                }
            }
            if(bead)
            {
                // Drilled spherical bead. Two flat seats border an open axial bore.
                // Same signed-volume inertia and triangle narrow phase as the spool.
                double limit=Math.Asin(BeadHalfHeight/(double)Waist);
                for(int i=0;i<HalfRings;i++)
                {
                    double phi=(i+.5)*limit/(HalfRings-1.5);
                    double radius=i==HalfRings-1?BeadBore:Waist*Math.Cos(phi);
                    float z=i>=HalfRings-2?BeadHalfHeight:(float)(Waist*Math.Sin(phi));
                    for(int j=0;j<Sectors;j++)
                    {
                        double theta=j*(2*Math.PI/Sectors);
                        var v=new Vector3((float)(radius*Math.Cos(theta)),(float)(radius*Math.Sin(theta)),z);
                        vertices[i*Sectors+j]=v;
                        vertices[(Rings-1-i)*Sectors+j]=new Vector3(v.x,v.y,-v.z);
                    }
                }
            }
            else
            {
                Fillet(19.75,11,180,90);
                Fillet(21,13,-90,0);
                Fillet(21,15,0,90);
                Fillet(8,15,90,180);
            }

            Triangulate(Rings,Sectors);
            inertia=Integrate(out volume);
        }

        // RH5 handle family, longitudinal axis Y. Through hole, variable outside
        // profile and flat contact seats. The IK reads sections from the same mesh.
        public const int Slices=13,Facets=48;
        public static Vector3 Extent(int type,float diameter)
        {
            float r=diameter*.5f;
            return new Vector3(r,.052f,type==1?r*.78f:type==2?r*.91f:r);
        }
        public MeshWorkpiece(int profile,float diameter)
        {
            if(profile<0||profile>4||!(diameter>=.032f&&diameter<=.050f))throw new ArgumentOutOfRangeException();
            Vector3 h=Extent(profile,diameter);
            bound=h.magnitude;
            vertices=new Vector3[(Slices+2)*Facets];indices=new int[vertices.Length*6];
            for(int i=0;i<Slices+2;i++)
            {
                int row=Math.Min(i,Slices-1);
                float y=i==Slices+1?-h.y:h.y*(2f*row/(Slices-1)-1);
                double taper=profile==3?.86+.14*y*y/(h.y*h.y):1;
                for(int j=0;j<Facets;j++)
                {
                    double t=j*(2*Math.PI/Facets),c=Math.Cos(t),s=Math.Sin(t);
                    double d=1;
                    if(profile==2)d=Math.Pow(Math.Pow(c,6)+Math.Pow(s,6),-1.0/6);
                    if(profile==4)d=1/Math.Cos(t-Math.Round(t*4/Math.PI)*Math.PI/4);
                    var v=i<Slices?new Vector3((float)(d*taper*h.x*c),y,(float)(-d*taper*h.z*s)):
                        new Vector3((float)(.006*c),y,(float)(-.006*s));
                    vertices[i*Facets+j]=v;
                }
            }
            Triangulate(Slices+2,Facets);
            inertia=Integrate(out volume);
        }
        public float HalfWidth(float y)
        {
            float t=Mathf.Clamp01(.5f+y/.104f)*(Slices-1);int i=Mathf.FloorToInt(t);
            return Mathf.Lerp(vertices[i*Facets].x,vertices[Math.Min(Slices-1,i+1)*Facets].x,t-i);
        }
        void Triangulate(int rings,int sectors)
        {
            int k=0;
            for(int i=0;i<rings;i++)
            for(int j=0;j<sectors;j++)
            {
                int next=(j+1)%sectors,a=i*sectors,b=((i+1)%rings)*sectors;
                // d(theta) cross d(profile) is the outward normal.
                indices[k++]=a+j;indices[k++]=a+next;indices[k++]=b+next;
                indices[k++]=a+j;indices[k++]=b+next;indices[k++]=b+j;
            }
        }
        Vector3 Integrate(out float volume)
        {
            // Integrate the signed tetrahedra (0,a,b,c). Opposite octants cancel
            // first and cross moments. Interior faces subtract the through-hole.
            double vol=0,xx=0,yy=0,zz=0;
            for(int i=0;i<indices.Length;i+=3)
            {
                Vector3 a=vertices[indices[i]],b=vertices[indices[i+1]],c=vertices[indices[i+2]];
                double dv=(a.x*((double)b.y*c.z-(double)b.z*c.y)+
                           a.y*((double)b.z*c.x-(double)b.x*c.z)+
                           a.z*((double)b.x*c.y-(double)b.y*c.x))/6;
                vol+=dv;
                xx+=dv*SquareMoment(a.x,b.x,c.x);
                yy+=dv*SquareMoment(a.y,b.y,c.y);
                zz+=dv*SquareMoment(a.z,b.z,c.z);
            }
            volume=(float)vol;
            return new Vector3((float)((yy+zz)/vol),(float)((xx+zz)/vol),(float)((xx+yy)/vol));
        }

        static double SquareMoment(double a,double b,double c)
            =>((a+b+c)*(a+b+c)+a*a+b*b+c*c)/20;

        // Thread-local index scratch avoids allocations at physics frequency.
        [ThreadStatic] static int[] candidates;

        // The plane normal points into the permitted half-space. Projecting
        // vertices is exact for triangle extrema against an infinite plane.
        // Retain the deepest vertex and spread remaining points in its tangent plane.
        public int Plane(Vector3 center,Quaternion rotation,Vector3 planePoint,
                         Vector3 planeNormal,float margin,SurfaceHit[] dst)
        {
            if(dst==null||dst.Length==0)return 0;
            float length=planeNormal.magnitude;
            if(!(length>1e-8f)||!float.IsFinite(length)||!float.IsFinite(margin)||margin<0||
               !(Math.Abs(Quaternion.Dot(rotation,rotation)-1)<.0001f))
                throw new ArgumentException("Invalid plane, rotation or margin");
            var n=planeNormal/length;
            float offset=Vector3.Dot(center-planePoint,n);
            if(!float.IsFinite(offset))throw new ArgumentException("Non-finite centre or plane");
            if(offset>margin+bound)return 0; // enclosing sphere, not a collision proxy
            var axis=new Quaternion(-rotation.x,-rotation.y,-rotation.z,rotation.w)*n;
            var active=candidates??(candidates=new int[vertices.Length]);
            int count=0,first=-1;
            float minGap=float.PositiveInfinity,r2=0;
            for(int i=0;i<vertices.Length;i++)
            {
                var v=vertices[i];
                float gap=offset+Vector3.Dot(axis,v);
                if(gap>margin+2e-7f)continue;
                active[count++]=i;
                // Break coplanar ties at the outer edge, away from the bore.
                if(gap<minGap||gap==minGap&&v.sqrMagnitude>r2)
                {first=i;minGap=gap;r2=v.sqrMagnitude;}
            }
            if(first<0)return 0;
            // Deep landings may submerge an entire fillet. Do not turn the
            // upper edges of that fillet into false support points.
            int support=0;
            for(int j=0;j<count;j++)
            {
                int index=active[j];
                if(offset+Vector3.Dot(axis,vertices[index])<=minGap+.00005f)
                    active[support++]=index;
            }
            int size=0,chosen=first;
            while(size<4&&size<dst.Length)
            {
                if(size>0)
                {
                    chosen=-1;
                    float best=1e-12f;
                    for(int j=0;j<support;j++)
                    {
                        int index=active[j];
                        var p=center+rotation*vertices[index];
                        float score=float.PositiveInfinity;
                        for(int s=0;s<size;s++)
                        {
                            var d=p-dst[s].point;
                            float lateral=(d-n*Vector3.Dot(d,n)).sqrMagnitude;
                            if(lateral<score)score=lateral;
                        }
                        if(score>best){best=score;chosen=index;}
                    }
                    if(chosen<0)break;
                }
                var v=vertices[chosen];
                float gap=offset+Vector3.Dot(axis,v);
                dst[size++]=new SurfaceHit{gap=gap,normal=n,point=center+rotation*v-n*(gap*.5f)};
            }
            return size;
        }
    }
}
