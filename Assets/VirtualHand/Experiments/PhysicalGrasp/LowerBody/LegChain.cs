using System;
using UnityEngine;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Neuralife.VirtualHand.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Neuralife.VirtualHand.PlayTests")]
#endif

namespace Neuralife.LowerLimb
{
    // Rotations are expressed in the avatar's standing frame, not FBX Euler axes.
    // Both sides use positive flexion, abduction, external rotation and inversion.
    internal sealed class LegChain
    {
        internal static readonly float[] Min={-25,-20,-35,0,-45,-18,-20};
        internal static readonly float[] Max={115,45,45,130,25,30,55};
        internal static readonly string[] Axis={"屈曲 / 后伸","外展 / 内收","外旋 / 内旋","屈曲 / 伸直","背屈 / 跖屈","内翻 / 外翻","背伸 / 跖屈"};
        internal readonly int sign;
        internal readonly Transform hip,knee,ankle,toe;
        internal readonly Vector3 restAnkle;
        internal readonly float upper,lower;
        // Preserve the original in/out API. Each FK solve snapshots its inputs before
        // replacing the command buffer with the applied angles, relative to rest.
        internal readonly float[] angles=new float[7], requested=new float[7];
        internal int limitMask {get;private set;}
        internal bool hasFkSample {get;private set;}
        internal Vector3 offset;
        internal float floor, error;
        internal bool limited;
        readonly Quaternion hipRest,kneeRest,ankleRest,toeRest;
        readonly Vector3 a,b,normal;

        internal LegChain(Transform[] rig,int side):this(new LegBinding(rig,side),side){}
        internal LegChain(LegBinding binding,int side)
        {
            sign=side;
            hip=binding.hip;knee=binding.knee;ankle=binding.ankle;toe=binding.toe;
            if(knee.parent!=hip || ankle.parent!=knee || toe.parent!=ankle)
                throw new InvalidOperationException("Unexpected anatomy: "+hip.name);
            hipRest=hip.rotation;kneeRest=knee.rotation;ankleRest=ankle.rotation;toeRest=toe.rotation;
            restAnkle=ankle.position;
            a=knee.position-hip.position;b=restAnkle-knee.position;
            upper=a.magnitude;lower=b.magnitude;
            normal=Vector3.Cross(a,b).normalized;
        }

        internal void Reset()
        {
            Array.Clear(angles,0,angles.Length);offset=Vector3.zero;
            Array.Clear(requested,0,requested.Length);
            hasFkSample=false;limitMask=0;limited=false;error=0;
        }

        internal void Forward()
        {
            limitMask=0;
            for(int i=0;i<angles.Length;i++){
                float command=requested[i]=angles[i];
                angles[i]=float.IsFinite(command)?Mathf.Clamp(command,Min[i],Max[i]):0;
                if(angles[i]!=command)limitMask|=1<<i;
            }
            Quaternion thigh=Quaternion.AngleAxis(sign*angles[1],Vector3.forward)*
                Quaternion.AngleAxis(-angles[0],Vector3.right)*Quaternion.AngleAxis(sign*angles[2],-a.normalized);
            Quaternion calf=thigh*Quaternion.AngleAxis(angles[3],Vector3.right);
            Quaternion foot=calf*Quaternion.AngleAxis(-angles[4],Vector3.right)*
                Quaternion.AngleAxis(-sign*angles[5],Vector3.forward);
            hip.rotation=thigh*hipRest;knee.rotation=calf*kneeRest;
            ankle.rotation=foot*ankleRest;toe.rotation=foot*Quaternion.AngleAxis(-angles[6],Vector3.right)*toeRest;
            hasFkSample=true;limited=limitMask!=0;error=0;
        }

        // Pelvis may descend to keep both feet anchored, but bones never stretch.
        internal float RequiredDrop(Vector3 target)
        {
            Vector3 d=hip.position-target;
            float reach=upper+lower-.0015f;
            return d.y-Mathf.Sqrt(Mathf.Max(0,reach*reach-d.x*d.x-d.z*d.z));
        }

        static Quaternion Frame(Vector3 direction,Vector3 side)=>Quaternion.LookRotation(direction,side);

        internal void Inverse(Vector3 target)
        {
            // IK reports reach error independently. There is no requested FK vector here.
            hasFkSample=false;limitMask=0;
            Vector3 d=target-hip.position;
            float radius=d.magnitude;
            Vector3 down=radius>1e-5f?d/radius:Vector3.down;
            // Limit knee bend relative to the small flexion in the standing mesh.
            float bend=Mathf.Deg2Rad*(Max[3]+Vector3.Angle(a,b));
            float minRadius=Mathf.Sqrt(upper*upper+lower*lower+2*upper*lower*Mathf.Cos(bend));
            float r=Mathf.Clamp(radius,minRadius,upper+lower-.0001f);
            float along=(r*r+upper*upper-lower*lower)/(2*r);
            float height=Mathf.Sqrt(Mathf.Max(0,upper*upper-along*along));
            // Transport the rest bend plane so the knee points forward even near extension.
            Vector3 side=Quaternion.FromToRotation(a+b,down)*normal;
            Vector3 thigh=down*along+Vector3.Cross(down,side)*height;
            Vector3 calf=down*r-thigh;
            hip.rotation=Frame(thigh,side)*Quaternion.Inverse(Frame(a,normal))*hipRest;
            knee.rotation=Frame(calf,side)*Quaternion.Inverse(Frame(b,normal))*kneeRest;
            ankle.rotation=ankleRest;toe.rotation=toeRest;
            error=Vector3.Distance(target,ankle.position);
            limited=error>.001f;
        }

        internal float KneeFlexion=>Vector3.Angle(knee.position-hip.position,ankle.position-knee.position);
        internal Quaternion ThighFrame=>hip.rotation*Quaternion.Inverse(hipRest);
        internal Quaternion CalfFrame=>knee.rotation*Quaternion.Inverse(kneeRest);
        internal Quaternion FootFrame=>ankle.rotation*Quaternion.Inverse(ankleRest);
        internal Vector3 RestAxis=>-a.normalized;
    }
}
