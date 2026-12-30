using System;
using System.IO;
using System.Linq;
using System.Globalization;
using NUnit.Framework;
using UnityEngine;
using Neuralife.Integration;

public class BWearPreviewTests
{
    static string Output=>Environment.GetEnvironmentVariable("B_WEAR_OUT");
    static void Capture(RenderTexture texture,string id)
    {
        if(string.IsNullOrEmpty(Output))return;
        var saved=RenderTexture.active;
        var img=new Texture2D(texture.width,texture.height,TextureFormat.RGB24,false);
        try
        {
            RenderTexture.active=texture;
            img.ReadPixels(new Rect(0,0,img.width,img.height),0,0);img.Apply();
            File.WriteAllBytes(Path.Combine(Output,id+".png"),img.EncodeToPNG());
            var colors=img.GetPixels32();
            Assert.Greater(colors.Count(c=>c.r>90||c.g>95),3000,id);
        }
        finally{RenderTexture.active=saved;BWearPreview.Release(img);}
    }

    [Test] public void BothCamerasAndFivePoses()
    {
        using var p=new BWearPreview();
        string stats="pose,angle,proxyGapMm,skinVertexGapMm,barBoxGapMm,driftMm,wristX,wristY,wristZ,indexX,indexY,indexZ,endX,endY,endZ\n";
        for(int n=0;n<5;n++)
        {
            p.Sample(n);
            var initial=p.BoneState();
            for(int side=0;side<2;side++)
            for(int mode=0;mode<3;mode++)
            {
                p.Render(mode,side==1);
                CollectionAssert.AreEqual(initial,p.BoneState());
                Capture(p.Image,$"pose{n}-cam{side}-view{mode}");
            }
            var b=p.Brace;
            var mesh=new Mesh();
            float sample,box;
            try{sample=p.VertexGapMm(mesh);box=p.BoxGapMm(mesh);}finally{BWearPreview.Release(mesh);}
            string Coords(Vector3 v)=>FormattableString.Invariant($"{v.x:F6},{v.y:F6},{v.z:F6}");
            stats+=FormattableString.Invariant($"{n},{b.Angle:F3},{b.GapMm:F4},{sample:F4},{box:F4},{b.DriftMm:F5},{Coords(b.Hub)},{Coords(b.IndexPin)},{Coords(b.EndPin)}\n");
            Assert.Less(b.DriftMm,.01f);
            Assert.That(sample,Is.InRange(-10f,25f),"Unexpected skin scale");
        }
        if(!string.IsNullOrEmpty(Output))File.WriteAllText(Path.Combine(Output,"joints.csv"),stats);
    }

    [Test] public void OffAndOnUseIdenticalInput()
    {
        var raw=BWearSample.Capture();var fit=new BFit{subject="B.demo.M"};
        var original=BCup.Compare(raw,fit,.55f,"baseline");
        var copy=BCup.ReadVerified(original,raw);
        using var p=new BWearPreview();
        float min=1000;int step=-1;
        float boxMin=float.PositiveInfinity;
        float minAngle=180,maxAngle=-180,maxDrift=0;
        var samples=new System.Text.StringBuilder("frame,phase,pads,complete,angle,proxyGapMm,driftMm,barBoxGapMm,cupX,cupY,cupZ,bonesEqual\n");
        var surface=new Mesh();
        bool draw=Environment.GetEnvironmentVariable("B_WEAR_DRAW_ALL")=="1";
        try
        {
        foreach(var t in copy.need)
        {
            p.Pose(t.q,t.wrist);
            var before=p.BoneState();
            p.Render(0,false,draw);
            CollectionAssert.AreEqual(before,p.BoneState());
            p.Render(1,false,draw);
            CollectionAssert.AreEqual(before,p.BoneState());
            var b=p.Brace;
            float gap=p.BoxGapMm(surface);
            boxMin=Mathf.Min(boxMin,gap);
            minAngle=Mathf.Min(minAngle,b.Angle);maxAngle=Mathf.Max(maxAngle,b.Angle);maxDrift=Mathf.Max(maxDrift,b.DriftMm);
            samples.AppendLine(FormattableString.Invariant($"{t.ms/10},{t.phase},{t.pads},{t.complete},{b.Angle:F4},{b.GapMm:F4},{b.DriftMm:F5},{gap:F4},{t.item.x:F6},{t.item.y:F6},{t.item.z:F6},True"));
            if(p.Brace.GapMm<min){min=p.Brace.GapMm;step=t.ms/10;}
        }
        }
        finally{BWearPreview.Release(surface);}
        Assert.AreEqual(JsonUtility.ToJson(original),JsonUtility.ToJson(copy));
        Assert.That(boxMin,Is.InRange(.1f,15f));
        Assert.Greater(min,0);Assert.Less(maxDrift,.01f);
        Assert.Greater(minAngle,-1);Assert.Less(maxAngle,110);
        if(!string.IsNullOrEmpty(Output))File.WriteAllText(Path.Combine(Output,"frames.csv"),samples.ToString());
        if(!string.IsNullOrEmpty(Output))File.WriteAllText(Path.Combine(Output,"overlay.txt"),
            $"{copy.sha256} ticks={copy.need.Count} minMm={min:F4} frame={step} complete={copy.need.Last().complete} cameraDraws={(draw?2*copy.need.Count:0)}");
    }
}
