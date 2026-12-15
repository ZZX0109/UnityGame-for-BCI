using System;
using System.IO;
using UnityEngine;
using NUnit.Framework;

namespace Neuralife.G2.Tests
{
    public class AuditFailures
    {
        Mechanism m;
        [SetUp]public void Init(){m=Mechanism.Load();}
        static Sample Command(int i,double t,float v=0)
        {
            var q=new float[13];q[0]=v;
            return new Sample{source="MANUAL",manual=q,time=t,frame=i};
        }
        [Test] public void EdgeCounterexample()
        {
            var q=new float[13];q[4]=.60f;q[5]=.15f;q[9]=.77f;
            var fk=new FK(m);fk.Set(q);
            var b=new Bench(m);var s=new Setup{fixture=Fixture.Foam};
            b.Tick(new Target{valid=true,q=q},0,s);
            Assert.AreEqual(.001603f,b.Separation(fk.pad[1],s),.00001f);
        }
        [Test] public void DeepFlex()
        {
            var map=new Retarget(m);
            foreach(float a in new[]{89f,91f})
            {
                var h=Inputs.Human(0,0,.2f);
                var p=h.points;
                Vector3 Ray(float deg)=>Quaternion.AngleAxis(-deg,Vector3.right)*Vector3.up;
                p[8]=p[7]+Ray(a)*.043f;p[9]=p[8]+Ray(a+60)*.025f;p[10]=p[9]+Ray(a+80)*.018f;
                map.Reset();
                Assert.True(map.Map(h,0,false).valid);
                Assert.AreEqual(60,map.raw[9]*Mathf.Rad2Deg,.01);
            }
        }
        [Test] public void SameSampleCannotCollapseOpening()
        {
            var a=new Retarget(m);var h=Inputs.Clip(0);
            var first=a.Map(h,0,true);
            a.cal.Capture(0,a.raw,first.ratio);
            a.cal.Capture(4,a.raw,first.ratio);
            a.Reset();var r=a.Map(h,0,true);
            Assert.AreEqual(first.desired,r.desired,.00001);
        }
        [TestCase(.149,true)][TestCase(.150,true)][TestCase(.151,false)][TestCase(.300,false)]
        public void SilentGap(double t,bool continuous)
        {
            var s=new Session(m);var cfg=new Setup();
            s.Run(Command(0,0,.5f),0,false,cfg);
            var y=s.Run(Command(1,t),t,false,cfg).feedback;
            Assert.AreEqual(continuous?.2f:0,y.q[0],.00001);
        }
        [Test] public void SnapshotNotMutable()
        {
            var s=new Session(m);var cfg=new Setup{fixture=Fixture.Foam};
            var v=Command(0,0,.5f);var r=s.Run(v,0,false,cfg);
            cfg.fixture=Fixture.Air;v.manual[0]=0;s.map.cal.open=0;
            Assert.AreEqual(Fixture.Foam,r.setup.fixture);Assert.AreEqual(.5f,r.input.manual[0]);
            Assert.Greater(r.calibration.open,1);
        }
        [Test] public void NoContactOnMissingPacket()
        {
            var s=new Session(m);var r=s.Run(Command(0,0),0,false,new Setup());
            r.feedback.q=Array.Empty<float>();r.feedback.valid=false;
            r.feedback.zones[0].level=1;r.feedback.zones[0].state="hold";
            string path=Path.GetTempFileName();
            try{File.WriteAllText(path,JsonUtility.ToJson(r));Assert.Throws<InvalidDataException>(()=>Recording.Load(path,m));}
            finally{File.Delete(path);}
        }
    }
}
