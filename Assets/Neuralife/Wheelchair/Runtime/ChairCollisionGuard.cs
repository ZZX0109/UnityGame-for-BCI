using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    public sealed class ChairCollisionGuard
    {
        public const int ObstacleLayer = 0;
        readonly List<Transform> parts = new List<Transform>();
        readonly Collider[] overlaps = new Collider[1];
        float radius;
        public IReadOnlyList<Transform> Envelope => parts;
        public string Hit { get; private set; }

        // Parts are direct children of the unit-scale drive axle.
        public void Add(Transform part)
        {
            parts.Add(part);
            radius = Mathf.Max(radius, part.localPosition.magnitude + .5f * part.localScale.magnitude);
        }

        internal void RestoreGreybox()
        {
            parts.RemoveAll(t => t.name.StartsWith("Rear caster "));
            radius = 0;
            foreach (var t in parts)
                radius = Mathf.Max(radius,t.localPosition.magnitude + .5f*t.localScale.magnitude);
        }

        bool Clear(Vector3 origin, Quaternion rotation, Vector3 travel)
        {
            foreach (var part in parts)
            {
                Vector3 c = origin + rotation * part.localPosition;
                Vector3 extents = part.localScale * .5f;
                const int mask = 1 << ObstacleLayer;
                if (Physics.OverlapBoxNonAlloc(c, extents, overlaps, rotation, mask, QueryTriggerInteraction.Ignore) > 0)
                {
                    Hit = part.name + "/" + overlaps[0].name;
                    return false;
                }
                if (travel.sqrMagnitude > 0 && Physics.BoxCast(c, extents, travel.normalized,
                    out var hit, rotation, travel.magnitude, mask, QueryTriggerInteraction.Ignore))
                {
                    Hit = part.name + "/" + hit.collider.name;
                    return false;
                }
            }
            return true;
        }

        public float Move(Transform axle, float distance, float yaw, float resolution)
        {
            Hit = null;
            if (distance == 0 && yaw == 0) return Clear(axle.position,axle.rotation,Vector3.zero) ? 1 : 0;
            float steps = (Mathf.Abs(distance) + radius * Mathf.Abs(yaw)) / resolution;
            if (!(resolution > 0 && resolution <= float.MaxValue && steps >= 0 && steps < int.MaxValue))
            {
                Hit = "Invalid sweep";
                return 0;
            }
            int n = Mathf.Max(1, Mathf.CeilToInt(steps));
            var origin = axle.position;
            var start = axle.rotation;
            var pos = origin;
            var rot = start;
            // Preserve recorded straight and pivot trajectories bit-for-bit.
            bool arc = distance != 0 && yaw != 0;
            var pivot = arc ? Quaternion.identity : Quaternion.AngleAxis(yaw * Mathf.Rad2Deg / (2f*n), Vector3.up);
            int i = 0;
            for (; i < n; i++)
            {
                Vector3 end, travel;
                Quaternion next;
                if (!arc)
                {
                    travel = rot * pivot * Vector3.forward * (distance/n);
                    end = pos + travel;
                    next = rot * pivot * pivot;
                }
                else
                {
                    // Sample from the origin to avoid accumulating substep errors.
                    float t = (i + 1f) / n;
                    float half = yaw * (.5f * t);
                    float s = Mathf.Sin(half), c = Mathf.Cos(half);
                    float chord = distance * t * (Mathf.Abs(half) < 1e-4f ? 1 : s / half);
                    end = origin + start * new Vector3(chord * s, 0, chord * c);
                    travel = end - pos;
                    next = start * new Quaternion(0, s, 0, c);
                }
                if (!Clear(pos, rot, travel) || !Clear(end, next, Vector3.zero)) break;
                pos = end;
                rot = next;
            }
            axle.SetPositionAndRotation(pos, rot);
            return (float)i / n;
        }
    }
}
