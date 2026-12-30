using System.Text;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.UpperLimb;
using UnityEngine;

namespace Neuralife.Integration
{
    // Dedicated B demo. Never replace the host's default TextAsset or user trace files.
    public static class Arm7HandSample
    {
        public const int Rate=24;
        static readonly int[] Sequence={0,1,2,3,4,5,0,6,0,10,11,0};
        public static int Pairs=>(Sequence.Length-1)*Rate+1;

        public static string JsonLines()
        {
            var text=new StringBuilder();
            var from=new float[20];var to=new float[20];var q=new float[20];
            for(int tick=0;tick<Pairs;tick++)
            {
                int segment=Mathf.Min(tick/Rate,Sequence.Length-2);
                H39Motion.Demonstration(Sequence[segment],from);
                H39Motion.Demonstration(Sequence[segment+1],to);
                float t=(float)tick/Rate;
                float phase=Mathf.SmoothStep(0,1,(t-segment)*1.35f);
                for(int j=0;j<20;j++)q[j]=Mathf.Lerp(from[j],to[j],phase);
                for(int hand=0;hand<2;hand++)
                {
                    float sign=hand==0?1:-1;
                    var pose=new UpperLimbJointAngles{
                        shoulderFlexionDeg=23+6*Mathf.Sin(t),shoulderAbductionDeg=13,
                        shoulderRotationDeg=sign*6,elbowFlexionDeg=63+9*Mathf.Sin(t),
                        forearmPronationDeg=sign*18*Mathf.Sin(.7f*t),wristFlexionDeg=6*Mathf.Sin(t)
                    };
                    var data=new UpperLimbMotionFrame{
                        recordType="upper_limb_motion_frame",schemaVersion=3,
                        side=hand==0?SeatedHandSide.Left:SeatedHandSide.Right,
                        provenance=UpperLimbInputProvenance.Simulated,sourceId="B.Arm7.HandSample.Synthetic",
                        timestampS=(double)tick/Rate,elbowFlexionConventionVersion=1,
                        isValid=true,hasPose=true,userInputAngles=pose,finalOutputAngles=pose,
                        jointAngles=pose,finalHandControls20=q
                    };
                    text.AppendLine(JsonUtility.ToJson(data));
                }
            }
            return text.ToString();
        }
    }
}
