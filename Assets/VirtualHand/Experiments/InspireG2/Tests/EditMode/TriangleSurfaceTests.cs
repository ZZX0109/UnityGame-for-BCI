using System;
using NUnit.Framework;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2.Tests
{
    public class TriangleSurfaceTests
    {
        static readonly Vector3 X=Vector3.right,Y=Vector3.up,Z=Vector3.forward,O=Vector3.zero;
        readonly SurfaceHit[] hits=new SurfaceHit[4];

        [Test] public void SnapshotCopiesInputAndUsesBothSides()
        {
            var v=new[]{O,.04f*X,.04f*Y};
            var ids=new[]{0,1,2};
            var mesh=new TriangleSurface(v,ids);
            v[0]=Z;ids[1]=0;
            Vector3 plane=(X+Y)*.01f;
            foreach(var axis in new[]{Z,-Z})
            {
                Assert.AreEqual(1,mesh.Contacts(plane+axis*.005f,.006f,0,hits));
                Assert.AreEqual(-.001f,hits[0].gap,1e-7f);
                Assert.Greater(Vector3.Dot(axis,hits[0].normal),.999999f);
                Assert.Less((hits[0].point-plane+.0005f*axis).magnitude,1e-7f);
            }
            Assert.AreEqual(0,mesh.Contacts(plane+.007f*Z,.006f,0,hits));
            Assert.AreEqual(1,mesh.Contacts(plane+.007f*Z,.006f,.0011f,hits));
            Assert.AreEqual(.001f,hits[0].gap,1e-7f);
        }

        [Test] public void OpenBoundaryEdgesAndVerticesGiveRadialNormals()
        {
            var mesh=new TriangleSurface(new[]{O,X,Y},new[]{0,1,2});
            Vector3 edge=.01f*X;
            Vector3 d=new Vector3(0,-.004f,.003f);
            Assert.AreEqual(1,mesh.Contacts(edge+d,.006f,0,hits));
            Assert.Greater(Vector3.Dot(d.normalized,hits[0].normal),.999999f);
            Assert.AreEqual(-.001f,hits[0].gap,1e-7f);
            d=new Vector3(-.003f,-.004f,0);
            Assert.AreEqual(1,mesh.Contacts(d,.006f,0,hits));
            Assert.Greater(Vector3.Dot(d.normalized,hits[0].normal),.999999f);
        }

        [Test] public void NoSpuriousEdgeImpulseAcrossDuplicatedSeam()
        {
            var v=new[]{O,X,Y, X,Y,X+Y};
            var mesh=new TriangleSurface(v,new[]{0,1,2,3,5,4});
            for(int i=-20;i<=20;i++)
            {
                var center=.5f*(X+Y)+i*.0001f*X+.004f*Z;
                Assert.AreEqual(1,mesh.Contacts(center,.006f,0,hits));
                Assert.Greater(Vector3.Dot(hits[0].normal,Z),.999999f);
            }
        }

        [Test] public void ConcaveCornerKeepsIndependentPlanesDeepestFirst()
        {
            var mesh=new TriangleSurface(new[]{O,X,Y,Z},new[]{0,1,2,0,2,3,0,3,1});
            Vector3 center=new Vector3(.003f,.004f,.002f);
            Assert.AreEqual(3,mesh.Contacts(center,.006f,0,hits));
            Assert.AreEqual(-.004f,hits[0].gap,1e-7f);
            Assert.AreEqual(-.003f,hits[1].gap,1e-7f);
            Assert.AreEqual(-.002f,hits[2].gap,1e-7f);
            var one=new SurfaceHit[1];
            Assert.AreEqual(1,mesh.Contacts(center,.006f,0,one));
            Assert.Greater(Vector3.Dot(Z,one[0].normal),.999999f);
        }

        [Test] public void RejectInvalidMeshesAndQueries()
        {
            var v=new[]{O,X,Y};
            Assert.Throws<ArgumentException>(()=>new TriangleSurface(v,new[]{0,1,1}));
            Assert.Throws<ArgumentException>(()=>new TriangleSurface(v,new[]{0,1}));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new TriangleSurface(v,new[]{0,-1,2}));
            var good=new TriangleSurface(v,new[]{0,1,2});
            v[1].y=float.NaN;
            Assert.Throws<ArgumentException>(()=>new TriangleSurface(v,new[]{0,1,2}));
            Assert.Throws<ArgumentException>(()=>good.Contacts(v[1],1,0,hits));
            Assert.Throws<ArgumentException>(()=>good.Contacts(O,float.PositiveInfinity,0,hits));
            Assert.Throws<ArgumentException>(()=>good.Contacts(O,.005f,-.001f,hits));
        }

        [Test] public void ReadableUnityMeshWithReflectedNonuniformTransform()
        {
            var source=new Mesh();
            try
            {
                source.vertices=new[]{O,X,Y};
                source.triangles=new[]{0,1,2};
                var m=Matrix4x4.TRS(new Vector3(.1f,.01f,-.04f),Quaternion.Euler(27,-39,17),
                    new Vector3(-.08f,.04f,.03f));
                var surface=TriangleSurface.FromMesh(source,m);
                source.Clear();
                var foot=m.MultiplyPoint3x4(new Vector3(.31f,.25f,0));
                var axis=m.MultiplyVector(Z).normalized;
                Assert.AreEqual(1,surface.Contacts(foot+axis*.005f,.006f,0,hits));
                Assert.Less((hits[0].point-foot+.0005f*axis).magnitude,2e-7f);
                Assert.Greater(Vector3.Dot(hits[0].normal,axis),.99999f);
            }
            finally {UnityEngine.Object.DestroyImmediate(source);}
        }

        [Test] public void BeadSeamNearVertexStillHasAProximitySample()
        {
            var part=new MeshWorkpiece(true);
            var mesh=new TriangleSurface(part.vertices,part.indices);
            var hits=new SurfaceHit[1];
            var p=new Vector3(-.021770298f,.006891739f,.012027933f);
            for(int i=-40;i<=40;i++)
            {
                var center=p+Vector3.up*(i*.000001f);
                Assert.AreEqual(1,mesh.Contacts(center,.006f,.005f,hits));
                Assert.AreEqual(center.magnitude-MeshWorkpiece.Waist-.006f,hits[0].gap,.00005f);
            }
            Assert.Zero(mesh.Contacts(Vector3.zero,.003f,0,hits));
            Assert.Positive(mesh.Contacts(Vector3.zero,.004f,0,hits));
        }

        [Test] public void ThroughBoreAdmitsSmallProbeButBlocksLargeProbe()
        {
            var part=new MeshWorkpiece();
            var mesh=new TriangleSurface(part.vertices,part.indices);
            for(int z=-32;z<=32;z++)
                Assert.AreEqual(0,mesh.Contacts(Z*(.001f*z),.006f,0,hits));
            Assert.AreEqual(4,mesh.Contacts(O,.008f,0,hits));
            Assert.Less(hits[0].gap,-.001f);
            Assert.Greater(mesh.Contacts(Z*.019f,.009f,0,hits),0);
            Assert.Greater(hits[0].normal.z,.25f);
        }

        [Test] public void FullWaistAndBoreCircuitNoMissingContactOrNormalFlip()
        {
            var part=new MeshWorkpiece();
            var mesh=new TriangleSurface(part.vertices,part.indices);
            const int n=1024;
            int total=0;
            foreach(bool bore in new[]{false,true})
            {
                Vector3 previous=O;
                for(int i=0;i<=n;i++)
                {
                    float a=i*(2*PI/n);
                    Vector3 ray=new Vector3(Cos(a),Sin(a),0);
                    Vector3 p=bore?.003f*ray+.017f*Z:.02425f*ray+.0003f*Z;
                    int count=mesh.Contacts(p,.006f,0,hits,out var tested);
                    total+=tested;
                    Assert.Greater(count,0);
                    Assert.Less(hits[0].gap,0);
                    if(!bore)Assert.AreEqual(1,count);
                    Assert.Greater(Vector3.Dot(hits[0].normal,ray)*(bore?-1:1),bore?.92f:.999f);
                    if(i>0)Assert.Greater(Vector3.Dot(previous,hits[0].normal),.994f);
                    previous=hits[0].normal;
                }
            }
            Assert.Less(total,2*(n+1)*mesh.TriangleCount/4);
            TestContext.WriteLine($"Waist and bore, queries {2*(n+1)}, tested {total} of {2*(n+1)*mesh.TriangleCount} triangles");
        }

        // Independent point/triangle reference: project onto a face using
        // barycentrics and check all three line segments when outside.
        static float Edge2(Vector3 p,Vector3 a,Vector3 b)
        {
            var v=b-a;
            return (p-a-v*Clamp01(Vector3.Dot(p-a,v)/v.sqrMagnitude)).sqrMagnitude;
        }
        static float Brute2(Vector3 p,Vector3 a,Vector3 b,Vector3 c)
        {
            Vector3 u=b-a,v=c-a,w=p-a;
            double uu=Vector3.Dot(u,u),uv=Vector3.Dot(u,v),vv=Vector3.Dot(v,v);
            double wu=Vector3.Dot(w,u),wv=Vector3.Dot(w,v);
            double d=uu*vv-uv*uv,s=wu*vv-wv*uv,t=wv*uu-wu*uv;
            if(s>=0&&t>=0&&s+t<=d)
            {
                var n=Vector3.Cross(u,v);
                float h=Vector3.Dot(n,w);
                return h*h/n.sqrMagnitude;
            }
            return Min(Edge2(p,a,b),Min(Edge2(p,b,c),Edge2(p,c,a)));
        }

        [Test] public void BvhMatchesBruteForceOnBoreAndFlanges()
        {
            var part=new MeshWorkpiece();
            var mesh=new TriangleSurface(part.vertices,part.indices);
            var rng=new System.Random(3965);
            float Draw()=>(float)(2*rng.NextDouble()-1);
            var v=part.vertices;var ix=part.indices;
            float worst=0;int contacts=0;
            for(int i=0;i<160;i++)
            {
                var p=new Vector3(.029f*Draw(),.029f*Draw(),.026f*Draw());
                float best=float.PositiveInfinity;
                for(int j=0;j<ix.Length;j+=3)
                    best=Min(best,Brute2(p,v[ix[j]],v[ix[j+1]],v[ix[j+2]]));
                float gap=Sqrt(best)-.006f;
                int count=mesh.Contacts(p,.006f,0,hits);
                Assert.AreEqual(gap<=2e-7f,count>0);
                if(count==0)continue;
                contacts++;
                worst=Max(worst,Abs(hits[0].gap-gap));
                Assert.Less(Abs(hits[0].normal.sqrMagnitude-1),2e-5f);
            }
            Assert.Greater(contacts,32);
            Assert.Less(worst,5e-7f);
            TestContext.WriteLine($"BVH vs brute force, contacts {contacts}/160, max error {worst*1000} mm");
        }
    }
}
