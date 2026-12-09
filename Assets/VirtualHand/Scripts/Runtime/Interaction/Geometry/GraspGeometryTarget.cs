using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.Geometry
{
    /// <summary>
    /// Reusable analytic surface attached to an experiment object.
    ///
    /// This is a geometry extension, not a replacement for GLM-H09-151's
    /// authored <c>GraspLabGeometry</c> target catalog.  The catalog describes
    /// grasp affordance points; this component projects an actual Elena skin
    /// sample onto one configured surface.  It never emits contact events or
    /// changes grasp ownership.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GraspGeometryTarget : MonoBehaviour
    {
        public const string CurrentGeometryVersion = "neuralife.grasp-target/1.0.0";

        public enum SurfaceShape
        {
            Sphere = 0,
            Box = 1,
            Cylinder = 2,
            Plane = 3,
        }

        [Min(1)] public int objectId = 1;
        public string targetId = "target";
        public SurfaceShape shape = SurfaceShape.Sphere;
        [SerializeField] string geometryVersion = CurrentGeometryVersion;

        [Header("Geometry in object-local metres")]
        [Min(0.0001f)] public float sphereRadiusM = 0.03f;
        public Vector3 boxSizeM = new Vector3(0.04f, 0.02f, 0.06f);
        [Min(0.0001f)] public float cylinderRadiusM = 0.02f;
        [Min(0.0001f)] public float cylinderHeightM = 0.08f;
        public Vector2 planeSizeM = new Vector2(0.10f, 0.10f);

        [Tooltip("Optional scene collider. Geometry remains analytic and does not create contact authority.")]
        public Collider sceneCollider;

        /// <summary>The versioned analytic geometry contract used for export/replay.</summary>
        public string GeometryVersion => geometryVersion;

        /// <summary>
        /// Target transform relative to its authored scene parent. Scale is
        /// deliberately excluded because analytic dimensions are already SI metres.
        /// </summary>
        public Matrix4x4 LocalTransform =>
            Matrix4x4.TRS(transform.localPosition, transform.localRotation, Vector3.one);

        /// <summary>
        /// Canonical shape dimensions in metres: sphere=(diameter,diameter,diameter),
        /// box=size xyz, cylinder=(diameter,height,diameter), plane=(width,0,depth).
        /// </summary>
        public Vector3 DimensionsM
        {
            get
            {
                switch (shape)
                {
                    case SurfaceShape.Sphere:
                        return Vector3.one * (sphereRadiusM * 2f);
                    case SurfaceShape.Box:
                        return boxSizeM;
                    case SurfaceShape.Cylinder:
                        return new Vector3(cylinderRadiusM * 2f, cylinderHeightM,
                            cylinderRadiusM * 2f);
                    case SurfaceShape.Plane:
                        return new Vector3(planeSizeM.x, 0f, planeSizeM.y);
                    default:
                        return Vector3.zero;
                }
            }
        }

        public bool SurfaceValidity => TryValidate(out _);

        public bool TryValidate(out string reason)
        {
            if (objectId <= 0)
                return InvalidTarget("invalid_object_id", out reason);
            if (string.IsNullOrWhiteSpace(targetId))
                return InvalidTarget("missing_target_id", out reason);
            if (!string.Equals(geometryVersion, CurrentGeometryVersion,
                    StringComparison.Ordinal))
                return InvalidTarget("unsupported_geometry_version", out reason);
            if (!HasUnitPositiveScale(transform))
                return InvalidTarget("target_requires_unit_positive_scale", out reason);
            if (!HasValidDimensions())
                return InvalidTarget("invalid_shape_dimensions", out reason);
            reason = string.Empty;
            return true;
        }

        const float ScaleTolerance = 1e-5f;
        const float Epsilon = 1e-8f;

        [Serializable]
        public struct Projection
        {
            public bool GeometryValid;
            public string InvalidReason;
            public Vector3 SampleWorldM;
            public Vector3 SurfaceWorldM;
            public Vector3 SurfaceNormalWorld;
            public Vector3 ObjectLocalPositionM;
            public Vector3 ObjectLocalNormal;
            public float SignedDistanceM;
        }

        public bool TryProject(Vector3 sampleWorldM, out Projection result)
        {
            result = new Projection
            {
                SampleWorldM = sampleWorldM,
                InvalidReason = string.Empty,
            };

            if (!IsFinite(sampleWorldM))
                return Invalid("non_finite_sample", ref result);
            if (!TryValidate(out string targetReason))
                return Invalid(targetReason, ref result);

            Vector3 local = transform.worldToLocalMatrix.MultiplyPoint3x4(sampleWorldM);
            if (!TryProjectLocal(local, out Vector3 closest, out Vector3 normal,
                out float signedDistance))
                return Invalid("unsupported_shape", ref result);

            if (!IsFinite(closest) || !IsFinite(normal) || !IsFinite(signedDistance) ||
                normal.sqrMagnitude < Epsilon)
                return Invalid("non_finite_projection", ref result);

            result.ObjectLocalPositionM = closest;
            result.ObjectLocalNormal = normal.normalized;
            result.SurfaceWorldM = transform.localToWorldMatrix.MultiplyPoint3x4(closest);
            result.SurfaceNormalWorld = transform.localToWorldMatrix.inverse.transpose
                .MultiplyVector(result.ObjectLocalNormal).normalized;
            result.SignedDistanceM = signedDistance;
            result.GeometryValid = IsFinite(result.SurfaceWorldM) && IsFinite(result.SurfaceNormalWorld) &&
                                   result.SurfaceNormalWorld.sqrMagnitude > Epsilon;
            if (!result.GeometryValid)
                result.InvalidReason = "non_finite_world_projection";
            return result.GeometryValid;
        }

        internal bool TryProjectLocal(Vector3 local, out Vector3 closest,
            out Vector3 normal, out float signedDistance)
        {
            switch (shape)
            {
                case SurfaceShape.Sphere:
                    ProjectSphere(local, sphereRadiusM, out closest, out normal, out signedDistance);
                    break;
                case SurfaceShape.Box:
                    ProjectBox(local, boxSizeM * 0.5f, out closest, out normal, out signedDistance);
                    break;
                case SurfaceShape.Cylinder:
                    ProjectCylinder(local, cylinderRadiusM, cylinderHeightM * 0.5f,
                        out closest, out normal, out signedDistance);
                    break;
                case SurfaceShape.Plane:
                    ProjectPlane(local, planeSizeM * 0.5f, out closest, out normal, out signedDistance);
                    break;
                default:
                    closest = normal = default;
                    signedDistance = 0f;
                    return false;
            }

            return true;
        }

        bool HasValidDimensions()
        {
            switch (shape)
            {
                case SurfaceShape.Sphere:
                    return IsPositiveFinite(sphereRadiusM);
                case SurfaceShape.Box:
                    return IsPositiveFinite(boxSizeM.x) && IsPositiveFinite(boxSizeM.y) &&
                           IsPositiveFinite(boxSizeM.z);
                case SurfaceShape.Cylinder:
                    return IsPositiveFinite(cylinderRadiusM) && IsPositiveFinite(cylinderHeightM);
                case SurfaceShape.Plane:
                    return IsPositiveFinite(planeSizeM.x) && IsPositiveFinite(planeSizeM.y);
                default:
                    return false;
            }
        }

        static void ProjectSphere(Vector3 p, float radius, out Vector3 closest,
                                  out Vector3 normal, out float signedDistance)
        {
            float length = p.magnitude;
            normal = length > Epsilon ? p / length : Vector3.right;
            closest = normal * radius;
            signedDistance = length - radius;
        }

        static void ProjectBox(Vector3 p, Vector3 half, out Vector3 closest,
                               out Vector3 normal, out float signedDistance)
        {
            Vector3 clamped = new Vector3(
                Mathf.Clamp(p.x, -half.x, half.x),
                Mathf.Clamp(p.y, -half.y, half.y),
                Mathf.Clamp(p.z, -half.z, half.z));
            Vector3 outside = p - clamped;
            float outsideDistance = outside.magnitude;
            if (outsideDistance > 0f)
            {
                closest = clamped;
                normal = outside / outsideDistance;
                signedDistance = outsideDistance;
                return;
            }

            Vector3 gap = half - new Vector3(Mathf.Abs(p.x), Mathf.Abs(p.y), Mathf.Abs(p.z));
            if (gap.x <= gap.y && gap.x <= gap.z)
            {
                normal = p.x < 0f ? Vector3.left : Vector3.right;
                closest = new Vector3(normal.x * half.x, p.y, p.z);
                signedDistance = -gap.x;
            }
            else if (gap.y <= gap.z)
            {
                normal = p.y < 0f ? Vector3.down : Vector3.up;
                closest = new Vector3(p.x, normal.y * half.y, p.z);
                signedDistance = -gap.y;
            }
            else
            {
                normal = p.z < 0f ? Vector3.back : Vector3.forward;
                closest = new Vector3(p.x, p.y, normal.z * half.z);
                signedDistance = -gap.z;
            }
        }

        static void ProjectCylinder(Vector3 p, float radius, float halfHeight,
                                    out Vector3 closest, out Vector3 normal,
                                    out float signedDistance)
        {
            float radial = Mathf.Sqrt(p.x * p.x + p.z * p.z);
            Vector3 radialNormal = radial > Epsilon
                ? new Vector3(p.x / radial, 0f, p.z / radial)
                : Vector3.right;
            float radialDelta = radial - radius;
            float axialDelta = Mathf.Abs(p.y) - halfHeight;
            float outsideRadial = Mathf.Max(radialDelta, 0f);
            float outsideAxial = Mathf.Max(axialDelta, 0f);
            signedDistance = new Vector2(outsideRadial, outsideAxial).magnitude +
                             Mathf.Min(Mathf.Max(radialDelta, axialDelta), 0f);

            if (radialDelta > 0f && axialDelta > 0f)
            {
                closest = new Vector3(radialNormal.x * radius,
                    Mathf.Sign(p.y) * halfHeight, radialNormal.z * radius);
                Vector3 offset = p - closest;
                normal = offset / offset.magnitude;
            }
            else if (radialDelta >= axialDelta)
            {
                closest = new Vector3(radialNormal.x * radius,
                    Mathf.Clamp(p.y, -halfHeight, halfHeight), radialNormal.z * radius);
                normal = radialNormal;
            }
            else
            {
                float capSign = p.y < 0f ? -1f : 1f;
                float cappedRadius = Mathf.Min(radial, radius);
                closest = new Vector3(radialNormal.x * cappedRadius,
                    capSign * halfHeight, radialNormal.z * cappedRadius);
                normal = capSign < 0f ? Vector3.down : Vector3.up;
            }
        }

        static void ProjectPlane(Vector3 p, Vector2 half, out Vector3 closest,
                                 out Vector3 normal, out float signedDistance)
        {
            closest = new Vector3(Mathf.Clamp(p.x, -half.x, half.x), 0f,
                Mathf.Clamp(p.z, -half.y, half.y));
            Vector3 delta = p - closest;
            bool insideFootprint = Mathf.Abs(p.x) <= half.x && Mathf.Abs(p.z) <= half.y;
            if (insideFootprint)
            {
                normal = p.y < 0f ? Vector3.down : Vector3.up;
                signedDistance = p.y;
            }
            else
            {
                signedDistance = delta.magnitude;
                normal = signedDistance > 0f ? delta / signedDistance : Vector3.up;
            }
        }

        static bool Invalid(string reason, ref Projection result)
        {
            result.GeometryValid = false;
            result.InvalidReason = reason;
            result.SignedDistanceM = float.NaN;
            return false;
        }

        static bool InvalidTarget(string value, out string reason)
        {
            reason = value;
            return false;
        }

        static bool HasUnitPositiveScale(Transform value)
        {
            Vector3 scale = value.lossyScale;
            return IsFinite(scale) && Mathf.Abs(scale.x - 1f) <= ScaleTolerance &&
                   Mathf.Abs(scale.y - 1f) <= ScaleTolerance &&
                   Mathf.Abs(scale.z - 1f) <= ScaleTolerance;
        }

        static bool IsPositiveFinite(float value) => IsFinite(value) && value > 0f;
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
    }
}
