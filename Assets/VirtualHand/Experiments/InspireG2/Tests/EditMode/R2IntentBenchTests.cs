using Neuralife.VirtualHand;
using UnityEngine;
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Neuralife.G2.Tests
{
    public class R2IntentBenchTests
    {
        [Test] public void FingerFaultAndLossStayLatched()
        {
            Assert.Throws<ArgumentOutOfRangeException>(()=>new R2GloveBench(new[]{0,0,0,float.NaN,1}));
            var b=new R2GloveBench(new[]{1f,.7f,.3f,0f,0f});
            b.Tick(0,"REST");
            var first=b.Tick(.1,"CLOSE");
            Assert.Greater(first.simulatedBend[0],first.simulatedBend[1]);
            Assert.AreEqual(0,first.simulatedBend[3]);
            Assert.Less(first.simulatedBend[0],first.requested[0]);
            Assert.AreEqual("channel",b.Tick(.12,"HOLD",27).fault);
            Assert.IsNull(b.Tick(.14,"CLOSE").simulatedInput);
            b.Reset();
            Assert.IsNull(b.Tick(.2,"REST").fault);
            Assert.AreEqual("clock",b.Tick(.4,"CLOSE").fault);
            b.Reset();
            Assert.AreEqual("offline",b.Tick(.5,"CLOSE",31,false).fault);
            Assert.IsNull(b.Tick(.52,"CLOSE").simulatedBend);
        }

        [Test,Explicit("Uses generated R2_INPUTS clips and a local evidence directory")]
        public void MatchedVirtualBench()
        {
            var root=Environment.GetEnvironmentVariable("NEURALIFE_R2_INPUTS");
            var dest=Environment.GetEnvironmentVariable("NEURALIFE_R2_SCREEN");
            var model=Mechanism.Load();
            var replay=new R2Replay();
            string[] sources={"SIM","FAULT","CUE","PRED"};
            string[] tasks={"PourMilk","CutPotato","UnscrewLid","CapPen","CarryTray"};
            int completed=0;
            for(int source=0;source<4;source++)
            for(int task=0;task<5;task++)
            {
                string file=Path.Combine(root,sources[source],tasks[task]+".csv");
                replay.Begin(task,source+1,file);
                Assert.AreEqual("REST",replay.Command,replay.Error);
                var session=new Session(model);
                var setup=new Setup();
                double[] err=new double[13],glove=new double[5];
                int count=0,closed=0;
                for(int i=0;i<=24001;i++)
                {
                    double t=i*.025;
                    bool active=replay.Advance(t);
                    var sample=new Sample{time=t,frame=i,source="MANUAL",
                        intentSource=replay.Source,intentCommand=replay.Command,
                        manual=active?Inputs.Pinch(.72f):new float[13]};
                    var row=session.Run(sample,t,true,setup);
                    Assert.True(row.target.valid && row.feedback.valid,row.target.reason);
                    Assert.True(model.Legal(row.target.q) && model.Legal(row.feedback.q));
                    if(replay.Command=="STOP")
                    {
                        Assert.IsFalse(active);
                        Assert.AreEqual("stop",row.glove.fault);
                        break;
                    }
                    Assert.IsNull(row.glove.fault);
                    for(int j=0;j<13;j++)
                        err[j]+=Math.Abs(row.target.q[j]-row.feedback.q[j])*Mathf.Rad2Deg;
                    for(int j=0;j<5;j++)
                        glove[j]+=Math.Abs(row.glove.requested[j]-row.glove.simulatedBend[j]);
                    if(active)closed++;
                    count++;
                }
                Assert.AreEqual("STOP",replay.Command);
                Assert.AreEqual("回放结束",replay.Error);
                Assert.Greater(closed,0,sources[source]);
                var metrics=new BenchError{source=sources[source],task=tasks[task],steps=count,active=closed,
                    rh5_sim_mae_deg=err.Select(x=>x/count).ToArray(),glove_sim_mae_01=glove.Select(x=>x/count).ToArray()};
                File.WriteAllText(Path.Combine(dest,"bench-"+metrics.source+"-"+metrics.task+".json"),JsonUtility.ToJson(metrics));
                completed++;
            }
            Assert.AreEqual(20,completed);
        }

        [Serializable] public class BenchError
        {
            public string source,task;
            public int steps,active;
            public double[] rh5_sim_mae_deg,glove_sim_mae_01;
        }
    }
}