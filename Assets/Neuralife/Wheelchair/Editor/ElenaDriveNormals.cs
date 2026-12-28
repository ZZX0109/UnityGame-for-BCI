using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

namespace Neuralife.Wheelchair.Editor
{
    // Import only. Weld the *normals* at UV seams without touching contact vertices,
    // indices, pivots, or the calibrated Elena Release displacement.
    sealed class ElenaDriveNormals : AssetPostprocessor
    {
        void OnPostprocessModel(GameObject model)
        {
            if(assetPath!="Assets/Neuralife/Wheelchair/Resources/ElenaDriveHands.fbx")return;
            foreach(var filter in model.GetComponentsInChildren<MeshFilter>()) Smooth(filter.sharedMesh);
            foreach(var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>()) Smooth(skin.sharedMesh);
        }
        static void Smooth(Mesh mesh)
        {
            var v=mesh.vertices;
            var tri=mesh.triangles;
            var groups=new Dictionary<Vector3,int>();
            int[] ids=new int[v.Length];
            for(int i=0;i<v.Length;++i)
            {
                if(!groups.TryGetValue(v[i],out int g))groups.Add(v[i],g=groups.Count);
                ids[i]=g;
            }
            Vector3[] Normals(Vector3[] points)
            {
                var n=new Vector3[groups.Count];
                for(int i=0;i<tri.Length;i+=3)
                {
                    int a=tri[i],b=tri[i+1],c=tri[i+2];
                    var f=Vector3.Cross(points[b]-points[a],points[c]-points[a]);
                    n[ids[a]]+=f;n[ids[b]]+=f;n[ids[c]]+=f;
                }
                // FBX units can be centimetres or metres. Normalise relative to the actual area.
                for(int i=0;i<n.Length;i++)n[i]/=Mathf.Max(n[i].magnitude,1e-18f);
                for(int pass=0;pass<2;pass++)
                {
                    var next=new Vector3[n.Length];
                    for(int i=0;i<tri.Length;i+=3)
                    {
                        int a=ids[tri[i]],b=ids[tri[i+1]],c=ids[tri[i+2]];
                        var mean=n[a]+n[b]+n[c];
                        next[a]+=mean;next[b]+=mean;next[c]+=mean;
                    }
                    for(int i=0;i<n.Length;++i)n[i]=next[i].normalized;
                }
                var result=new Vector3[v.Length];
                for(int i=0;i<v.Length;++i)result[i]=n[ids[i]];
                return result;
            }
            var basis=Normals(v);
            mesh.normals=basis;
            if(mesh.blendShapeCount!=1 || mesh.GetBlendShapeFrameCount(0)!=1)return;
            string key=mesh.GetBlendShapeName(0);
            float weight=mesh.GetBlendShapeFrameWeight(0,0);
            var dv=new Vector3[v.Length];var dt=new Vector3[v.Length];
            mesh.GetBlendShapeFrameVertices(0,0,dv,null,dt);
            for(int i=0;i<v.Length;++i)v[i]+=dv[i];
            var dn=Normals(v);
            for(int i=0;i<v.Length;++i)dn[i]-=basis[i];
            mesh.ClearBlendShapes();
            mesh.AddBlendShapeFrame(key,weight,dv,dn,dt);
        }
    }
}
