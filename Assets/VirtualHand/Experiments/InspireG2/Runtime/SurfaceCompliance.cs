using UnityEngine;
using System.Collections.Generic;

namespace Neuralife.G2
{
    // Post-skin soft surface only. Never feeds the contact mask, motion or grade.
    sealed class SurfaceCompliance
    {
        readonly SkinnedMeshRenderer skin;
        readonly Mesh source, work, sample = new Mesh();
        readonly Vector3[] baseline, points, relative, correction;
        readonly int[] triangles;
        const float Budget=SyncWearer.TissueTravelM;
        const float Clearance=.00003f;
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
            relative=new Vector3[baseline.Length];
            correction=new Vector3[baseline.Length];
            triangles=source.triangles;
            bones=skin.bones;
            weights=source.boneWeights;
            bind=source.bindposes;
            matrices=new Matrix4x4[bind.Length];
        }
        public void Restore(){if(skin && skin.sharedMesh==work)skin.sharedMesh=source;}
        public void Dispose(){ Restore(); Object.Destroy(work); Object.Destroy(sample); }

        static float MinProjection(Vector3 a,Vector3 b,Vector3 c,Vector3 n)=>
            Mathf.Min(Vector3.Dot(a,n),Mathf.Min(Vector3.Dot(b,n),Vector3.Dot(c,n)));
        public void Resolve(Transform cylinder)
        {
            Restore();
            skin.BakeMesh(sample,true);
            sample.GetVertices(posed);
            var localToWorld=skin.transform.localToWorldMatrix;
            var up=cylinder.up;
            var center=cylinder.position;
            var scale=cylinder.lossyScale;
            float halfHeight=Mathf.Abs(scale.y), radius=Mathf.Abs(scale.x)*.5f;
            for(int b=0;b<bind.Length;b++)matrices[b]=bones[b].localToWorldMatrix*bind[b];
            bool changed=false;
            System.Array.Copy(baseline,points,points.Length);
            for(int i=0;i<points.Length;i++)
            {
                relative[i]=localToWorld.MultiplyPoint3x4(posed[i])-center;
                // Near the rim, project neighbouring vertices to the same
                // side wall when reachable. Splitting them across the cap
                // and wall can leave a chord through the solid.
                var v=relative[i];
                float h=Vector3.Dot(v,up);
                Vector3 radial=v-h*up;
                float end=halfHeight-Mathf.Abs(h),side=radius-radial.magnitude;
                if(end<=0||side<=0){correction[i]=Vector3.zero;continue;}
                bool toCap=side+Clearance>Budget && end<side;
                correction[i]=(toCap?up*Mathf.Sign(h):radial.normalized)*
                    Mathf.Min(Budget,(toCap?end:side)+Clearance);
            }
            // Separate the entire face from the convex load, not only its
            // vertices. All points on one side of a tangent plane are safe.
            // Choose a radial or end plane with the smallest worst displacement.
            float search=(radius+Budget)*(radius+Budget)+halfHeight*halfHeight;
            for(int j=0;j<triangles.Length;j+=3)
            {
                int a=triangles[j],b=triangles[j+1],c=triangles[j+2];
                if(relative[a].sqrMagnitude>search && relative[b].sqrMagnitude>search &&
                    relative[c].sqrMagnitude>search)continue;
                Vector3 p=relative[a]+correction[a],q=relative[b]+correction[b],r=relative[c]+correction[c];
                var centroid=p+q+r;
                var cap=up*Mathf.Sign(Vector3.Dot(centroid,up));
                float end=halfHeight-MinProjection(p,q,r,cap);
                if(end<=0)continue;
                Vector3 outward=Vector3.ProjectOnPlane(centroid,up).normalized;
                float side=radius-MinProjection(p,q,r,outward);
                if(side<=0)continue;
                var n=side<end?outward:cap;
                float plane=(side<end?radius:halfHeight)+Clearance;
                for(int k=j;k<j+3;k++){
                    int id=triangles[k];
                    float needed=plane-Vector3.Dot(relative[id]+correction[id],n);
                    if(needed<=0)continue;
                    var next=correction[id]+n*needed;
                    if(next.sqrMagnitude>Budget*Budget)continue;
                    var moved=relative[id]+next;
                    if(Mathf.Abs(Vector3.Dot(moved,up))>=halfHeight ||
                        Vector3.ProjectOnPlane(moved,up).sqrMagnitude>=radius*radius)
                        correction[id]=next;
                }
            }
            for(int i=0;i<points.Length;i++){
                if(correction[i].sqrMagnitude==0)continue;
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
                points[i]+=m.inverse.MultiplyVector(correction[i]);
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
