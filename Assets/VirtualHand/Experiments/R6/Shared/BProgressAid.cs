using System;
using UnityEngine;

namespace Neuralife.Integration
{
    // One controller per simulated trial. Progress is estimated from the previous
    // movement after subtracting the delivered assist, not from future targets.
    public sealed class BProgressAid
    {
        readonly int delay;
        readonly float[] motion=new float[23], previousAid=new float[23], level=new float[23];
        readonly int[] behind=new int[23];
        readonly bool[] engaged=new bool[23];
        readonly bool[] recovery=new bool[3];
        bool permitted,carrying;
        Vector3 separation;
        public BProgressAid(int dwellMs)
        {
            if(dwellMs<20||dwellMs>500||dwellMs%10!=0)throw new ArgumentOutOfRangeException(nameof(dwellMs));
            delay=dwellMs/10;
        }
        public void Begin(int phase,int pads,bool held,bool open,bool released,
                          float previousSlip=0,Vector3 previousSeparation=default)
        {
            int fingers=0;
            for(int i=1;i<5;i++)fingers+=(pads>>i)&1;
            bool support=held&&(pads&1)!=0&&fingers>=3;
            carrying=phase>=5&&phase<=7&&support;
            permitted=!open&&!released&&phase>=2&&phase<=7&&(phase<5||support);
            // Near the 4 mm loss boundary, a new coarse input can pull the wrist
            // farther than the cup can follow. Only slow outward motion, never
            // add a force, constrain an opening command or overwrite the cup.
            separation=carrying&&permitted&&previousSlip>=.0035f?previousSeparation:Vector3.zero;
        }
        public float Gain(int i,float error,float lastError,float moved,bool allow)
        {
            if(!permitted||!allow||lastError*error<0)
            {
                if(i<3)recovery[i]=false;
                behind[i]=0;level[i]=motion[i]=previousAid[i]=0;engaged[i]=false;
                return 0;
            }
            float enter=i<3?.0018f:.017f;
            float exit=i<3?.0007f:.006f;
            float distance=Mathf.Abs(error);
            if(Mathf.Abs(lastError)>exit)
            {
                float progress=Mathf.Clamp((moved-previousAid[i])/lastError,-.2f,.25f);
                motion[i]=Mathf.Lerp(motion[i],progress,.45f);
            }
            else motion[i]=0;
            // A descending wrist with confirmed support has less time to settle than
            // unconstrained reaching. Never delay or override a release command.
            bool lowering=carrying&&i==1&&error<0;
            // With support, a near-stationary wrist may lag a moving target before
            // crossing the entry threshold. Count only sustained error outside the
            // exit band. A small residual alone must never turn assistance on.
            bool stationaryWrist=carrying&&i<3&&motion[i]<.025f;
            bool lag=(distance>enter&&motion[i]<(lowering?.090f:.078f))||
                     (stationaryWrist&&distance>exit);
            behind[i]=lag?behind[i]+1:0;
            if(behind[i]>=delay&&distance>enter)engaged[i]=true;
            if(distance<exit||motion[i]>(lowering?.097f:.09f))engaged[i]=false;
            // Keep the first increment gentle. With continued lack of voluntary
            // progress, reach the same cap faster, within BCup's axis budget.
            float rise=stationaryWrist&&level[i]>0?.11f:.055f;
            level[i]=Mathf.MoveTowards(level[i],engaged[i]?.55f:0f,engaged[i]?rise:.09f);
            if(i<3&&carrying&&engaged[i])recovery[i]=true;
            return level[i];
        }
        // Keep the simulated wrist inside the existing per-axis slew budget during
        // catch-up. Only after sustained lag while carrying, never during withdrawal.
        public bool LimitRecovery(int i,float active)
        {
            if(i>=3||!carrying||!permitted)return false;
            if(!recovery[i]&&active*separation[i]<=0)return false;
            if(Mathf.Abs(active)>.16f/18)return true;
            if(!engaged[i]&&level[i]<=0&&Mathf.Abs(active)<.08f/18)recovery[i]=false;
            return false;
        }
        public void Delivered(int i,float amount){previousAid[i]=amount;}
    }
}
