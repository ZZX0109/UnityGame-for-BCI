using System;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests.R14
{
    public sealed class GraspGeometryLabTests
    {
        const string HandsPrefab = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string ScenePath = "Assets/VirtualHand/Experiments/GraspGeometry/GraspGeometryLab.unity";
        const string TargetPrefab = "Assets/VirtualHand/Experiments/GraspGeometry/GraspGeometryTarget.prefab";
        const string DataPath = "Assets/VirtualHand/Experiments/GraspGeometry/GraspGeometrySamples.ndjson";

        [TestCase(GraspGeometryTarget.SurfaceShape.Sphere, 0.03f, 0f, 0f)]
        [TestCase(GraspGeometryTarget.SurfaceShape.Box, 0.02f, 0f, 0f)]
        [TestCase(GraspGeometryTarget.SurfaceShape.Cylinder, 0.02f, 0f, 0f)]
        [TestCase(GraspGeometryTarget.SurfaceShape.Plane, 0.01f, 0f, 0f)]
        public void AllShapesUseOneProjectionComponent(GraspGeometryTarget.SurfaceShape shape,
                                                       float x, float y, float z)
        {
            var go = new GameObject("surface-test");
            try
            {
                var target = go.AddComponent<GraspGeometryTarget>();
                target.objectId = 1;
                target.targetId = shape.ToString();
                target.shape = shape;
                target.sphereRadiusM = 0.03f;
                target.boxSizeM = new Vector3(0.04f, 0.02f, 0.06f);
                target.cylinderRadiusM = 0.02f;
                target.cylinderHeightM = 0.08f;
                target.planeSizeM = new Vector2(0.10f, 0.10f);

                Assert.AreEqual(GraspGeometryTarget.CurrentGeometryVersion,
                    target.GeometryVersion);
                Assert.IsTrue(target.SurfaceValidity);

                Assert.IsTrue(target.TryProject(new Vector3(x, y, z), out var projection),
                    projection.InvalidReason);
                Assert.IsTrue(projection.GeometryValid);
                Assert.That(projection.SurfaceNormalWorld.sqrMagnitude, Is.EqualTo(1f).Within(1e-5f));
                Assert.That(Mathf.Abs(projection.SignedDistanceM), Is.LessThanOrEqualTo(0.011f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void BoxProjectionAtSubmillimetreCornerStillLandsOnBothFaces()
        {
            var go = new GameObject("box-corner");
            try
            {
                var target = go.AddComponent<GraspGeometryTarget>();
                target.shape = GraspGeometryTarget.SurfaceShape.Box;
                var corner = target.boxSizeM * 0.5f;
                var offset = new Vector3(0.00004f, 0.00003f, 0f);

                Assert.IsTrue(target.TryProject(corner + offset, out var projection),
                    projection.InvalidReason);
                Assert.That(Vector3.Distance(projection.ObjectLocalPositionM, corner),
                    Is.LessThan(1e-7f));
                Assert.That(projection.SignedDistanceM, Is.EqualTo(0.00005f).Within(1e-7f));
                Assert.That(Vector3.Distance(projection.ObjectLocalNormal, offset.normalized),
                    Is.LessThan(1e-4f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PlaneProjectionNearEdgeKeepsTheOutwardNormalBelowThePlane()
        {
            var go = new GameObject("plane-edge");
            try
            {
                var target = go.AddComponent<GraspGeometryTarget>();
                target.shape = GraspGeometryTarget.SurfaceShape.Plane;
                var sample = new Vector3(target.planeSizeM.x * 0.5f + 0.000003f, -0.000004f, 0f);

                Assert.IsTrue(target.TryProject(sample, out var projection), projection.InvalidReason);
                Assert.That(projection.SignedDistanceM, Is.EqualTo(0.000005f).Within(1e-8f));
                Assert.That(Vector3.Distance(projection.ObjectLocalNormal,
                    new Vector3(0.6f, -0.8f, 0f)), Is.LessThan(1e-3f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void CylinderProjectionNearRimKeepsTheDiagonalNormal()
        {
            var go = new GameObject("cylinder-rim");
            try
            {
                var target = go.AddComponent<GraspGeometryTarget>();
                target.shape = GraspGeometryTarget.SurfaceShape.Cylinder;
                var rim = new Vector3(target.cylinderRadiusM, target.cylinderHeightM * 0.5f, 0f);
                var sample = rim + new Vector3(0.000003f, 0.000004f, 0f);

                Assert.IsTrue(target.TryProject(sample, out var projection), projection.InvalidReason);
                Assert.That(Vector3.Distance(projection.ObjectLocalPositionM, rim), Is.LessThan(1e-8f));
                Assert.That(projection.SignedDistanceM, Is.EqualTo(0.000005f).Within(1e-8f));
                Assert.That(Vector3.Distance(projection.ObjectLocalNormal,
                    new Vector3(0.6f, 0.8f, 0f)), Is.LessThan(1e-3f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ProjectionRejectsNonUnitTargetScaleExplicitly()
        {
            var go = new GameObject("scaled-target");
            try
            {
                go.transform.localScale = new Vector3(2f, 1f, 1f);
                var target = go.AddComponent<GraspGeometryTarget>();
                target.objectId = 1;
                target.targetId = "scaled";
                Assert.IsFalse(target.TryProject(Vector3.zero, out var projection));
                Assert.AreEqual("target_requires_unit_positive_scale", projection.InvalidReason);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ActualElenaAssetsResolveTenTipsAndTwoPalmsFromSkin()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefab);
            Assert.IsNotNull(prefab);
            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                HandRigDriver[] drivers = instance.GetComponentsInChildren<HandRigDriver>(true);
                Assert.AreEqual(2, drivers.Length);
                foreach (HandRigDriver driver in drivers)
                {
                    var sampler = driver.gameObject.AddComponent<ElenaSkinContactSampler>();
                    sampler.hand = driver.IsMirrored ? FingerContactHand.Left : FingerContactHand.Right;
                    sampler.handDriver = driver;
                    Assert.IsTrue(sampler.TryResolve(out string reason), reason);
                    Assert.IsNotNull(sampler.PalmReference, sampler.hand + " palm missing");
                    for (int finger = 0; finger < 5; finger++)
                    {
                        Assert.IsTrue(sampler.TryGetTipTransform((FingerContactFinger)finger,
                            out Transform tip, out string path), sampler.hand + "/" + (FingerContactFinger)finger);
                        Assert.IsNotNull(tip);
                        Assert.IsFalse(string.IsNullOrEmpty(path));
                        Assert.IsTrue(tip.IsChildOf(driver.transform));
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void GeneratedExperimentAssetsArePresentAndReusable()
        {
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath));
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(TargetPrefab);
            Assert.IsNotNull(prefab);
            Assert.IsNotNull(prefab.GetComponent<GraspGeometryTarget>());
            Assert.IsTrue(File.Exists(Path.GetFullPath(DataPath)));
        }

        [Test]
        public void GeneratedSceneOpensWithRealHandsFourTargetsAndExporter()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Assert.AreEqual(4, UnityEngine.Object.FindObjectsOfType<GraspGeometryTarget>(true).Length);
            Assert.AreEqual(2, UnityEngine.Object.FindObjectsOfType<ElenaSkinContactSampler>(true).Length);
            Assert.AreEqual(2, UnityEngine.Object.FindObjectsOfType<HandRigDriver>(true).Length);
            GraspGeometryExporter[] exporters =
                UnityEngine.Object.FindObjectsOfType<GraspGeometryExporter>(true);
            Assert.AreEqual(1, exporters.Length);
            foreach (GraspGeometryExporter.Record record in exporters[0].CaptureRecords()
                         .Where(record => record.HasGeometry))
            {
                Assert.That(record.PalmLocalPosition.magnitude, Is.LessThan(0.5f),
                    record.SampleId + " palm-local value must remain in metres");
                Assert.That(record.DistanceToSurface, Is.GreaterThanOrEqualTo(0f));
                Assert.AreEqual(Mathf.Abs(record.SignedDistance), record.DistanceToSurface,
                    1e-7f);
                Vector3 recomputedWorld = record.TargetLocalToWorld
                    .MultiplyPoint3x4(record.ObjectLocalPosition);
                Assert.That(Vector3.Distance(recomputedWorld, record.ContactPosition),
                    Is.LessThan(1e-6f), record.SampleId + " must be independently reproducible");
            }
        }

        [Test]
        public void NdjsonIsDeterministicCompleteAndExplicitAboutInvalidSamples()
        {
            string absolute = Path.GetFullPath(DataPath);
            string first = File.ReadAllText(absolute);
            string second = File.ReadAllText(absolute);
            Assert.AreEqual(first, second);
            string[] lines = first.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Assert.AreEqual(40, lines.Length, "4 targets x 2 hands x 5 fingers");
            Assert.That(lines.Count(line => line.Contains("\"validity\":true")), Is.GreaterThanOrEqualTo(4));
            Assert.That(lines.Count(line => line.Contains("\"validity\":false")), Is.GreaterThanOrEqualTo(1));
            foreach (string line in lines)
            {
                StringAssert.Contains("\"schema_version\":\"neuralife.grasp-geometry/1.1.0\"", line);
                StringAssert.Contains("\"object_id\":", line);
                StringAssert.Contains("\"target_id\":", line);
                StringAssert.Contains("\"hand\":", line);
                StringAssert.Contains("\"finger\":", line);
                StringAssert.Contains("\"sample_id\":", line);
                StringAssert.Contains("\"source_epoch\":", line);
                StringAssert.Contains("\"timestamp\":", line);
                StringAssert.Contains("\"source_type\":\"REPLAY\"", line);
                StringAssert.Contains("\"shape_type\":", line);
                StringAssert.Contains("\"geometry_version\":\"neuralife.grasp-target/1.0.0\"", line);
                StringAssert.Contains("\"target_dimensions\":", line);
                StringAssert.Contains("\"target_local_to_world\":", line);
                StringAssert.Contains("\"contact_position\":", line);
                StringAssert.Contains("\"object_local_position\":", line);
                StringAssert.Contains("\"object_local_normal\":", line);
                StringAssert.Contains("\"palm_local_position\":", line);
                StringAssert.Contains("\"surface_distance\":", line);
                StringAssert.Contains("\"signed_distance\":", line);
                StringAssert.Contains("\"contact_validity\":", line);
                StringAssert.Contains("\"invalid_reason\":", line);
                StringAssert.Contains("\"provenance\":\"synthetic_scene_asset_readback\"", line);
            }
        }
    }
}
