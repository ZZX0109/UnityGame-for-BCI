using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    internal static class WristEnd
    {
        // The Elena graft has one open proximal boundary. Keep all vertices and all weights.
        internal static void Build(Mesh mesh,Vector3 wrist,Vector3 axis)
        {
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
