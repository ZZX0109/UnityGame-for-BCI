using System;
using UnityEngine;

namespace Neuralife.G2
{
    // Relative bend only. No vendor units, no connection to an actuator.
    [Serializable]
    public sealed class R2Response
    {
        public string provenance="SIM";
        public float[] requested, simulatedInput, simulatedBend;
        public string fault;
    }

    public sealed class R2GloveBench
    {
        readonly float[] y=new float[5];
        readonly float[] end;
        double previous=-1;
        string trip;

        public R2GloveBench(float[] endpoints=null)
        {
            end=endpoints==null?new[]{.72f,.72f,.72f,.72f,.72f}:(float[])endpoints.Clone();
            if(end.Length!=5 || Array.Exists(end,x=>!float.IsFinite(x)||x<0||x>1))
                throw new ArgumentOutOfRangeException(nameof(endpoints));
        }

        public void Reset()
        {
            previous=-1;
            trip=null;
            Array.Clear(y,0,y.Length);
        }

        public R2Response Tick(double time,string intent,int validMask=31,bool connected=true)
        {
            if(!connected) trip??="offline";
            if(validMask!=31) trip??="channel";
            double delta=previous<0?0:time-previous;
            if(!double.IsFinite(time)||time<0 || previous>=0 && (delta<=0 || delta>.150000001)) trip??="clock";
            bool close=intent=="CLOSE"||intent=="HOLD";
            if(intent=="STOP") trip??="stop";
            if(!close && intent!="REST" && intent!="OPEN" && intent!="REJECT") trip??="intent";
            if(trip!=null) return new R2Response{fault=trip};
            previous=time;
            var row=new R2Response{requested=new float[5],simulatedInput=new float[5]};
            float gain=(float)(1-Math.Exp(-delta/.4));
            for(int i=0;i<5;i++)
            {
                float target=row.requested[i]=close?end[i]:0;
                float u=row.simulatedInput[i]=Mathf.Clamp01(target+.4f*(target-y[i]));
                y[i]+=gain*(u-y[i]);
            }
            row.simulatedBend=(float[])y.Clone();
            return row;
        }
    }
}