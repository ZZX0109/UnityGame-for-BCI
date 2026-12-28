using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction.Geometry;

namespace Neuralife.VirtualHand.Tests
{
    public class HoiGeometryTests
    {
        [Test]
        public void RimFrictionIsDissipativeAndCannotActInFlight()
        {
            var inertia = new Vector3(.00008f,.00003f,.00008f);
            var principal = Quaternion.Euler(18,56,24);
            const float mass = .035f;
            var arm = new Vector3(.025f,-.04f,.056f);
            Vector3 Solve(Vector3 v, float mu, float load, out Vector3 dw) =>
                Experiments.PhysicalGrasp.ManualGraspDesk.SlidingImpulse(v,Vector3.up,arm,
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
                        const float margin = .0007f;
                        prop.FingerStopOffsetM = margin;
                        float gap = ElenaSkinContactSampler.MeasurePropClearance(prop,points,delta)-margin;
                        Assert.AreEqual(Mathf.Min(0f,gap),sweep.FingerGap(prop,delta));
                        Assert.AreEqual(gap,sweep.FingerGap(prop,delta,compound:true));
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
        public void BottleProfileMatchesSegmentProjectionIncludingSeams()
        {
            var go=new GameObject("Bottle profile reference");
            try
            {
                var bottle=go.AddComponent<GraspGeometryTarget>();
                bottle.shape=GraspGeometryTarget.SurfaceShape.Cylinder;
                bottle.cylinderHeightM=.15f;
                bottle.cylinderRadiusM=.045f;
                var rows=bottle.SolidProfile=new[] { new Vector2(-.075f,.041f), new Vector2(-.071f,.045f),
                    new Vector2(.051f,.045f), new Vector2(.062f,.043f), new Vector2(.072f,.035f),
                    new Vector2(.081f,.022f), new Vector2(.093f,.021f) };
                var outline=new Vector2[rows.Length+2];
                rows.CopyTo(outline,1);
                outline[0]=new Vector2(rows[0].x,0f);
                outline[outline.Length-1]=new Vector2(rows[rows.Length-1].x,0f);
                var rng=new System.Random(1228);
                var points=new Vector3[4096];
                for(int i=0;i<points.Length;i++){
                    var p=i<outline.Length ? outline[i] :
                        new Vector2((float)rng.NextDouble()*.2f-.095f,(float)rng.NextDouble()*.06f);
                    points[i]=new Vector3(p.y,p.x,0);
                    var hit=Vector2.zero;
                    var face=Vector2.zero;
                    float best=float.PositiveInfinity;
                    bool inside=false;
                    for(int j=1;j<outline.Length;j++){
                        var a=outline[j-1];var d=outline[j]-a;
                        var q=a+d*Mathf.Clamp01(Vector2.Dot(p-a,d)/d.sqrMagnitude);
                        float squared=(q-p).sqrMagnitude;
                        if(squared<best){best=squared;hit=q;face=new Vector2(-d.y,d.x).normalized;}
                        if(d.x>0 && p.x>=a.x && p.x<=outline[j].x)
                            inside=p.y<=a.y+d.y*((p.x-a.x)/d.x);
                    }
                    Assert.True(bottle.TryProjectLocal(points[i],out var nearest,out var normal,out float distance));
                    var expected=new Vector3(hit.y,hit.x,0);
                    Assert.AreEqual(expected,nearest);
                    Assert.AreEqual(Mathf.Sqrt(best)*(inside?-1:1),distance);
                    Assert.AreEqual(Mathf.Abs(distance)>1e-7f?(points[i]-expected)/distance:
                        new Vector3(face.y,face.x,0),normal);
                }
                float checksum=0;
                var timer=System.Diagnostics.Stopwatch.StartNew();
                for(int n=0;n<16;n++)
                foreach(var p in points){
                    bottle.TryProjectLocal(p,out _,out _,out float distance);
                    checksum+=distance;
                }
                timer.Stop();
                Debug.Log($"[BottleProjection] count={points.Length*16} elapsedMs={timer.Elapsed.TotalMilliseconds:F3} checksum={checksum:R}");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void FingerMarginIncludesBottleNeckAboveBody()
        {
            var go = new GameObject("neck");
            try
            {
                var bottle = go.AddComponent<GraspGeometryTarget>();
                bottle.shape = GraspGeometryTarget.SurfaceShape.Cylinder;
                bottle.cylinderRadiusM = .045f;
                bottle.cylinderHeightM = .15f;
                bottle.SolidProfile = new[] { new Vector2(-.075f,.041f), new Vector2(.051f,.045f),
                    new Vector2(.081f,.022f), new Vector2(.093f,.021f) };
                bottle.FingerStopOffsetM = .0005f;
                var sweep = new ElenaSkinContactSampler.SkinSweep();
                var points = new Vector3[1];
                for (int i=-12; i<=12; ++i)
                {
                    points[0] = new Vector3(.015f, .093f+i*.00005f, 0f);
                    sweep.Prepare(points);
                    float full = ElenaSkinContactSampler.MeasurePropClearance(bottle,points,Matrix4x4.identity);
                    Assert.AreEqual(Mathf.Min(0f,full-bottle.FingerStopOffsetM),
                        sweep.FingerGap(bottle,Matrix4x4.identity));
                }
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void ReservedGapMatchesExhaustiveAcrossThePositiveContactBand()
        {
            var go = new GameObject("reserved contact");
            try
            {
                var prop = go.AddComponent<GraspGeometryTarget>();
                prop.boxSizeM = Vector3.one * .04f;
                prop.cylinderRadiusM = .004f;
                prop.cylinderHeightM = .115f;
                var sweep = new ElenaSkinContactSampler.SkinSweep();
                var points = new Vector3[65];
                for (int i=0; i<64; ++i) points[i] = Vector3.one;
                var delta = Matrix4x4.TRS(new Vector3(.01f,.04f,.03f),
                    Quaternion.Euler(31,47,23), Vector3.one);
                go.transform.SetPositionAndRotation(new Vector3(.02f,.01f,.03f),Quaternion.Euler(54,21,83));
                foreach (var shape in new[] { GraspGeometryTarget.SurfaceShape.Box, GraspGeometryTarget.SurfaceShape.Cylinder })
                foreach (var reserve in new[] { .0006f, .0009f })
                foreach (float wall in new[] { 0f, .001f })
                {
                    prop.shape = shape;
                    prop.wallM = wall;
                    prop.FingerStopOffsetM = reserve;
                    float edge = prop.DimensionsM.x * .5f;
                    for (int i=-10; i<=24; ++i)
                    {
                        points[64] = delta.inverse.MultiplyPoint3x4(go.transform.TransformPoint(
                            Vector3.right * (edge + i*.00005f)));
                        sweep.Prepare(points);
                        float full = ElenaSkinContactSampler.MeasurePropClearance(prop,points,delta);
                        Assert.AreEqual(Mathf.Min(0f,full-reserve),sweep.FingerGap(prop,delta),
                            $"{shape} offset {reserve} sample {i}");
                        if (shape != GraspGeometryTarget.SurfaceShape.Cylinder || wall <= 0f) continue;
                        foreach (float height in new[] { 0f, prop.cylinderHeightM*.5f + i*.00005f })
                        {
                            var inner = new Vector3(edge-wall-.00025f, height, 0f);
                            points[64] = delta.inverse.MultiplyPoint3x4(go.transform.TransformPoint(inner));
                            sweep.Prepare(points);
                            full = ElenaSkinContactSampler.MeasurePropClearance(prop,points,delta);
                            Assert.AreEqual(Mathf.Min(0f,full-reserve),sweep.FingerGap(prop,delta));
                        }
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
                var sweep = new ElenaSkinContactSampler.SkinSweep();
                var points = new Vector3[65];
                for (int i=0; i<64; ++i) points[i] = Vector3.forward;
                points[64] = Vector3.right * .06f;
                sweep.Prepare(points);
                Assert.False(sweep.VesselClear(vessel, Matrix4x4.Translate(Vector3.left*.12f)),
                    "Clear endpoints on opposite sides must not hide a crossing");
                var rng = new System.Random(418);
                float Next() => (float)rng.NextDouble()*2f-1f;
                int blocked=0;
                for (int i=0; i<256; ++i)
                {
                    go.transform.SetPositionAndRotation(new Vector3(.1f*Next(),.1f*Next(),.1f*Next()),
                        Quaternion.Euler(90*Next(),90*Next(),90*Next()));
                    var next = Matrix4x4.TRS(new Vector3(.06f*Next(),.06f*Next(),.06f*Next()),
                        Quaternion.Euler(45*Next(),45*Next(),45*Next()),Vector3.one)*go.transform.worldToLocalMatrix;
                    points[64] = go.transform.TransformPoint(new Vector3(.06f*Next(),.09f*Next(),.05f*Next()));
                    sweep.Prepare(points);
                    bool full = ElenaSkinContactSampler.VesselSweepClear(vessel,points,next);
                    if (!full) blocked++;
                    Assert.AreEqual(full, sweep.VesselClear(vessel,next), $"pose {i}");
                }
                Assert.That(blocked, Is.InRange(1,255));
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
