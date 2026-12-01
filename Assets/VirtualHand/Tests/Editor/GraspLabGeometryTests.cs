using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H09-151: Grasp Lab geometry and contact target checks.
    ///
    /// Surface residuals and normals are verified against INDEPENDENT analytic
    /// formulas recomputed here (not against GraspLabGeometry.Validate), so the
    /// test does not share the implementation's failure modes.
    /// </summary>
    public class GraspLabGeometryTests
    {
        private const float SurfaceToleranceM = 0.0005f;   // 0.5 mm
        private const float NormalNormTolerance = 0.0001f; // |‖n‖ − 1|

        private static IEnumerable<GraspLabGeometry.ContactTarget> ForShape(string shapeId)
        {
            foreach (var t in GraspLabGeometry.Targets)
            {
                if (string.Equals(t.ShapeId, shapeId, StringComparison.Ordinal))
                {
                    yield return t;
                }
            }
        }

        // ------------------------------------------------------------------
        // Coverage: all four affordances on all three shapes
        // ------------------------------------------------------------------

        [Test]
        public void AllThreeShapesHaveAllFourAffordances()
        {
            foreach (var shape in new[] { GraspLabGeometry.ShapeSphere, GraspLabGeometry.ShapeCylinder, GraspLabGeometry.ShapeBlock })
            {
                foreach (var affordance in new[]
                {
                    GraspLabGeometry.AffordancePinch, GraspLabGeometry.AffordanceTripod,
                    GraspLabGeometry.AffordanceLateral, GraspLabGeometry.AffordancePower,
                })
                {
                    var targets = GraspLabGeometry.GetTargetsFor(shape, affordance);
                    Assert.IsTrue(targets.Count >= 1, $"{shape}/{affordance} has no target");
                }
            }
        }

        [Test]
        public void EveryTargetHasPopulatedKeyTriple()
        {
            foreach (var t in GraspLabGeometry.Targets)
            {
                Assert.IsFalse(string.IsNullOrEmpty(t.ShapeId), "empty shape_id");
                Assert.IsFalse(string.IsNullOrEmpty(t.AffordanceId), "empty affordance_id");
                Assert.IsFalse(string.IsNullOrEmpty(t.RoleId), "absent role on " + t.ShapeId);
            }
        }

        // ------------------------------------------------------------------
        // Independent analytic geometry checks
        // ------------------------------------------------------------------

        [Test]
        public void SphereTargetsLieOnSurfaceWithOutwardRadialNormals()
        {
            foreach (var t in ForShape(GraspLabGeometry.ShapeSphere))
            {
                float radius = t.PointM.magnitude;
                Assert.AreEqual(GraspLabGeometry.SphereRadiusM, radius, SurfaceToleranceM,
                    "sphere point not on surface: " + t.RoleId);
                Vector3 expected = t.PointM / radius; // radial outward
                Assert.That(Vector3.Dot(t.NormalUnit, expected), Is.GreaterThan(0.999f),
                    "sphere normal not outward: " + t.RoleId);
            }
        }

        [Test]
        public void CylinderTargetsLieOnSurfaceWithCorrectNormals()
        {
            float r = GraspLabGeometry.CylinderRadiusM;
            float halfH = GraspLabGeometry.CylinderHeightM * 0.5f;
            foreach (var t in ForShape(GraspLabGeometry.ShapeCylinder))
            {
                float radial = Mathf.Sqrt(t.PointM.x * t.PointM.x + t.PointM.z * t.PointM.z);
                float lateralResidual = Mathf.Abs(radial - r);
                float capResidual = Mathf.Abs(Mathf.Abs(t.PointM.y) - halfH);
                Assert.That(Mathf.Min(lateralResidual, capResidual), Is.LessThanOrEqualTo(SurfaceToleranceM),
                    "cylinder point off surface: " + t.RoleId);

                if (lateralResidual <= capResidual)
                {
                    Vector3 expected = new Vector3(t.PointM.x, 0f, t.PointM.z) / radial;
                    Assert.That(Vector3.Dot(t.NormalUnit, expected), Is.GreaterThan(0.999f),
                        "cylinder lateral normal not outward: " + t.RoleId);
                }
                else
                {
                    // cap: normal must point along ±Y away from the cap
                    Assert.AreEqual(1f, Mathf.Abs(t.NormalUnit.y), NormalNormTolerance,
                        "cylinder cap normal not axial: " + t.RoleId);
                    Assert.AreEqual(Mathf.Sign(t.PointM.y), Mathf.Sign(t.NormalUnit.y),
                        "cylinder cap normal flipped: " + t.RoleId);
                }
            }
        }

        [Test]
        public void BlockTargetsLieOnSurfaceWithFaceNormals()
        {
            float hx = GraspLabGeometry.BlockSizeXM * 0.5f;
            float hy = GraspLabGeometry.BlockSizeYM * 0.5f;
            float hz = GraspLabGeometry.BlockSizeZM * 0.5f;
            foreach (var t in ForShape(GraspLabGeometry.ShapeBlock))
            {
                Vector3 p = t.PointM;
                float inside = Mathf.Max(Mathf.Max(Mathf.Abs(p.x) - hx, Mathf.Abs(p.y) - hy), Mathf.Abs(p.z) - hz);
                Assert.That(inside, Is.LessThanOrEqualTo(SurfaceToleranceM),
                    "block point inside/beyond surface: " + t.RoleId);

                // distance from the box surface along the closest face
                float dist = Mathf.Min(Mathf.Abs(Mathf.Abs(p.x) - hx),
                    Mathf.Min(Mathf.Abs(Mathf.Abs(p.y) - hy), Mathf.Abs(Mathf.Abs(p.z) - hz)));
                Assert.That(dist, Is.LessThanOrEqualTo(SurfaceToleranceM),
                    "block point not on any face: " + t.RoleId);

                // face normal must be the corresponding axis with outward sign
                bool onX = Mathf.Abs(Mathf.Abs(p.x) - hx) <= SurfaceToleranceM;
                bool onY = Mathf.Abs(Mathf.Abs(p.y) - hy) <= SurfaceToleranceM;
                bool onZ = Mathf.Abs(Mathf.Abs(p.z) - hz) <= SurfaceToleranceM;
                bool axisMatch = (onX && Mathf.Approximately(Mathf.Abs(t.NormalUnit.x), 1f)
                    && Mathf.Sign(t.NormalUnit.x) == Mathf.Sign(p.x))
                    || (onY && Mathf.Approximately(Mathf.Abs(t.NormalUnit.y), 1f)
                    && Mathf.Sign(t.NormalUnit.y) == Mathf.Sign(p.y))
                    || (onZ && Mathf.Approximately(Mathf.Abs(t.NormalUnit.z), 1f)
                    && Mathf.Sign(t.NormalUnit.z) == Mathf.Sign(p.z));
                Assert.IsTrue(axisMatch, "block normal not the outward face axis: " + t.RoleId);
            }
        }

        [Test]
        public void AllNormalsAreUnitWithinTolerance()
        {
            foreach (var t in GraspLabGeometry.Targets)
            {
                Assert.That(Mathf.Abs(t.NormalUnit.magnitude - 1f), Is.LessThanOrEqualTo(NormalNormTolerance),
                    "non-unit normal on " + t.ShapeId + "/" + t.RoleId);
            }
        }

        // ------------------------------------------------------------------
        // Lookup semantics
        // ------------------------------------------------------------------

        [Test]
        public void TryGetTargetResolvesExactKeyAndRejectsAbsentRole()
        {
            Assert.IsTrue(GraspLabGeometry.TryGetTarget(
                GraspLabGeometry.ShapeSphere, GraspLabGeometry.AffordancePinch, "index_pad", out var hit));
            Assert.AreEqual(GraspLabGeometry.SphereRadiusM, hit.PointM.x, SurfaceToleranceM);

            Assert.IsFalse(GraspLabGeometry.TryGetTarget(
                GraspLabGeometry.ShapeSphere, GraspLabGeometry.AffordancePinch, "ring_pad", out _),
                "absent role must not resolve");
            Assert.IsFalse(GraspLabGeometry.TryGetTarget(
                "teapot", GraspLabGeometry.AffordancePinch, "index_pad", out _),
                "absent shape must not resolve");
        }

        // ------------------------------------------------------------------
        // Transform invariance: rotating/moving the object never changes
        // the object-local metadata, and repeated export is byte-identical.
        // ------------------------------------------------------------------

        [Test]
        public void ExportIsByteIdenticalAcrossObjectRotationAndReset()
        {
            string before = GraspLabGeometry.ExportTargetsJson();

            var root = new GameObject("GraspLab_InvariantProbe");
            try
            {
                root.transform.position = new Vector3(1.25f, -2f, 0.5f);
                root.transform.rotation = Quaternion.Euler(37f, 111f, -63f);
                root.transform.localScale = Vector3.one;

                // Recompute every target through the probe's world transform:
                // local metadata must be recovered unchanged.
                foreach (var t in GraspLabGeometry.Targets)
                {
                    Vector3 world = root.transform.TransformPoint(t.PointM);
                    Vector3 local = root.transform.InverseTransformPoint(world);
                    Assert.AreEqual(t.PointM.x, local.x, 1e-6f, "point drifted: " + t.RoleId);
                    Assert.AreEqual(t.PointM.y, local.y, 1e-6f, "point drifted: " + t.RoleId);
                    Assert.AreEqual(t.PointM.z, local.z, 1e-6f, "point drifted: " + t.RoleId);

                    Quaternion rot = root.transform.rotation;
                    Vector3 worldNormal = rot * t.NormalUnit;
                    Vector3 localNormal = Quaternion.Inverse(rot) * worldNormal;
                    Assert.That((localNormal - t.NormalUnit).magnitude, Is.LessThanOrEqualTo(1e-5f),
                        "normal drifted: " + t.RoleId);
                }

                string after = GraspLabGeometry.ExportTargetsJson();
                Assert.AreEqual(before, after, "export must be byte-identical under transform");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RepeatedExportsAreDeterministic()
        {
            Assert.AreEqual(GraspLabGeometry.ExportTargetsJson(), GraspLabGeometry.ExportTargetsJson());
        }

        [Test]
        public void ExportJsonCarriesSchemaAndCount()
        {
            string json = GraspLabGeometry.ExportTargetsJson();
            StringAssert.Contains("\"schema\": \"grasp-lab-targets/v1\"", json);
            StringAssert.Contains("\"target_count\": " + GraspLabGeometry.Targets.Count, json);
            StringAssert.Contains("point_m", json);
            StringAssert.Contains("normal_unit", json);
        }

        [Test]
        public void ExportWritesFileOnDisk()
        {
            string path = Path.Combine(Application.temporaryCachePath, "grasp-lab-targets-test.json");
            try
            {
                GraspLabGeometry.ExportTargets(path);
                string onDisk = File.ReadAllText(path);
                Assert.AreEqual(GraspLabGeometry.ExportTargetsJson(), onDisk,
                    "on-disk export must match in-memory export byte for byte");
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        // ------------------------------------------------------------------
        // Validation edge cases (spec: duplicates, absent role, off-surface,
        // zero/incorrect normal, unknown shape)
        // ------------------------------------------------------------------

        [Test]
        public void ValidateRejectsDuplicateKeys()
        {
            var targets = new List<GraspLabGeometry.ContactTarget> { T1(), T1() };
            CollectionAssert.Contains(GraspLabGeometry.Validate(targets), "DUPLICATE_ID:sphere/pinch/x");
        }

        [Test]
        public void ValidateRejectsAbsentRole()
        {
            var t = T1();
            t.RoleId = "";
            var errors = GraspLabGeometry.Validate(new List<GraspLabGeometry.ContactTarget> { t });
            StringAssert.Contains("ABSENT_ROLE", string.Join(";", errors.ToArray()));
        }

        [Test]
        public void ValidateRejectsOffSurfacePoint()
        {
            var t = T1();
            t.PointM += new Vector3(0f, 0.01f, 0f); // 10 mm off the sphere surface
            var errors = GraspLabGeometry.Validate(new List<GraspLabGeometry.ContactTarget> { t });
            StringAssert.Contains("OFF_SURFACE", string.Join(";", errors.ToArray()));
        }

        [Test]
        public void ValidateRejectsZeroAndInwardNormals()
        {
            var zero = T1();
            zero.NormalUnit = Vector3.zero;
            var inward = T1();
            inward.RoleId = "y";
            inward.NormalUnit = -inward.NormalUnit;

            var errors = GraspLabGeometry.Validate(new List<GraspLabGeometry.ContactTarget> { zero, inward });
            string joined = string.Join(";", errors.ToArray());
            StringAssert.Contains("NORMAL_NOT_UNIT", joined);
            StringAssert.Contains("NORMAL_NOT_OUTWARD", joined);
        }

        [Test]
        public void ValidateRejectsNonFiniteInput()
        {
            var t = T1();
            t.PointM = new Vector3(float.NaN, 0f, 0f);
            var errors = GraspLabGeometry.Validate(new List<GraspLabGeometry.ContactTarget> { t });
            StringAssert.Contains("NON_FINITE", string.Join(";", errors.ToArray()));
        }

        [Test]
        public void ValidateRejectsUnknownShape()
        {
            var t = T1();
            t.ShapeId = "teapot";
            var errors = GraspLabGeometry.Validate(new List<GraspLabGeometry.ContactTarget> { t });
            StringAssert.Contains("UNKNOWN_SHAPE", string.Join(";", errors.ToArray()));
        }

        // ------------------------------------------------------------------
        // ASTRA-DEV-GLM-H09-151-V1 (adopted subset): object<->world conversion
        // pure functions — roundtrip, rigid-transform invariance, and the
        // non-uniform-scale case where TransformDirection would be wrong.
        // ------------------------------------------------------------------

        [Test]
        public void PointAndNormalRoundtripThroughWorldTransform()
        {
            var root = new GameObject("GraspLab_ConversionProbe");
            try
            {
                root.transform.position = new Vector3(1.5f, -0.25f, 3f);
                root.transform.rotation = Quaternion.Euler(37f, 111f, -63f);
                root.transform.localScale = Vector3.one; // unit scale per fixture contract

                foreach (var t in GraspLabGeometry.Targets)
                {
                    Vector3 worldPoint = GraspLabGeometry.PointToWorld(root.transform, t.PointM);
                    Vector3 localPoint = GraspLabGeometry.PointToLocal(root.transform, worldPoint);
                    Assert.That((localPoint - t.PointM).magnitude, Is.LessThanOrEqualTo(1e-5f),
                        "point roundtrip failed: " + t.RoleId);

                    Vector3 worldNormal = GraspLabGeometry.NormalToWorld(root.transform, t.NormalUnit);
                    Vector3 localNormal = GraspLabGeometry.NormalToLocal(root.transform, worldNormal);
                    Assert.That((localNormal - t.NormalUnit).magnitude, Is.LessThanOrEqualTo(1e-4f),
                        "normal roundtrip failed: " + t.RoleId);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void WorldNormalsStayOutwardUnderNonUniformScale()
        {
            var root = new GameObject("GraspLab_NonUniformProbe");
            try
            {
                root.transform.rotation = Quaternion.Euler(20f, 40f, 60f);
                root.transform.localScale = new Vector3(2f, 1f, 3f);

                int naivePathDiffersCount = 0;
                // The naive TransformDirection path is WRONG under non-uniform
                // scale; require at least one real divergence so the test
                // cannot silently pass with a dewatertighted guard. Axis-
                // aligned normals stay parallel under diagonal scale (both
                // paths normalize to the same direction), so scan ALL targets
                // — the √½ and 120° off-axis ones are where they diverge.
                foreach (var t in GraspLabGeometry.Targets)
                {
                    // inverse-transpose must undo itself: recovered local
                    // normal matches the authored one for every target.
                    Vector3 worldNormal = GraspLabGeometry.NormalToWorld(root.transform, t.NormalUnit);
                    Vector3 localNormal = GraspLabGeometry.NormalToLocal(root.transform, worldNormal);
                    Assert.That((localNormal - t.NormalUnit).magnitude, Is.LessThanOrEqualTo(1e-4f),
                        "inverse-transpose roundtrip failed under non-uniform scale: " + t.RoleId);

                    Vector3 naive = root.transform.TransformDirection(t.NormalUnit).normalized;
                    if ((naive - worldNormal).magnitude > 1e-3f)
                    {
                        naivePathDiffersCount++;
                    }
                }
                Assert.That(naivePathDiffersCount, Is.GreaterThanOrEqualTo(1),
                    "the naive TransformDirection normal path must diverge from inverse-transpose on at least one target");

                // Explicit provable off-axis case (Codex review 2026-12-01-1512):
                // sphere power index_pad has n = (√½, 0, √½). With R and
                // S = diag(2,1,3), the correct world normal is
                // normalize(R · S⁻¹ · n) — computed here independently — and it
                // MUST diverge from the naive normalize(R · S · n) path. If the
                // implementation is mutated to the naive path, both assertions fail.
                Assert.IsTrue(GraspLabGeometry.TryGetTarget(
                    GraspLabGeometry.ShapeSphere, GraspLabGeometry.AffordancePower, "index_pad", out var offAxis));
                Vector3 n = offAxis.NormalUnit;
                Vector3 scaledInverse = new Vector3(n.x / 2f, n.y / 1f, n.z / 3f); // S⁻¹·n
                Vector3 expectedWorld = root.transform.rotation * scaledInverse;   // R·S⁻¹·n
                expectedWorld = expectedWorld.normalized;

                Vector3 properWorld = GraspLabGeometry.NormalToWorld(root.transform, n);
                Assert.That((properWorld - expectedWorld).magnitude, Is.LessThanOrEqualTo(1e-5f),
                    "NormalToWorld must equal the analytic inverse-transpose result normalize(R·S⁻¹·n)");

                Vector3 naiveWorld = root.transform.TransformDirection(n).normalized;
                Assert.That((naiveWorld - expectedWorld).magnitude, Is.GreaterThan(1e-3f),
                    "the off-axis case must provably diverge from the naive TransformDirection path");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void WorldPointsFollowRigidTransform()
        {
            var root = new GameObject("GraspLab_RigidProbe");
            try
            {
                root.transform.position = new Vector3(-2f, 1f, 0.5f);
                root.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
                root.transform.localScale = Vector3.one;

                var t = GraspLabGeometry.TryGetTarget(
                    GraspLabGeometry.ShapeSphere, GraspLabGeometry.AffordancePinch, "index_pad", out var target);
                Assert.IsTrue(t);

                Vector3 world = GraspLabGeometry.PointToWorld(root.transform, target.PointM);
                float expectedDistance = target.PointM.magnitude; // rigid: preserved
                Assert.AreEqual(expectedDistance,
                    (world - root.transform.position).magnitude, SurfaceToleranceM,
                    "rigid transform must preserve distance from origin");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static GraspLabGeometry.ContactTarget T1()
        {
            return new GraspLabGeometry.ContactTarget
            {
                ShapeId = GraspLabGeometry.ShapeSphere,
                AffordanceId = GraspLabGeometry.AffordancePinch,
                RoleId = "x",
                PointM = new Vector3(GraspLabGeometry.SphereRadiusM, 0f, 0f),
                NormalUnit = Vector3.right,
            };
        }
    }
}
