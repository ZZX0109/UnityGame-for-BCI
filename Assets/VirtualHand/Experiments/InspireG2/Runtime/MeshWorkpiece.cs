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
        public readonly Vector3[] vertices=new Vector3[Rings*Sectors];
        public readonly int[] indices=new int[Rings*Sectors*6];
        public readonly Vector3 inertia; // diagonal of I / mass (m^2), about the centre of mass
        public readonly float volume;    // m^3

        public const float BeadHalfHeight=.0183f, BeadBore=.0035f;
        public MeshWorkpiece(bool bead=false)
        {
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

            int k=0;
            for(int i=0;i<Rings;i++)
            for(int j=0;j<Sectors;j++)
            {
                int next=(j+1)%Sectors,a=i*Sectors,b=((i+1)%Rings)*Sectors;
                // d(theta) cross d(profile) is the outward normal.
                indices[k++]=a+j;indices[k++]=a+next;indices[k++]=b+next;
                indices[k++]=a+j;indices[k++]=b+next;indices[k++]=b+j;
            }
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
            inertia=new Vector3((float)((yy+zz)/vol),(float)((xx+zz)/vol),(float)((xx+yy)/vol));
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
            if(offset>margin+.028f)return 0; // enclosing sphere, not a collision proxy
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
