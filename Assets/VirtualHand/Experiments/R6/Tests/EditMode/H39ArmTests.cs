using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Neuralife.Integration;
public class H39ArmTests
{
    [TestCase(false)][TestCase(true)]
    public void ShoulderToWrist(bool left)
    {
        using var p=new BWearPreview(left);
        var q=new float[20];BHandRig.Gesture(3,q);
        string prefix=left?"L":"R";
        foreach(var v in p.Visuals)
        {
            Debug.Log("B39 "+prefix+" "+v.Mesh.name+" peak "+v.PeakMm);
            if(!string.IsNullOrEmpty(H39Tests.Output))
            {
                using var fp=new BinaryWriter(File.Create(Path.Combine(H39Tests.Output,prefix+"-fit"+Array.IndexOf(p.Visuals,v)+".bin")));
                var vs=v.Mesh.vertices;
                fp.Write(vs.Length);
                foreach(var pt in vs.Concat(v.Change)){fp.Write(pt.x);fp.Write(pt.y);fp.Write(pt.z);}
                foreach(var idx in v.Mesh.triangles)fp.Write(idx);
            }
        }
        var rows=new System.Text.StringBuilder("frame,elbowDeg,railMm,anchorErrorMm,triangles,renderers,rangeFault\n");
        Vector3 prev=default;
        for(int i=0;i<=40;i++)
        {
            float t=i/40f;
            p.Animate(.7f*t,.65f*t,32*t,q,Quaternion.Euler(-12*t,0,0));
            p.Station=4;p.Shape(t);
            var before=p.BoneState();
            p.Render(7,false);
            CollectionAssert.AreEqual(before,p.BoneState());
            var mount=p.Linkage;
            float drift=1000*Vector3.Distance(mount.ElbowPin,mount.Fore.position+mount.ElbowAxis*.058f);
            rows.AppendLine(FormattableString.Invariant($"{i},{mount.ElbowAngle:F3},{mount.RailStroke:F3},{drift:F5},{mount.Triangles},{mount.Draws},{mount.Fault}"));
            if(i>0)Assert.Greater(Vector3.Dot(prev,mount.ElbowAxis),.8f);
            prev=mount.ElbowAxis;
            Assert.Less(drift,.1f);
            if(i%20==0){
                H39Tests.Photo(p,prefix+"-arm"+i);
                p.Render(0,false);H39Tests.Photo(p,prefix+"-skin"+i);
            }
        }
        if(!string.IsNullOrEmpty(H39Tests.Output))File.WriteAllText(Path.Combine(H39Tests.Output,prefix+"-arm.csv"),rows.ToString());
        foreach(int v in new[]{4,5,6}){p.Station=v;p.Render(7,false);H39Tests.Photo(p,prefix+"-view"+v);}
        Assert.AreEqual(3,p.Visuals.Length);
        Assert.That(p.Linkage.Items.Values.All(obj=>obj.transform.localScale.x>0));
    }
}
