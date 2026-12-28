using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.EyeTracking.Tests
{
    public class EyeTrackingTests
    {
        static GazeFrame F(double t, bool valid=true, GazeSource src=GazeSource.OpenXREye) =>
            new GazeFrame(t,src,new Ray(Vector3.zero,Vector3.forward),Pose.identity,valid,true,"sample");

        static GazeFrame Eye(double t,double stamp) =>
            new GazeFrame(t,GazeSource.OpenXREye,new Ray(Vector3.zero,Vector3.forward),
                Pose.identity,true,true,"OpenXR sample",stamp);

        [TestCase(ConfirmMode.Dwell)]
        [TestCase(ConfirmMode.Pinch)]
        [TestCase(ConfirmMode.NearPinch)]
        [TestCase(ConfirmMode.BCI)]
        public void RepeatedInputCannotConfirmOrExtendDwell(ConfirmMode mode)
        {
            var s=new GazeSelection();
            Assert.False(s.Step(Eye(1,40),"A",mode,.125f,false));
            Assert.False(s.Step(Eye(1.125,40),"A",mode,.125f,true));
            Assert.Zero(s.Seconds);
            Assert.True(s.Step(Eye(1.14,40.14),"A",mode,.125f,true));
        }

        [Test]
        public void RegressingInputBreaksDwellAndCannotBeCountedTwice()
        {
            var s=new GazeSelection();
            bool At(double t,double stamp)=>s.Step(Eye(t,stamp),"A",ConfirmMode.Dwell,.125f,false);
            Assert.False(At(1,40));
            Assert.False(At(1.1,40.1));
            Assert.False(At(1.14,40.05));
            Assert.False(At(1.16,40.1));
            Assert.False(At(1.2,40.2));
            Assert.Zero(s.Seconds);
            Assert.True(At(1.34,40.34));
        }

        [Test]
        public void DwellUsesElapsedClocksWithoutAccumulatingRenderJitter()
        {
            var s=new GazeSelection();
            for(int i=0;i<=16;i++)
            {
                double t=i/64.0;
                Assert.AreEqual(i==16,s.Step(Eye(t+(i%2)/128.0,40+t),"A",ConfirmMode.Dwell,.25f,false));
            }
            Assert.AreEqual(.25,s.Seconds,1e-8);
            s.Reset();
            Assert.False(s.Step(Eye(1,42),"A",ConfirmMode.Pinch,.25f,false));
            Assert.False(s.Step(Eye(1.2,42.1),"A",ConfirmMode.Pinch,.25f,true));
        }

        [Test]
        public void LossPausesDwellAndLongGapDropsIt()
        {
            var s=new GazeSelection();
            bool At(double t,bool valid=true)=>s.Step(F(t,valid),"a",ConfirmMode.Dwell,.5f,false);
            for(int i=0;i<=4;i++) Assert.False(At(i*.1));
            Assert.False(At(.49,false)); Assert.False(At(.56));
            Assert.That(s.Seconds,Is.EqualTo(.4).Within(1e-6));
            Assert.True(At(.67)); Assert.False(At(.76));
            Assert.False(At(1.25)); Assert.Zero(s.Seconds);
        }

        [TestCase(ConfirmMode.Pinch)]
        [TestCase(ConfirmMode.NearPinch)]
        [TestCase(ConfirmMode.BCI)]
        public void NoStaleConfirmationAcrossLossTargetOrSource(ConfirmMode mode)
        {
            var s=new GazeSelection();
            Assert.False(s.Step(F(0),"A",mode,.8f,true));
            Assert.False(s.Step(F(.01),"B",mode,.8f,true));
            Assert.False(s.Step(F(.02,false),"B",mode,.8f,true));
            Assert.False(s.Step(F(.03),"B",mode,.8f,true));
            Assert.False(s.Step(F(.04,true,GazeSource.HeadDirection),"B",mode,.8f,true));
            Assert.False(s.Step(F(.02,true,GazeSource.HeadDirection),"B",mode,.8f,true));
            Assert.True(s.Step(F(.05,true,GazeSource.HeadDirection),"B",mode,.8f,true));
            Assert.False(s.Step(F(.06,true,GazeSource.HeadDirection),"B",mode,.8f,true));
        }

        [Test]
        public void PinchRequiresOpenAndFreshBothTips()
        {
            var p=new PinchEdge();
            Assert.False(p.Read(true,.01f)); Assert.False(p.Read(true,.05f));
            Assert.True(p.Read(true,.015f)); Assert.False(p.Read(true,.014f));
            Assert.False(p.Read(true,.045f)); Assert.False(p.Read(false,0)); Assert.False(p.Read(true,.012f));
        }

        [Test]
        public void TransformsOriginOnceAndRejectsInvalidPose()
        {
            var go=new GameObject();
            try
            {
                go.transform.SetPositionAndRotation(new Vector3(2,3,4),Quaternion.Euler(0,90,0));
                var r=GazeFrame.ToWorld(go.transform,Vector3.forward,Quaternion.identity);
                Assert.Less(Vector3.Distance(r.origin,new Vector3(3,3,4)),1e-5);
                Assert.Less(Vector3.Angle(r.direction,Vector3.right),.01);
                Assert.False(GazeSensor.PoseValid(Vector3.zero,default));
                Assert.False(GazeSensor.PoseValid(new Vector3(float.NaN,0,0),Quaternion.identity));
                Assert.False(new GazeFrame(1,GazeSource.OpenXREye,default,Pose.identity,true,true,"").Valid);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void KnownOffsetAndMissingSamplesAreAccountedFor()
        {
            var go=new GameObject();
            try
            {
                var m=new GazeMeasurement();
                m.Observe(F(0),new Vector3(1,0,1),go.transform,false,out double angle,out double offset);
                m.Observe(F(.1,false),Vector3.forward,go.transform,false,out _,out _);
                Assert.That(angle,Is.EqualTo(45).Within(.01)); Assert.That(offset,Is.EqualTo(1).Within(.001));
                Assert.AreEqual(.5,m.ValidFraction); Assert.IsNull(m.LagSeconds());
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void PursuitFindsKnown120msDelay()
        {
            var go=new GameObject();
            try
            {
                var m=new GazeMeasurement();
                Vector3 Target(double t)=>new Vector3((float)Math.Sin(2*t)*.4f,0,1);
                for(int i=0;i<320;i++)
                {
                    double t=i*.01;
                    var f=new GazeFrame(t,GazeSource.SimulatedMouse,new Ray(Vector3.zero,Target(t-.12)),Pose.identity,true,false,"");
                    m.Observe(f,Target(t),go.transform,true,out _,out _);
                }
                Assert.That(m.LagSeconds(),Is.EqualTo(.12).Within(.011));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void OnlyPriorRecentFixationsEnterAgreement()
        {
            var m=new HandEyeMetrics(1);
            Assert.False(m.Observe(1,true,"A")); Assert.True(m.Observe(1.12,true,"A"));
            Assert.False(m.Wrist("Left",Vector3.zero,1.12)); Assert.True(m.Wrist("Left",Vector3.right*.008f,1.15));
            StringAssert.Contains("hand_minus_gaze_s=0.15",m.Timing("A","Left",1.15));
            m.Grasp("A","Left",1.2); m.Grasp("B","Right",1.3);
            m.Observe(1.4,false,null); m.Grasp("A","Left",1.41);
            Assert.AreEqual(3,m.Grabs); Assert.AreEqual(2,m.Eligible); Assert.AreEqual(1,m.Matches);
        }

        [Test]
        public void CsvPreservesDistinctSourceClockTicksAndMissingTime()
        {
            string path;
            using(var log=new GazeLog("Clock",Application.temporaryCachePath))
            {
                path=log.FilePath;
                double[] times={0,0,0.0000001,double.NaN,0.02,0.01};
                for(int i=0;i<times.Length;i++)
                    log.Write(new GazeFrame(i*.01,GazeSource.OpenXREye,new Ray(Vector3.zero,Vector3.forward),
                        Pose.identity,true,true,"synthetic",times[i]),"NinePoints","sample");
            }
            var rows=File.ReadAllLines(path);
            int col=System.Array.IndexOf(rows[0].Split(','),"source_time_s");
            string Stamp(int i)=>rows[i].Split(',')[col];
            double Parse(int i)=>double.Parse(Stamp(i),System.Globalization.CultureInfo.InvariantCulture);
            Assert.AreEqual(7,rows.Length);
            Assert.Zero(Parse(1));
            Assert.AreEqual(Stamp(1), Stamp(2));
            Assert.AreEqual(0.0000001,Parse(3));
            Assert.AreEqual("",Stamp(4));
            Assert.Greater(Parse(5),Parse(6));
        }

        [Test]
        public void CsvDoesNotInventInvalidRayOrLoseProvenance()
        {
            string path;
            using(var log=new GazeLog("Unit",Application.temporaryCachePath))
            {
                path=log.FilePath;
                log.Write(F(4,false,GazeSource.SimulatedMouse),"desk","contact_Down",handSource:"REPLAY",objectId:"11");
            }
            var rows=File.ReadAllLines(path);
            var v=rows[1].Split(',');
            Assert.AreEqual(rows[0].Split(',').Length,v.Length);
            Assert.AreEqual("",v[6]); Assert.AreEqual("",v[11]);
            StringAssert.Contains("SimulatedMouse",v[3]); StringAssert.Contains("REPLAY",rows[1]);
        }
    }
}
