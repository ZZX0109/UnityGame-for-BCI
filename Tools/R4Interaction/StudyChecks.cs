using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Geometry and support are synthetic inputs to the production rules.
    // No IK, measured trajectories or patient outcomes are represented.
    static void StudyBatch(string root,string revision)
    {
        for(int trial=1;trial<=8;trial++)
        {
            var items=Item.Layout(2,17);
            var log=new Trace(revision,17,"双杯","Visual",.02,"fixture",2,items:items,motion:true);
            var hints=new HintObserver(log,FeedbackMode.Visual,.02);
            int step=0;
            var states=new[]{new Transfer(),new Transfer()};
            var edges=new List<string>();
            for(int i=0;i<2;i++)
            {
                var t=states[i];
                int id=items[i].Id, side=i+1, duration=80+trial*4+i*8;
                bool slip=i==1 && (trial==1 || trial==6);
                for(int j=0;j<duration+30;j++)
                {
                    ++step;
                    bool held=j>=6 && j<duration;
                    double u=Math.Clamp((j-10.0)/(duration-15),0,1);
                    float x=items[i].X*(float)(.5+.5*Math.Cos(Math.PI*u));
                    float y=(float)(.055*Math.Sin(Math.PI*u));
                    float z=.14f+(float)((.008+.002*trial)*Math.Sin(2*Math.PI*u));
                    int open=duration-((trial+i)%4);
                    bool closing=held && (j<open || slip);
                    var s=new Observation{FixedStep=step,Owner=held?side:0,Fresh=true,Bound=held,
                        IntendedRelease=!slip && j>=open,Touch=j>=3 && j<duration,
                        X=x,Z=z,Raised=y>.005f,Inside=Math.Abs(x)<.015f && !slip,Supported=!held,Still=!held,
                        Depth=held?.0002f*trial:0};
                    edges.Clear();
                    t.Step(s,items[i].SettleSteps,edges.Add);
                    foreach(var edge in edges)
                        log.ObjectEvent(step,edge,t,side,id,0,0,0,0,reference:id);
                    log.Motion(step,t,id,0,x,y,z);
                    for(int zone=0;zone<6;zone++)
                    {
                        bool near=j>=3+zone && j<duration+1;
                        hints.Observe(step,new PatchSample{Side=side,Id=id,Zone=zone,Held=held,
                            Dropped=t.DroppedBy(side,false),Gap=near?-.00015f*(6-zone):.02f,
                            Slip=slip && j>=duration-8?.0022f:0});
                    }
                }
                Expect(t.Scored==!slip && t.Drops==(slip?1:0),"synthetic study outcome");
            }
            hints.Stop();
            for(int i=0;i<2;i++) log.ObjectSummary(step,items[i].Id,0,states[i]);
            log.Finish(step,TrialStop.Manual);
            log.Export(Path.Combine(root,trial.ToString("D2")));
        }
    }

    // Same cup and both hands in every trial. Only the giver, sample gaps and
    // final state change. The receiver owns the transition step exclusively.
    static void StudyExchanges(string root,string revision)
    {
        for(int trial=1;trial<=10;trial++)
        {
            int giver=trial==4?2:1;
            var item=Item.Layout(2,17)[0];
            var log=new Trace(revision,17,"exchange","Off",.02,"fixture",1,items:new[]{item},motion:trial!=9);
            var state=new Transfer();
            var edges=new List<string>();
            for(int step=1;step<=34;step++)
            {
                bool held=step<15 || trial==10;
                int side=step<7?giver:3-giver;
                var sample=new Observation{FixedStep=step,Owner=held?side:0,Fresh=true,Bound=held,
                    Raised=held,Inside=step>=12,Still=!held,Supported=!held,X=step*.01f,
                    IntendedRelease=trial!=10 && step>=13,Depth=0};
                edges.Clear();
                state.Step(sample,item.SettleSteps,edges.Add);
                foreach(var edge in edges)
                    log.ObjectEvent(step,edge,state,side,item.Id,0,0,0,0,reference:item.Id);
                bool missing=trial==6 && step>=3 && step<=5 || trial==7 && step>=7 || trial==8;
                log.Motion(step,state,item.Id,0,missing?float.NaN:sample.X,0,0);
            }
            Expect(state.Scored==(trial!=10) && state.Drops==0,"exchange sample coverage affected score");
            log.ObjectSummary(34,item.Id,0,state);
            log.Finish(34,TrialStop.Manual);
            log.Export(Path.Combine(root,trial.ToString("D2")));
        }
    }
}
