using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    public static class RightHandSnapshot
    {
        public static bool CopyRight(this BareHandTrackingSource source,Vector3[] points,bool[] valid,out int frame,out double time)
        {
            var x=source.Right;
            frame=x.ReceivedFrame; time=x.UpdatedAt;
            if(points?.Length!=BareHandJointFrame.JointCount || valid?.Length!=points.Length) return false;
            for(int i=0;i<points.Length;i++)
            {
                valid[i]=x.TryGetJoint(XRHandJointIDUtility.FromIndex(i),out var p);
                points[i]=valid[i]?p.position:Vector3.zero;
            }
            return x.IsTracked;
        }
    }
}
