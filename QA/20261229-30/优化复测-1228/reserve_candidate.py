from pathlib import Path
from difflib import unified_diff
def edit(p,*pairs):
 path=Path(__file__).parent.parent/p
 source=s=path.read_text(encoding="utf8")
 for a,b in pairs:
  assert a in s,a
  s=s.replace(a,b)
 new=p.removeprefix("Opt/")
 print(''.join(unified_diff(source.splitlines(True),s.splitlines(True),'a/'+new,'b/'+new)),end='')
edit('Opt/Assets/VirtualHand/Scripts/Runtime/Interaction/Geometry/ElenaSkinContactSampler.cs',('''                float gap = target.FingerStopOffsetM > 0f
                    ? MeasurePropClearance(target, vertices, prop.AnchorDelta) - target.FingerStopOffsetM
                    : _fingerSweep.Prop(target, prop.AnchorDelta);''','''                float gap = _fingerSweep.FingerGap(target, prop.AnchorDelta);'''),
('''                    // Reserved wall margins can stop the finger in positive
                    // free space. Never truncate those distances to zero.
                    float distance=prop.FingerStopOffsetM>0
                        ? MeasurePropClearance(prop,_points,Matrix4x4.identity)-prop.FingerStopOffsetM
                        : Prop(prop,Matrix4x4.identity);
                    limit=Mathf.Min(limit,distance);''','''                    limit=Mathf.Min(limit,FingerGap(prop, Matrix4x4.identity));'''),
('''            internal float Prop(GraspGeometryTarget prop, Matrix4x4 delta)
''','''            // Both finger thresholds are non-positive. A positive reserve
            // expands the candidate bounds; subtract it only after projection.
            internal float FingerGap(GraspGeometryTarget prop, Matrix4x4 delta)
            {
                float reserve = prop.FingerStopOffsetM;
                if (reserve <= 0f) return Prop(prop, delta);
                bool box = prop.shape == GraspGeometryTarget.SurfaceShape.Box && prop.gripSpacingM <= 0f;
                bool cylinder = prop.shape == GraspGeometryTarget.SurfaceShape.Cylinder &&
                    prop.wallM <= 0f && prop.SolidProfile == null;
                if (!box && !cylinder)
                    return MeasurePropClearance(prop, _points, delta) - reserve;
                Vector3 half = prop.DimensionsM * .5f + Vector3.one * reserve;
                return Minimum(prop, prop.transform.worldToLocalMatrix * delta,
                    Vector3.zero, half, reserve) - reserve;
            }

            internal float Prop(GraspGeometryTarget prop, Matrix4x4 delta)
'''),('''float Minimum(GraspGeometryTarget prop, Matrix4x4 m, Vector3 center, Vector3 half)
            {
                float minimum = 0f;''','''float Minimum(GraspGeometryTarget prop, Matrix4x4 m, Vector3 center, Vector3 half,
                float minimum = 0f)
            {'''))
edit('Opt/Assets/VirtualHand/Tests/Editor/HoiGeometryTests.cs',('''        [Test]
        public void CarriedVesselCannotPassThroughStationarySkinButCanWithdraw()''','''        [Test]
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
                {
                    prop.shape = shape;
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
                    }
                }
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void CarriedVesselCannotPassThroughStationarySkinButCanWithdraw()'''))
