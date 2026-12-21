using UnityEngine;
using System.Collections.Generic;

namespace Neuralife.G2
{
    // Post-skin soft surface only. Never feeds the contact mask, motion or grade.
    sealed class SurfaceCompliance
    {
        readonly SkinnedMeshRenderer skin;
        readonly Mesh source, work, sample = new Mesh();
        readonly Vector3[] baseline, points;
        readonly Transform[] bones;
        readonly BoneWeight[] weights;
        readonly Matrix4x4[] bind, matrices;
        readonly List<Vector3> posed = new List<Vector3>();
        public SurfaceCompliance(SkinnedMeshRenderer renderer)
        {
            skin=renderer;
            source=renderer.sharedMesh;
            work=Object.Instantiate(source);
            work.MarkDynamic();
            baseline=source.vertices;
            points=new Vector3[baseline.Length];
            bones=skin.bones;
            weights=source.boneWeights;
            bind=source.bindposes;
            matrices=new Matrix4x4[bind.Length];
        }
        public void Restore(){if(skin && skin.sharedMesh==work)skin.sharedMesh=source;}
        public void Dispose(){ Restore(); Object.Destroy(work); Object.Destroy(sample); }

        public void Resolve(Transform cylinder)
        {
            Restore();
            skin.BakeMesh(sample,true);
            sample.GetVertices(posed);
            var localToWorld=skin.transform.localToWorldMatrix;
            var up=cylinder.up;
            var center=cylinder.position;
            for(int b=0;b<bind.Length;b++)matrices[b]=bones[b].localToWorldMatrix*bind[b];
            bool changed=false;
            System.Array.Copy(baseline,points,points.Length);
            for(int i=0;i<points.Length;i++)
            {
                Vector3 d=localToWorld.MultiplyPoint3x4(posed[i])-center;
                float h=Vector3.Dot(d,up), end=.05f-Mathf.Abs(h);
                if(end<=0)continue;
                Vector3 radial=d-up*h;
                float side=.019f-radial.magnitude;
                if(side<=0)continue;
                var normal=end<side?up*Mathf.Sign(h):radial.normalized;
                var w=weights[i];
                var m=Matrix4x4.identity;
                for(int col=0;col<3;col++)
                {
                    m.SetColumn(col,matrices[w.boneIndex0].GetColumn(col)*w.weight0+
                        matrices[w.boneIndex1].GetColumn(col)*w.weight1+
                        matrices[w.boneIndex2].GetColumn(col)*w.weight2+
                        matrices[w.boneIndex3].GetColumn(col)*w.weight3);
                }
                if(Mathf.Abs(m.determinant)<1e-10f)continue;
                // Keep errors beyond the deformation budget visible in residual checks.
                points[i]+=m.inverse.MultiplyVector(normal*Mathf.Min(.006f,Mathf.Min(end,side)+.00003f));
                changed=true;
            }
            if(!changed)return;
            work.vertices=points;
            work.RecalculateNormals();
            work.RecalculateBounds();
            skin.sharedMesh=work;
        }
    }
}
