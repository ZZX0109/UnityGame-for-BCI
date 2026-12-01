using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H09-151: reusable object-local contact targets for the Grasp Lab.
    ///
    /// One target record carries shape_id, affordance_id, role_id, point_m[3]
    /// and normal_unit[3] in OBJECT-LOCAL coordinates (meters / unit vector).
    /// Targets are authored fixtures for later pinch/tripod/lateral/power
    /// solvers — NOT a grasp classification, a measured hand contact or force.
    ///
    /// The table is deterministic: exports are byte-identical for identical
    /// local data, so transforming or resetting a prop never changes them.
    /// </summary>
    public static class GraspLabGeometry
    {
        public const string Schema = "grasp-lab-targets/v1";

        public const string ShapeSphere = "sphere";
        public const string ShapeCylinder = "cylinder";
        public const string ShapeBlock = "block";

        public const string AffordancePinch = "pinch";
        public const string AffordanceTripod = "tripod";
        public const string AffordanceLateral = "lateral";
        public const string AffordancePower = "power";

        // Metric fixture dimensions (meters), frozen by the task spec.
        public const float SphereRadiusM = 0.03f;
        public const float CylinderRadiusM = 0.02f;
        public const float CylinderHeightM = 0.08f;
        public const float BlockSizeXM = 0.04f;
        public const float BlockSizeYM = 0.02f;
        public const float BlockSizeZM = 0.06f;

        /// <summary>Point-to-intended-surface tolerance (0.5 mm, spec metric).</summary>
        public const float SurfaceToleranceM = 0.0005f;

        /// <summary>Max allowed |‖n‖ − 1| for an outward normal (spec metric).</summary>
        public const float NormalNormTolerance = 0.0001f;

        /// <summary>A single object-local contact target. Pure data, no scene back-reference.</summary>
        public struct ContactTarget
        {
            public string ShapeId;
            public string AffordanceId;
            public string RoleId;
            public Vector3 PointM;
            public Vector3 NormalUnit;
        }

        private static ContactTarget[] _targets;

        /// <summary>All authored targets, in stable (shape, affordance, authored) order.</summary>
        public static IReadOnlyList<ContactTarget> Targets
        {
            get
            {
                if (_targets == null)
                {
                    var built = BuildAuthoredTargets();
                    var errors = Validate(built);
                    if (errors.Count > 0)
                    {
                        // The authored table is a code invariant; a violation is a
                        // programming error, not a runtime condition.
                        throw new InvalidOperationException(
                            "GraspLabGeometry authored table is invalid: " + string.Join("; ", errors));
                    }
                    _targets = built.ToArray();
                }
                return _targets;
            }
        }

        /// <summary>Exact lookup by the (shape, affordance, role) key triple.</summary>
        public static bool TryGetTarget(string shapeId, string affordanceId, string roleId, out ContactTarget target)
        {
            foreach (var candidate in Targets)
            {
                if (string.Equals(candidate.ShapeId, shapeId, StringComparison.Ordinal)
                    && string.Equals(candidate.AffordanceId, affordanceId, StringComparison.Ordinal)
                    && string.Equals(candidate.RoleId, roleId, StringComparison.Ordinal))
                {
                    target = candidate;
                    return true;
                }
            }
            target = default;
            return false;
        }

        /// <summary>All targets of one (shape, affordance) pair, e.g. for a grasp solver.</summary>
        public static IReadOnlyList<ContactTarget> GetTargetsFor(string shapeId, string affordanceId)
        {
            var result = new List<ContactTarget>();
            foreach (var candidate in Targets)
            {
                if (string.Equals(candidate.ShapeId, shapeId, StringComparison.Ordinal)
                    && string.Equals(candidate.AffordanceId, affordanceId, StringComparison.Ordinal))
                {
                    result.Add(candidate);
                }
            }
            return result;
        }

        /// <summary>
        /// Validates an arbitrary target table: key uniqueness, finite values,
        /// on-surface points and outward unit normals per declared shape.
        /// Returns a list of typed error strings; empty means valid.
        /// </summary>
        public static List<string> Validate(IReadOnlyList<ContactTarget> targets)
        {
            var errors = new List<string>();
            var seenKeys = new HashSet<string>();
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                string key = t.ShapeId + "/" + t.AffordanceId + "/" + t.RoleId;
                if (!seenKeys.Add(key))
                {
                    errors.Add("DUPLICATE_ID:" + key);
                }
                if (string.IsNullOrEmpty(t.ShapeId) || string.IsNullOrEmpty(t.AffordanceId)
                    || string.IsNullOrEmpty(t.RoleId))
                {
                    errors.Add("ABSENT_ROLE:" + key + " (index " + i + ")");
                }
                if (!IsFinite(t.PointM) || !IsFinite(t.NormalUnit))
                {
                    errors.Add("NON_FINITE:" + key);
                    continue;
                }
                if (Mathf.Abs(t.NormalUnit.magnitude - 1f) > NormalNormTolerance)
                {
                    errors.Add("NORMAL_NOT_UNIT:" + key + " |n|=" + t.NormalUnit.magnitude
                        .ToString("R", CultureInfo.InvariantCulture));
                }
                float pointResidualM;
                Vector3 expectedNormal;
                if (!SurfaceResidualAndNormal(t.ShapeId, t.PointM, out pointResidualM, out expectedNormal))
                {
                    errors.Add("UNKNOWN_SHAPE:" + key);
                    continue;
                }
                if (pointResidualM > SurfaceToleranceM)
                {
                    errors.Add("OFF_SURFACE:" + key + " residual_m=" + pointResidualM
                        .ToString("R", CultureInfo.InvariantCulture));
                }
                if (Vector3.Dot(t.NormalUnit, expectedNormal) < 0.999f)
                {
                    errors.Add("NORMAL_NOT_OUTWARD:" + key);
                }
            }
            return errors;
        }

        /// <summary>Serializes the full table to a deterministic versioned JSON string.</summary>
        public static string ExportTargetsJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"schema\": \"").Append(Schema).Append("\",\n");
            sb.Append("  \"coordinate_frame\": \"object-local\",\n");
            sb.Append("  \"units\": {\"length\": \"m\", \"normal\": \"unit\", \"note\": \"never silently converted\"},\n");
            sb.Append("  \"provenance\": \"authored fixture, synthetic\",\n");
            sb.Append("  \"shape_dimensions_m\": {");
            sb.Append("\"sphere\": {\"radius\": ").Append(F(SphereRadiusM)).Append("}");
            sb.Append(", \"cylinder\": {\"radius\": ").Append(F(CylinderRadiusM))
                .Append(", \"height\": ").Append(F(CylinderHeightM)).Append("}");
            sb.Append(", \"block\": {\"size_xyz\": [").Append(F(BlockSizeXM)).Append(", ")
                .Append(F(BlockSizeYM)).Append(", ").Append(F(BlockSizeZM)).Append("]}},\n");
            sb.Append("  \"affordances\": [\"").Append(AffordanceLateral).Append("\", \"")
                .Append(AffordancePinch).Append("\", \"")
                .Append(AffordancePower).Append("\", \"")
                .Append(AffordanceTripod).Append("\"],\n");
            var all = Targets;
            sb.Append("  \"target_count\": ").Append(all.Count).Append(",\n");
            sb.Append("  \"targets\": [\n");
            for (int i = 0; i < all.Count; i++)
            {
                var t = all[i];
                sb.Append("    {\"shape_id\": \"").Append(t.ShapeId)
                    .Append("\", \"affordance_id\": \"").Append(t.AffordanceId)
                    .Append("\", \"role_id\": \"").Append(t.RoleId)
                    .Append("\", \"point_m\": [").Append(F(t.PointM.x)).Append(", ").Append(F(t.PointM.y))
                    .Append(", ").Append(F(t.PointM.z))
                    .Append("], \"normal_unit\": [").Append(F(t.NormalUnit.x)).Append(", ")
                    .Append(F(t.NormalUnit.y)).Append(", ").Append(F(t.NormalUnit.z)).Append("]}");
                sb.Append(i + 1 < all.Count ? ",\n" : "\n");
            }
            sb.Append("  ]\n}\n");
            return sb.ToString();
        }

        /// <summary>Writes the export to a file; returns the written path.</summary>
        public static string ExportTargets(string path)
        {
            string json = ExportTargetsJson();
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            File.WriteAllText(path, json, new UTF8Encoding(false));
            return path;
        }

        // ------------------------------------------------------------------
        // ASTRA-DEV-GLM-H09-151-V1 (adopted subset): object-local <-> world
        // conversion pure functions. Normals MUST use the inverse-transpose
        // (correct under non-uniform scale); points use the matrix directly.
        // These stay authored-fixture helpers — contact events remain owned by
        // the existing contact state machine, Elena surface descriptors are
        // deferred to H09-022.
        // ------------------------------------------------------------------

        /// <summary>Object-local point → world point.</summary>
        public static Vector3 PointToWorld(Transform obj, Vector3 pointLocalM)
        {
            return obj.localToWorldMatrix.MultiplyPoint3x4(pointLocalM);
        }

        /// <summary>
        /// Object-local normal → world normal via inverse-transpose, then
        /// normalize. Correct under non-uniform scale where
        /// TransformDirection is not.
        /// </summary>
        public static Vector3 NormalToWorld(Transform obj, Vector3 normalLocalUnit)
        {
            return obj.localToWorldMatrix.inverse.transpose.MultiplyVector(normalLocalUnit).normalized;
        }

        /// <summary>World point → object-local point.</summary>
        public static Vector3 PointToLocal(Transform obj, Vector3 pointWorldM)
        {
            return obj.worldToLocalMatrix.MultiplyPoint3x4(pointWorldM);
        }

        /// <summary>World normal → object-local normal via transpose of local-to-world.</summary>
        public static Vector3 NormalToLocal(Transform obj, Vector3 normalWorldUnit)
        {
            return obj.localToWorldMatrix.transpose.MultiplyVector(normalWorldUnit).normalized;
        }

        private static string F(float v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }

        /// <summary>
        /// Analytic distance residual of a point to the intended surface of a
        /// fixture shape, plus the expected outward normal there.
        /// Returns false for unknown shapes.
        /// </summary>
        public static bool SurfaceResidualAndNormal(string shapeId, Vector3 p,
            out float residualM, out Vector3 expectedNormal)
        {
            switch (shapeId)
            {
                case ShapeSphere:
                {
                    float radius = new Vector3(p.x, p.y, p.z).magnitude;
                    residualM = Mathf.Abs(radius - SphereRadiusM);
                    expectedNormal = radius > 1e-9f ? p / radius : Vector3.zero;
                    return true;
                }
                case ShapeCylinder:
                {
                    float radial = Mathf.Sqrt(p.x * p.x + p.z * p.z);
                    float halfH = CylinderHeightM * 0.5f;
                    float lateralResidual = Mathf.Abs(radial - CylinderRadiusM);
                    float capResidual = Mathf.Abs(Mathf.Abs(p.y) - halfH);
                    if (lateralResidual <= capResidual)
                    {
                        residualM = lateralResidual;
                        expectedNormal = radial > 1e-9f
                            ? new Vector3(p.x / radial, 0f, p.z / radial)
                            : Vector3.zero;
                    }
                    else
                    {
                        residualM = capResidual;
                        expectedNormal = p.y >= 0f ? Vector3.up : Vector3.down;
                    }
                    return true;
                }
                case ShapeBlock:
                {
                    float hx = BlockSizeXM * 0.5f, hy = BlockSizeYM * 0.5f, hz = BlockSizeZM * 0.5f;
                    float dx = Mathf.Abs(Mathf.Abs(p.x) - hx);
                    float dy = Mathf.Abs(Mathf.Abs(p.y) - hy);
                    float dz = Mathf.Abs(Mathf.Abs(p.z) - hz);
                    float inside = Mathf.Max(
                        Mathf.Max(Mathf.Abs(p.x) - hx, Mathf.Abs(p.y) - hy), Mathf.Abs(p.z) - hz);
                    residualM = Mathf.Max(inside, Mathf.Min(dx, Mathf.Min(dy, dz)));
                    if (dx <= dy && dx <= dz)
                    {
                        expectedNormal = p.x >= 0f ? Vector3.right : Vector3.left;
                    }
                    else if (dy <= dz)
                    {
                        expectedNormal = p.y >= 0f ? Vector3.up : Vector3.down;
                    }
                    else
                    {
                        expectedNormal = p.z >= 0f ? Vector3.forward : Vector3.back;
                    }
                    return true;
                }
                default:
                    residualM = float.MaxValue;
                    expectedNormal = Vector3.zero;
                    return false;
            }
        }

        private static List<ContactTarget> BuildAuthoredTargets()
        {
            // Sphere poles / equator, cylinder axis on local Y, block faces.
            float s = SphereRadiusM;
            float cr = CylinderRadiusM;
            float bhx = BlockSizeXM * 0.5f, bhy = BlockSizeYM * 0.5f, bhz = BlockSizeZM * 0.5f;
            float sqrtHalf = Mathf.Sqrt(0.5f);          // 0.70710678…
            float triSin = Mathf.Sin(Mathf.PI / 3f);    // 0.86602540…
            float triCos = Mathf.Cos(Mathf.PI / 3f);    // 0.5

            var list = new List<ContactTarget>
            {
                // ---- block / lateral ----
                T(ShapeBlock, AffordanceLateral, "index_pad", new Vector3(bhx, 0f, 0f), Vector3.right),
                T(ShapeBlock, AffordanceLateral, "thumb_pad", new Vector3(0f, bhy, 0f), Vector3.up),
                // ---- block / pinch ----
                T(ShapeBlock, AffordancePinch, "index_pad", new Vector3(bhx, 0f, 0f), Vector3.right),
                T(ShapeBlock, AffordancePinch, "thumb_pad", new Vector3(-bhx, 0f, 0f), Vector3.left),
                // ---- block / power ----
                T(ShapeBlock, AffordancePower, "palm", new Vector3(0f, -bhy, 0f), Vector3.down),
                T(ShapeBlock, AffordancePower, "index_pad", new Vector3(0f, bhy, 0.02f), Vector3.up),
                T(ShapeBlock, AffordancePower, "middle_pad", new Vector3(0f, bhy, 0f), Vector3.up),
                T(ShapeBlock, AffordancePower, "thumb_pad", new Vector3(bhx, 0f, 0f), Vector3.right),
                // ---- block / tripod ----
                T(ShapeBlock, AffordanceTripod, "thumb_pad", new Vector3(-bhx, 0f, 0f), Vector3.left),
                T(ShapeBlock, AffordanceTripod, "index_pad", new Vector3(bhx, 0f, 0.015f), Vector3.right),
                T(ShapeBlock, AffordanceTripod, "middle_pad", new Vector3(bhx, 0f, -0.015f), Vector3.right),

                // ---- cylinder / lateral (thumb presses the top cap) ----
                T(ShapeCylinder, AffordanceLateral, "index_pad", new Vector3(cr, 0.03f, 0f), Vector3.right),
                T(ShapeCylinder, AffordanceLateral, "thumb_pad", new Vector3(0f, CylinderHeightM * 0.5f, 0f), Vector3.up),
                // ---- cylinder / pinch (opposed pads on the curved surface) ----
                T(ShapeCylinder, AffordancePinch, "index_pad", new Vector3(cr, 0f, 0f), Vector3.right),
                T(ShapeCylinder, AffordancePinch, "thumb_pad", new Vector3(-cr, 0f, 0f), Vector3.left),
                // ---- cylinder / power (wrap + palm on the side) ----
                T(ShapeCylinder, AffordancePower, "thumb_pad", new Vector3(-cr, 0f, 0f), Vector3.left),
                T(ShapeCylinder, AffordancePower, "index_pad", new Vector3(cr, 0f, 0f), Vector3.right),
                T(ShapeCylinder, AffordancePower, "middle_pad",
                    new Vector3(cr * sqrtHalf, 0f, cr * sqrtHalf), new Vector3(sqrtHalf, 0f, sqrtHalf)),
                T(ShapeCylinder, AffordancePower, "palm", new Vector3(0f, 0f, -cr), Vector3.back),
                // ---- cylinder / tripod (120° apart around the axis) ----
                T(ShapeCylinder, AffordanceTripod, "thumb_pad", new Vector3(-cr, 0f, 0f), Vector3.left),
                T(ShapeCylinder, AffordanceTripod, "index_pad",
                    new Vector3(cr * triSin, 0f, cr * triCos), new Vector3(triSin, 0f, triCos)),
                T(ShapeCylinder, AffordanceTripod, "middle_pad",
                    new Vector3(cr * triSin, 0f, -cr * triCos), new Vector3(triSin, 0f, -triCos)),

                // ---- sphere / lateral (index on the side, thumb on top) ----
                T(ShapeSphere, AffordanceLateral, "index_pad", new Vector3(s, 0f, 0f), Vector3.right),
                T(ShapeSphere, AffordanceLateral, "thumb_pad", new Vector3(0f, s, 0f), Vector3.up),
                // ---- sphere / pinch (opposed poles) ----
                T(ShapeSphere, AffordancePinch, "index_pad", new Vector3(s, 0f, 0f), Vector3.right),
                T(ShapeSphere, AffordancePinch, "thumb_pad", new Vector3(-s, 0f, 0f), Vector3.left),
                // ---- sphere / power (finger ring at ±45°/±135° + opposition thumb) ----
                T(ShapeSphere, AffordancePower, "index_pad",
                    new Vector3(s * sqrtHalf, 0f, s * sqrtHalf), new Vector3(sqrtHalf, 0f, sqrtHalf)),
                T(ShapeSphere, AffordancePower, "middle_pad",
                    new Vector3(-s * sqrtHalf, 0f, s * sqrtHalf), new Vector3(-sqrtHalf, 0f, sqrtHalf)),
                T(ShapeSphere, AffordancePower, "ring_pad",
                    new Vector3(-s * sqrtHalf, 0f, -s * sqrtHalf), new Vector3(-sqrtHalf, 0f, -sqrtHalf)),
                T(ShapeSphere, AffordancePower, "little_pad",
                    new Vector3(s * sqrtHalf, 0f, -s * sqrtHalf), new Vector3(sqrtHalf, 0f, -sqrtHalf)),
                T(ShapeSphere, AffordancePower, "thumb_pad", new Vector3(-s, 0f, 0f), Vector3.left),
                // ---- sphere / tripod (120° apart on the equator) ----
                T(ShapeSphere, AffordanceTripod, "thumb_pad", new Vector3(-s, 0f, 0f), Vector3.left),
                T(ShapeSphere, AffordanceTripod, "index_pad",
                    new Vector3(s * triCos, 0f, s * triSin), new Vector3(triCos, 0f, triSin)),
                T(ShapeSphere, AffordanceTripod, "middle_pad",
                    new Vector3(s * triCos, 0f, -s * triSin), new Vector3(triCos, 0f, -triSin)),
            };
            return list;
        }

        private static ContactTarget T(string shapeId, string affordanceId, string roleId,
            Vector3 pointM, Vector3 normalUnit)
        {
            return new ContactTarget
            {
                ShapeId = shapeId,
                AffordanceId = affordanceId,
                RoleId = roleId,
                PointM = pointM,
                NormalUnit = normalUnit.normalized,
            };
        }
    }

    /// <summary>
    /// Resettable fixture component for the Grasp Lab scene: remembers the
    /// authored local poses of the registered props and restores them on
    /// ResetFixture(). Purely diagnostic — not part of the production runtime.
    /// </summary>
    public sealed class GraspLabFixture : MonoBehaviour
    {
        [Serializable]
        public sealed class PropEntry
        {
            public Transform prop;
            public Vector3 initialLocalPosition;
            public Quaternion initialLocalRotation;
            public Vector3 initialLocalScale;
        }

        public GraspLabShape shapeKind = GraspLabShape.Block;
        public List<PropEntry> props = new List<PropEntry>();

        public enum GraspLabShape { Sphere, Cylinder, Block }

        /// <summary>Restores every registered prop to its authored local pose.</summary>
        public void ResetFixture()
        {
            foreach (var entry in props)
            {
                if (entry == null || entry.prop == null)
                {
                    continue;
                }
                entry.prop.localPosition = entry.initialLocalPosition;
                entry.prop.localRotation = entry.initialLocalRotation;
                entry.prop.localScale = entry.initialLocalScale;
            }
        }
    }
}
