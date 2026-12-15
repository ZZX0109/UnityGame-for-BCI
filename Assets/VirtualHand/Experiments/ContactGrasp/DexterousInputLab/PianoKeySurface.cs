using UnityEngine;
using Neuralife.VirtualHand.Interaction.Geometry;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    // A piano switch uses top-normal displacement, never the nearest side wall.
    // The pose source provides a distal end point. No extra skin radius is inferred.
    public static class PianoKeySurface
    {
        public static bool Project(GraspGeometryTarget key,Vector3 world,out GraspGeometryTarget.Projection hit)
        {
            if(!key.TryProject(world,out hit)) return false;
            var local=key.transform.InverseTransformPoint(world);
            var half=key.boxSizeM*.5f;
            if(Mathf.Abs(local.x)>half.x || Mathf.Abs(local.z)>half.z || local.y < -half.y) return false;
            hit.SignedDistanceM=local.y-half.y;
            local.y=half.y;
            hit.ObjectLocalPositionM=local;
            hit.ObjectLocalNormal=Vector3.up;
            hit.SurfaceWorldM=key.transform.TransformPoint(local);
            hit.SurfaceNormalWorld=key.transform.up;
            return true;
        }
        public static float Switch(float clearance,float travel,bool enteredFromTop)
        {
            if(!enteredFromTop || !(travel>0) || float.IsInfinity(travel)) return .01f;
            return .005f*(clearance/travel);
        }
    }
}
