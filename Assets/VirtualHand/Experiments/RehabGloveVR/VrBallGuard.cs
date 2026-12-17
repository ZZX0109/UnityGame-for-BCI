using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.GloveVR
{
    // Unilateral sphere stop for the displayed wrist only. Work in metres on the
    // same baked skin used by the contact reader. No change to finger controls,
    // tracker observations, evidence, the sphere transform or the analytic radius.
    internal sealed class VrBallGuard
    {
        Vector3 previous;
        public Vector3 Shift {get;private set;}
        public float VisibleGapMm {get;private set;}
        public void Reset(){previous=Shift=Vector3.zero;VisibleGapMm=float.PositiveInfinity;}

        static float Nearest(IReadOnlyList<Vector3> points,Vector3 center,out Vector3 radial)
        {
            float best=float.MaxValue;radial=default;
            for(int j=0;j<points.Count;j++){
                var v=points[j]-center;
                float d=v.sqrMagnitude;
                if(d<best){best=d;radial=v;}
            }
            return Mathf.Sqrt(best);
        }

        // A rigid palm or a closed fist can straddle the centre. If local
        // projections disagree, exit the swept sphere intervals along one ray.
        static Vector3 Exit(IReadOnlyList<Vector3> points,Vector3 center,float radius,Vector3 dir)
        {
            float travel=0,r2=radius*radius;
            for(int pass=0;pass<6;pass++){
                float end=travel;
                for(int j=0;j<points.Count;j++){
                    var p=points[j]-center;
                    float z=Vector3.Dot(p,dir);
                    float chord=r2-p.sqrMagnitude+z*z;
                    if(chord<=0)continue;
                    float half=Mathf.Sqrt(chord);
                    if(pass==5||-z-half<=travel)end=Mathf.Max(end,half-z+.00002f);
                }
                if(end==travel)break;
                travel=end;
            }
            return dir*travel;
        }

        internal Vector3 Project(IReadOnlyList<Vector3> points,Vector3 center,float radius,
                                 float rawMm,Vector3 away)
        {
            if(points==null||points.Count==0||rawMm>=.3f){
                Reset();VisibleGapMm=rawMm;return Shift;
            }
            // Sub-millimetre clearance for the triangles between skin vertices.
            float shell=radius+.0003f;
            var delta=Vector3.zero;
            var seed=away.sqrMagnitude>1e-8f?away.normalized:Vector3.up;
            if(previous.sqrMagnitude>1e-6f)seed=previous.normalized;
            float dist=Nearest(points,center,out var radial);
            // Keep a stable contact normal when the closest vertex changes from
            // one finger to its neighbour. Never retain any offset in free space.
            if(previous.sqrMagnitude>.000004f&&dist<shell){
                delta=seed*((shell-dist)*.86f);
                dist=Nearest(points,center-delta,out radial);
            }
            for(int k=0;k<5&&dist<shell-.00001f;k++){
                var normal=dist>.00001f?radial/dist:seed;
                if(k==0&&previous.sqrMagnitude>.000004f&&Vector3.Dot(normal,seed)<-.15f)break;
                delta+=normal*(shell-dist);
                dist=Nearest(points,center-delta,out radial);
            }
            if(dist<shell-.00001f){
                delta=Exit(points,center,shell,seed);
                if(delta.sqrMagnitude>.0025f){
                    // Prefer a shorter lateral exit to shoving the whole arm back.
                    var axis=Vector3.Cross(seed,Mathf.Abs(seed.y)<.85f?Vector3.up:Vector3.right).normalized;
                    for(int i=0;i<4;i++){
                        var test=Exit(points,center,shell,(seed*.55f+axis).normalized);
                        if(test.sqrMagnitude<delta.sqrMagnitude)delta=test;
                        axis=Vector3.Cross(seed,axis);
                    }
                }
                dist=Nearest(points,center-delta,out _);
            }
            VisibleGapMm=(dist-radius)*1000;
            previous=Shift=delta;
            return delta;
        }
    }
}
