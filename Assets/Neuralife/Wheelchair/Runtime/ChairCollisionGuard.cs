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
            int n = Mathf.Max(1, Mathf.CeilToInt((Mathf.Abs(distance) + radius * Mathf.Abs(yaw)) / resolution));
            var half = Quaternion.AngleAxis(yaw * Mathf.Rad2Deg / (2*n), Vector3.up);
            var pos = axle.position;
            var rot = axle.rotation;
            int i = 0;
            for (; i < n; i++)
            {
                var travel = rot * half * Vector3.forward * (distance/n);
                var next = rot * half * half;
                if (!Clear(pos, rot, travel) || !Clear(pos + travel, next, Vector3.zero)) break;
                pos += travel;
                rot = next;
            }
            axle.SetPositionAndRotation(pos, rot);
            return (float)i / n;
        }
    }
}
