#if UNITY_EDITOR
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.Wheelchair.Tests
{
    public sealed class E50ModelTests
    {
        GameObject axle;
        WheelchairProfile profile;

        [SetUp]
        public void Start()
        {
            axle=new GameObject("E50 geometry fixture");
            profile=WheelchairProfile.E50Preview();
        }

        [TearDown]
        public void Finish() => Object.DestroyImmediate(axle);

        [Test]
        public void GeneratedAssemblyFitsPreviewEnvelope()
        {
            var p=profile;
            var rig=E50Model.Build(axle.transform,p);
            Assert.IsTrue(rig.Omni);
            Assert.IsEmpty(rig.swivels);
            Assert.AreEqual(2,rig.rollers.Length);
            Assert.AreEqual(2,rig.drives.Length);
            Assert.AreEqual(0,rig.GetComponentsInChildren<Collider>().Length);
            Assert.Less(Vector3.Distance(rig.soles[1].position,p.soleRight),.0001f);
            Assert.That(rig.eye.position.y,Is.EqualTo(p.eyeHeight).Within(.0001f));
            Assert.That(rig.seat.position.y,Is.EqualTo(p.seatHeight).Within(.0001f));
            var parts=rig.GetComponentsInChildren<MeshRenderer>();
            Assert.AreEqual(1,parts.Select(r=>r.sharedMaterial).Distinct().Count());
            Assert.AreEqual("Neuralife/E50Surface",parts[0].sharedMaterial.shader.name);
            var bounds=parts[0].bounds;
            int total=0;
            foreach(var part in parts)
            {
                bounds.Encapsulate(part.bounds);
                var mesh=part.GetComponent<MeshFilter>().sharedMesh;
                Assert.AreEqual(mesh.vertexCount,mesh.colors32.Length);
                Assert.AreEqual(mesh.vertexCount,mesh.uv2.Length,mesh.name+" requires a new occlusion bake");
                Assert.IsTrue(mesh.uv2.All(v=>v.x>=0 && v.x<=1));
                total+=mesh.triangles.Length/3;
            }
            Debug.Log($"[E50 model] {parts.Length} renderers, {total} triangles, {bounds}");
            Assert.That(bounds.size.x,Is.EqualTo(p.width).Within(.001f));
            Assert.That(bounds.max.z,Is.EqualTo(p.length-p.rearExtent).Within(.001f));
            Assert.That(bounds.min.z,Is.EqualTo(-p.rearExtent).Within(.001f));
            Assert.That(bounds.min.y,Is.EqualTo(0f).Within(.001f));
        }

        [Test]
        public void OmniWheelsFollowSignedLongitudinalTravelWithoutSwivelling()
        {
            var p=profile;
            axle.transform.rotation=Quaternion.Euler(0,47,0);
            var driver=new SeatedDriver(axle.transform,p);
            driver.Roll(new Vector2(.5f,-.5f));
            var rig=driver.Rig;
            float expected=.5f*p.radius*p.frontTrack/(p.track*p.frontRadius)*Mathf.Rad2Deg;
            Assert.That(Quaternion.Angle(rig.rollers[0].localRotation,
                Quaternion.AngleAxis(expected,Vector3.right)), Is.LessThan(.1f));
            Assert.That(Quaternion.Angle(rig.rollers[1].localRotation,
                Quaternion.AngleAxis(-expected,Vector3.right)), Is.LessThan(.1f));
            driver.Roll(new Vector2(-.5f,.5f));
            foreach(var wheel in rig.rollers.Concat(rig.drives))
                Assert.That(Quaternion.Angle(wheel.localRotation,Quaternion.identity),Is.LessThan(.1f));
        }

        [Test]
        public void ControllerOffsetAndTravelSurviveRegrip()
        {
            var p=profile;
            p.stickTravel=.013f;
            p.controllerOrigin+=new Vector3(-.008f,.011f,.009f);
            var driver=new SeatedDriver(axle.transform,p);
            var rig=driver.Rig;
            var rest=rig.grip.position;
            Assert.Less(Vector3.Distance(rest,p.controllerOrigin+Vector3.up*.083f),.0001f);
            for(int cycle=0;cycle<2;cycle++)
            {
                driver.Manipulate(Vector2.zero,true,true);
                Assert.IsTrue(driver.Holding);
                var command=driver.Manipulate(Vector2.one,false,true);
                Assert.Less(Vector2.Distance(command,Vector2.one.normalized),.0001f);
                Assert.That(Vector3.Distance(rest,rig.grip.position),Is.EqualTo(p.stickTravel).Within(.0001f));
                Assert.Less(Vector3.Distance(rig.handle.Find("Stem").position,p.controllerOrigin),.0001f);
                driver.Release();
                Assert.IsFalse(driver.Holding);
                Assert.Less(Vector3.Distance(rig.grip.position,rest),.0001f);
            }
        }
    }
}
#endif
