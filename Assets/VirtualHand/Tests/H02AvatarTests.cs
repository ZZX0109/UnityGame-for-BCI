#if UNITY_EDITOR
using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Neuralife.LowerLimb.H02.Tests
{
    public sealed class H02AvatarTests
    {
        GameObject instance;

        AvatarRigAdapter Load(string role)
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/LL01H02/Prefabs/"+role+".prefab");
            Assert.IsTrue(prefab,"Generate H02 prefabs before testing the H02 candidates");
            instance=Object.Instantiate(prefab);
            var adapter=instance.GetComponent<AvatarRigAdapter>();
            Assert.IsTrue(adapter);
            adapter.Initialize();
            return adapter;
        }

        [TearDown]
        public void Release()
        {
            if(instance)Object.DestroyImmediate(instance);
        }

        [TestCase("Female")]
        [TestCase("Male")]
        public void ImportedMeshesUseSharedSkeletonAndCompleteLodGroups(string role)
        {
            var rig=Load(role);
            var skin=rig.skin;
            Assert.That(rig.NominalHeight,Is.InRange(1.40f,2.05f));
            Assert.IsTrue(skin.left.hip.position.x<0 && skin.right.hip.position.x>0);
            Assert.That(rig.CorrectiveCount,Is.GreaterThanOrEqualTo(6));
            var levels=rig.detail.GetLODs();
            Assert.AreEqual(3,levels.Length);
            int previous=int.MaxValue;
            foreach(var level in levels)
            {
                Assert.IsTrue(level.renderers.Any(r=>r.name.IndexOf("body",StringComparison.OrdinalIgnoreCase)>=0));
                Assert.IsTrue(level.renderers.Any(r=>r.name.IndexOf("shirt",StringComparison.OrdinalIgnoreCase)>=0));
                Assert.IsTrue(level.renderers.Any(r=>r.name.IndexOf("short",StringComparison.OrdinalIgnoreCase)>=0));
                Assert.IsTrue(level.renderers.Any(r=>r.name.IndexOf("hair",StringComparison.OrdinalIgnoreCase)>=0));
                int triangles=0;
                foreach(var r in level.renderers)
                {
                    Assert.IsTrue(r);
                    Assert.IsTrue(r.sharedMaterials.All(m=>m && m.shader));
                    var skinned=r as SkinnedMeshRenderer;
                    Assert.IsTrue(skinned,r.name);
                    var mesh=skinned.sharedMesh;
                    Assert.AreEqual(mesh.bindposes.Length,skinned.bones.Length);
                    Assert.IsTrue(skinned.bones.All(t=>t && t.IsChildOf(skin.transform)));
                    Assert.AreEqual(mesh.vertexCount,mesh.boneWeights.Length);
                    Assert.AreEqual(mesh.vertexCount,mesh.uv.Length);
                    for(int k=0;k<mesh.blendShapeCount;k++)
                        Assert.AreEqual(0,skinned.GetBlendShapeWeight(k),.01f,mesh.GetBlendShapeName(k)+" must start neutral");
                    for(int j=0;j<mesh.subMeshCount;j++)triangles+=(int)mesh.GetIndexCount(j)/3;
                }
                Assert.That(triangles,Is.InRange(1,previous-1));
                previous=triangles;
            }
            var materials=skin.surface.sharedMaterials;
            var skinMaterial=materials.First(m=>m.name.IndexOf("skin",StringComparison.OrdinalIgnoreCase)>=0);
            foreach(string id in new[]{"_MainTex","_BumpMap","_RoughnessMap","_OcclusionMap"})
                Assert.IsTrue(skinMaterial.GetTexture(id),id);
            rig.skin.SetView(HumanView.Porcelain);
            rig.skin.SetView(HumanView.Training);
            CollectionAssert.AreEqual(materials,skin.surface.sharedMaterials);
        }

        [TestCase("Female")]
        [TestCase("Male")]
        public void CalibratedChainsRemainInTheAnchorsFrame(string role)
        {
            var rig=Load(role);
            for(int side=0;side<2;side++)
            {
                var rest=rig.RestAnkle(side);
                Assert.That(rig.Measure(side,out _),Is.InRange(-.002f,.002f));
                var binding=rig.Leg(side);
                Assert.Greater(binding.toe.position.z,binding.ankle.position.z);
                rig.ApplyTrial(3,.5f,side==1);
                Assert.AreEqual(75,rig.Actual(side,3),.01f);
                Assert.AreEqual(0,rig.Actual(1-side,3),.01f);
                Assert.Greater(binding.ankle.position.y,rest.y+.08f);
                Assert.Less(Vector3.Distance(binding.ankle.position,rig.ExpectedAnkle(side)),.001f);
                Assert.Less(Vector3.Distance(rig.Leg(1-side).ankle.position,rig.RestAnkle(1-side)),.001f);
                rig.ApplyTrial(0,0);
            }
            var hipA=rig.UpperLength(0);
            rig.Calibrate(1.84f,1.04f);
            var hipB=rig.UpperLength(0);
            rig.Calibrate(1.84f,1.04f);
            Assert.AreEqual(hipB,rig.UpperLength(0),.00001f);
            rig.Calibrate(rig.NominalHeight,1);
            Assert.AreEqual(hipA,rig.UpperLength(0),.00001f);
            rig.transform.SetPositionAndRotation(new Vector3(1.7f,.32f,-.15f),Quaternion.Euler(0,87,0));
            rig.ApplyTrial(0,0);
            for(int i=0;i<2;i++)Assert.AreEqual(.32f,rig.Measure(i,out _),.002f);
            rig.Apply(new H02Frame {ik=true,leftOffset=new Vector3(.035f,.17f,.15f)});
            for(int side=0;side<2;side++)
            {
                var expected=rig.transform.TransformPoint(rig.RestAnkle(side)+(side==0?new Vector3(.035f,.17f,.15f):Vector3.zero));
                Assert.IsFalse(rig.HasFk(side));
                Assert.Less(Vector3.Distance(rig.Leg(side).ankle.position,expected),.001f);
            }
        }

        sealed class Feed : IBodySource
        {
            public bool tracked;
            public BodyCommand cmd;
            public bool TrySample(double time,out BodyCommand sample){sample=cmd;return tracked;}
        }

        [TestCase("Female")]
        [TestCase("Male")]
        public void CommandsCorrectivesAndLossAreIsolated(string role)
        {
            var rig=Load(role);
            var skin=rig.skin.surface;
            int channel=Enumerable.Range(0,skin.sharedMesh.blendShapeCount).First(i=>
                skin.sharedMesh.GetBlendShapeName(i).Replace(".","").Replace("_","")
                    .EndsWith("KneeFlexR",StringComparison.OrdinalIgnoreCase));
            var feed=new Feed{tracked=true,cmd=new BodyCommand{right=new LimbCommand{knee=208,flex=40}}};
            Vector3 wrist=rig.skin.leftWrist.position;
            rig.InputSource=feed;
            rig.UpperBody=new H02UpperBody{left=new H02ArmCommand{swing=55,elbow=30}};
            Assert.IsTrue(rig.SampleInput(.2));
            Assert.Greater(Vector3.Distance(wrist,rig.skin.leftWrist.position),.1f);
            Assert.AreEqual(208,rig.Requested(1,3));
            Assert.AreEqual(130,rig.Actual(1,3));
            Assert.AreEqual(8,rig.Mask(1));
            Assert.AreEqual(0,rig.Mask(0));
            Assert.Greater(skin.GetBlendShapeWeight(channel),.9f*skin.sharedMesh.GetBlendShapeFrameWeight(channel,0));
            feed.tracked=false;
            Assert.IsFalse(rig.SampleInput(.4));
            Assert.AreEqual(0,rig.Actual(1,3));
            Assert.Less(skin.GetBlendShapeWeight(channel),.01f);
            Assert.Less(Vector3.Distance(wrist,rig.skin.leftWrist.position),.0001f);
            feed.tracked=true;
            feed.cmd=new BodyCommand{left=new LimbCommand{invert=float.NaN}};
            Assert.IsFalse(rig.SampleInput(.6));
            Assert.IsFalse(rig.InputValid);
            Assert.AreEqual(0,rig.Mask(0));
        }
    }
}
#endif
