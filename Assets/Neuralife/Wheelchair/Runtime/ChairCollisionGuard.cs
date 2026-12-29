using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    public sealed partial class ChairCollisionGuard
    {
        public const int ObstacleLayer = 0;
        readonly List<Transform> parts = new List<Transform>();
        readonly Collider[] overlaps = new Collider[1];
        float radius;
        public IReadOnlyList<Transform> Envelope => parts;
        public string Hit { get; private set; }
        internal bool LegacyGeometry { get; private set; }

        // Parts are direct children of the unit-scale drive axle.
        public void Add(Transform part)
        {
            parts.Add(part);
            radius = Mathf.Max(radius, part.localPosition.magnitude + .5f * part.localScale.magnitude);
        }

        internal void RestoreGreybox()
        {
            LegacyGeometry = true;
            parts.RemoveAll(t => t.name.StartsWith("Rear caster "));
            radius = 0;
            foreach (var t in parts)
                radius = Mathf.Max(radius,t.localPosition.magnitude + .5f*t.localScale.magnitude);
        }

        // Support intervals on the normal and tangent of the doorway.
        // Unlike a single rectangle, this respects the shorter, narrower
        // footplate and the asymmetric position of the joystick when rotated.
        public void ProjectDoor(Transform axle,float width,out float trailing,out float side)
        {
            float minZ=float.PositiveInfinity, maxAbsX=0;
            var rotation=axle.rotation;
            var origin=axle.position;
            var r=rotation*Vector3.right;
            var u=rotation*Vector3.up;
            var f=rotation*Vector3.forward;
            foreach(var part in parts)
            {
                Vector3 center=origin+rotation*part.localPosition, e=part.localScale*.5f;
                float rz=Mathf.Abs(r.z)*e.x+Mathf.Abs(u.z)*e.y+Mathf.Abs(f.z)*e.z;
                float rx=Mathf.Abs(r.x)*e.x+Mathf.Abs(u.x)*e.y+Mathf.Abs(f.x)*e.z;
                minZ=Mathf.Min(minZ,center.z-rz);
                maxAbsX=Mathf.Max(maxAbsX,Mathf.Abs(center.x)+rx);
            }
            trailing=minZ-3.06f;
            side=Neuralife.Mobility.ChairFootprint.SideGap(width,maxAbsX*2);
        }

        public void DrawDiagnostics(Transform axle,Camera view,DockingTask task)
        {
            if(Event.current.type!=EventType.Repaint)return;
            var color=GUI.color;
            void Marker(Vector3 point,string label,Color tint)
            {
                var p=view.WorldToScreenPoint(point);
                if(p.z<=0)return;
                GUI.color=tint;
                GUI.DrawTexture(new Rect(p.x-6,Screen.height-p.y-1,12,2),Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(p.x-1,Screen.height-p.y-6,2,12),Texture2D.whiteTexture);
                GUI.Box(new Rect(p.x+8,Screen.height-p.y-12,162,24),label);
            }
            if(task.TurnCenterX.HasValue)
                Marker(axle.position+axle.right*task.TurnCenterX.Value,"Turn centre",Color.yellow);
            else Marker(axle.position,"Drive axle",Color.yellow);
            if(task.FirstHit!=null)
                foreach(var t in parts)
                    if(task.FirstContact!=null ? System.Array.Exists(task.FirstContact.pairs,
                        s=>s.StartsWith(t.name+"/",System.StringComparison.Ordinal)) :
                        task.FirstHit.StartsWith(t.name+"/",System.StringComparison.Ordinal))
                    {
                        Marker(t.position,"First: "+t.name,new Color(1,.46f,.24f));
                        Vector3 Corner(int i)=>view.WorldToScreenPoint(t.TransformPoint(
                            new Vector3((i&1)-.5f,((i>>1)&1)-.5f,((i>>2)&1)-.5f)));
                        for(int i=0;i<8;i++) for(int bit=1;bit<8;bit*=2)
                        {
                            if((bit&i)!=0)continue;
                            var a=Corner(i);var b=Corner(i|bit);
                            if(a.z<=0 || b.z<=0) continue;
                            Vector2 delta=new Vector2(b.x-a.x,a.y-b.y), start=new Vector2(a.x,Screen.height-a.y);
                            var old=GUI.matrix;
                            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg,start);
                            GUI.DrawTexture(new Rect(start.x,start.y,delta.magnitude,2),Texture2D.whiteTexture);
                            GUI.matrix=old;
                        }
                        if(task.FirstContact==null)break;
                    }
            GUI.color=color;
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
            LastContact=null;
            if (distance == 0 && yaw == 0)
            {
                if(E50Sweep)return BlockedStep(axle.position,axle.rotation,Vector3.zero,0,0,1,0,0) ? 0 : 1;
                return Clear(axle.position,axle.rotation,Vector3.zero) ? 1 : 0;
            }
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
                if (E50Sweep ? BlockedStep(pos,rot,travel,yaw/n,i,n,distance,yaw) :
                    !Clear(pos, rot, travel) || !Clear(end, next, Vector3.zero)) break;
                pos = end;
                rot = next;
            }
            axle.SetPositionAndRotation(pos, rot);
            return (float)i / n;
        }
    }
}
