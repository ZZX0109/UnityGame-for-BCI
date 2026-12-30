using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Neuralife.Integration;

// Separating axes of each baked triangle and the oriented box enclosing a bar.
// A positive projection is a lower bound on the Euclidean separation in metres.
// A nonpositive value signals overlap or touch, not a penetration depth.
public class BWearSurfaceTests
{
    static float Axial(float a,float b,float c,float half)
    {
        return Mathf.Max(Mathf.Min(a,Mathf.Min(b,c)),-Mathf.Max(a,Mathf.Max(b,c)))-half;
    }
    static float Gap(Vector3 a,Vector3 b,Vector3 c,Vector3 half,float best)
    {
        float gap=Axial(a.x,b.x,c.x,half.x);
        if(gap>=best)return gap;
        gap=Mathf.Max(gap,Axial(a.y,b.y,c.y,half.y));
        if(gap>=best)return gap;
        gap=Mathf.Max(gap,Axial(a.z,b.z,c.z,half.z));
        if(gap>=best)return gap;
        void Project(Vector3 axis)
        {
            float sq=axis.sqrMagnitude;
            if(sq<=1e-20f)return;
            float radius=half.x*Mathf.Abs(axis.x)+half.y*Mathf.Abs(axis.y)+half.z*Mathf.Abs(axis.z);
            float offset=Axial(Vector3.Dot(axis,a),Vector3.Dot(axis,b),Vector3.Dot(axis,c),radius);
            gap=Mathf.Max(gap,offset/Mathf.Sqrt(sq));
        }
        void Edge(Vector3 e)
        {
            Project(new Vector3(0,e.z,-e.y));
            Project(new Vector3(-e.z,0,e.x));
            Project(new Vector3(e.y,-e.x,0));
        }
        Project(Vector3.Cross(b-a,c-a));
        if(gap<best)Edge(b-a);
        if(gap<best)Edge(c-b);
        if(gap<best)Edge(a-c);
        return gap;
    }

    [Test] public void DetectTriangleWithAllVerticesOutsideAndGrazingContact()
    {
        Vector3 h=Vector3.one;
        float Slice(float z)=>Gap(new Vector3(-4,-2,z),new Vector3(4,-2,z),new Vector3(0,4,z),h,float.PositiveInfinity);
        Assert.Less(Slice(0),0);Assert.AreEqual(0,Slice(1));
        Assert.AreEqual(.002f,Slice(1.002f),1e-6f);
        // Overlapping AABBs, separated only on a diagonal.
        var a=new Vector3(3,0,0);var b=new Vector3(0,3,0);var c=new Vector3(3,3,0);
        Assert.AreEqual(1/Mathf.Sqrt(2),Gap(a,b,c,h,float.PositiveInfinity),1e-5f);
        Assert.AreEqual(1/Mathf.Sqrt(2),Gap(c,b,a,h,float.PositiveInfinity),1e-5f);
        Assert.IsTrue(Gap(h,h,h,h,float.PositiveInfinity)<=0);
    }

    [Test] public void ThreeBarsAndBakedHandAtEveryFrameAndFivePoses()
    {
        using var preview=new BWearPreview();
        var mesh=new Mesh();
        var vertices=new List<Vector3>();
        var points=new List<Vector3>();
        var tris=new List<int>();
        var report=new StringBuilder("input,frame,bar,triangleCount,closestTriangle,lowerBoundMm\n");
        float minimum=float.PositiveInfinity;
        string where="";
        void Measure(string input,int frame)
        {
            // Place the linkage from the final hand pose just as the camera does.
            preview.Render(1,false,false);
            var world=preview.BakeHand(mesh);
            Assert.AreEqual(1,mesh.subMeshCount);
            mesh.GetVertices(vertices);
            mesh.GetTriangles(tris,0);
            Assert.Greater(tris.Count,0);
            Assert.AreEqual(3,preview.Brace.BarCount);
            for(int bar=0;bar<preview.Brace.BarCount;bar++)
            {
                preview.Brace.BarBox(bar,out var toBar,out var half);
                var map=toBar*world;
                points.Clear();
                foreach(var p in vertices)points.Add(map.MultiplyPoint3x4(p));
                float best=float.PositiveInfinity;
                int closest=-1;
                for(int t=0;t<tris.Count;t+=3)
                {
                    float gap=Gap(points[tris[t]],points[tris[t+1]],points[tris[t+2]],half,best);
                    if(gap<best){best=gap;closest=t/3;}
                }
                Assert.GreaterOrEqual(closest,0);
                report.AppendLine(FormattableString.Invariant($"{input},{frame},{bar},{tris.Count/3},{closest},{1000*best:F6}"));
                if(best<minimum){minimum=best;where=$"{input} frame={frame} bar={bar} triangle={closest}";}
            }
        }
        try
        {
            for(int i=0;i<5;i++){preview.Sample(i);Measure("pose",i);}
            var pair=BCup.Compare(BWearSample.Capture(),new BFit{subject="B.demo.M"},.55f,"control");
            Assert.AreEqual(551,pair.need.Count);
            foreach(var t in pair.need){preview.Pose(t.q,t.wrist);Measure("original",t.ms/10);}
        }
        finally{BWearPreview.Release(mesh);}
        var folder=Environment.GetEnvironmentVariable("B_WEAR_OUT");
        if(!string.IsNullOrEmpty(folder))File.WriteAllText(Path.Combine(folder,"surface.csv"),report.ToString());
        Assert.That(minimum,Is.InRange(.0001f,.015f),where);
    }
}
