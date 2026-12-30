using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Neuralife.Integration;
using System.Text;
using UnityEngine.Profiling;

public class H39DeliveryTests
{
    static string Folder=>H39Tests.Output;
    static bool Export=>Environment.GetEnvironmentVariable("B39_SURFACE")=="1"&&!string.IsNullOrEmpty(Folder);
    public static void Geometry(BWearPreview p,string name)
    {
        var m=p.Linkage;
        m.Update(5,false,true);
        if(p.Prop!=0)m.DrawReference(p.Prop);
        try
        {
            using var f=new BinaryWriter(File.Create(Path.Combine(Folder,name+".geo")));
            void MeshOut(string id,Mesh mesh,Matrix4x4 mat)
            {
                byte[] b=Encoding.UTF8.GetBytes(id);
                f.Write(b.Length);f.Write(b);
                var vertices=mesh.vertices;var tri=mesh.triangles;
                f.Write(vertices.Length);f.Write(tri.Length/3);
                foreach(var v in vertices)
                {
                    var w=mat.MultiplyPoint3x4(v);
                    f.Write(w.x);f.Write(w.y);f.Write(w.z);
                }
                foreach(int i in tri)f.Write(i);
            }
            foreach(var kv in m.Items)
            {
                var part=kv.Value;
                if(part.enabled)MeshOut(kv.Key,part.GetComponent<MeshFilter>().sharedMesh,part.transform.localToWorldMatrix);
            }
            var skin=new Mesh();
            try
            {
                for(int i=0;i<3;i++)
                {
                    var target=p.Visuals[i].Target;
                    target.BakeMesh(skin,false);
                    MeshOut("skin"+i,skin,target.transform.localToWorldMatrix);
                }
            }
            finally{BWearPreview.Release(skin);}
        }
        finally{m.Clear();}
    }
    [TestCase(false)][TestCase(true)]
    public void Sweep(bool left)
    {
        var q=new float[20];var a=new float[20];var b=new float[20];H39Motion.Pose(0,a);
        using var p=new BWearPreview(left);
        string side=left?"L":"R";
        var areas=new[]{true,true,true};
        int step=0;
        var rows=new StringBuilder("frame,pose,blend,finger,deg,strokeMm,lengthError,holeError,valid,residualDeg,fault\n");
        foreach(int id in new[]{0,6,7,8,9,10,11,12,13,14,15})
        {
            H39Motion.Pose(id,b);
            for(int k=1;k<=3;k++)
            {
                float u=k/3f;
                for(int j=0;j<20;j++)q[j]=Mathf.Lerp(a[j],b[j],u);
                float roll=id==14?u*142:id==15?(1-u)*142:0;
                float arm=id==15?u*.68f:0;
                p.Animate(arm,arm,roll,q,Quaternion.identity);
                p.ShapeByPose(1,areas,true,q,roll);p.Station=4;
                p.Prop=id==9?1:id==11?2:0;
                var bones=p.BoneState();
                p.Render(0,false);p.Render(7,false);
                CollectionAssert.AreEqual(bones,p.BoneState());
                string name=side+step.ToString("D3");
                if(Export)
                {
                    Geometry(p,name);
                    p.Station=7;p.Render(7,false);H39Tests.Photo(p,name);
                    if(k==3)
                    {
                        p.Station=1;p.Render(7,false);H39Tests.Photo(p,name+"-palm");
                    }
                }
                int index=0;
                foreach(var c in p.Linkage.Chains)
                    rows.AppendLine(FormattableString.Invariant($"{step},{id},{k},{index++},{c.Angle:F4},{c.Stroke:F5},{c.LengthError:F6},{c.HoleError:F6},{c.Valid},{c.Residual:F4},{p.Linkage.Fault}"));
                step++;
            }
            Array.Copy(b,a,20);
        }
        if(!string.IsNullOrEmpty(Folder))File.WriteAllText(Path.Combine(Folder,side+"-sweep.csv"),rows.ToString());
    }
    [Test]
    public void Appearance()
    {
        var q=new float[20];H39Motion.Pose(6,q);
        using var p=new BWearPreview();
        p.Animate(.53f,.61f,18,q,Quaternion.identity);
        var bones=p.BoneState();
        for(int part=0;part<3;part++)
        {
            p.Station=part==0?5:part==1?4:0;
            for(int step=0;step<=2;step++)
            {
                p.Shape(0);p.Visuals[part].Weight(step*.5f);
                p.Render(0,false);H39Tests.Photo(p,$"fit{part}-{step}");
                CollectionAssert.AreEqual(bones,p.BoneState());
            }
        }
        p.Shape(1);
        foreach(int station in new[]{0,1,2,3,4,5,6,7})
        {
            p.Station=station;p.Render(7,false);
            H39Tests.Photo(p,"angle"+station);
        }
    }
    [Test]
    public void MobileComparison()
    {
        var report=new StringBuilder("lod,sides,triangles,enabledRenderers,meshMaterialBytes,elapsedMsPerUpdateAndCamera,editorBatches\n");
        for(int lod=0;lod<3;lod++)
        {
            using var p=new BWearPreview(false,lod);
            using var other=new BWearPreview(true,lod);
            foreach(int sides in new[]{1,2})
            {
                var pair=new[]{p,other}.Take(sides).ToArray();
                foreach(var c in pair){c.Sample(3);c.Station=4;c.Render(7,false);}
                int tris=pair.Sum(c=>c.Linkage.Triangles),renderers=pair.Sum(c=>c.Linkage.Draws);
                var objects=pair.SelectMany(c=>c.Linkage.Items.Values)
                    .SelectMany(o=>new UnityEngine.Object[]{o.GetComponent<MeshFilter>().sharedMesh,o.sharedMaterial}).Distinct();
                long total=objects.Sum(x=>Profiler.GetRuntimeMemorySizeLong(x));
                var timer=System.Diagnostics.Stopwatch.StartNew();
                for(int i=0;i<36;i++)foreach(var c in pair){c.Sample(i%5);c.Render(7,false);}
                timer.Stop();
                int batches=UnityEditor.UnityStats.batches;
                report.AppendLine(FormattableString.Invariant($"{lod},{sides},{tris},{renderers},{total},{timer.Elapsed.TotalMilliseconds/36:F4},{batches}"));
                Assert.Greater(tris,4000);
            }
            H39Tests.Photo(p,"level"+lod);
        }
        if(!string.IsNullOrEmpty(Folder))File.WriteAllText(Path.Combine(Folder,"lod.csv"),report.ToString());
    }
    [Test]
    public void DeterministicReplay()
    {
        var raw=BWearSample.Capture();var fit=new BFit{subject="B.demo.M"};
        var source=BCup.Compare(raw,fit,.55f,"baseline");
        var copy=BCup.ReadVerified(source,raw);
        using var p=new BWearPreview();
        bool draw=Environment.GetEnvironmentVariable("B_WEAR_DRAW_ALL")=="1";
        int renders=0,fail=0;
        var rows=new StringBuilder("frame,stage,pads,held,complete,itemX,itemY,itemZ,valid,fault\n");
        foreach(var tick in copy.need)
        {
            p.Pose(tick.q,tick.wrist);
            var before=p.BoneState();
            foreach(int mode in new[]{5,7})
            {
                p.Render(mode,false,draw);
                if(draw)renders++;
                CollectionAssert.AreEqual(before,p.BoneState());
            }
            var v=tick.item;var m=p.Linkage;
            bool ok=string.IsNullOrEmpty(m.Fault);
            if(!ok)fail++;
            rows.AppendLine(FormattableString.Invariant($"{tick.ms/10},{tick.phase},{tick.pads},{tick.held},{tick.complete},{v.x:R},{v.y:R},{v.z:R},{ok},{m.Fault}"));
        }
        Assert.AreEqual(551,copy.need.Count);
        Assert.AreEqual(JsonUtility.ToJson(source),JsonUtility.ToJson(copy));
        if(!string.IsNullOrEmpty(Folder))File.WriteAllText(Path.Combine(Folder,"replay39.csv"),rows.ToString());
        Debug.Log("B39 renders="+renders+" rangeFaults="+fail);
    }
}
