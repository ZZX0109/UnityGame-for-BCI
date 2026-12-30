using System;
using System.IO;
using System.Linq;
using UnityEngine;
using NUnit.Framework;
using Neuralife.Integration;
using Neuralife.VirtualHand;

public class H39ReferenceTests
{
    static string V(Vector3 x)=>FormattableString.Invariant($"{x.x:F8},{x.y:F8},{x.z:F8}");
    [Test] public void NeutralAndFlexionLandmarks()
    {
        var path=Environment.GetEnvironmentVariable("B_WEAR_OUT");
        using var p=new BWearPreview();
        var root=p.ReferenceRoot;
        var all=root.GetComponentsInChildren<Transform>(true);
        var data=Resources.Load<BWearRig>("BWearRig").avatar;
        var original=data.GetComponentsInChildren<Transform>(true);
        if(!string.IsNullOrEmpty(path))
        {
            File.WriteAllLines(Path.Combine(path,"bind.csv"),new[]{"name,parent,x,y,z,axisX,axisY,axisZ,lengthM"}.Concat(
                original.Select(t=>t.name+","+(t.parent?t.parent.name:"")+","+V(t.position)+","+V(t.right)+","+
                    (t.parent?Vector3.Distance(t.position,t.parent.position):0).ToString("F8",System.Globalization.CultureInfo.InvariantCulture))));
            File.WriteAllLines(Path.Combine(path,"skins.txt"),data.GetComponentsInChildren<SkinnedMeshRenderer>(true)
               .Select(s=>s.name+" "+s.sharedMesh.name+" "+s.sharedMesh.vertexCount+" "+s.sharedMaterial.name+" "+s.rootBone?.name+" "+s.bones.Length));
        }
        var table=new System.Text.StringBuilder("pose,bone,localX,localY,localZ,rx,ry,rz,armLengthM\n");
        for(int i=0;i<5;i++)
        {
            p.Sample(i);
            var wrist=all.First(t=>t.name=="hand.R_02");
            var inverse=Quaternion.Inverse(p.NeutralBasis);
            foreach(var bone in all)
                table.AppendLine(i+","+bone.name+","+V(inverse*(bone.position-wrist.position))+","+V(inverse*bone.right)+","+
                    Vector3.Distance(bone.position,bone.parent?bone.parent.position:bone.position).ToString("F7",System.Globalization.CultureInfo.InvariantCulture));
            if(string.IsNullOrEmpty(path))continue;
            var baked=new Mesh();
            try
            {
                var matrix=p.BakeHand(baked);
                using var file=new BinaryWriter(File.Create(Path.Combine(path,"skin"+i+".bin")));
                file.Write(baked.vertexCount);
                foreach(var point in baked.vertices)
                {
                    var q=inverse*(matrix.MultiplyPoint3x4(point)-wrist.position);
                    file.Write(q.x);file.Write(q.y);file.Write(q.z);
                }
                foreach(int ix in baked.triangles)file.Write(ix);
            }
            finally{BWearPreview.Release(baked);}
        }
        Assert.IsTrue(original.Any(t=>t.name=="upperarm_r")&&original.Any(t=>t.name=="lowerarm_r"));
        if(!string.IsNullOrEmpty(path))File.WriteAllText(Path.Combine(path,"landmarks.csv"),table.ToString());
    }
}
