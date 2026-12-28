using UnityEngine;
using Neuralife.VirtualHand.Interaction.Geometry;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    // A piano switch uses top-normal displacement, never the nearest side wall.
    // The pose source provides a distal end point. No extra skin radius is inferred.
    public static class PianoKeySurface
    {
        // The integrated scene and its builder share the same target parent.
        // Move the parented geometry, label and renderer together. A sharp
        // sits on the rear seam of two consecutive natural keys.
        internal static void Layout(Transform root)
        {
            if(!root || root.name!="PianoAnalyticContactTargets") return;
            var keys=root.GetComponentsInChildren<GraspGeometryTarget>(true);
            System.Array.Sort(keys,(a,b)=>a.objectId.CompareTo(b.objectId));
            if(keys.Length<2) return;
            int count=0;
            foreach(var key in keys)
            {
                if(key.transform.parent!=root || string.IsNullOrEmpty(key.targetId) ||
                    !key.targetId.StartsWith("piano-key-",System.StringComparison.Ordinal)) return;
                if(!key.targetId.Contains("#")) count++;
            }
            if(count==0) return;
            float pitch=Mathf.Min(.022f,.84f/count);
            int white=0;
            foreach(var key in keys)
            {
                bool sharp=key.targetId.Contains("#");
                var size=key.boxSizeM;
                size.x=pitch*(sharp?.59f:.91f);
                key.boxSizeM=size;
                var tr=key.transform;
                tr.localPosition=new Vector3((white-(count-1)*.5f-(sharp?.5f:0))*pitch,
                    (sharp?.012f:0)-size.y*.5f,sharp?.018f:0);
                var visual=tr.Find("Visual");
                if(visual)
                {
                    var dimensions=visual.localScale;
                    dimensions.x=size.x;
                    visual.localScale=dimensions;
                    visual.localPosition=Vector3.up*((size.y-dimensions.y)*.5f);
                }
                if(!sharp) white++;
            }
        }

        public static bool Project(GraspGeometryTarget key,Vector3 world,out GraspGeometryTarget.Projection hit)
        {
            return Footprint(key,world,out hit) && hit.SignedDistanceM>=-key.boxSizeM.y;
        }

        // Select the visible footprint before checking the lower travel limit.
        // A sample below a raised key cannot see through it to an underlying key.
        internal static bool Footprint(GraspGeometryTarget key,Vector3 world,out GraspGeometryTarget.Projection hit)
        {
            // Most keys miss the fingertip. Only run full shape validation
            // and projection for candidates beneath it, including black keys.
            hit = default;
            if (!key) return false;
            var tr = key.transform;
            var local = tr.InverseTransformPoint(world);
            var half=key.boxSizeM*.5f;
            if(Mathf.Abs(local.x)>half.x || Mathf.Abs(local.z)>half.z) return false;
            if (!key.TryProject(world, out hit)) return false;
            hit.SignedDistanceM=local.y-half.y;
            local.y=half.y;
            hit.ObjectLocalPositionM=local;
            hit.ObjectLocalNormal=Vector3.up;
            hit.SurfaceWorldM=tr.TransformPoint(local);
            hit.SurfaceNormalWorld=tr.up;
            return true;
        }
        public static float Switch(float clearance,float travel,bool enteredFromTop)
        {
            if(!enteredFromTop || !(travel>0) || float.IsInfinity(travel)) return .01f;
            return .005f*(clearance/travel);
        }
    }
}
