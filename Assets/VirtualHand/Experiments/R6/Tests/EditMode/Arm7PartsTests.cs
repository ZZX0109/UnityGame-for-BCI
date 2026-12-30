using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Neuralife.Integration;
using NUnit.Framework;
using UnityEngine;

public class Arm7PartsTests
{
    [Test]
    public void IndependentArmsKeepTheHealthySourceWhenTrackingDrops()
    {
        var obj=new GameObject("B paired fixture");
        var board=obj.AddComponent<Arm7Desk>();
        try
        {
            board.Source(2);board.Tab(1);board.mode=3;
            Assert.AreEqual(1,board.LeftRun.Side);Assert.AreEqual(2,board.run.Side);
            Assert.AreEqual(0,Arm7.BSide(board.run.Side));
            Assert.AreNotEqual(board.LeftRun.SourceHash,board.run.SourceHash);
            board.Seek(37);Assert.AreEqual(74,board.RightTick);Assert.AreEqual(0,board.LeftTick);
            board.Seek(72);Assert.AreEqual(100,board.RightTick);Assert.AreEqual(44,board.LeftTick);
            for(int n=0;n<3;n++){
                board.fit=n;board.Source(2);board.Seek(128);board.BuildPose();
                Assert.AreEqual(128,board.LeftTick);Assert.AreEqual(128,board.RightTick);
                for(int k=1;k<=2;k++){
                    var other=k==1?board.preview:board.partner;
                    var watch=k==1?board.run:board.LeftRun;
                    string raw=JsonUtility.ToJson(watch.Rows[128]);
                    var state=other.BoneState();
                    board.Tracking(k);board.BuildPose();
                    Assert.AreSame(other,k==1?board.preview:board.partner);
                    var next=other.BoneState();
                    Assert.AreEqual(state.Length,next.Length);
                    for(int i=0;i<state.Length;i++)for(int j=0;j<16;j++)
                        Assert.AreEqual(state[i][j],next[i][j],1e-5f);
                    Assert.AreEqual(raw,JsonUtility.ToJson(watch.Rows[128]));
                    board.Seek(149);board.BuildPose();Assert.AreEqual("",other.Linkage.Fault);
                    var moved=other.BoneState();Assert.IsTrue(next.Where((m,i)=>m!=moved[i]).Any());
                    board.Tracking(0);board.Seek(128);board.BuildPose();
                }
            }
        }
        finally{UnityEngine.Object.DestroyImmediate(obj);}
    }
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