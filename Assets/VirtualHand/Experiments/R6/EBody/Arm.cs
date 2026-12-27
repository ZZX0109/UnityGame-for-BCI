using UnityEngine;
namespace Neuralife.R6
{
    public static class Arm
    {
        public static bool Solve(Vector3 shoulder, Vector3 target, Vector3 pole,
            float a, float b, out Vector3 elbow, out Vector3 wrist)
        {
            elbow=wrist=Vector3.zero;
            Vector3 delta=target-shoulder;
            if (!(a>.04f && b>.04f && a<1 && b<1 && delta.sqrMagnitude<100 && pole.sqrMagnitude<100)) return false;
            Vector3 axis=delta.magnitude>1e-5f?delta.normalized:Vector3.forward;
            Vector3 bend=Vector3.ProjectOnPlane(pole,axis);
            if(bend.sqrMagnitude<1e-8f) bend=Vector3.Cross(axis,Mathf.Abs(axis.y)<.8f?Vector3.up:Vector3.right);
            float low=Mathf.Sqrt(a*a+b*b+2*a*b*Mathf.Cos(155*Mathf.Deg2Rad));
            float d=Mathf.Clamp(delta.magnitude,low,a+b);
            float x=(d*d+a*a-b*b)/(2*d);
            elbow=shoulder+x*axis+Mathf.Sqrt(Mathf.Max(0,a*a-x*x))*bend.normalized;
            wrist=shoulder+d*axis;
            return Vector3.Distance(wrist,target)<=.02f;
        }
    }
}
