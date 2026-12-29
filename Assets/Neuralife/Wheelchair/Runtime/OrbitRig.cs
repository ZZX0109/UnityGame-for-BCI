using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Shared seating contract. Both assemblies follow the accepted wheel travel
    // after collision clipping, never raw controller demands.
    public sealed class OrbitRig : MonoBehaviour
    {
        public Transform seat, pelvis, eye, controller, handle, grip;
        public Transform[] wrists, soles, drives, hinges, swivels, rollers;
        Quaternion[] swivelRest, hingeRest;
        Vector3[] offsets;
        public bool Omni => profile != null && profile.IsE50;
        Transform axle;
        Transform stem;
        Quaternion stemRest;
        WheelchairProfile profile;

        public void Bind(Transform origin, WheelchairProfile p)
        {
            axle=origin; profile=p;
            stem=handle.Find("Stem");
            stemRest=stem.localRotation;
            swivelRest=new Quaternion[swivels.Length];
            hingeRest=new Quaternion[hinges.Length];
            offsets=new Vector3[rollers.Length];
            for(int i=0;i<swivels.Length;i++)
            {
                swivelRest[i]=swivels[i].localRotation;
                offsets[i]=origin.InverseTransformPoint(swivels[i].position);
            }
            if(Omni)
                for(int i=0;i<rollers.Length;i++)
                    offsets[i]=origin.InverseTransformPoint(rollers[i].position);
            for(int i=0;i<hinges.Length;i++) hingeRest[i]=hinges[i].localRotation;
        }

        // The drive reads the calibrated parallel translation. Only the visual rod
        // articulates at the fixed boot; its upper end meets the moving grip.
        internal void ArticulateStick()
        {
            var deflection=handle.position-controller.position;
            stem.position=controller.position;
            stem.localRotation=stemRest;
            if(deflection.sqrMagnitude>1e-12f)
                stem.rotation=Quaternion.FromToRotation(axle.up,axle.up*(Omni?profile.stickHeight-.018f:.065f)+deflection)*stem.rotation;
        }

        public void TiltPlate(int side,float degrees)
        {
            var t=hinges[side];
            t.localRotation=hingeRest[side];
            t.Rotate(axle.right,-Mathf.Clamp(degrees,0,12),Space.World);
        }

        internal void RollCasters(Vector2 radians)
        {
            float distance=.5f*(radians.x+radians.y)*profile.radius;
            float yaw=(radians.x-radians.y)*profile.radius/profile.track;
            for(int i=0;i<rollers.Length;i++)
            {
                float x=yaw*offsets[i].z, z=distance-yaw*offsets[i].x;
                if(Omni)
                {
                    // The wheel body follows only its signed longitudinal travel.
                    // Lateral motion is taken up by the passive barrel rollers.
                    rollers[i].Rotate(axle.right,z/profile.frontRadius*Mathf.Rad2Deg,Space.World);
                    continue;
                }
                float travel=Mathf.Sqrt(x*x+z*z);
                if (travel<1e-7f) continue;
                // Centre-pivot forks can reverse rolling direction without a 180 degree snap.
                float angle=Mathf.Atan2(x,z)*Mathf.Rad2Deg;
                if (angle>90 || angle< -90) { angle-=Mathf.Sign(angle)*180; travel=-travel; }
                swivels[i].localRotation=swivelRest[i];
                swivels[i].Rotate(axle.up,angle,Space.World);
                var axis=Quaternion.AngleAxis(angle,axle.up)*axle.right;
                rollers[i].Rotate(axis,travel/.069f*Mathf.Rad2Deg,Space.World);
            }
        }
    }
}
