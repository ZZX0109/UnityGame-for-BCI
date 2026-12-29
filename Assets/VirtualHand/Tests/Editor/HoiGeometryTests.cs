using NUnit.Framework;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using UnityEngine;
using Neuralife.VirtualHand.Interaction.Geometry;

namespace Neuralife.VirtualHand.Tests
{
    public class HoiGeometryTests
    {
        [Test]
        public void TransferAndDeskUseTheSameLiftClearance()
        {
            var field = typeof(ManualGraspDesk).GetField("LiftedClearanceM",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.IsNotNull(field);
            Assert.AreEqual((float)field.GetRawConstantValue(), DeskTransferEvidence.LiftedClearanceM);
        }

        [Test]
        public void RollStrokePreservesOutwardAndTangentTravelWithoutDrivingIntoTheFace()
        {
            var n=new Vector3(0,.8f,.6f);
            var along=new Vector3(.0001f,.0003f,-.0004f);
            var step=along+n*.0003f;
            Assert.AreEqual(step,InHandOperatorRuntime.RollStroke(step,n));
            var clipped=InHandOperatorRuntime.RollStroke(along-n*.0002f,n);
            Assert.That((clipped-along).magnitude,Is.LessThan(1e-9f));
            Assert.That(Vector3.Dot(n,clipped),Is.EqualTo(0f).Within(1e-9f));
        }

        [Test]
        public void RegripNeedsTheMiddleFingerAtAllThreeLimits()
        {
            var controls=new float[20];
            controls[9]=controls[10]=1;
            Assert.False(InHandOperatorRuntime.NeedMiddleReturn(controls));
            controls[11]=.96f;
            Assert.True(InHandOperatorRuntime.NeedMiddleReturn(controls));
            controls[10]=float.NaN;
            Assert.False(InHandOperatorRuntime.NeedMiddleReturn(controls));
            Assert.False(InHandOperatorRuntime.NeedMiddleReturn(null));
        }

        [Test]
        public void PinchTrimIsSymmetricBoundedAndIgnoresUnknownSamples()
        {
            float x=BilateralTaskMenu.CenterPinch(0,-.0001f,.001f);
            Assert.That(x,Is.EqualTo(.00008f).Within(1e-8f));
            Assert.AreEqual(-x,BilateralTaskMenu.CenterPinch(0,.001f,-.0001f));
            Assert.AreEqual(x,BilateralTaskMenu.CenterPinch(x,float.NaN,.001f));
            Assert.AreEqual(x,BilateralTaskMenu.CenterPinch(x,.0005f,.0005f));
            for(int i=0;i<100;i++) x=BilateralTaskMenu.CenterPinch(x,.0002f,.001f);
            Assert.That(x,Is.EqualTo(.0015f).Within(1e-8f));
        }

        [Test]
        public void CoupledDragOnlyForFlatBarrel()
        {
            bool Flat(float tilt)=>DeskRollingContact.FlatBarrel(
                Quaternion.AngleAxis(tilt,Vector3.forward)*Vector3.right,Vector3.up,.1375f);
            Assert.True(Flat(0f));
            Assert.True(Flat(.2f));
            Assert.False(Flat(15f));
            Assert.False(Flat(-15f));
            Assert.False(Flat(90f));
        }

        [Test]
        public void BarrelResistanceSharesOneLoadBudgetWithoutReversingOrAddingSlip()
        {
            const float m=.035f, r=.04f, inertia=.5f*m*r*r;
            float Solve(float w,float v,float cap,out float torque) =>
                DeskRollingContact.RollingDrag(
                    w,v,m,r,1f/inertia,cap,out torque);
            Assert.Zero(Solve(2f,.1f,0f,out var unloaded));
            Assert.Zero(unloaded);
            Assert.Zero(Solve(2f,-.1f,.001f,out _));
            Assert.Zero(Solve(0f,.1f,.001f,out _));
            Assert.Zero(Solve(2f,.1f,float.NaN,out _));
            foreach(float omega in new[]{.001f,.695f,10f})
            foreach(float ratio in new[]{.1f,1f,2f})
            foreach(float cap in new[]{.000001f,.00001373f,.01f})
            {
                float v=ratio*omega*r;
                float drag=Solve(omega,v,cap,out float torque);
                float v1=v-drag/m, w1=omega-torque/inertia;
                Assert.Greater(drag,0f);
                Assert.Greater(torque,0f);
                Assert.GreaterOrEqual(v1,-1e-6f);
                Assert.GreaterOrEqual(w1,-1e-6f);
                Assert.LessOrEqual(drag*r+torque,cap+1e-9f);
                Assert.AreEqual(v-omega*r,v1-w1*r,1e-6f);
                Assert.Less(m*v1*v1+inertia*w1*w1,m*v*v+inertia*omega*omega);
            }
        }

        [Test]
        public void RimFrictionIsDissipativeAndCannotActInFlight()
        {
            var inertia = new Vector3(.00008f,.00003f,.00008f);
            var principal = Quaternion.Euler(18,56,24);
            const float mass = .035f;
            var arm = new Vector3(.025f,-.04f,.056f);
            Vector3 Solve(Vector3 v, float mu, float load, out Vector3 dw) =>
                DeskRollingContact.SlidingImpulse(v,Vector3.up,arm,
                    principal,inertia,mass,mu,load,out dw);
            Assert.AreEqual(Vector3.zero,Solve(Vector3.right,.4f,0,out var spin));
            Assert.AreEqual(Vector3.zero,spin);
            Assert.AreEqual(Vector3.zero,Solve(Vector3.right,0,.01f,out _));
            Assert.AreEqual(Vector3.zero,Solve(Vector3.down,.4f,.01f,out _));
            for (int i=0; i<36; ++i)
            foreach (float speed in new[] { .001f, .1f, 3f })
            {
                var v = Quaternion.AngleAxis(i*10f,Vector3.up)*Vector3.right*speed;
                Vector3 impulse = Solve(v,.4f,.01f,out var dw);
                Assert.AreEqual(0f,impulse.y);
                Assert.That(impulse.magnitude,Is.InRange(1e-10f,.00400001f));
                var dv = impulse/mass + Vector3.Cross(dw,arm);
                Assert.GreaterOrEqual(Vector3.Dot(v+dv,v),-1e-7f);
                Assert.Less(Vector3.Dot(impulse,v+.5f*dv),0f);
            }
        }

        [Test]
        public void DeskRollNeedsLoadAndDoesNotBrakeYaw()
        {
            Vector3 Impulse(Vector3 spin, float load) => DeskRollingContact.RollingImpulse(
                spin, Vector3.up, Quaternion.identity, Vector3.one * .00003f, load, .04f);
            Assert.AreEqual(Vector3.zero, Impulse(Vector3.right, 0f));
            Assert.AreEqual(Vector3.zero, Impulse(Vector3.up, 1f));
            Vector3 fast = Impulse(new Vector3(-12, 6, 0), .007f);
            Assert.That(fast.x, Is.EqualTo(.05f * .04f * .007f).Within(1e-10f));
            Assert.That(fast.y, Is.Zero);
            Assert.That(fast.z, Is.Zero);
        }

        [TestCase(0f)]
        [TestCase(47f)]
        [TestCase(90f)]
        public void EndAndSideRollingCannotReverseOrAddEnergy(float tilt)
        {
            Quaternion q = Quaternion.AngleAxis(tilt, Vector3.forward);
            Vector3 inertia = new Vector3(.00007f, .000028f, .00007f);
            Vector3 spin = new Vector3(.001f, 0, -.002f);
            Vector3 impulse = DeskRollingContact.RollingImpulse(spin, Vector3.up, q, inertia, .007f, .04f);
            Assert.Less(Vector3.Dot(spin, impulse), 0f);
            Vector3 before = Quaternion.Inverse(q) * spin;
            Vector3 local = Quaternion.Inverse(q) * impulse;
            Vector3 after = before + new Vector3(local.x/inertia.x, local.y/inertia.y, local.z/inertia.z);
            Assert.That(Vector3.Dot(before, after), Is.EqualTo(0f).Within(1e-10f));
            float TwiceEnergy(Vector3 w) => Vector3.Dot(w, Vector3.Scale(inertia, w));
            Assert.Less(TwiceEnergy(after), TwiceEnergy(before));
        }

        [Test]
        public void WristBroadPhaseMatchesExhaustiveSignedPenetration()
        {
            var go = new GameObject("arm sweep bounds");
            try
            {
                var prop = go.AddComponent<GraspGeometryTarget>();
                prop.boxSizeM = new Vector3(.225f, .042f, .039f);
                prop.cylinderRadiusM = .04f;
                prop.cylinderHeightM = .1375f;
                prop.sphereRadiusM = .015f;
                var table = new Bounds(Vector3.down * .05f, new Vector3(.72f, .1f, .52f));
                var sweep = new ElenaSkinContactSampler.SkinSweep();
                var rng = new System.Random(404);
                float Next() => (float)rng.NextDouble() * 2f - 1f;
                var points = new Vector3[129];
                for (int n = 0; n < 96; ++n)
                {
                    go.transform.SetPositionAndRotation(new Vector3(.05f*Next(),0,.05f*Next()),
                        Quaternion.Euler(90*Next(),90*Next(),90*Next()));
                    Matrix4x4 delta = Matrix4x4.TRS(new Vector3(.05f*Next(),.06f*Next(),0),
                        Quaternion.Euler(180*Next(),90*Next(),90*Next()),Vector3.one);
                    for (int i = 0; i < points.Length; ++i)
                        points[i] = new Vector3(i/32 * .1f + .02f*Next(),.04f*Next(),.05f*Next());
                    // Partial final block. Include the tray's raised handle and thin cup rim.
                    points[128] = delta.inverse.MultiplyPoint3x4(go.transform.TransformPoint(
                        n%2==0 ? new Vector3(.065f,.035f,0) : new Vector3(.0395f,.068f,0)));
                    sweep.Prepare(points);
                    Assert.AreEqual(Mathf.Min(0, ElenaSkinContactSampler.MeasureTableClearance(table,points,delta)),
                        sweep.Table(table,delta));
                    for(int j=0;j<5;j++)
                    {
                        prop.shape = j==0 ? GraspGeometryTarget.SurfaceShape.Sphere :
                            j<=2 ? GraspGeometryTarget.SurfaceShape.Box : GraspGeometryTarget.SurfaceShape.Cylinder;
                        prop.gripSpacingM = j==2 ? .13f : 0;
                        prop.gripSizeM = new Vector3(.02f,.03f,.03f);
                        prop.wallM = j==4 ? .002f : 0;
                        Assert.AreEqual(Mathf.Min(0, ElenaSkinContactSampler.MeasurePropClearance(prop,points,delta)),
                            sweep.Prop(prop,delta), $"sample {n}, geometry {j}");
                        prop.FingerStopOffsetM=j==4?.0005f:0;
                        var props=new[]{prop};
                        const float tolerance=HandRigDriver.DesktopGraspPenetrationToleranceM;
                        float full=Mathf.Min(-tolerance,
                            Mathf.Min(ElenaSkinContactSampler.MeasureTableClearance(table,points,Matrix4x4.identity)-tolerance,
                            ElenaSkinContactSampler.MeasurePropClearance(props,points,Matrix4x4.identity,true)));
                        Assert.AreEqual(full,sweep.FingerLimit(props,table,float.NegativeInfinity));
                        Assert.AreEqual(full>=-tolerance,sweep.FingerLimit(props,table,-tolerance)>=-tolerance);
                    }
                }
            }
            finally { Object.DestroyImmediate(go); }
        }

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
