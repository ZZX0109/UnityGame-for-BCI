using System;
using NUnit.Framework;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Neuralife.G2.Tests
{
    public class ContinuityTests
    {
        Mechanism m;
        [SetUp]public void Init(){m=Mechanism.Load();}
        static Sample Cmd(int n,double t,float v=0)
        {
            var q=new float[13];q[0]=v;
            return new Sample{source="MANUAL",time=t,frame=n,manual=q};
        }

        [TestCase(.149)][TestCase(.150)][TestCase(.151)][TestCase(.300)]
        public void ExplicitLoss(double t)
        {
            foreach(bool offline in new[]{false,true})
            {
                var s=new Session(m);var cfg=new Setup();
                s.Run(Cmd(0,0,.5f),0,false,cfg);
                cfg.offline=offline;
                var v=Cmd(1,.02);if(!offline)v.fault="lost";
                var failed=s.Run(v,.02,false,cfg);
                if(offline){Assert.False(failed.feedback.valid);Assert.AreEqual(0,failed.feedback.stamp);}
                else Assert.False(failed.target.valid);
                cfg.offline=false;
                var restore=s.Run(Cmd(2,t),t,false,cfg);
                Assert.AreEqual(1,restore.segment);
                Assert.AreEqual(0,restore.feedback.q[0]);
                Assert.True(restore.target.valid);
                Assert.AreEqual(0,s.Run(Cmd(3,t+.08),t+.08,false,cfg).feedback.q[0]);
            }
        }
        [Test]public void InterruptedMotionPreservesPositionNotDrive()
        {
            var s=new Session(m);var a=new Setup{delay=0};
            var r=s.Run(Cmd(0,0,.6f),0,false,a);
            Assert.Greater(r.feedback.q[0],0);
            a.delay=.06f;
            var u=s.Run(Cmd(1,.3),.3,false,a);
            Assert.AreEqual("gap",u.boundary);Assert.AreEqual(r.feedback.q,u.feedback.q);
            Assert.False(s.Run(Cmd(1,.6),.6,false,a).target.valid);
        }
        [Test]public void RoundTripAndRejectContradictions()
        {
            string dir="Results/InspireG2/contract/";
            Directory.CreateDirectory(dir);
            string ok=dir+"ok.jsonl";
            var s=new Session(m);
            string[] actions={"select","confirm","open","close","rest"};
            using(var w=new StreamWriter(ok))
            for(int i=0;i<7;i++)
            {
                double t=.25+i*.025;
                if(i<actions.Length)
                {
                    var marker=new Annotation{eventId="evt-"+i,kind=actions[i],item=i,time=t-.001,source="synthetic,offline",trial="T-1",clock="test_clock"};
                    s.Mark(marker);marker.trial="mutated";
                }
                var row=s.Run(Cmd(i,t),t,false,new Setup{fixture=Fixture.Foam,offline=i==5});
                w.WriteLine(JsonUtility.ToJson(row));
            }
            var rows=Recording.Load(ok,m);
            var replay=new Session(m);
            for(int i=0;i<rows.Length;i++)
            {
                var r=replay.Recompute(rows[i],true);
                Assert.AreEqual(rows[i].external,r.external);
                Assert.AreEqual(i<5?1:0,r.annotations.Length);
                if(i<5)
                {
                    var e=r.annotations.Single();
                    Assert.AreEqual("T-1",e.trial);Assert.AreEqual("evt-"+i,e.eventId);
                    Assert.AreEqual(actions[i],e.kind);Assert.AreEqual("test_clock",e.clock);
                    Assert.AreEqual("synthetic,offline",e.source);
                    Assert.AreEqual(.249+i*.025,e.time,1e-10);
                    Assert.AreNotSame(e,rows[i].annotations[0]);
                }
                Assert.AreEqual(rows[i].feedback.q??Array.Empty<float>(),r.feedback.q??Array.Empty<float>());
            }
            Assert.IsEmpty(replay.Run(Cmd(7,.5),.5,false,new Setup()).annotations);
            string csv=dir+"ok.csv";
            string tmp=dir+Guid.NewGuid().ToString("N")+".csv";
            Recording.Csv(tmp,rows);File.Copy(tmp,csv,true);File.Delete(tmp);
            Assert.AreEqual(92,File.ReadAllLines(csv).Length);
            void Bad(string id,int i,Action<Row> mutate)
            {
                var row=JsonUtility.FromJson<Row>(JsonUtility.ToJson(rows[i]));
                mutate(row);
                string path=dir+"bad-"+id+".jsonl";
                File.WriteAllText(path,JsonUtility.ToJson(row)+"\n");
                Assert.Throws<InvalidDataException>(()=>Recording.Load(path,m),id);
            }
            Bad("bilateral",5,r=>r.feedback.bilateral=true);
            Bad("zone",5,r=>r.feedback.zones[0].valid=true);
            Bad("contact",5,r=>r.feedback.contacts[0].valid=true);
            Bad("age",0,r=>r.feedback.stamp=0);
            Bad("future",0,r=>r.feedback.stamp=2);
            Bad("angle",0,r=>r.feedback.q[1]=100);
            Bad("calibration",0,r=>r.calibration.closed=r.calibration.open);
            Bad("marker",0,r=>r.annotations[0].clock="");
            Bad("level",0,r=>r.feedback.zones[0].level=1);
        }
    }
}
