using System;
using System.IO;
using System.Linq;
using Neuralife.Integration;
using NUnit.Framework;

public class ArmCapacityTests
{
    [Test] public void ReplayProfilesAndAblate()
    {
        using var file=new StreamWriter(Path.Combine(Arm7Tests.Root,"adapt.csv"));
        file.WriteLine("pattern,repeat,trial,ability,version,prior,next,reason");
        foreach(int direction in new[]{0,-1,1}){
            string last="";
            for(int rep=0;rep<2;rep++){
                var p=new ArmCapacity{task="cup",ability="engineering",posture="seat",side=0};
                string trace="";
                for(int i=0;i<8;i++){
                    float strength=.71f+direction*(i-3)*.074f;float old=p.cap;
                    var observed=BStudy.Example(0,60,strength,20);
                    var score=observed.measures[0];
                    string why=p.Commit(LearningMode.Adaptive,p.Key,true,true,true,score.complete,score.peakMm<21,false);
                    file.WriteLine(FormattableString.Invariant($"{direction},{rep},{i},{strength:R},{p.version},{old:R},{p.cap:R},{why}"));
                    trace+=p.cap.ToString("R")+"|";
                    Assert.AreEqual("frozen",p.Commit(LearningMode.Fixed,p.Key,true,true,true,true,true,false));
                    Assert.AreEqual("frozen",p.Commit(LearningMode.Adaptive,p.Key,true,false,true,true,true,false));
                }
                if(rep>0)Assert.AreEqual(last,trace);
                last=trace;float before=p.cap;
                p.Commit(LearningMode.Adaptive,p.Key,true,true,true,false,false,true);
                Assert.GreaterOrEqual(p.cap,before);p.Undo();Assert.AreEqual(before,p.cap);p.Reset();Assert.AreEqual(.55f,p.cap);
            }
        }
        var model=new ArmCapacity{side=0};var healthy=BStudy.Example(0,60,.995f,20);
        Assert.IsTrue(model.Calibrate(healthy.paths[0],0,true,true));
        Assert.IsFalse(model.Calibrate(healthy.paths[0],1,true,true));
        using var cal=new StreamWriter(Path.Combine(Arm7Tests.Root,"calibration.csv"));
        cal.WriteLine("axis,range,jitter,speed,arrivalMs,returnMs");
        for(int i=0;i<23;i++)cal.WriteLine(FormattableString.Invariant($"{i},{model.range[i]:R},{model.noise[i]:R},{model.speed[i]:R},{model.arrival[i]},{model.returnMs[i]}"));
        using var ab=new StreamWriter(Path.Combine(Arm7Tests.Root,"ablation.csv"));
        ab.WriteLine("strength,ms,stage,complete,unionMs,peakMm");
        foreach(var dt in new[]{10,50})foreach(var strength in new[]{.28f,.53f,.92f})for(int step=0;step<=5;step++){
            var solver=model.Start(step==0?LearningMode.Off:LearningMode.Fixed);solver.Stage=step;
            if(step==5)solver.Cap=.52f;
            var m=ArmTrials.Run(BWearSample.Capture(false,dt),strength,"pause",2170,2480,null,solver).scores[3];
            ab.WriteLine(FormattableString.Invariant($"{strength:R},{dt},{step},{m.complete},{m.interventionMs},{m.peakMm:R}"));
        }
    }
}
