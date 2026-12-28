using System.Reflection;
using System.Linq;
using Neuralife.VirtualHand.Interaction.Geometry;
using NUnit.Framework;
using UnityEditor.SceneManagement;

namespace Neuralife.VirtualHand.Tests.R18
{
    public sealed class R18ContactGraspEditModeTests
    {
        const string GeometryScene =
            "Assets/VirtualHand/Experiments/GraspGeometry/GraspGeometryLab.unity";

        [Test]
        public void RotatedSkinSweepMatchesFullMeshOnBothHands()
        {
            EditorSceneManager.OpenScene(GeometryScene, OpenSceneMode.Single);
            var targets = UnityEngine.Object.FindObjectsOfType<GraspGeometryTarget>(true)
                .OrderBy(target => target.objectId).ToArray();
            var samplers = UnityEngine.Object.FindObjectsOfType<ElenaSkinContactSampler>(true);
            Assert.AreEqual(2, samplers.Length);
            foreach (var sampler in samplers)
            {
                Assert.IsTrue(sampler.TryReadBakedSkin(out var skin, out _));
                var sweep = new ElenaSkinContactSampler.SkinSweep();
                var table = new UnityEngine.Bounds(UnityEngine.Vector3.down * .05f, new UnityEngine.Vector3(.8f, .1f, .8f));
                var transforms = new UnityEngine.Matrix4x4[32];
                for (int n = 0; n < transforms.Length; n++)
                {
                    var point = skin[n * skin.Count / transforms.Length];
                    var rotation = UnityEngine.Quaternion.Euler(n * 13, n * 5, -n * 3);
                    var offset = UnityEngine.Vector3.up * ((n % 8 - 2) * .06f);
                    transforms[n] = UnityEngine.Matrix4x4.TRS(offset - rotation * point, rotation, UnityEngine.Vector3.one);
                }
                sweep.Prepare(skin);
                foreach (var delta in transforms)
                {
                    Assert.AreEqual(System.Math.Min(0, ElenaSkinContactSampler.MeasureTableClearance(table, skin, delta)),
                        sweep.Table(table, delta));
                    foreach (var target in targets)
                    {
                        if (!target.SurfaceValidity) continue;
                        var motion = target.transform.localToWorldMatrix * delta;
                        Assert.AreEqual(System.Math.Min(0, ElenaSkinContactSampler.MeasurePropClearance(target, skin, motion)),
                            sweep.Prop(target, motion), target.targetId);
                    }
                }
                var timer = new System.Diagnostics.Stopwatch();
                for (int batch = 0; batch < 4; batch++)
                {
                    timer.Restart();
                    for (int n = 0; n < 100; n++) sweep.Prepare(skin);
                    timer.Stop();
                    double prepare = timer.Elapsed.TotalMilliseconds;
                    float sum = 0;
                    timer.Restart();
                    for (int n = 0; n < 10; n++)
                        foreach (var delta in transforms)
                        {
                            sum += sweep.Table(table, delta);
                            sum += sweep.Prop(targets[0], targets[0].transform.localToWorldMatrix * delta);
                        }
                    timer.Stop();
                    UnityEngine.Debug.Log($"SweepCost {sampler.hand} {batch} prepare100={prepare:F3} pairs320={timer.Elapsed.TotalMilliseconds:F3} checksum={sum:R}");
                }
            }
        }

        [Test]
        public void ClearanceSweepThenKeyedProjectionRetainsVertexAndNormal()
        {
            EditorSceneManager.OpenScene(GeometryScene, OpenSceneMode.Single);
            var targets = UnityEngine.Object.FindObjectsOfType<GraspGeometryTarget>(true)
                .OrderBy(target => target.objectId).ToArray();
            var samplers = UnityEngine.Object.FindObjectsOfType<ElenaSkinContactSampler>(true);
            Assert.AreEqual(2, samplers.Length);
            Assert.GreaterOrEqual(targets.Length, 2);
            foreach (var sampler in samplers)
            {
                Assert.IsTrue(sampler.TrySampleAllClosestSurfaces(targets[0], out var original));
                var watch = new System.Diagnostics.Stopwatch();
                for (int batch = 0; batch < 4; batch++)
                {
                    bool ok = true;
                    int beforeSweep = sampler.BakedSnapshotCount;
                    watch.Restart();
                    for (int i = 0; i < 100; i++) ok &= sampler.TryReadBakedSkin(out _, out _);
                    watch.Stop();
                    var sweepMs = watch.Elapsed.TotalMilliseconds;
                    Assert.IsTrue(ok);
                    Assert.AreEqual(100, sampler.BakedSnapshotCount - beforeSweep);
                    int start = sampler.BakedSnapshotCount;
                    watch.Restart();
                    for (int i = 0; i < 200; i++)
                        ok &= sampler.TrySampleAllClosestSurfaces(targets[i%2], 28, 1+batch, out _);
                    watch.Stop();
                    Assert.IsTrue(ok);
                    Assert.AreEqual(1, sampler.BakedSnapshotCount - start);
                    Assert.IsTrue(sampler.TrySampleAllClosestSurfaces(targets[0], 28, 1+batch, out var after));
                    for (int i = 0; i < 5; i++)
                    {
                        Assert.AreEqual(original[i].SourceVertexIndex, after[i].SourceVertexIndex);
                        Assert.AreEqual(original[i].HandSurfaceWorldM, after[i].HandSurfaceWorldM);
                        Assert.AreEqual(original[i].HandSurfaceNormalWorld, after[i].HandSurfaceNormalWorld);
                        Assert.Greater(after[i].HandSurfaceNormalWorld.sqrMagnitude, .99f);
                    }
                    var ids = string.Join(",", after.Select(sample => sample.SourceVertexIndex));
                    UnityEngine.Debug.Log($"SkinCost {sampler.hand} {batch} sweep100={sweepMs:F3} projection200={watch.Elapsed.TotalMilliseconds:F3} ids={ids}");
                }
            }
        }

