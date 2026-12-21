using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    internal static class WristEnd
    {
        // Reapplying a saturated measurement must not compound the scale.
        // Cache only meshes for which a profile was actually accepted.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mesh,Vector3[]> reference =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Mesh,Vector3[]>();

        // A measured section across the graft 40 mm proximal to the wrist.
        // No scaling outside the transition band or on the graft seam.
        internal static bool Fit(Mesh mesh, Vector3 wrist, Vector3 axis, Vector3 across, WristCalibration.Side side)
        {
            if(side==null || !side.confirm40mm || !side.Valid() ||
               side.wristWidth.origin!=WristCalibration.Origin.Measured ||
               side.wristThickness.origin!=WristCalibration.Origin.Measured)return false;
            if(!mesh || axis.sqrMagnitude<1e-8f || Vector3.Cross(axis,across).sqrMagnitude<1e-8f)return false;
            axis=axis.normalized;
            var y=Vector3.Cross(axis,across).normalized;
            var x=Vector3.Cross(y,axis);
            var tags=mesh.uv3;
            if(tags.Length!=mesh.vertexCount||mesh.normals.Length!=mesh.vertexCount)return false;
            var p=reference.TryGetValue(mesh,out var raw)?(Vector3[])raw.Clone():mesh.vertices;
            var lo=Vector2.positiveInfinity;
            var hi=Vector2.negativeInfinity;
            var tri=mesh.triangles;
            for(int i=0;i<tri.Length;i++){
                var a=p[tri[i]]-wrist;
                var b=p[tri[i%3==2?i-2:i+1]]-wrist;
                float da=Vector3.Dot(a,axis), db=Vector3.Dot(b,axis);
                if((da<.04f)==(db<.04f))continue;
                var v=Vector3.Lerp(a,b,Mathf.InverseLerp(da,db,.04f));
                var q=new Vector2(Vector3.Dot(v,x),Vector3.Dot(v,y));
                lo=Vector2.Min(lo,q);hi=Vector2.Max(hi,q);
            }
            var span=hi-lo;
            if(span.x<.005f || span.y<.005f)return false;
            var mid=(lo+hi)*.5f;
            float width=side.wristWidth.Metres(0)/span.x, thickness=side.wristThickness.Metres(0)/span.y;
            if(!float.IsFinite(width)||!float.IsFinite(thickness))return false;
            float sx=Mathf.Clamp(width,.88f,1.12f),sy=Mathf.Clamp(thickness,.88f,1.12f);
            if(raw==null)reference.Add(mesh,(Vector3[])p.Clone());
            if(width!=sx || thickness!=sy)
                Debug.LogWarning($"[W02] {mesh.name} 40 mm 截面已限幅。请求 {width:F3} × {thickness:F3}，实际 {sx:F3} × {sy:F3}。仅调整腕部外观。");
            sx-=1;sy-=1;
            var old=mesh.normals;
            for(int i=0;i<p.Length;i++){
                if(tags[i]==Vector2.up)continue;
                var v=p[i]-wrist;
                float d=Vector3.Dot(v,axis);
                float w=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.012f,.038f,d))*
                         Mathf.SmoothStep(1,0,Mathf.InverseLerp(.042f,.068f,d));
                p[i]+=w*(x*(Vector3.Dot(v,x)-mid.x)*sx+y*(Vector3.Dot(v,y)-mid.y)*sy);
            }
            mesh.vertices=p;
            mesh.RecalculateNormals();
            var n=mesh.normals;
            for(int i=0;i<p.Length;i++)if(tags[i]==Vector2.up || Vector3.Dot(p[i]-wrist,axis)<=.012f)n[i]=old[i];
            mesh.normals=n;
            mesh.RecalculateBounds();
            return true;
        }

        // The Elena graft has one open proximal boundary. Keep all vertices and all weights.
        internal static void Build(Mesh mesh,Vector3 wrist,Vector3 axis)
        {
            reference.Remove(mesh);
            if(mesh.subMeshCount!=1) throw new InvalidOperationException("Unexpected wrist submeshes");
            var tags=mesh.uv3;
            var vertices=mesh.vertices;
            var triangles=mesh.triangles;
            var next=new Dictionary<int,int>();
            float end=0;
            for(int i=0;i<vertices.Length;i++)
                end=Mathf.Max(end,Vector3.Dot(vertices[i]-wrist,axis));
            for(int i=0;i<triangles.Length;i+=3)
            for(int j=0;j<3;j++)
            {
                int a=triangles[i+j], b=triangles[i+(j+1)%3];
                if(tags[a]==Vector2.right && tags[b]==Vector2.right) next.Add(b,a);
            }
            var ring=new List<int>();
            int start=Array.IndexOf(tags,Vector2.right), p=start;
            do
            {
                ring.Add(p);
                if(ring.Count>next.Count || !next.TryGetValue(p,out p))
                    throw new InvalidOperationException("Invalid proximal boundary");
            } while(p!=start);
            if(ring.Count!=next.Count || end<=.04f) throw new InvalidOperationException("Unsupported wrist graft");

            // Keep the native bend zone (34 mm) and the 40 mm reference section.
            // Ease into a rounded tip. A finite ring avoids the former 40 coincident vertices.
            var original=mesh.normals;
            for(int i=0;i<vertices.Length;i++)
            {
                var delta=vertices[i]-wrist;
                float d=Vector3.Dot(delta,axis);
                if(d<=.040f) continue;
                float u=tags[i]==Vector2.right?1:Mathf.InverseLerp(.040f,end,d);
                float t=Mathf.InverseLerp(.46f,1,u);
                float radius=(1-.30f*Mathf.SmoothStep(0,1,u))*Mathf.Cos(1.35f*t);
                float length=.040f+.031f*(1.4f*u-.4f*u*u);
                vertices[i]=wrist+axis*length+(delta-axis*d)*radius;
            }
            var capped=new List<int>(triangles);
            for(int j=2;j<ring.Count;j++)
            {
                capped.Add(start); capped.Add(ring[j-1]); capped.Add(ring[j]);
            }
            mesh.vertices=vertices;
            mesh.SetTriangles(capped,0);
            mesh.RecalculateNormals();
            var normals=mesh.normals;
            for(int i=0;i<vertices.Length;i++)
            {
                float d=Vector3.Dot(vertices[i]-wrist,axis);
                if(d<=.034f) normals[i]=original[i];
                else if(tags[i]==Vector2.right) normals[i]=axis;
                else normals[i]=Vector3.Lerp(original[i],normals[i],Mathf.InverseLerp(.034f,.05f,d)).normalized;
            }
            mesh.normals=normals;

            // A bridge triangle spanning separate hand UV islands samples
            // non-skin texels. Use its authored vertex tone at that seam.
            var uv=mesh.uv;
            var colors=mesh.colors;
            triangles=mesh.triangles;
            for(int i=0;i<triangles.Length;i+=3)
            {
                int a=triangles[i],b=triangles[i+1],c=triangles[i+2];
                if((uv[a]-uv[b]).sqrMagnitude<.25f && (uv[b]-uv[c]).sqrMagnitude<.25f &&
                   (uv[c]-uv[a]).sqrMagnitude<.25f) continue;
                for(int j=i;j<i+3;j++)
                {
                    int v=triangles[j];
                    colors[v].a=Mathf.Min(colors[v].a,.919f);
                }
            }
            mesh.colors=colors;
        }

    }
}
