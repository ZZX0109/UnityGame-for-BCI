using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.EyeTracking.Tests
{
    public class SignalTests
    {
        static GazeFrame Frame(double t, float yaw=0, float head=0, bool ok=true,
            GazeSource source=GazeSource.SimulatedMouse) =>
            new GazeFrame(t,source,new Ray(Vector3.zero,Quaternion.Euler(0,yaw,0)*Vector3.forward),
                new Pose(Vector3.zero,Quaternion.Euler(0,head,0)),ok,true,"test");

        [TestCase(Smoothing.MovingAverage)]
        [TestCase(Smoothing.EMA)]
        [TestCase(Smoothing.OneEuro)]
        public void AttenuatesJitterResetsWithoutMixingSources(Smoothing mode)
        {
            var filter=new GazeFilter {mode=mode};
            Ray y=default;
            for(int i=0;i<50;i++) y=filter.Apply(Frame(i*.01,i%2==0?.5f:-.5f));
            Assert.Less(FixationDetector.Angle(Vector3.forward,y.direction),.2);
            for(int i=50;i<70;i++) y=filter.Apply(Frame(i*.01,20));
            Assert.Less(FixationDetector.Angle(Frame(.7,20).Ray.direction,y.direction),.75);
            filter.Apply(Frame(.7,0,0,false));
            Assert.AreEqual(Vector3.forward,filter.Apply(Frame(.71)).direction);
            var newInput=Frame(.72,8,0,true,GazeSource.HeadDirection);
            Assert.Less(FixationDetector.Angle(newInput.Ray.direction,filter.Apply(newInput).direction),1e-4);
        }

        [Test]
        public void WorldAndHeadRelativeMotionAndCandidateAreDifferent()
        {
            var d=new FixationDetector();
            for(int i=0;i<=10;i++) d.Push(Frame(i*.01));
            Assert.True(d.Ivt && d.Idt);
            d.Push(Frame(.11,2,2));
            Assert.That(d.WorldSpeed,Is.EqualTo(200).Within(.01));
            Assert.Less(d.RelativeSpeed,.01);
            Assert.False(d.Ivt || d.Idt);
            d.Push(Frame(.12,4,4));
            d.Push(Frame(.13,4,4));
            Assert.True(d.SaccadeCandidateEnded);
            Assert.That(d.SaccadeDegrees,Is.EqualTo(4).Within(.001));
            d.Push(Frame(.14,4,4,false));
            Assert.True(d.Lost); Assert.False(d.Idt);
            d.Push(Frame(.2,4,4));
            Assert.True(d.Recovered);
            Assert.That(d.RecoverySeconds,Is.EqualTo(.06).Within(1e-6));
            d.Push(Frame(.6,4,4));
            Assert.True(d.Gap); Assert.False(d.Ivt);
            d.Push(Frame(.61,6,4));
            Assert.That(d.RelativeSpeed,Is.EqualTo(200).Within(.01));
        }

        [Test]
        public void QuietMovementCanPassVelocityButFailDispersion()
        {
            var d=new FixationDetector();
            for(int i=0;i<=10;i++) d.Push(Frame(.01*i,i*.2f));
            Assert.True(d.Ivt); Assert.False(d.Idt);
        }

        [Test]
        public void LockIsNotASelectionOrAnEyeMovement()
        {
            var proc=new GazeProcessing();
            var ui=new GazeSelection();
            int count=0;
            for(int i=0;i<=90;i++)
            {
                var f=Frame(i*.01); proc.Process(f); proc.Resolve(f,"cup");
                if(ui.Step(f,"cup",ConfirmMode.Dwell,.8f,false)) count++;
                if(i==52) {Assert.AreEqual("cup",proc.LockedTarget); Assert.AreEqual(0,count);}
            }
            Assert.AreEqual(1,count);
            var lost=Frame(.91,0,0,false); proc.Process(lost); proc.Resolve(lost,null);
            Assert.IsNull(proc.LockedTarget);
        }

        [Test]
        public void HeatmapAndCsvPreserveUnfilteredSpaceAndExcludeMissingTime()
        {
            var heat=new GazeHeatmap();
            heat.Push(1,Vector3.zero); heat.Push(1.05,Vector3.right); heat.Push(1.06,null);
            heat.Push(2,Vector3.right); heat.Push(2.1,Vector3.right); heat.Push(3,Vector3.right);
            Assert.That(heat.Seconds,Is.EqualTo(.15).Within(1e-6));
            Assert.AreEqual(2,heat.Count);
            var proc=new GazeProcessing();
            var f=Frame(3); proc.Process(f); proc.RawTarget="X"; proc.Resolve(f,"Y");
            string path;
            using(var log=new GazeLog("Signal",Application.temporaryCachePath))
            {
                path=log.FilePath;
                log.Write(f,"T","sample","Y",processing:proc);
                heat.Export(log,f,"T");
            }
            var rows=File.ReadAllLines(path);
            Assert.AreEqual(4,rows.Length);
            foreach(string row in rows) Assert.AreEqual(rows[0].Split(',').Length,row.Split(',').Length);
            Assert.AreEqual("\"X\"",rows[1].Split(',')[40]);
        }

        [Test]
        public void EyeInHeadDiagnosticExcludesCameraAndHeadOnlyChannels()
        {
            var plane=new GameObject();
            try
            {
                foreach(GazeSource s in System.Enum.GetValues(typeof(GazeSource)))
                {
                    var m=new GazeMeasurement();
                    m.Observe(Frame(0,0,0,true,s),Vector3.forward,plane.transform,false,out _,out _);
                    m.Observe(Frame(.1,14,1,true,s),Vector3.forward,plane.transform,false,out _,out _);
                    if(s==GazeSource.OpenXREye)
                    {
                        Assert.That(m.HeadMotion,Is.EqualTo(1).Within(.01));
                        Assert.That(m.EyeInHeadMotion,Is.EqualTo(13).Within(.01));
                    }
                    else Assert.True(double.IsNaN(m.EyeInHeadMotion));
                }
            }
            finally { Object.DestroyImmediate(plane); }
        }

        [Test]
        public void SpatialDeviationUsesRecentRawSameObjectOnly()
        {
            var m=new HandEyeMetrics(0);
            m.Observe(0,true,"L",Vector3.zero);
            m.Observe(.11,true,"L",Vector3.zero);
            Assert.That(m.ContactError("L",Vector3.right*.012f,.12),Is.EqualTo(.012).Within(1e-6));
            Assert.True(double.IsNaN(m.ContactError("L",Vector3.zero,.31)));
            Assert.True(double.IsNaN(m.ContactError("R",Vector3.zero,.12)));
            m.Observe(.15,true,"R"); m.Observe(.26,true,"R");
            Assert.AreEqual(1,m.Switches);
            m.Observe(.28,false,null);
            Assert.True(double.IsNaN(m.ContactError("L",Vector3.zero,.29)));
            m.Wrist("L",Vector3.zero,0); m.Wrist("L",Vector3.right*.02f,.1);
            m.Wrist("L",Vector3.right*.0205f,.12); m.Wrist("L",Vector3.zero,.2);
            Assert.AreEqual(1,m.Corrections);
        }
    }
}
