using System;
using UnityEngine;
using static UnityEngine.Mathf;
namespace Neuralife.G2
{
    // All positions, distances and directions are in the unreflected URDF base frame, metres.
    [Serializable] public class ContactSample
    {
        public int finger;
        public string part;
        public bool valid,touching;
        public Vector3 center,point,normal;
        public float radius,candidateGap,gap,compression,facing;
        public float remainingTravel;
    }

    public static class ContactGeometry
    {
        public const float ProbeRadius=.003f;
        // Place the centre halfway through the probe travel, shared by the indicator and the sampler.
        public static Vector3 ProbeCenter(FK fk,int i)=>fk.pad[i]+fk.normal[i]*(FK.Radius+ProbeRadius*.5f);
        public static readonly Vector3 Inclined=new Vector3(-.38f,-.23f,.90f).normalized;
        public static bool Wrap(Setup s)=>s.fixture==Fixture.Cylinder && s.wrap;
        public static Vector3 Axis(Setup s)=>Wrap(s)?Quaternion.AngleAxis(s.wrapYaw,Vector3.forward)*Vector3.up:Inclined;
        public static float Radius(Setup s)=>s.fixture==Fixture.Cylinder&&s.diameter>0?s.diameter*.5f:.019f;
        public static Vector3 Center(Setup s)
        {
            if(Wrap(s))
            {
                // Tangency to the palm proxy row y = +/-23 mm, z = 111 mm at zero offset.
                float r=Radius(s)+FK.Radius;
                return new Vector3(.026f+Sqrt(Max(0,r*r-.011f*.011f))+s.eccentricity,s.wrapOffset,.122f);
            }
            return new Vector3(.11f,.036f,.152f)+Inclined*(s.fixture==Fixture.OneSide?.025f:0)+Vector3.right*s.eccentricity;
        }
        public static float Distance(Vector3 p,Setup s,Vector3 center,float radius,out Vector3 nearest,out Vector3 normal)
        {
            Vector3 d=p-center;
            normal=Vector3.right;nearest=center;
            if(s.fixture==Fixture.Air)return 1;
            if(s.fixture==Fixture.Probe)
            {
                if(d.sqrMagnitude>1e-14f)normal=d/d.magnitude;
                nearest=center+ProbeRadius*normal;
                return d.magnitude-radius-ProbeRadius;
            }
            var axis=Axis(s);
            float h=s.thickness*.5f,z=Vector3.Dot(d,axis);
            float r=Radius(s);
            Vector3 u,v;
            float x,y;
            if(s.fixture==Fixture.Cylinder)
            {
                var radial=d-axis*z;
                x=radial.magnitude;
                u=x>1e-7f?radial/x:Vector3.Cross(Vector3.forward,axis).normalized;
                y=0;v=Vector3.zero;
            }
            else
            {
                u=Vector3.Cross(Vector3.up,axis).normalized;v=Vector3.Cross(axis,u);
                x=Vector3.Dot(d,u);y=Vector3.Dot(d,v);
            }
            float a=Abs(x)-r,b=Abs(y)-r,c=Abs(z)-h;
            float outside=Sqrt(Max(a,0)*Max(a,0)+Max(b,0)*Max(b,0)+Max(c,0)*Max(c,0));
            float signed=outside+Min(Max(a,Max(b,c)),0);
            if(outside>1e-7f)
                normal=(u*(Sign(x)*Max(a,0))+v*(Sign(y)*Max(b,0))+axis*(Sign(z)*Max(c,0)))/outside;
            else
                normal=a>=b&&a>=c?u*Sign(x):b>=c?v*Sign(y):axis*Sign(z);
            nearest=p-normal*signed;
            return signed-radius;
        }
        public const float Touch=.000025f; // SDF/bisection tolerance, not a sensor threshold.
        public static ContactSample Sample(Vector3 p,Vector3 n,int finger,string part,float radius,Setup s,Vector3 center,float planned,bool valid)
        {
            float gap=Distance(p,s,center,radius,out var point,out var normal);
            return new ContactSample{finger=finger,part=part,valid=valid&&s.fixture!=Fixture.Air,
                center=p,point=point,normal=normal,radius=radius,gap=gap,candidateGap=planned,
                compression=Max(0,-planned),facing=Vector3.Dot(-normal,n),
                touching=valid&&gap<=Touch&&gap>=-Touch};
        }
    }
}
