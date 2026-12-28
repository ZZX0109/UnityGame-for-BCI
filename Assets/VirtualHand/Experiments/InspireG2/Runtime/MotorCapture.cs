using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Neuralife.G2
{
    public partial class HandSyncLab
    {
        public MotorReport Results { get; private set; }
        string motorFile;
        MotorReport comparison;
        readonly System.Collections.Generic.Queue<double>[] traces = {
            new System.Collections.Generic.Queue<double>(),new System.Collections.Generic.Queue<double>(),
            new System.Collections.Generic.Queue<double>() };
        double[] spectrum;
        int lastScope;
        partial void BeginMotor(MotorSession motor)
        {
            comparison=motor.Task==MotorTask.Assistance?Results:null;
            Results=new MotorReport(motor);
            if((motor.Gate.Origin is "recorded" or "external" or "synthetic") && !string.IsNullOrEmpty(motorFile) &&
                File.Exists(motorFile+".targets.csv"))Results.ReadTargets(motorFile+".targets.csv");
            lastScope=drawnSeq=-1; spectrum=null;looking=false;
            foreach(var q in traces)q.Clear();
        }

        MotorLane LaneSample(int i,float[] requested,float[] actual,LoadTrace load)
        {
            // Four non-thumb MCP channels, or their 0.72 bend equivalents. No averaging of radians and bends.
            double closure=0;
            for(int d=1;d<5;d++)
            {
                int j=d==1?4:4-d;
                closure+=Mathf.Clamp01(i==0?actual[d*4]:i==1?actual[d]/.72f:actual[j]/model.hi[j])*.25;
            }
            var lane=new MotorLane{requested=(float[])requested.Clone(),actual=(float[])actual.Clone(),
                closure=closure,state=closure<.1?"张开":closure>=.9?"闭合":"过渡"};
            if(load!=null)
            {
                lane.grip=load.grip;lane.released=load.released;lane.dropped=load.dropped;
                lane.geometry=load.geometry_valid;
                lane.state=load.geometry_valid?State(load):"几何无效";
                lane.wristMm=load.wrist_m.z*1000;
                if(load.integrated_mm!=null && load.integrated_mm.All(float.IsFinite))
                    lane.penetrationMm=Math.Max(0,-Math.Min(load.min_proxy_gap_mm,load.integrated_mm.Min()));
            }
            return lane;
        }

        partial void ObserveMotor()
        {
            var m=Trial.Motor;
            var p=m.Gate.Last;
            var tick=new MotorTick{ms=Row.t_ms};
            if(!Trial.Stopped)
            {
                tick.lanes=new[]{LaneSample(0,Row.elena_goal,Row.elena,Row.EL),
                    LaneSample(1,Row.glove_goal,Row.glove,Row.G),LaneSample(2,Row.rh5_goal,Row.rh5,Row.RH)};
                if(m.Wrap)tick.wristRequestMm=Trial.Config.handGoal.z*1000;
                if(p?.c3!=null && p.seq!=lastScope)
                {
                    var data=new[]{p.c3,p.c4,p.cz};
                    for(int i=0;i<3;i++)
                    {
                        foreach(double x in data[i])traces[i].Enqueue(x);
                        while(traces[i].Count>p.hz.Value*2)traces[i].Dequeue();
                    }
                    lastScope=p.seq;
                    spectrum=p.power;
                }
            }
            Results.Add(m,tick);
            if(Trial.Stopped && comparison!=null)
            {
                if(Results.PairWith(comparison))motorStatus="已配对相同输入的开关两轮   ·   导出报告查看独立抓握与脱手对照";
                comparison=null;
            }
        }
    }
}
