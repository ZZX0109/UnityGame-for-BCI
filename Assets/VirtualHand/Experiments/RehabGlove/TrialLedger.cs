using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    // A new pair advances only the shorter continuous timeline. Never reuse time over a break.
    public sealed class BimanualClock
    {
        double cursor;
        bool started;
        public void Reset()=>started=false;
        public double Advance(double a,double b)
        {
            if(!double.IsFinite(a)||!double.IsFinite(b)){ Reset(); return 0; }
            if(!started)
            {
                cursor=a>b?a:b;
                started=true;
                return 0;
            }
            double through=a<b?a:b;
            if(through<=cursor)return 0;
            double dt=through-cursor;
            cursor=through;
            return dt;
        }
    }

    public sealed class TrialLedger
    {
        public sealed class Trial
        {
            public int id,target=-1,spillDigit=-1;
            public double open,begin,qualified=-1,release=-1,end,held,weight,sum,squares,spill,spillAt=-1;
            public string outcome;
            public readonly float[] min=new float[5],max=new float[5],reference=new float[5];
            // Continue observing after qualification, until the first sample outside the target.
            public double exit=-1,afterQualified;
            public double Opening=>release>=exit && exit>=0 ? release-exit : double.NaN;
            public double Spread(int j)=>max[j]-min[j];
            public int intervals;
            public double Deviation=>intervals>=2 && weight>0?Math.Sqrt(Math.Max(0,squares/weight-Math.Pow(sum/weight,2))):double.NaN;
            public string Csv()
            {
                string V(double n)=>n<0||!double.IsFinite(n)?"":n.ToString("R",CultureInfo.InvariantCulture);
                return string.Join(",",id,target,V(open),V(begin),V(qualified),V(release),V(end),outcome,V(held),V(Deviation),
                    V(Spread(0)),V(Spread(1)),V(Spread(2)),V(Spread(3)),V(Spread(4)),target<0?"":V(spill),spillDigit,V(spillAt),V(exit),V(afterQualified),V(Opening),V(weight),V(weight>0?sum/weight:double.NaN));
            }
        }
        public const string Header="trial,target,open_s,attempt_s,qualified_s,release_s,end_s,outcome,hold_s,sd,thumb,index,middle,ring,little,maxOther,digit,when_s,exit_s,post_qualified_hold_s,opening_s,continuous_window_s,window_mean";
        public readonly List<Trial> Rows=new();
        public Trial Current {get;private set;}
        public double Last {get;private set;}
        public int Number=>Current?.id??Rows.Count;
        public double Paired,JointHold;
        double ready;
        readonly float[] reference=new float[5];
        public void Observe(GloveFrame sample,Phase before,bool open,bool good,int target,double dt)
        {
            var v=sample.Bend;
            Last=sample.TimeS;
            if((before==Phase.Open||before==Phase.Approach)&&open&&Current==null)
            {ready=Last;Array.Copy(v,reference,5);}
            if(before==Phase.Approach && Current==null && (!open||good))
            {
                Current=new Trial{id=Rows.Count+1,open=ready,begin=Last,target=target};
                Array.Copy(reference,Current.reference,5);Array.Copy(reference,Current.min,5);Array.Copy(reference,Current.max,5);
            }
            var t=Current;
            if(t==null)return;
            for(int i=0;i<5;i++)
            {
                t.min[i]=Math.Min(t.min[i],v[i]);t.max[i]=Math.Max(t.max[i],v[i]);
                double change=Math.Abs(v[i]-t.reference[i]);
                if(target>=0 && i!=target && change>t.spill){t.spill=change;t.spillDigit=i;t.spillAt=Last;}
            }
            bool continuing=before==Phase.Release && t.exit<0;
            if(continuing&&!good)t.exit=Last;
            if((before==Phase.Hold || continuing) && good && dt>0)
            {
                double x=target>=0?v[target]:ExerciseSession.Mean(v);
                t.intervals++;
                if(continuing)t.afterQualified+=dt;
                t.held+=dt;t.weight+=dt;t.sum+=dt*x;t.squares+=dt*x*x;
            }
        }
        public void End(string reason)
        {
            if(Current==null)return;
            Current.end=Last;Current.outcome=reason;
            Rows.Add(Current);Current=null;
        }
        public void ResetSegment()
        {
            if(Current==null)return;
            Current.weight=Current.sum=Current.squares=0;
            Current.intervals=0;
        }
    }
}
