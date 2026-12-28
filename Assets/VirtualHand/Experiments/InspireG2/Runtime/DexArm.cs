using System;
using UnityEngine;
using static UnityEngine.Mathf;
using UFrame=UnityEngine.Pose;

namespace Neuralife.G2
{
    // T_A_B maps B into A. Everything through FK and contact stays Z-up, in SI.
    [Serializable] public class ArmModel
    {
        [Serializable] public class Origin
        {
            public float[] p,rpy;
            public UFrame Frame=>new UFrame(Vec(p),Quaternion.AngleAxis(rpy[2]*Rad2Deg,Vector3.forward)*
                Quaternion.AngleAxis(rpy[1]*Rad2Deg,Vector3.up)*Quaternion.AngleAxis(rpy[0]*Rad2Deg,Vector3.right));
        }
        [Serializable] public class Joint:Origin
        {
            public string name,parent,link,sha;
            public float[] axis;
            public float lo,hi,speed;
        }
        public Joint[] joints;
        public string digest;
        public Origin fh,hp,sp;
        public float[] bench;
        public static Vector3 Vec(float[] v)=>new Vector3(v[0],v[1],v[2]);
        public static UFrame Compose(UFrame a,UFrame b)=>new UFrame(a.position+a.rotation*b.position,(a.rotation*b.rotation).normalized);
        public static UFrame Inverse(UFrame p)
        {
            var q=Quaternion.Inverse(p.rotation);
            return new UFrame(q*(-p.position),q);
        }
        public UFrame Mount=>Compose(Compose(fh.Frame,hp.Frame),Inverse(sp.Frame));
        static ArmModel instance;
        public static ArmModel Config=>instance??(instance=JsonUtility.FromJson<ArmModel>(Resources.Load<TextAsset>("ArmModel").text));
        public bool Legal(float[] q)
        {
            if(q?.Length!=7)return false;
            for(int i=0;i<7;i++)if(!(q[i]>=joints[i].lo&&q[i]<=joints[i].hi))return false;
            return true;
        }
    }

    // Solve for the flange, never for an independently movable palm.
    public sealed class DexArm
    {
        public static float[] Seed()=>new[]{-.40934496f,-1.0199395f,.83649357f,-1.65415231f,.31345032f,.4474135f,.02364271f};
        public readonly ArmModel model=ArmModel.Config;
        public readonly UFrame[] links=new UFrame[7];
        public readonly Vector3[] axes=new Vector3[7];
        readonly UFrame[] origins=new UFrame[7];
        public readonly UFrame mount;
        readonly Vector3 shoulderCenter, rollAxis, toolOffset;
        readonly float maxReach;
        public float ReachExcessM { get; private set; }
        public UFrame root;
        public UFrame palm;
        public DexArm()
        {
            root=new UFrame(ArmModel.Vec(model.bench),Quaternion.identity);
            mount=model.Mount;
            for(int i=0;i<7;i++)origins[i]=model.joints[i].Frame;
            var pitch = ArmModel.Vec(model.joints[0].axis).normalized;
            var hub = Vector3.Project(origins[1].position, pitch);
            shoulderCenter = origins[0].position + origins[0].rotation * hub;
            maxReach = (origins[1].position - hub).magnitude + PairReach(2) + PairReach(4);
            rollAxis = ArmModel.Vec(model.joints[6].axis).normalized;
            toolOffset = Quaternion.Inverse(origins[6].rotation) * origins[6].position;
        }

        // Conservative upper bound for two adjacent links joined by a hinge:
        // their axial components add, their radial components can at best align.
        float PairReach(int i)
        {
            Vector3 axis = ArmModel.Vec(model.joints[i].axis).normalized;
            Vector3 a = Quaternion.Inverse(origins[i].rotation) * origins[i].position;
            Vector3 b = origins[i+1].position;
            float axial = Vector3.Dot(axis, a + b);
            float radial = Vector3.ProjectOnPlane(a, axis).magnitude + Vector3.ProjectOnPlane(b, axis).magnitude;
            return Mathf.Sqrt(axial * axial + radial * radial);
        }

