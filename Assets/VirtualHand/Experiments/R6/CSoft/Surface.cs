using UnityEngine;
namespace Neuralife.R6
{
    // One slice of the solver grid. Points are in local metres.
    public static class Surface
    {
        public static void UpdateMesh(Mesh mesh, Vector3[] points, int n)
        {
            if (n<2 || points.Length!=n*n) throw new System.ArgumentException("grid");
            foreach(var p in points)
                if (!(p.sqrMagnitude<100)) throw new System.ArgumentException("point");
            if (mesh.vertexCount!=points.Length)
            {
                mesh.Clear();
                mesh.vertices=points;
                var triangles=new int[6*(n-1)*(n-1)];
                int k=0;
                for(int i=0;i<n-1;i++) for(int j=0;j<n-1;j++)
                {
                    int a=i*n+j;
                    foreach(int v in new[]{a,a+1,a+n,a+1,a+n+1,a+n}) triangles[k++]=v;
                }
                mesh.triangles=triangles;
            }
            else mesh.vertices=points;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }
    }
}
