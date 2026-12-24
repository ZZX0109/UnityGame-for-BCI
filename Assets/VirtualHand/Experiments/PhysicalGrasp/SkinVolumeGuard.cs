using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;
using Shape = Neuralife.VirtualHand.Interaction.Geometry.GraspGeometryTarget.SurfaceShape;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // One guard per skin. Shared mesh indices correspond to the baked vertices.
    // Clip only faces whose bounding box reaches the prop. No per-face allocations.
    internal sealed class SkinVolumeGuard
    {
        Mesh mesh;
        int[] triangles;
        Vector3[] local;
        byte[] outside;
        Vector3[] polygon=new Vector3[12], buffer=new Vector3[12];

        internal bool Clear(ElenaSkinContactSampler hand,IReadOnlyList<Vector3> points,
            Matrix4x4 inverse,Shape shape,Vector3 half)
        {
            if(!hand || !hand.skinRenderer || !hand.skinRenderer.sharedMesh || points==null ||
                !(half.x>0 && half.y>0 && half.z>0) || !float.IsFinite(half.sqrMagnitude))return false;
            var source=hand.skinRenderer.sharedMesh;
            if(mesh!=source){
                // BakeMesh retains topology even if CPU access to the imported mesh is disabled.
                var topology=source.isReadable?source:hand.BakedSkinMesh;
                if(!topology || !topology.isReadable || topology.vertexCount!=source.vertexCount)return false;
                mesh=source; triangles=topology.triangles;
                local=new Vector3[mesh.vertexCount];outside=new byte[local.Length];
            }
            if(local.Length!=points.Count || triangles.Length==0)return false;
            int common=63;
            for(int i=0;i<local.Length;i++){
                var p=local[i]=inverse.MultiplyPoint3x4(points[i]);
                if(!float.IsFinite(p.sqrMagnitude))return false;
                int code=(p.x<=-half.x?1:p.x>=half.x?2:0) |
                    (p.y<=-half.y?4:p.y>=half.y?8:0) | (p.z<=-half.z?16:p.z>=half.z?32:0);
                if(code==0 && (shape==Shape.Box || (shape==Shape.Sphere?p.sqrMagnitude:
                    p.x*p.x+p.z*p.z)<half.x*half.x))return false;
                outside[i]=(byte)code;common&=code;
            }
            if(common!=0)return true;
            for(int i=0;i<triangles.Length;i+=3){
                int a=triangles[i],b=triangles[i+1],c=triangles[i+2];
                if((outside[a]&outside[b]&outside[c])!=0)continue;
                if(Intersects(local[a],local[b],local[c],shape,half))return false;
            }
            return true;
        }

        int Clip(int n,int axis,float sign,float limit)
        {
            if(n==0)return 0;
            int count=0;
            var a=polygon[n-1];float da=limit-sign*a[axis];
            for(int i=0;i<n;i++){
                var b=polygon[i];float db=limit-sign*b[axis];
                if((da>0)!=(db>0))buffer[count++]=a+(b-a)*(da/(da-db));
                if(db>0)buffer[count++]=b;
                a=b;da=db;
            }
            var swap=buffer;buffer=polygon;polygon=swap;
            return count;
        }

        static bool Edge(Vector3 a,Vector3 b,float r2)
        {
            var d=b-a;
            float t=Mathf.Clamp01(-Vector3.Dot(a,d)/Mathf.Max(1e-20f,d.sqrMagnitude));
            return (a+t*d).sqrMagnitude<r2;
        }

        internal bool Intersects(Vector3 a,Vector3 b,Vector3 c,Shape shape,Vector3 h)
        {
            float r2=h.x*h.x;
            if(shape==Shape.Sphere){
                if(Edge(a,b,r2)||Edge(b,c,r2)||Edge(c,a,r2))return true;
                var n=Vector3.Cross(b-a,c-a);
                float d=Vector3.Dot(a,n);
                return d*d<r2*n.sqrMagnitude && Vector3.Dot(Vector3.Cross(a,b),n)>=0 &&
                    Vector3.Dot(Vector3.Cross(b,c),n)>=0 && Vector3.Dot(Vector3.Cross(c,a),n)>=0;
            }
            polygon[0]=a;polygon[1]=b;polygon[2]=c;
            int count=Clip(Clip(3,1,1,h.y),1,-1,h.y);
            if(shape==Shape.Box){
                count=Clip(Clip(count,0,1,h.x),0,-1,h.x);
                return Clip(Clip(count,2,1,h.z),2,-1,h.z)!=0;
            }
            if(count==0)return false;
            // Cylinder axis is local Y. A disk can be wholly inside the
            // projected polygon even when none of its edges crosses the disk.
            bool positive=false,negative=false;
            a=polygon[count-1];a.y=0;
            for(int i=0;i<count;i++){
                b=polygon[i];b.y=0;
                if(Edge(a,b,r2))return true;
                float cross=a.x*b.z-b.x*a.z;
                positive|=cross>0;negative|=cross<0;a=b;
            }
            return positive!=negative;
        }
    }
}
