using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Neuralife.Integration;
using NUnit.Framework;
using UnityEngine;

public class Arm7PartsTests
{
    [TestCase(false)][TestCase(true)]
    public void InspectLayers(bool left)
    {
        using var log=new StreamWriter(Path.Combine(Arm7Tests.Root,left?"zones-L.csv":"zones-R.csv"));
        log.WriteLine("size,pose,zone,visible,triangles,handOriginal,handDetail,addedTriangles");
        for(int size=0;size<3;size++){
            using var p=new BWearPreview(left,0,size,true);
            var m=p.Linkage;m.Detail=true;
            var hand=p.Visuals[2].Target;
            var original=hand.sharedMesh;var mat=hand.sharedMaterial;
            p.FineHand(true);var mesh=hand.sharedMesh;
            Assert.Greater(mesh.vertexCount,original.vertexCount);
            Assert.AreEqual(original.blendShapeCount,mesh.blendShapeCount);
            Assert.AreEqual(original.bindposes,mesh.bindposes);
            Assert.AreEqual(original.vertices,mesh.vertices.Take(original.vertexCount));
            Assert.AreEqual(original.boneWeights,mesh.boneWeights.Take(original.vertexCount));
            Assert.AreEqual(mesh.vertexCount,mesh.uv3.Length);
            int added=(mesh.triangles.Length-original.triangles.Length)/3;
            for(int pose=0;pose<=3;pose++){
                float phase=pose/3f;
                var q=new float[20];H39Motion.Demonstration(pose==0?0:pose==1?6:pose==2?8:11,q);
                p.Animate(.55f*phase,.8f*phase,60*phase,q,Quaternion.identity);
                if(pose==2)p.Oppose(1);
                var bones=p.BoneState();
                var all=new HashSet<string>();
                for(int i=0;i<=6;i++){
                    m.VisibleZones=i==6?H39Mount.Zone.All:(H39Mount.Zone)(1<<i);
                    m.Update(5,false,true);
                    Assert.IsEmpty(m.Fault);
                    var parts=m.Items.Where(x=>x.Value.enabled).Select(x=>x.Key).ToArray();
                    Assert.AreEqual(parts.Length,m.Draws);
                    Assert.IsNotEmpty(parts);
                    if(i<6)foreach(var id in parts)Assert.IsTrue(all.Add(id),id);
                    else{
                        CollectionAssert.AreEquivalent(all,parts);
                        Assert.LessOrEqual(m.Triangles+added,80000);
                        Assert.AreEqual(1,parts.Count(x=>x=="A39 single wrist"));
                        Assert.AreEqual(6,parts.Count(x=>x.StartsWith("A39 shoulder vent")));
                        Assert.IsTrue(m.Items["A39 elbow bearing"].enabled);
                        Assert.IsTrue(m.Items["A39 rail"].enabled);
                    }
                    log.WriteLine($"{size},{pose},{m.VisibleZones},{parts.Length},{m.Triangles},{original.vertexCount},{mesh.vertexCount},{added}");
                    CollectionAssert.AreEqual(bones,p.BoneState());
                }
            }
            p.FineHand(false);
            Assert.AreSame(original,hand.sharedMesh);Assert.AreSame(mat,hand.sharedMaterial);
        }
    }
}