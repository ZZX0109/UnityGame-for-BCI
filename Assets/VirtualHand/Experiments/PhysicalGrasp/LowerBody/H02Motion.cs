using System;
using UnityEngine;

namespace Neuralife.LowerLimb
{
    // Reference commands only. Solvers and visual rigs own the actual joint pose.
    public struct H02Frame
    {
        public BodyCommand command;
        public bool ik, lockLeft, lockRight;
        public Vector3 leftOffset, rightOffset;
        public float travel;
    }

    public static class H02Motion
    {
        public const int Count=14;
        static readonly string[] Names={
            "stand","sit","sitToStand","singleLift","hipFlexExtend","hipAbductAdduct",
            "hipRotate","kneeFlexExtend","ankleFlexExtend","ankleInvertEvert","squat",
            "walk","cross","limits"
        };

        public static string Name(int index)=>Names[index];

        public static H02Frame Sample(int index,float t,bool right=false)
        {
            if(index<0||index>=Count)throw new ArgumentOutOfRangeException(nameof(index));
            if(!float.IsFinite(t))throw new ArgumentOutOfRangeException(nameof(t));
            t=Mathf.Clamp01(t);
            float u=Mathf.SmoothStep(0,1,t);
            float cycle=Mathf.SmoothStep(0,1,1-Mathf.Abs(2*t-1));
            var frame=new H02Frame{lockLeft=right,lockRight=!right};
            var limb=new LimbCommand();
            switch(index)
            {
                case 0:
                    frame.lockLeft=frame.lockRight=true;
                    return frame;
                case 1: case 2: case 10:
                    // Same sagittal posture convention as the LL01 motion presets.
                    bool squat=index==10;
                    float progress=index==1?1:index==2?1-u:cycle;
                    float bend=(squat?124:90)*progress;
                    float arch=4*progress*(1-progress);
                    float ankle=(squat?22*progress:0)+10*arch;
                    limb.flex=bend-ankle;limb.knee=bend;limb.dorsiflex=ankle;
                    frame.command.left=frame.command.right=limb;
                    frame.command.trunkDegrees.x=(squat?28*progress:0)+22*arch;
                    frame.lockLeft=frame.lockRight=true;
                    return frame;
                case 3: limb.flex=limb.knee=75*cycle;break;
                case 4: limb.flex=Mathf.Lerp(-25,105,cycle);limb.knee=55;break;
                case 5: limb.flex=42;limb.knee=50;limb.abduct=Mathf.Lerp(-20,45,cycle);break;
                case 6: limb.flex=48;limb.knee=62;limb.external=Mathf.Lerp(-35,45,cycle);break;
                case 7: limb.flex=55;limb.knee=130*cycle;break;
                case 8: limb.flex=limb.knee=50;limb.dorsiflex=Mathf.Lerp(-45,25,cycle);break;
                case 9: limb.flex=limb.knee=50;limb.invert=Mathf.Lerp(-18,30,cycle);break;
                case 11:
                    frame.ik=true;
                    frame.leftOffset=LowerLimbLab.TreadmillStep(t,.085f,.72f,1);
                    frame.rightOffset=LowerLimbLab.TreadmillStep(t+.5f,.085f,.72f,1);
                    frame.lockLeft=Mathf.Repeat(t,1)<=.5f;
                    frame.lockRight=Mathf.Repeat(t+.5f,1)<=.5f;
                    frame.travel=t*.72f;
                    return frame;
                case 12:
                    // Move the free foot in front of the support leg before crossing.
                    limb.flex=42*cycle;limb.knee=32*cycle;limb.abduct=-20*cycle;
                    break;
                case 13:
                    // Deliberate knee over-command. Other channels reach their endpoints.
                    limb.flex=45;limb.knee=200*u;limb.forefoot=Mathf.Lerp(-20,55,u);
                    break;
            }
            if(right)frame.command.right=limb;
            else frame.command.left=limb;
            return frame;
        }
    }
}
