// GLM-H09-112: one logical object as a validated set of child colliders
// ("parts") with stable part IDs. The surface answers nearest-part queries
// (world point + normal via Unity Collider geometry) and emits versioned
// geometry observations shaped for the accepted GeometricGraspPolicy
// contact-candidate consumption — WITHOUT granting grasp ownership or
// touching any grasp state machine.
//
// Honesty contract:
//   - part ID and object ID are distinct fields (a part is NOT the object);
//   - observations carry a schema version and the surface's instance id;
//   - unregistered colliders are refused, never silently adopted.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.Geometry
{
    /// <summary>One versioned geometry observation for a compound part.</summary>
    [Serializable]
    public struct CompoundSurfaceObservation
    {
        public const string SchemaVersion = "compound-surface-observation/1.0.0";

        public int ObjectId;
        public int PartId;
        public Vector3 WorldPointM;
        public Vector3 WorldNormal;
        public float DistanceM;
        /// <summary>"compound-part" — the observation's kind label.</summary>
        public string Kind;
        /// <summary>SchemaVersion — carried verbatim for the consumer.</summary>
        public string Schema;
    }

    /// <summary>
    /// A validated set of child colliders exposing separately addressable
    /// contact surfaces for one compound grasp object (cup handle, key, …).
    /// </summary>
    public sealed class CompoundGraspSurface : MonoBehaviour
    {
        [Tooltip("The logical object id every part belongs to (distinct " +
                 "from the per-part ids).")]
        public int objectId;

        [Tooltip("The registered child colliders, in registration order.")]
        public List<Collider> parts = new List<Collider>();

        // r2 (review hour17): PERSISTENT part identity - a part's id is
        // assigned at registration and survives removal/reordering of
        // OTHER parts; it is never a list index.
        readonly Dictionary<Collider, int> partIds =
            new Dictionary<Collider, int>();
        int nextPartId;

        const int MinParts = 1;

        public int ObjectId => objectId;

        /// <summary>Number of currently registered parts.</summary>
        public int PartCount => parts != null ? parts.Count : 0;

        /// <summary>
        /// Registers a collider as a part. Duplicates and nulls are refused
        /// (a part id is the collider's index in the validated list).
        /// </summary>
        public bool RegisterPart(Collider collider)
        {
            if (collider == null) return false;
            if (parts.Contains(collider)) return false;
            parts.Add(collider);
            partIds[collider] = nextPartId++;
            return true;
        }

        /// <summary>Removes a part; the remaining parts keep relative
        /// order (part ids are re-stable only across a Save/Load cycle —
        /// consumers must re-query after removal).</summary>
        public bool UnregisterPart(Collider collider)
        {
            if (collider == null) return false;
            if (!parts.Remove(collider)) return false;
            partIds.Remove(collider);
            return true;
        }

        /// <summary>r2: the PERSISTENT part id for a registered collider
        /// (survives removal/reordering of other parts); -1 when absent.</summary>
        public int PartIdOf(Collider collider)
        {
            if (collider == null) return -1;
            EnsurePartIds();
            return partIds.TryGetValue(collider, out var id) ? id : -1;
        }

        /// <summary>
        /// r2: parts loaded from a SAVED SCENE bypass RegisterPart (the
        /// list is serialized). Give every unassigned part a persistent id
        /// in list order, exactly as if it had been registered in that
        /// order; assigned ids are never touched (removal safety).
        /// </summary>
        void EnsurePartIds()
        {
            if (parts == null) return;
            foreach (var part in parts)
            {
                if (part == null || partIds.ContainsKey(part)) continue;
                partIds[part] = nextPartId++;
            }
        }

        /// <summary>
        /// Validates the part set: at least one registered part and no
        /// destroyed entries. Throws on a broken set so a misconfigured
        /// surface fails its queries with a typed error instead of
        /// silently answering from geometry that no longer exists. Every
        /// query path calls this — a fresh AddComponent with zero parts
        /// is valid until registration, and broken the moment it must
        /// answer.
        /// </summary>
        public void ValidateOrThrow()
        {
            if (parts == null || parts.Count < MinParts)
                throw new InvalidOperationException(
                    "compound surface needs at least one registered part");
            foreach (var part in parts)
                if (part == null)
                    throw new InvalidOperationException(
                        "compound surface holds a destroyed part collider");
        }

        /// <summary>
        /// Queries the nearest registered part to <paramref name="queryPoint"/>
        /// (world space) and emits ONE observation for the closest point on
        /// that part's collider. Returns false when no part exists, the
        /// query is nonfinite, or the nearest surface point is farther than
        /// <paramref name="maxDistanceM"/>. Equal-distance ties break to the
        /// LOWEST part id (deterministic). Disabled colliders are skipped —
        /// a disabled child never answers a stale hit.
        /// </summary>
        public bool TryProjectSurface(Vector3 queryPoint, float maxDistanceM,
            out CompoundSurfaceObservation observation)
        {
            observation = default;
            ValidateOrThrow();
            EnsurePartIds();
            if (!IsFinite(queryPoint) || !IsFinite(maxDistanceM) ||
                maxDistanceM < 0f)
                return false;

            Collider nearest = null;
            var nearestPoint = Vector3.zero;
            var nearestDistanceSqr = float.MaxValue;
            foreach (var part in parts)
            {
                if (!IsQueryable(part)) continue;
                var p = part.ClosestPoint(queryPoint);
                var d = (p - queryPoint).sqrMagnitude;
                // strict < keeps the LOWEST PERSISTENT part id on
                // equal-distance ties (deterministic across removals)
                if (d < nearestDistanceSqr ||
                    (d == nearestDistanceSqr && nearest != null &&
                     PartIdOf(part) < PartIdOf(nearest)))
                {
                    nearestDistanceSqr = d;
                    nearest = part;
                    nearestPoint = p;
                }
            }
            if (nearest == null) return false;

            var distance = Mathf.Sqrt(nearestDistanceSqr);
            if (distance > maxDistanceM) return false;

            // r3 (review hour17): Unity's ClosestPoint gives no normal.
            // When the query point is OFF the surface, the direction
            // (query - closest) IS the geometric normal - normalized. When
            // the query sits ON or INSIDE the surface, no real world
            // normal exists: report a typed unavailable normal (zero +
            // Kind suffix) instead of borrowing the collider's transform.up.
            var normal = queryPoint - nearestPoint;
            string kind = "compound-part";
            if (normal.sqrMagnitude < 1e-10f)
            {
                normal = Vector3.zero;
                kind = "compound-part/normal-unavailable";
            }
            else
            {
                normal.Normalize();
            }

            observation = new CompoundSurfaceObservation
            {
                ObjectId = objectId,
                PartId = PartIdOf(nearest),
                WorldPointM = nearestPoint,
                WorldNormal = normal,
                DistanceM = distance,
                Kind = kind,
                Schema = CompoundSurfaceObservation.SchemaVersion,
            };
            return true;
        }

        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
            !float.IsInfinity(v.x) && !float.IsInfinity(v.y) &&
            !float.IsInfinity(v.z);

        static bool IsFinite(float f) =>
            !float.IsNaN(f) && !float.IsInfinity(f);

        /// <summary>A part answers queries only while its collider is
        /// enabled and its hierarchy is active; destroyed parts were
        /// already refused by the validator.</summary>
        static bool IsQueryable(Collider part) =>
            part != null && part.enabled &&
            part.gameObject.activeInHierarchy;

        /// <summary>
        /// r3 (review hour18): the PERSISTENT part ids of all registered
        /// parts, ascending — the SAME identity TryProjectSurface reports
        /// and ExportGeometry stamps. Ids are sparse after a removal
        /// (the surviving parts keep their assigned ids; no reindexing).
        /// </summary>
        public List<int> EnumerateParts()
        {
            EnsurePartIds();
            var ids = new List<int>(parts != null ? parts.Count : 0);
            foreach (var part in parts)
                if (part != null)
                    ids.Add(PartIdOf(part));
            ids.Sort();
            return ids;
        }

        /// <summary>
        /// Exports the versioned geometry observations for EVERY queryable
        /// part (nearest point to the given probe point per part) in
        /// part-id order — the machine-readable deliverable a consumer can
        /// hash. Disabled parts are skipped; a nonfinite probe is refused
        /// with a typed argument exception.
        /// </summary>
        public List<CompoundSurfaceObservation> ExportGeometry(Vector3 probePoint)
        {
            ValidateOrThrow();
            EnsurePartIds();
            if (!IsFinite(probePoint))
                throw new ArgumentException(
                    "nonfinite probe point", nameof(probePoint));
            // r3: iterate COLLIDERS and stamp each one's PERSISTENT id —
            // ids are sparse after a removal and must not index the list.
            var exported = new List<CompoundSurfaceObservation>(PartCount);
            foreach (var part in parts)
            {
                if (!IsQueryable(part)) continue;
                var closest = part.ClosestPoint(probePoint);
                var normal = probePoint - closest;
                string kind = "compound-part";
                if (normal.sqrMagnitude < 1e-10f)
                {
                    normal = Vector3.zero;
                    kind = "compound-part/normal-unavailable";
                }
                else
                {
                    normal.Normalize();
                }
                exported.Add(new CompoundSurfaceObservation
                {
                    ObjectId = objectId,
                    PartId = PartIdOf(part),
                    WorldPointM = closest,
                    WorldNormal = normal,
                    DistanceM = Vector3.Distance(probePoint, closest),
                    Kind = kind,
                    Schema = CompoundSurfaceObservation.SchemaVersion,
                });
            }
            // ascending persistent-id order (query/export/enumerate share
            // one identity)
            exported.Sort((a, b) => a.PartId.CompareTo(b.PartId));
            return exported;
        }
    }
}
