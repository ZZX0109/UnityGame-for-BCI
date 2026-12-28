using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Visual followers only: read the accepted wheel travel after collision clipping.
    public sealed class OrbitRig : MonoBehaviour
    {
        public Transform seat, pelvis, eye, controller, handle, grip;
        public Transform[] wrists, soles, drives, hinges, swivels, rollers;
        readonly Quaternion[] swivelRest=new Quaternion[4], hingeRest=new Quaternion[2];
        readonly Vector3[] offsets=new Vector3[4];
        Transform axle;
        Transform stem;
        Quaternion stemRest;
        WheelchairProfile profile;

        public void Bind(Transform origin, WheelchairProfile p)
        {
            axle=origin; profile=p;
            stem=handle.Find("Stem");
            stemRest=stem.localRotation;
            for(int i=0;i<4;i++)
            {
                swivelRest[i]=swivels[i].localRotation;
                offsets[i]=origin.InverseTransformPoint(swivels[i].position);
            }
            for(int i=0;i<2;i++) hingeRest[i]=hinges[i].localRotation;
        }

        // The drive reads the original 7 mm parallel translation. Only the visual rod
        // articulates at the fixed boot; its upper end meets the moving grip.
        internal void ArticulateStick()
        {
            var deflection=handle.position-controller.position;
            stem.position=controller.position;
            stem.localRotation=stemRest;
            if(deflection.sqrMagnitude>1e-12f)
                stem.rotation=Quaternion.FromToRotation(axle.up,axle.up*.065f+deflection)*stem.rotation;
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
            for(int i=0;i<4;i++)
            {
                float x=yaw*offsets[i].z, z=distance-yaw*offsets[i].x;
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
