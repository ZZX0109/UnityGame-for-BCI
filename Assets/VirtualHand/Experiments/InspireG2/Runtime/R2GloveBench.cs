using System;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.RehabGlove;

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

    public sealed class R2GloveBench : Neuralife.VirtualHand.RehabGlove.IGloveDataSource
    {
        readonly float[] y=new float[5];
        readonly float[] end;
        double previous=-1;
        string trip;
        GloveFrame latest;
        long seq;
        public string Name=>"R2GloveBench/SIM";
        public bool IsConnected {get;private set;}=true;
        public GloveProvenance Provenance=>GloveProvenance.Estimated;
        public void Connect() { Reset(); IsConnected=true; }
        public void Disconnect() { IsConnected=false; trip="offline"; latest=null; }
        public bool TryReadFrame(SeatedHandSide hand,double timeS,out GloveFrame frame)
        {
            frame=null;
            if(!IsConnected || trip!=null || hand!=SeatedHandSide.Right || latest==null ||
               !double.IsFinite(timeS) || timeS!=latest.TimeS) return false;
            frame=latest.Clone();
            return true;
        }

        public R2GloveBench(float[] endpoints=null)
        {
            end=endpoints==null?new[]{.72f,.72f,.72f,.72f,.72f}:(float[])endpoints.Clone();
            if(end.Length!=5 || Array.Exists(end,x=>!float.IsFinite(x)||x<0||x>1))
                throw new ArgumentOutOfRangeException(nameof(endpoints));
        }

        public void Reset()
        {
            previous=-1; latest=null; seq=0;
            trip=null;
            Array.Clear(y,0,y.Length);
        }

        public R2Response Tick(double time,string intent,int validMask=31,bool connected=true,float[] bends=null)
        {
            if(bends!=null && (bends.Length!=5 || Array.Exists(bends,b=>!float.IsFinite(b)||b<0||b>1)))
                trip??="bend";
            if(!IsConnected||!connected) trip??="offline";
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
                float target=row.requested[i]=close?(bends==null?end[i]:bends[i]):0;
                float u=row.simulatedInput[i]=Mathf.Clamp01(target+.4f*(target-y[i]));
                y[i]+=gain*(u-y[i]);
            }
            row.simulatedBend=(float[])y.Clone();
            latest=GloveFrame.Neutral(SeatedHandSide.Right,time,Provenance,Name);
            latest.Sequence=seq++;
            latest.ReceivedS=time;
            latest.Bend=(float[])y.Clone();
            latest.Role="simulation";
            return row;
        }
    }
}