        [Test]
        public void KeyedBatchBakesOncePerHandEpochRevisionAcrossTargets()
        {
            EditorSceneManager.OpenScene(GeometryScene, OpenSceneMode.Single);
            var targets = UnityEngine.Object.FindObjectsOfType<GraspGeometryTarget>(true)
                .OrderBy(value => value.objectId).ToArray();
            var samplers = UnityEngine.Object.FindObjectsOfType<ElenaSkinContactSampler>(true)
                .OrderBy(value => (int)value.hand).ToArray();
            Assert.That(targets.Length, Is.GreaterThanOrEqualTo(2));
            Assert.AreEqual(2, samplers.Length);

            foreach (ElenaSkinContactSampler sampler in samplers)
            {
                int start = sampler.BakedSnapshotCount;
                Assert.IsTrue(sampler.TrySampleAllClosestSurfaces(targets[0], 7, 11,
                    out var first));
                Assert.AreEqual(5, first.Length);
                Assert.AreEqual(start + 1, sampler.BakedSnapshotCount);
                for (int i = 0; i < first.Length; ++i)
                {
                    int vertex = first[i].SourceVertexIndex;
                    Assert.True(sampler.TryReadSnapshotVertex(7,11,vertex,i,out var point));
                    Assert.AreEqual(first[i].HandSurfaceWorldM, point);
                    Assert.False(sampler.TryReadSnapshotVertex(8,11,vertex,i,out _));
                    Assert.False(sampler.TryReadSnapshotVertex(7,12,vertex,i,out _));
                    Assert.False(sampler.TryReadSnapshotVertex(7,11,vertex,(i+1)%5,out _));
                }
                Assert.False(sampler.TryReadSnapshotVertex(7,11,-1,0,out _));
                Assert.AreEqual(start + 1, sampler.BakedSnapshotCount);

                Assert.IsTrue(sampler.TrySampleAllClosestSurfaces(targets[1], 7, 11,
                    out var second));
                Assert.AreEqual(start + 1, sampler.BakedSnapshotCount,
                    "second target must reuse the accepted mesh snapshot");
                Assert.IsTrue(second.All(value => value.Valid));

                Assert.IsTrue(sampler.TrySampleAllClosestSurfaces(targets[0], 7, 12,
                    out _));
                Assert.AreEqual(start + 2, sampler.BakedSnapshotCount);
                Assert.IsTrue(sampler.TrySampleAllClosestSurfaces(targets[0], 8, 12,
                    out _));
                Assert.AreEqual(start + 3, sampler.BakedSnapshotCount,
                    "epoch is part of the snapshot identity");

                Assert.IsFalse(sampler.TrySampleAllClosestSurfaces(targets[0], 0, 12,
                    out var invalidEpoch));
                Assert.AreEqual(start + 3, sampler.BakedSnapshotCount);
                Assert.IsTrue(invalidEpoch.All(value => !value.Valid &&
                    value.InvalidReason == "invalid_source_epoch"));
                Assert.IsFalse(sampler.TrySampleAllClosestSurfaces(targets[0], 8, 0,
                    out var invalidRevision));
                Assert.IsTrue(invalidRevision.All(value => !value.Valid &&
                    value.InvalidReason == "invalid_source_revision"));

                sampler.InvalidateAcceptedSnapshot();
                Assert.False(sampler.TryReadSnapshotVertex(8,12,first[0].SourceVertexIndex,0,out _));
                Assert.IsTrue(sampler.TrySampleAllClosestSurfaces(targets[0], 8, 12,
                    out _));
                Assert.AreEqual(start + 4, sampler.BakedSnapshotCount);

                FieldInfo fingerMap = typeof(ElenaSkinContactSampler).GetField(
                    "_fingerByVertex", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(fingerMap);
                int[] originalMap = (int[])fingerMap.GetValue(sampler);
                int beforeFailure = sampler.BakedSnapshotCount;
                try
                {
                    fingerMap.SetValue(sampler, new int[originalMap.Length + 1]);
                    Assert.IsFalse(sampler.TrySampleAllClosestSurfaces(targets[0], 9, 13,
                        out var failed));
                    Assert.IsTrue(failed.All(value => !value.Valid &&
                        value.InvalidReason == "baked_vertex_count_mismatch"));
                }
                finally
                {
                    fingerMap.SetValue(sampler, originalMap);
                }
                Assert.AreEqual(beforeFailure + 1, sampler.BakedSnapshotCount);
                Assert.IsTrue(sampler.TrySampleAllClosestSurfaces(targets[0], 8, 12,
                    out _));
                Assert.AreEqual(beforeFailure + 2, sampler.BakedSnapshotCount,
                    "a failed newer Bake must invalidate the older keyed snapshot");
            }
        }

        [Test]
        public void GeometryExporterUsesOneBatchPerTargetAndHand()
        {
            EditorSceneManager.OpenScene(GeometryScene, OpenSceneMode.Single);
            GraspGeometryExporter exporter =
                UnityEngine.Object.FindObjectOfType<GraspGeometryExporter>(true);
            var samplers = exporter.handSamplers;
            int leftStart = samplers[0].BakedSnapshotCount;
            int rightStart = samplers[1].BakedSnapshotCount;

            var rows = exporter.CaptureRecords();

            Assert.AreEqual(40, rows.Count);
            Assert.AreEqual(4, samplers[0].BakedSnapshotCount - leftStart);
            Assert.AreEqual(4, samplers[1].BakedSnapshotCount - rightStart);
            Assert.IsTrue(rows.All(value => value.HasGeometry));
        }
    }
}
