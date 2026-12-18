using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction.Geometry;

namespace Neuralife.VirtualHand.Tests
{
    public class HoiGeometryTests
    {
        [Test]
        public void CarriedVesselCannotPassThroughStationarySkinButCanWithdraw()
        {
            var go = new GameObject("held shell");
            try
            {
                var vessel = go.AddComponent<GraspGeometryTarget>();
                vessel.shape = GraspGeometryTarget.SurfaceShape.Cylinder;
                vessel.cylinderHeightM=.075f;
                vessel.cylinderRadiusM=.045f;
                vessel.wallM=.003f;
                var finger = new[] { new Vector3(.046f,0,0) };
                bool Clear(float x) => ElenaSkinContactSampler.VesselSweepClear(
                    vessel,finger,Matrix4x4.Translate(Vector3.left*x));
                Assert.False(Clear(.002f));
                Assert.False(Clear(.012f),"Both endpoints clear but wall crossed");
                Assert.True(Clear(-.005f));
                finger[0]=Vector3.up*.050f;
                Assert.True(Clear(.012f));
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void CylinderRangeNeverRejectsANearerWallRimOrSupport()
        {
            var go=new GameObject("projection bounds");
            try
            {
                var vessel=go.AddComponent<GraspGeometryTarget>();
                vessel.shape=GraspGeometryTarget.SurfaceShape.Cylinder;
                vessel.cylinderRadiusM=.045f;
                vessel.cylinderHeightM=.075f;
                var rng=new System.Random(677);
                foreach(float thickness in new[]{0f,.001f,.003f})
                {
                    vessel.wallM=thickness;
                    var points=new Vector3[2048];
                    float best=float.PositiveInfinity;
                    for(int i=0;i<points.Length;i++)
                    {
                        var p=points[i]=new Vector3((float)rng.NextDouble()*.14f-.07f,
                            (float)rng.NextDouble()*.14f-.07f,(float)rng.NextDouble()*.14f-.07f);
                        Assert.True(vessel.TryProjectLocal(p,out var q,out var normal,out float gap));
                        if(vessel.OutsideCylinderRange(p,Mathf.Max(best,.004f)))
                            Assert.Greater(gap,Mathf.Max(best,.004f));
                        best=Mathf.Min(best,gap);
                        float radial=new Vector2(p.x,p.z).magnitude-.045f;
                        if(radial<=0) continue;
                        float dy=Mathf.Max(Mathf.Abs(p.y)-.0375f,0);
                        Assert.AreEqual(Mathf.Sqrt(radial*radial+dy*dy),gap,1e-6f);
                        Assert.Less((q+normal*gap-p).magnitude,1e-6f);
                    }
                    Assert.AreEqual(best,ElenaSkinContactSampler.MeasurePropClearance(vessel,
                        points,Matrix4x4.identity),1e-6f);
                }
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void CylinderMatchesIndependentDistanceAndRejectsAir()
        {
            var go = new GameObject("test vessel");
            try
            {
                var target = go.AddComponent<GraspGeometryTarget>();
                target.shape = GraspGeometryTarget.SurfaceShape.Cylinder;
                target.cylinderRadiusM = .0375f;
                target.cylinderHeightM = .1f;
                go.transform.SetPositionAndRotation(new Vector3(1,2,3), Quaternion.Euler(35,70,4));
                foreach (float x in new[] {0,.0375f,.0425f,.051f})
                foreach (float z in new[] {0,.051f})
                foreach (float y in new[] {-.055f,0,.05f,.055f})
                {
                    Assert.True(target.TryProject(go.transform.TransformPoint(x,y,z), out var sample));
                    double r = System.Math.Sqrt((double)x*x+(double)z*z)-.0375, h = System.Math.Abs(y)-.05;
                    double expected = r>0 && h>0 ? System.Math.Sqrt(r*r+h*h) : System.Math.Max(r,h);
                    Assert.AreEqual(expected, sample.SignedDistanceM, .00001);
                    Assert.AreEqual(1,sample.SurfaceNormalWorld.magnitude,.00001);
                }
                target.wallM = .003f;
                Assert.True(target.TryProject(go.transform.position,out var air));
                Assert.AreEqual(.0345f,air.SignedDistanceM,.00001);
                Assert.True(target.SweptTouch(Vector3.left*.06f,Vector3.right*.06f,.001f));
                Assert.False(target.SweptTouch(Vector3.up*.08f,Vector3.zero,.001f));
                go.transform.localScale = new Vector3(-1,-1,1);
                Assert.False(target.TryValidate(out _));
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
