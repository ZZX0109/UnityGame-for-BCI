using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Rigid proxy boxes in the drive-axle frame. No physics components are
    // attached to the moving model. The 2 mm tyre gap excludes the floor.
    internal static class E50Collision
    {
        public static void Build(Transform axle, ChairCollisionGuard guard, WheelchairProfile p)
        {
            guard.E50Sweep=true;
            void Box(string name, Vector3 center, Vector3 size)
            {
                var part=new GameObject(name).transform;
                part.SetParent(axle,false);
                part.localPosition=center;
                part.localScale=size;
                guard.Add(part);
            }
            Vector3 V(float x,float y,float z)=>new Vector3(x,y,z);
            Vector3 co=p.controllerOrigin, sole=p.soleRight;
            Box("Base",V(0,.29f,.08f),V(.48f,.28f,.58f));
            Box("Seat",V(0,p.seatHeight-.035f,.081f),V(.47f,.07f,.45f));
            Box("Back",V(0,p.seatHeight+.235f,-(p.rearExtent+.067f)/2),
                V(.47f,.60f,p.rearExtent-.067f));
            Box("Joystick",co+V(0,-.024f,.025f),V(.098f,.066f,.173f));
            float cap=.046f+2*p.stickTravel;
            float height=p.stickHeight+.027f;
            Box("Stick cap",co+V(0,height*.5f,0),V(cap,height,cap));
            for(int s=-1;s<=1;s+=2)
            {
                Box("Drive wheel "+s,V(s*p.track/2,p.radius+.002f,0),V(p.width-p.track,p.radius*2,p.radius*2));
                Box("Omni wheel "+s,V(s*p.frontTrack/2,p.frontRadius+.002f,p.wheelbase),
                    V(.084f,2*p.frontRadius,2*p.frontRadius));
                Box("Anti-tip "+s,V(s*.165f,.057f,.04f-p.rearExtent),V(.032f,.08f,.08f));
                float frontPad=co.z-(s>0?.065f:.036f);
                Box("Armrest "+s,V(s*Mathf.Abs(co.x),co.y-.027f,(frontPad-.115f)/2),
                    V(.09f,.067f,frontPad+.115f));
                Box("Arm support "+s,V(s*.261f,(p.seatHeight+co.y)/2-.068f,-.082f),
                    V(.105f,co.y-p.seatHeight+.053f,.10f));
                float depth=p.length-p.rearExtent-sole.z;
                Box("Footplate "+s,V(s*sole.x,sole.y-.0135f,sole.z),
                    V(.17f,.027f,2*depth));
                // Include the padded calf rest between the two hinged struts.
                float front=sole.z-depth+.025f, bottom=sole.y-.027f;
                Box("Foot support "+s,V(s*sole.x,(bottom+p.seatHeight-.08f)/2,(.24f+front)/2),
                    V(.152f,p.seatHeight-.08f-bottom,front-.24f));
            }
        }
    }
}
