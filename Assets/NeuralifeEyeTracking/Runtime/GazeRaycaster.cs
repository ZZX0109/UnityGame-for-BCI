using System;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    // Direct hits have precedence. The optional near-miss score never bypasses occlusion.
    public sealed class GazeRaycaster
    {
        readonly RaycastHit[] hits = new RaycastHit[48];
        public float radiusM=.024f;
        public float maxAngleDeg=2;
        public float maxDistanceM=15;
        public float LastScore { get; private set; }
        public bool Assisted { get; private set; }

        public Collider Resolve(Ray ray, Func<Collider,bool> selectable, Collider previous, double dwellS,
            Vector3? wrist, Vector3 approach, out Vector3? point)
        {
            const int layers=Physics.DefaultRaycastLayers;
            const QueryTriggerInteraction ignore=QueryTriggerInteraction.Ignore;
            point=null; LastScore=0; Assisted=false;
            bool direct=Physics.Raycast(ray,out var center,maxDistanceM,layers,ignore);
            if(direct)
            {
                point=center.point;
                if(selectable(center.collider)) { LastScore=1; return center.collider; }
            }
            if(radiusM<=0 || maxAngleDeg<=0) return null;
            int count=Physics.SphereCastNonAlloc(ray,radiusM,hits,direct?center.distance+radiusM:maxDistanceM,layers,ignore);
            if(count==hits.Length) return null;
            Collider best=null;
            for(int i=0;i<count;i++)
            {
                var h=hits[i];
                if(h.distance<=0 || !selectable(h.collider)) continue;
                var v=h.point-ray.origin;
                float a=Vector3.Angle(ray.direction,v);
                if(a>maxAngleDeg || v.sqrMagnitude<.000001f) continue;
                // Do a second line of sight check at this object's actual surface.
                Vector3 inside=Vector3.Lerp(h.point,h.collider.bounds.center,.075f);
                var aim=inside-ray.origin;
                if(!Physics.Raycast(ray.origin,aim,out var visible,aim.magnitude+.001f,layers,ignore) ||
                    visible.collider!=h.collider) continue;
                float score=.75f*(1-a/maxAngleDeg);
                if(h.collider==previous) score+=.15f*Mathf.Clamp01((float)dwellS/.5f);
                if(wrist.HasValue && approach.sqrMagnitude>.000001f)
                {
                    Vector3 toward=h.point-wrist.Value;
                    score+=.1f*Mathf.Max(0,Vector3.Dot(approach.normalized,toward.normalized))*
                        Mathf.Clamp01(1-toward.magnitude/.4f);
                }
                if(score<=LastScore || score<.18f) continue;
                LastScore=score; best=h.collider; point=visible.point; Assisted=true;
            }
            return best;
        }
    }
}