        // Even granting unrestricted wrist roll, the wrist centre must
        // intersect the shoulder reach ball. Passing is only a necessary test.
        float OutsideReach(UFrame flange)
        {
            Vector3 pivot = root.position + root.rotation * shoulderCenter;
            Vector3 local = Quaternion.Inverse(flange.rotation) * (flange.position - pivot);
            float axial = Vector3.Dot(rollAxis, local - toolOffset);
            float radial = Vector3.ProjectOnPlane(local, rollAxis).magnitude -
                           Vector3.ProjectOnPlane(toolOffset, rollAxis).magnitude;
            return Mathf.Sqrt(axial * axial + radial * radial) - maxReach;
        }
        public UFrame FK(float[] q)
        {
            var f=root;
            for(int i=0;i<7;i++)
            {
                f=ArmModel.Compose(f,origins[i]);
                var a=ArmModel.Vec(model.joints[i].axis);
                axes[i]=f.rotation*a;
                f.rotation=(f.rotation*Quaternion.AngleAxis(q[i]*Rad2Deg,a)).normalized;
                links[i]=f;
            }
            return palm=ArmModel.Compose(f,mount);
        }
        public static Vector3 Log(Quaternion q)
        {
            var u=new Vector3(q.x,q.y,q.z);
            var l=u.magnitude;
            return l<1e-10f?Vector3.zero:u*(Sign(q.w)*2*Atan2(l,Abs(q.w))/l);
        }
        public static float Angle(Quaternion a,Quaternion b)=>Log(a*Quaternion.Inverse(b)).magnitude*Rad2Deg;
        readonly double[,] J=new double[6,7],A=new double[6,7];
        readonly double[] dq=new double[7];
        public int iterations;
        public float residual,angular;
        // Left damped pseudoinverse gives a minimum-increment redundancy policy.
        public bool Solve(UFrame target,float[] q,int locks=0)
        {
            var goal=ArmModel.Compose(target,ArmModel.Inverse(mount));
            ReachExcessM = Mathf.Max(0f, OutsideReach(goal));
            // Include the original position and orientation solver tolerances.
            if (ReachExcessM > .000015f + toolOffset.magnitude * (.003f * Deg2Rad) + .000002f)
            {
                iterations = 0;
                FK(q);
                residual = Vector3.Distance(goal.position, links[6].position);
                angular = Angle(goal.rotation, links[6].rotation);
                return false;
            }
            for(iterations=0;iterations<=48;iterations++)
            {
                FK(q);
                var d=goal.position-links[6].position;
                var w=Log(goal.rotation*Quaternion.Inverse(links[6].rotation));
                residual=d.magnitude;angular=w.magnitude*Rad2Deg;
                if(residual<.0000006f&&angular<.0002f)return true;
                if(iterations==48||locks==127||!Retarget.Finite(d)||!Retarget.Finite(w))break;
                const double scale=.13;
                for(int i=0;i<7;i++)
                {
                    var jnt=model.joints[i];
                    bool outward=iterations>0&&(q[i]<=jnt.lo+.000001f&&dq[i]<0||q[i]>=jnt.hi-.000001f&&dq[i]>0);
                    var axis=(locks&(1<<i))==0&&!outward?axes[i]:Vector3.zero;
                    var p=Vector3.Cross(axis,links[6].position-links[i].position);
                    for(int k=0;k<3;k++){J[k,i]=p[k];J[k+3,i]=axis[k]*scale;}
                }
                // (JJ' + lambda²I) is SPD even at full extension.
                for(int i=0;i<6;i++)
                {
                    for(int k=0;k<6;k++)
                    {
                        double v=i==k?.000009:0;
                        for(int j=0;j<7;j++)v+=J[i,j]*J[k,j];
                        A[i,k]=v;
                    }
                    A[i,6]=i<3?d[i]:w[i-3]*scale;
                }
                for(int i=0;i<6;i++)
                {
                    double div=A[i,i];
                    for(int k=i;k<=6;k++)A[i,k]/=div;
                    for(int j=0;j<6;j++)if(i!=j)
                    {
                        double m=A[j,i];
                        for(int k=i;k<=6;k++)A[j,k]-=m*A[i,k];
                    }
                }
                double norm=0;
                for(int i=0;i<7;i++)
                {
                    double v=0;
                    for(int k=0;k<6;k++)v+=J[k,i]*A[k,6];
                    dq[i]=v;norm+=v*v;
                }
                for(int i=0;i<7;i++)if((locks&(1<<i))==0)
                {
                    var m=model.joints[i];
                    q[i]=Clamp(q[i]+(float)(dq[i]/Math.Max(1,Math.Sqrt(norm)/.38)),m.lo,m.hi);
                }
            }
            return residual<.000015f&&angular<.003f&&model.Legal(q);
        }
    }
}
