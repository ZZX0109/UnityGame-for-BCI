using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Neuralife.Integration;

public class H39Tests
{
    public static string Output=>Environment.GetEnvironmentVariable("B_WEAR_OUT");
    public static void Photo(BWearPreview p,string name)
    {
        if(string.IsNullOrEmpty(Output))return;
        var old=RenderTexture.active;
        var image=new Texture2D(p.Image.width,p.Image.height,TextureFormat.RGB24,false);
        try
        {
            RenderTexture.active=p.Image;image.ReadPixels(new Rect(0,0,image.width,image.height),0,0);image.Apply();
            File.WriteAllBytes(Path.Combine(Output,name+".png"),image.EncodeToPNG());
            Assert.Greater(image.GetPixels32().Count(x=>x.r>100||x.g>120),2200,name);
        }
        finally{RenderTexture.active=old;BWearPreview.Release(image);}
    }
    [Test] public void PlateAndIndex()
    {
        using var p=new BWearPreview();
        foreach(int pose in new[]{0,2})
        {
            p.Sample(pose);
            var snapshot=p.BoneState();
            foreach(int mode in new[]{0,1,3,4})
            {
                p.Render(mode,false);
                Photo(p,$"index-{pose}-{mode}");
                CollectionAssert.AreEqual(snapshot,p.BoneState());
            }
            Assert.IsTrue(p.Linkage.Items.ContainsKey("H39_03"));
            var first=p.Linkage.Chains[0];
            Assert.IsTrue(first.Valid);Assert.Less(first.HoleError,.5f);
            Assert.IsTrue(first.Ids.All(id=>p.Linkage.Items.ContainsKey("H39_"+id.ToString("00"))));
            if(pose==0)Assert.Less(first.Angle,15f);else Assert.Greater(first.Angle,45f);
        }
    }
    [Test] public void FourClosuresSweepAndRejectUnreachable()
    {
        using var p=new BWearPreview();
        p.Render(3,false);
        foreach(var chain in p.Linkage.Chains)
        {
            float last=0;
            for(int i=0;i<=152;i++)
            {
                Assert.IsTrue(chain.Solve(i*.5f),chain.Fault);
                Assert.Less(chain.LengthError,.1f);
                Assert.AreEqual(i*.5f,chain.TurnDegrees(1),.001f);
                if(i>10)Assert.Less(chain.Solved[8].x,chain.Rest[8].x);
                for(int k=0;k<7;k++)
                {
                    int a=H39Chain.First[k],b=H39Chain.Last[k];
                    var v=Quaternion.AngleAxis(chain.TurnDegrees(k),Vector3.right)*H39Chain.Point(chain.Rest[b]-chain.Rest[a]);
                    Assert.Less((v-H39Chain.Point(chain.Solved[b]-chain.Solved[a])).magnitude,.0001f);
                }
                Assert.Less(chain.HoleError,.5f);
                Assert.Less(Mathf.Abs(Mathf.DeltaAngle(last,chain.TurnDegrees(0))),2);
                last=chain.TurnDegrees(0);
            }
            Assert.False(chain.Solve(100));Assert.False(chain.Solve(float.NaN));
        }
    }
}
