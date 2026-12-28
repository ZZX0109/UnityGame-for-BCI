using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    // Kinematic opposition in local URDF axes. All lengths in metres.
    // The neutral thumb is close to a singularity. Align the workpiece frame to
    // its pad first, then solve the other four independent kinematic chains.
    public sealed class AdaptiveGrip
    {
        static readonly Vector3 normal=new Vector3(-.367453f,0,.930042f).normalized;
        static readonly Vector3 origin=new Vector3(.102240117f,-.003236759f,.163953307f);
        static readonly float[] seed={.689419f,.650156f,.582989f,-.005680f,.650545f,.063179f,
            .257881f,.298842f,.365222f,.297488f,1.527910f,.230382f,.079923f};
        public static readonly Quaternion Basis=Quaternion.Inverse(Quaternion.LookRotation(Vector3.Cross(normal,Vector3.up),Vector3.up));
        public static Quaternion Yaw(float degrees)=>Quaternion.AngleAxis(degrees,Vector3.forward);
        public static Vector3 Center(Setup s)=>origin+normal*(s.diameter*.5f*(s.profile==3?.86f:1)-.022f);
        public static Vector3 Position(Setup s)=>s.spawn+Vector3.forward*MeshWorkpiece.Extent(s.profile,s.diameter).z;
        public static Vector3 Park(Setup s)=>Position(s)+new Vector3(-.012f,.02f,.078f);
        public static Setup Config(int profile,float diameter,Vector3 spawn,float yaw=0)
        {
            var s=DexterityWorld.Config(Arena.Adaptive);
            s.profile=profile;s.diameter=diameter;s.heading=yaw;s.spawn=spawn;s.attitude=Yaw(yaw);
            s.handGoal=Park(s);s.request="rest";
            if(!DexterityWorld.Legal(s))throw new ArgumentException("Invalid adaptive workpiece");
            return s;
        }
        readonly Vector3[] goals=new Vector3[5];
        readonly float[] offsets=new float[5],width=new float[5],gaps=new float[5];
        readonly DexterousPose ik;
        readonly Vector3 center;
        public bool closing;
        public float Residual=>ik.Residual;
        public bool Settled {get;private set;}
        public float Width(int digit)=>width[digit];
        public AdaptiveGrip(Mechanism model,Setup s)
        {
            if(!DexterityWorld.Legal(s)||s.arena!=Arena.Adaptive)throw new ArgumentException();
            ik=new DexterousPose(model);center=Center(s);
            var geometry=new MeshWorkpiece(s.profile,s.diameter);
            var fk=new FK(model);fk.Set(seed);
            for(int i=0;i<5;i++)
            {
                offsets[i]=fk.pad[i].y-center.y;
                width[i]=geometry.HalfWidth(offsets[i]);gaps[i]=.004f;
            }
        }
        public float[] Next(SolidFrame previous)
        {
            var q=(float[])seed.Clone();Settled=true;
            for(int i=0;i<5;i++)
            {
                // The opposing thumb carries the sum of the four commanded normal loads.
                float rest=i==0?-.00116f:-.00029f;
                float target=closing?rest:.004f;
                if(closing&&previous!=null&&gaps[i]<.0002f)
                {
                    // Bounded local pressure relief. Loss of support never creates
                    // a force or attaches a payload to the hand.
                    float load=previous.loads[i]/.025f;
                    target+=Clamp((load-(i==0?2:.5f))*.00009f,-.00010f,.00016f);
                }
                gaps[i]=MoveTowards(gaps[i],target,.00019f);
                if(Abs(gaps[i]-(closing?rest:.004f))>.0002f)Settled=false;
                goals[i]=center+Vector3.up*offsets[i]+normal*((i==0?-1:1)*(width[i]+FK.Radius+gaps[i]));
            }
            q[11]-=(gaps[0]+.00116f)/.1665f;
            return ik.Fit(q,goals,1);
        }
    }
}
