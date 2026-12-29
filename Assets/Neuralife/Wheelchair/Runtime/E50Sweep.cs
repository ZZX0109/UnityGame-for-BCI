using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    // The names in each array share the earliest unresolved impact interval.
    // The legacy event column uses one deterministic label for compatibility.
    [System.Serializable]
    public sealed class WheelContact
    {
        public string[] pairs;
        public float applied, interval_start, interval_end;
        public float remaining_m, remaining_yaw_deg;
        public Vector3 axle_m, impact_axle_m;
        public float yaw_deg, impact_yaw_deg;
        public bool start_overlap, gap_valid;
        public float min_axis_gap_m;
        public string clock = "physics_us";
        public long tick, tick_us, impact_lower_us, impact_upper_us;
    }

    public sealed partial class ChairCollisionGuard
    {
        internal bool E50Sweep { get; set; }
        public WheelContact LastContact { get; private set; }
        Collider[] candidates = new Collider[8];
        // Keep the same travel/heading integration as V2 for every accepted
        // substep. Search in chronological order *within* a rejected step.
        const float ImpactBand = .00001f;   // 10 micrometres of corner travel
        const float HorizontalSkin = .000002f; // include edge-on-edge contact

        // For upright boxes return the largest signed separating-axis gap.
        // Positive is separation, negative is penetration. Not a 3D distance.
        static bool AxisGap(Transform part,Vector3 pos,Quaternion q,Collider other,out float gap)
        {
            gap=0;
            if(!(other is BoxCollider box)) return false;
            var t=box.transform;
            if(Mathf.Abs(t.up.y)<.999999f || Mathf.Abs((q*Vector3.up).y)<.999999f) return false;
            Vector3 e=part.localScale*.5f;
            Vector3 b=Vector3.Scale(box.size,t.lossyScale)*.5f;
            Vector3 delta=t.TransformPoint(box.center)-(pos+q*part.localPosition);
            Vector3 right=q*Vector3.right, forward=q*Vector3.forward;
            Vector3 br=t.right, bf=t.forward;
            float Along(Vector3 axis) => Mathf.Abs(Vector3.Dot(delta,axis))
                - e.x*Mathf.Abs(Vector3.Dot(right,axis)) - e.z*Mathf.Abs(Vector3.Dot(forward,axis))
                - Mathf.Abs(b.x*Vector3.Dot(br,axis)) - Mathf.Abs(b.z*Vector3.Dot(bf,axis));
            gap=Mathf.Max(Mathf.Abs(delta.y)-e.y-Mathf.Abs(b.y),
                Mathf.Max(Mathf.Max(Along(right),Along(forward)),Mathf.Max(Along(br),Along(bf))));
            return true;
        }

        // Inflate at the interval midpoint by the maximum corner displacement.
        // Translation is along midpoint forward. Rotation is about the axle,
        // not the part centre. Y never changes on the level indoor floor.
        bool Intersects(Vector3 position,Quaternion rotation,float expand,float longitudinal,
                        List<string> tied,Vector3 stopped,Quaternion start,ref float gap)
        {
            Vector3 margin=new Vector3(expand+HorizontalSkin,0,expand+longitudinal+HorizontalSkin);
            foreach(var part in parts)
            {
                var center=position+rotation*part.localPosition;
                int count;
                while((count=Physics.OverlapBoxNonAlloc(center,part.localScale*.5f+margin,candidates,
                    rotation,1<<ObstacleLayer,QueryTriggerInteraction.Ignore)) == candidates.Length)
                    System.Array.Resize(ref candidates,2*candidates.Length);
                if(count==0)continue;
                if(tied==null) return true;
                for(int i=0;i<count;i++)
                {
                    Collider c=candidates[i];
                    tied.Add(part.name+"/"+c.name);
                    if(AxisGap(part,stopped,start,c,out float d)) gap=Mathf.Min(gap,d);
                }
            }
            return tied!=null && tied.Count>0;
        }

        bool BlockedStep(Vector3 pos,Quaternion rotation,Vector3 travel,float angle,
                         int step,int count,float distance,float yaw)
        {
            float gap=float.PositiveInfinity;
            float length=travel.magnitude;
            float angular=radius*Mathf.Abs(angle);
            float lower=0,upper=0;
            List<string> pairs=null;
            Quaternion At(float fraction) => rotation*Quaternion.AngleAxis(angle*fraction*Mathf.Rad2Deg,Vector3.up);
            bool Candidate(float lo,float hi,List<string> collect)
            {
                float mid=(lo+hi)*.5f, span=(hi-lo)*.5f;
                var q=At(mid);
                // Lateral movement inside a subinterval has to be accounted for
                // even though the complete substep travels along its mid-axis.
                Vector3 local=Quaternion.Inverse(q)*travel;
                return Intersects(pos+travel*mid,q,(angular+Mathf.Abs(local.x))*span,
                    Mathf.Abs(local.z)*span,collect,pos,rotation,ref gap);
            }
            bool Search(float lo,float hi,int depth)
            {
                if(!Candidate(lo,hi,null))return false;
                if(depth>=20 || (angular+length)*(hi-lo)<=ImpactBand)
                {
                    lower=lo;upper=hi;
                    return Candidate(lo,hi,pairs);
                }
                float mid=(lo+hi)*.5f;
                return Search(lo,mid,depth+1) || Search(mid,hi,depth+1);
            }
            if(!Candidate(0,1,null))return false;
            pairs=new List<string>();
            bool initial=Candidate(0,0,pairs);
            if(!initial && !Search(0,1,0))return false;
            pairs.Sort(System.StringComparer.Ordinal);
            Hit=pairs[0];
            float applied=(float)step/count;
            LastContact=new WheelContact {
                pairs=pairs.ToArray(), applied=applied, interval_start=(step+lower)/count,
                interval_end=(step+upper)/count, remaining_m=distance*(1-applied),
                remaining_yaw_deg=yaw*(1-applied)*Mathf.Rad2Deg, start_overlap=initial && step==0,
                axle_m=pos, yaw_deg=rotation.eulerAngles.y, impact_axle_m=pos+travel*upper,
                impact_yaw_deg=At(upper).eulerAngles.y, gap_valid=!float.IsInfinity(gap),
                min_axis_gap_m=float.IsInfinity(gap)?0:gap
            };
            return true;
        }
    }
}
