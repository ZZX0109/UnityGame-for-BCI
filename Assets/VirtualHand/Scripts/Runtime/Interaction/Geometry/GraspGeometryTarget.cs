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
        // Two optional raised grips share the rigid body's local axes.
        // Keep the exposed hull in the same frame as the visible child boxes.
        [HideInInspector] public Vector3 gripSizeM;
        [HideInInspector] public float gripSpacingM;
        public Vector3 boxSizeM = new Vector3(0.04f, 0.02f, 0.06f);
        [Min(0.0001f)] public float cylinderRadiusM = 0.02f;
        [Min(0.0001f)] public float cylinderHeightM = 0.08f;
        [Tooltip("Metres. Zero is solid. A positive thickness leaves a cavity open at local +Y.")]
        public float wallM;
        internal float FingerStopOffsetM;
        internal float? PlacementGapM;
        // Ordered (height, radius) cross-section shared with the solid physics hull.
        internal Vector2[] SolidProfile { get; set; }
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

            return new ProjectionFrame(transform).Project(this, sampleWorldM, ref result);
        }

        // A single synchronous skin query can visit thousands of vertices.
        // Validate once and retain the same transforms for this query only.
        internal readonly struct ProjectionFrame
        {
            readonly Matrix4x4 worldToLocal, localToWorld, normalMatrix;

            internal ProjectionFrame(Transform source)
            {
                worldToLocal = source.worldToLocalMatrix;
                localToWorld = source.localToWorldMatrix;
                normalMatrix = localToWorld.inverse.transpose;
            }

            internal bool Project(GraspGeometryTarget target, Vector3 sampleWorldM, ref Projection result)
            {
                Vector3 local = worldToLocal.MultiplyPoint3x4(sampleWorldM);
                if (!target.TryProjectLocal(local, out Vector3 closest, out Vector3 normal,
                    out float signedDistance))
                    return Invalid("unsupported_shape", ref result);

                if (!IsFinite(closest) || !IsFinite(normal) || !IsFinite(signedDistance) ||
                    normal.sqrMagnitude < Epsilon)
                    return Invalid("non_finite_projection", ref result);

                result.ObjectLocalPositionM = closest;
                result.ObjectLocalNormal = normal.normalized;
                result.SurfaceWorldM = localToWorld.MultiplyPoint3x4(closest);
                result.SurfaceNormalWorld = normalMatrix
                    .MultiplyVector(result.ObjectLocalNormal).normalized;
                result.SignedDistanceM = signedDistance;
                result.GeometryValid = IsFinite(result.SurfaceWorldM) && IsFinite(result.SurfaceNormalWorld) &&
                                       result.SurfaceNormalWorld.sqrMagnitude > Epsilon;
                if (!result.GeometryValid)
                    result.InvalidReason = "non_finite_world_projection";
                return result.GeometryValid;
            }
        }

        internal readonly struct ProjectionBatch
        {
            readonly GraspGeometryTarget target;
            readonly ProjectionFrame frame;
            readonly string failure;

            internal ProjectionBatch(GraspGeometryTarget target)
            {
                this.target = target;
                frame = target.TryValidate(out failure) ? new ProjectionFrame(target.transform) : default;
            }

            internal bool TryProject(Vector3 point, out Projection result)
            {
                result = new Projection { SampleWorldM = point, InvalidReason = string.Empty };
                if (!IsFinite(point)) return Invalid("non_finite_sample", ref result);
                if (!string.IsNullOrEmpty(failure)) return Invalid(failure, ref result);
                return frame.Project(target, point, ref result);
            }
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
                    if(gripSpacingM>0)
                    {
                        var offset=new Vector3(Mathf.Sign(local.x)*gripSpacingM*.5f,
                            (boxSizeM.y+gripSizeM.y)*.5f,0);
                        var p=local-offset;
                        // Ignore the buried seam when inside the grip footprint.
                        if(Mathf.Abs(p.x)<gripSizeM.x*.5f && Mathf.Abs(p.z)<gripSizeM.z*.5f &&
                            local.y>=0)
                        {
                            var half=gripSizeM*.5f;
                            half.y+=boxSizeM.y*.5f;
                            offset.y-=boxSizeM.y*.5f;
                            ProjectBox(local-offset,half,out closest,out normal,out signedDistance);
                            closest+=offset;
                        }
                        else
                        {
                            ProjectBox(p,gripSizeM*.5f,out var g,out var n,out var sd);
                            if(sd<signedDistance) { closest=g+offset; normal=n; signedDistance=sd; }
                        }
                    }
                    break;
                case SurfaceShape.Cylinder:
                    if (SolidProfile!=null)
                        ProjectProfile(local,out closest,out normal,out signedDistance);
                    else if (wallM > 0)
                        ProjectVessel(local, out closest, out normal, out signedDistance);
                    else ProjectCylinder(local, cylinderRadiusM, cylinderHeightM * 0.5f,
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
                           IsPositiveFinite(boxSizeM.z) && (gripSpacingM==0 ||
                            (IsPositiveFinite(gripSpacingM) && IsPositiveFinite(gripSizeM.x) &&
                             IsPositiveFinite(gripSizeM.y) && IsPositiveFinite(gripSizeM.z) &&
                             gripSpacingM>=gripSizeM.x && gripSpacingM+gripSizeM.x<=boxSizeM.x+.000001f &&
                             gripSizeM.z<=boxSizeM.z));
                case SurfaceShape.Cylinder:
                    return IsPositiveFinite(cylinderRadiusM) && IsPositiveFinite(cylinderHeightM) &&
                        IsFinite(wallM) && wallM >= 0 && wallM < Mathf.Min(cylinderHeightM, cylinderRadiusM);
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

        // Closest segment in a radial half-section, revolved about local Y.
        // Outside the enclosing disk or height interval the true unsigned
        // gap cannot beat this limit, even for a hollow or open container.
        internal bool OutsideCylinderRange(Vector3 p,float limit)
        {
            float slack=Mathf.Max(0f,limit)+.000001f;
            float r=cylinderRadiusM+slack;
            float top=SolidProfile==null?cylinderHeightM*.5f:SolidProfile[SolidProfile.Length-1].x;
            return p.y>top+slack || p.y< -cylinderHeightM*.5f-slack || p.x*p.x+p.z*p.z>r*r;
        }

        void ProjectProfile(Vector3 p,out Vector3 closest,out Vector3 normal,out float distance)
        {
            float radius=Mathf.Sqrt(p.x*p.x+p.z*p.z);
            Vector3 radial=radius>Epsilon?new Vector3(p.x/radius,0,p.z/radius):Vector3.right;
            var point=new Vector2(p.y,radius);
            var rows=SolidProfile;
            var a=new Vector2(rows[0].x,0);
            float best=float.PositiveInfinity;
            bool inside=false;
            Vector2 hit=default,face=default;
            for(int i=0;i<=rows.Length;i++){
                var b=i==rows.Length?new Vector2(a.x,0):rows[i];
                var delta=b-a;
                // Preserve the original projection arithmetic and ties. Only
                // segments within the current best axial range can win.
                float dy=Mathf.Max(0f,Mathf.Max(a.x-p.y,p.y-b.x)-.000001f);
                if(dy*dy<=best)
                {
                    var q=a+delta*Mathf.Clamp01(Vector2.Dot(point-a,delta)/delta.sqrMagnitude);
                    float d=(q-point).sqrMagnitude;
                    if(d<best){best=d;hit=q;face=new Vector2(-delta.y,delta.x);}
                }
                if(delta.x>0 && p.y>=a.x && p.y<=b.x)
                    inside=radius<=a.y+delta.y*((p.y-a.x)/delta.x);
                a=b;
            }
            closest=Vector3.up*hit.x+radial*hit.y;
            distance=Mathf.Sqrt(best)*(inside?-1:1);
            if(Mathf.Abs(distance)>1e-7f) normal=(p-closest)/distance;
            else
            {
                face.Normalize();
                normal=Vector3.up*face.x+radial*face.y;
            }
        }

        // The symmetry axis is not a wall. Skin samples have zero proxy radius.
        void ProjectVessel(Vector3 p, out Vector3 closest, out Vector3 normal, out float distance)
        {
            float h = cylinderHeightM * .5f, r = cylinderRadiusM, inner = r - wallM;
            float x = new Vector2(p.x, p.z).magnitude;
            Vector3 u = x > Epsilon ? new Vector3(p.x, 0, p.z) / x : Vector3.right;
            // Outside the radial envelope the nearest feature is always
            // the side or its rim. Preserve the exact rim normal tie-break.
            if (x>=r)
            {
                float y=Mathf.Clamp(p.y,-h,h);
                float dx=r-x,dy=y-p.y;
                distance=Mathf.Sqrt(dx*dx+dy*dy);
                closest=u*r+Vector3.up*y;
                normal=distance>1e-6f ? (p-closest)/distance : u;
                return;
            }
            float best = float.PositiveInfinity;
            Vector3 q = default, face = default;
            void Edge(float a, float b, Vector3 n)
            {
                float d = (a-x)*(a-x) + (b-p.y)*(b-p.y);
                if (d >= best) return;
                best = d;
                q = u*a + Vector3.up*b;
                face = n;
            }
            Edge(r, Mathf.Clamp(p.y, -h, h), u);
            Edge(inner, Mathf.Clamp(p.y, -h + wallM, h), -u);
            Edge(Mathf.Clamp(x, inner, r), h, Vector3.up);
            Edge(Mathf.Min(x, inner), -h + wallM, Vector3.up);
            Edge(Mathf.Min(x, r), -h, Vector3.down);
            bool inside = x < r && Mathf.Abs(p.y) < h && (x > inner || p.y < -h + wallM);
            distance = Mathf.Sqrt(best) * (inside ? -1f : 1f);
            closest = q;
            normal = Mathf.Abs(distance) > 1e-6f ? (p-q)/distance : face;
        }

        // Sweep the same visible vertex in target-local coordinates. This is
        // diagnostic only: a missed interval cannot establish a persistent grasp.
        public bool SweptTouch(Vector3 a, Vector3 b, float threshold)
        {
            if (!IsFinite(a) || !IsFinite(b) || !IsFinite(threshold) || !TryValidate(out _)) return false;
            float length = Vector3.Distance(a,b);
            if (length < Epsilon) return false;
            float t = 0f;
            for (int j=0; j<64 && t<=1f; j++)
            {
                if (!TryProjectLocal(Vector3.Lerp(a,b,t), out _, out _, out float gap)) return false;
                if (gap <= threshold + 1e-6f) return true;
                t += (gap - threshold) / length;
            }
            return false;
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
            for (Transform node = value; node; node = node.parent)
            {
                Vector3 local = node.localScale;
                if (!IsFinite(local) || (local-Vector3.one).sqrMagnitude > ScaleTolerance*ScaleTolerance)
                    return false;
            }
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
