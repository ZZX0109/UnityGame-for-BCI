#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using System.Linq;
using System.Collections;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public sealed class E50CavityTests
    {
        GameObject axle;
        E50Model model;
        byte[] packet;
        MeshFilter[] parts;

        [SetUp]
        public void Setup()
        {
            axle=new GameObject("Cavity verification");
            model=E50Model.Build(axle.transform,WheelchairProfile.E50Preview()).GetComponent<E50Model>();
            packet=Resources.Load<TextAsset>("E50Cavity").bytes;
            parts=model.GetComponentsInChildren<MeshFilter>();
            Assert.IsTrue(model.CavityLoaded,model.CavityStatus+" "+model.GeometryFingerprint);
            Assert.AreEqual(64,model.GeometryFingerprint.Length);
        }

        [TearDown]
        public void Teardown()
        {
            if(axle) Object.DestroyImmediate(axle);
        }

        [TestCase("missing")]
        [TestCase("bad signature")]
        [TestCase("truncated")]
        [TestCase("checksum")]
        [TestCase("extra data")]
        public void InvalidPacketClearsEntireBake(string error)
        {
            var candidate=(byte[])packet.Clone();
            if(error=="missing") candidate=null;
            else if(error=="bad signature") candidate[1]^=1;
            else if(error=="truncated") System.Array.Resize(ref candidate, candidate.Length-36);
            else if(error=="checksum") candidate[candidate.Length-40]^=1;
            else System.Array.Resize(ref candidate, candidate.Length+1);
            Assert.IsFalse(E50Cavity.TryApply(model.transform,candidate,out string why,out _));
            StringAssert.StartsWith(error,why);
            Assert.IsTrue(parts.All(p=>p.sharedMesh.uv2.Length==0));
            Assert.IsTrue(E50Cavity.TryApply(model.transform,packet,out why,out _),why);
            Assert.IsTrue(parts.All(p=>p.sharedMesh.uv2.Length==p.sharedMesh.vertexCount));
        }

        [TestCase("order")]
        [TestCase("position")]
        [TestCase("topology")]
        [TestCase("transform")]
        [TestCase("hierarchy")]
        public void UnchangedVertexCountDoesNotBypassGeometryCheck(string variant)
        {
            var part=parts[parts.Length-1];
            var m=part.sharedMesh;
            int count=m.vertexCount;
            if(variant=="topology")
            {
                var indices=m.triangles;
                (indices[1],indices[2])=(indices[2],indices[1]);
                m.triangles=indices;
            }
            else if(variant=="transform") part.transform.localPosition+=Vector3.forward*.001f;
            else if(variant=="hierarchy") part.transform.SetAsFirstSibling();
            else
            {
                var v=m.vertices;
                if(variant=="position") v[0].x+=.001f;
                else (v[0],v[1])=(v[1],v[0]);
                m.vertices=v;
            }
            Assert.AreEqual(count,m.vertexCount);
            Assert.IsFalse(E50Cavity.TryApply(model.transform,packet,out string why,out string geometry));
            StringAssert.StartsWith("geometry",why);
            Assert.AreNotEqual(model.GeometryFingerprint,geometry);
            Assert.IsTrue(parts.All(p=>p.sharedMesh.uv2.Length==0));
        }

        [UnityTest]
        public IEnumerator TeardownReleasesOwnedMeshesAndSurface()
        {
            var owned=parts.Select(p=>p.sharedMesh).ToArray();
            var paint=parts[0].GetComponent<Renderer>().sharedMaterial;
            Object.Destroy(axle);
            yield return null;
            yield return null;
            Assert.IsTrue(owned.All(m=>!m));
            Assert.IsFalse(paint);
        }
    }
    public partial class IndoorTests
    {
        IEnumerator ChangeWithF6()
        {
            bool e50=room.profile.IsE50;
            Assert.IsTrue(room.CanSwitchVehicle);
            var fixture=new UnityEngine.InputSystem.InputTestFixture();
            fixture.Setup();
            try
            {
                var keys=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
                UnityEngine.InputSystem.InputSystem.Update();
                UnityEngine.InputSystem.LowLevel.InputState.Change(keys,
                    new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.F6));
                room.SendMessage("Update");
            }
            finally { fixture.TearDown(); }
            for(int i=0;room && i<240;i++) yield return null;
            room=Object.FindObjectOfType<WheelchairIndoor>();
            Assert.IsTrue(room && room.profile.IsE50!=e50,"Expected a fresh scene after F6");
            axle=room.Axle;
        }

        [UnityTest]
        public IEnumerator E50WheelDetailAndRepeatedF6Release()
        {
            var rows=new System.Collections.Generic.List<string> {
                "cycle,near_triangles,far_triangles,renderers,near_mesh_bytes,far_wheel_bytes,live_owned_meshes_after_exit,live_owned_materials_after_exit"
            };
            for(int k=0;k<3;k++)
            {
                yield return ChangeWithF6();
                var rig=room.Seating;
                var model=rig.GetComponent<E50Model>();
                var parts=rig.GetComponentsInChildren<MeshFilter>();
                var near=parts.Select(p=>p.sharedMesh).ToArray();
                var shoe=room.Axle.Find("Wheel contact");
                var shade=shoe.GetComponent<MeshFilter>().sharedMesh;
                var materials=new[]{shoe.GetComponent<Renderer>().sharedMaterial, parts[0].GetComponent<Renderer>().sharedMaterial};
                var guard=room.Guard.Envelope.ToArray();
                var anchors=guard.Concat(new[]{rig.grip,rig.eye,rig.pelvis,rig.seat})
                    .Concat(rig.hinges).Concat(rig.drives).Concat(rig.rollers).ToArray();
                var before=anchors.Select(x=>x.localToWorldMatrix).ToArray();
                model.UpdateWheelDetail(4.9f);
                Assert.IsFalse(model.DistantWheels);
                model.UpdateWheelDetail(5f);
                model.UpdateWheelDetail(4.1f);
                Assert.IsTrue(model.DistantWheels);
                var far=parts.Select(p=>p.sharedMesh).ToArray();
                int triangles=near.Sum(m=>m.triangles.Length/3);
                int coarse=far.Sum(m=>m.triangles.Length/3);
                var simplified=far.Except(near).ToArray();
                Assert.AreEqual(4,simplified.Length);
                Assert.Less(coarse,triangles);
                Assert.AreEqual(0,rig.GetComponentsInChildren<Collider>().Length);
                Assert.AreEqual(1,rig.GetComponentsInChildren<MeshRenderer>().Select(r=>r.sharedMaterial).Distinct().Count());
                CollectionAssert.AreEqual(guard,room.Guard.Envelope);
                CollectionAssert.AreEqual(before,anchors.Select(x=>x.localToWorldMatrix).ToArray());
                var poses=rig.drives.Concat(rig.rollers).Select(t=>t.rotation).ToArray();
                rig.drives[0].Rotate(Vector3.right,32f);
                rig.rollers[1].Rotate(Vector3.right,-21f);
                model.UpdateWheelDetail(3.99f);
                Assert.IsFalse(model.DistantWheels);
                CollectionAssert.AreEqual(near,parts.Select(p=>p.sharedMesh).ToArray());
                Assert.That(Quaternion.Angle(poses[0],rig.drives[0].rotation),Is.EqualTo(32f).Within(.01f));
                Assert.That(Quaternion.Angle(poses[3],rig.rollers[1].rotation),Is.EqualTo(21f).Within(.01f));
                model.UpdateWheelDetail(8f);
                CollectionAssert.AreEqual(far,parts.Select(p=>p.sharedMesh).ToArray());
                long bytes=near.Sum(m=>UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(m));
                long added=simplified.Sum(m=>UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(m));
                var owned=near.Concat(simplified).Concat(new[]{shade}).ToArray();
                yield return ChangeWithF6();
                yield return null;
                yield return null;
                int live=owned.Count(m=>m!=null);
                int liveMaterials=materials.Count(m=>m!=null);
                rows.Add($"{k+1},{triangles},{coarse},{parts.Length},{bytes},{added},{live},{liveMaterials}");
                Assert.AreEqual(0,live);
                Assert.AreEqual(0,liveMaterials);
            }
            if(!string.IsNullOrEmpty(evidence))
            {
                System.IO.Directory.CreateDirectory(evidence);
                System.IO.File.WriteAllLines(System.IO.Path.Combine(evidence,"E50Detail.csv"),rows);
            }
        }
    }
}
#endif