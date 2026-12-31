using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    internal static class WristEnd
    {
        // Both private skins must use the same bind-space deformation at
        // the shared rim. Moving only the forearm leaves the palm heel proud.
        internal static void Taper(Mesh cuff, Mesh palm, int palmElbowIndex,
                                   Transform elbow, Transform wrist, Vector3 across)
        {
            if (!cuff.name.EndsWith(" (wrist bend skin)", StringComparison.Ordinal) ||
                !palm.name.EndsWith(" (wrist bend skin)", StringComparison.Ordinal))
                throw new InvalidOperationException("Wrist contour requires private bend skins.");
            var fromElbow = cuff.bindposes[0].inverse;
            var binds = palm.bindposes;
            if ((uint)palmElbowIndex >= (uint)binds.Length)
                throw new InvalidOperationException("Missing common forearm binding.");
            var toCuff = fromElbow * binds[palmElbowIndex];
            var origin = fromElbow.MultiplyPoint3x4(elbow.InverseTransformPoint(wrist.position));
            var axis = (fromElbow.MultiplyPoint3x4(Vector3.zero) - origin).normalized;
            var depth = Vector3.Cross(axis,fromElbow.MultiplyVector(elbow.InverseTransformVector(across))).normalized;
            if (!(depth.sqrMagnitude > .99f))
                throw new InvalidOperationException("Degenerate wrist contour axes.");
            var width = Vector3.Cross(depth,axis);

            // Start within the heel of the palm, before the seam at -10..-3 mm.
            // A second slope prevents the original round end bulging back out.
            // This runs once at binding. Axial shortening starts past the bend.
            void Fit(Mesh mesh, Matrix4x4 local, bool cap)
            {
                var vertices=mesh.vertices;
                var normals=mesh.normals;
                var inverse=local.inverse;
                var normalIn=inverse.transpose;
                var normalOut=local.transpose;
                for(int i=0;i<vertices.Length;i++)
                {
                    var v=local.MultiplyPoint3x4(vertices[i])-origin;
                    float d=Vector3.Dot(v,axis);
                    if(d<=-.027f)continue;
                    // Finish narrowing at the wrist joint. A slow taper
                    // beyond it keeps the heel from swelling above the stem.
                    const float heelSpan=.026f, wristSpan=.042f;
                    const float heelWidth=.258f, heelDepth=.316f;
                    const float endWidth=.022f, endDepth=.143f;
                    float t=Mathf.Clamp01((d+.027f)/heelSpan);
                    float s=Mathf.Clamp01((d-.005f)/wristSpan);
                    float q=t*t*(3-2*t), r=s*s*(3-2*s);
                    float dw=heelWidth+endWidth*r, dh=heelDepth+endDepth*r;
                    float a=1-q*dw, b=1-q*dh;
                    float x=Vector3.Dot(v,width), y=Vector3.Dot(v,depth);
                    float z=cap && d>.034f ? 12f/37f : 1f;
                    var shift=(a-1)*x*width+(b-1)*y*depth+(z-1)*(d-.034f)*axis;
                    vertices[i]+=inverse.MultiplyVector(shift);

                    // Inverse transpose of the local deformation gradient.
                    // Keep the imported smooth normals on both UV islands.
                    var n=normalIn.MultiplyVector(normals[i]);
                    float nx=Vector3.Dot(n,width)/a, ny=Vector3.Dot(n,depth)/b;
                    float dq=6*t*(1-t)/heelSpan, dr=6*s*(1-s)/wristSpan;
                    float da=-dq*dw-q*endWidth*dr;
                    float db=-dq*dh-q*endDepth*dr;
                    float nz=(Vector3.Dot(n,axis)-x*da*nx-y*db*ny)/z;
                    normals[i]=normalOut.MultiplyVector(width*nx+depth*ny+axis*nz).normalized;
                }
                mesh.vertices=vertices;
                mesh.normals=normals;
                mesh.RecalculateBounds();
            }
            Fit(cuff,Matrix4x4.identity,true);
            Fit(palm,toCuff,false);
        }

        // ADL shows a detached short cuff. Shape only the runtime graft, once,
        // in its bind space. Never scale the wrist transform, its hand or its
        // seam. A valid measured section always takes precedence over this fit.
        internal static void FitUncalibrated(Mesh mesh, Transform elbow, Transform wrist, Vector3 across)
        {
            if (!mesh.name.EndsWith(" (wrist bend skin)", StringComparison.Ordinal))
                throw new InvalidOperationException("Expected a private wrist skin.");
            var fromElbow = mesh.bindposes[0].inverse;
            Vector3 origin = fromElbow.MultiplyPoint3x4(elbow.InverseTransformPoint(wrist.position));
            Vector3 axis = (fromElbow.MultiplyPoint3x4(Vector3.zero) - origin).normalized;
            Vector3 wide = fromElbow.MultiplyVector(elbow.InverseTransformVector(across));
            Vector3 normal = Vector3.Cross(axis, wide).normalized;
            if (!(normal.sqrMagnitude > .99f)) return;
            wide = Vector3.Cross(normal, axis);

            // The original 40 mm section is almost round. Ease towards an
            // oval over the carpal region. Preserve axial positions throughout
            // the 34 mm bend span and finish the closed cap at 51 mm.
            var vertices = mesh.vertices;
            var tags = mesh.uv3;
            var original = mesh.normals;
            for (int i = 0; i < vertices.Length; ++i)
            {
                if (tags[i] == Vector2.up) continue;
                Vector3 v = vertices[i] - origin;
                float d = Vector3.Dot(v, axis);
                if (d <= .002f) continue;
                float blend = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.002f, .027f, d));
                vertices[i] -= blend * (.10f * Vector3.Dot(v, wide) * wide +
                                         .25f * Vector3.Dot(v, normal) * normal);
                if (d > .034f)
                    vertices[i] -= axis * ((d - .034f) * (20f / 37f));
            }
            mesh.vertices = vertices;
            mesh.RecalculateNormals();
            var updated = mesh.normals;
            for (int i = 0; i < vertices.Length; ++i)
            {
                float d = Vector3.Dot(vertices[i] - origin, axis);
                if (tags[i] == Vector2.up || d <= .002f) updated[i] = original[i];
                else if (tags[i] == Vector2.right) updated[i] = axis;
                else if (d < .011f)
                    updated[i] = Vector3.Lerp(original[i], updated[i], Mathf.InverseLerp(.002f, .011f, d)).normalized;
            }
            mesh.normals = updated;
            mesh.RecalculateBounds();
        }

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

            ProtectTextureSeam(mesh);
        }

        internal static void ProtectTextureSeam(Mesh mesh)
        {
            // A bridge triangle spanning separate hand UV islands samples
            // non-skin texels. Use its authored vertex tone at that seam.
            var uv=mesh.uv;
            var colors=mesh.colors;
            var triangles=mesh.triangles;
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
