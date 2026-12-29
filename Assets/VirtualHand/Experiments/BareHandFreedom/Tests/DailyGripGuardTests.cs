using System;
using NUnit.Framework;
using Neuralife.VirtualHand.Tracking;
using UnityEngine;
using UnityEngine.XR.Hands;
using Kind=Neuralife.VirtualHand.DailyGripGuard.Kind;
using Outcome=Neuralife.VirtualHand.DailyGripGuard.Outcome;

namespace Neuralife.VirtualHand
{
    public sealed class DailyGripGuardTests
    {
        [TestCase(true,true,true,0,false)]
        [TestCase(true,true,true,49,false)]
        [TestCase(false,true,true,50,false)]
        [TestCase(true,false,true,50,false)]
        [TestCase(true,true,false,50,false)]
        [TestCase(true,true,true,30,true)]
        [TestCase(true,true,true,50,true)]
        [TestCase(true,true,true,65,true)]
        public void FirmerVesselsRequireExplicitGuardedPractice(bool vessels,bool guard,bool requested,int window,bool firm)
        {
            Assert.AreEqual(firm,DailyWorld.UseFirmDrive(vessels,guard,requested,window));
        }

        [TestCase(60)]
        [TestCase(72)]
        [TestCase(90)]
        [TestCase(120)]
        public void OpeningRequiresTwoConsistentRatesOnNewSamples(int hz)
        {
            double dt=1d/hz;
            Assert.True(DailyGripGuard.Opening(dt,.09f/hz,90f/hz));
            Assert.False(DailyGripGuard.Opening(dt,.01f/hz,90f/hz));
            Assert.False(DailyGripGuard.Opening(dt,.09f/hz,10f/hz));
            Assert.False(DailyGripGuard.Opening(dt,-.09f/hz,90f/hz));
            Assert.False(DailyGripGuard.Opening(dt,.09f/hz,-90f/hz));
            Assert.False(DailyGripGuard.Opening(0,.01f,3f));
            Assert.False(DailyGripGuard.Opening(.045,.01f,12f));
            Assert.False(DailyGripGuard.Opening(dt,float.PositiveInfinity,3f));
            Assert.False(DailyGripGuard.Opening(dt,.01f,float.NaN));
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(50)]
        [TestCase(65)]
        public void WeakDurationCannotRestartOrConfirmWithOldSamples(int window)
        {
            for(int trial=0;trial<3;trial++)
            foreach(double interval in new[]{0.010,0.029,0.030,0.049,0.050,0.064,0.065,0.066})
            {
                var s=new DailyGripGuard();
                var first=s.Read(Kind.Support,window,1,1,2,3,10,true);
                Assert.AreEqual(window>0?Outcome.Hold:Outcome.End,first);
                if(window==0)continue;
                Assert.AreEqual(Outcome.Reject,s.Read(Kind.Support,window,1.001,1,2,3,10,true));
                Assert.AreEqual(Outcome.Hold,s.Read(Kind.Support,window,1.004,1,2,3,11,true));
                Assert.AreEqual(1d,s.Started);
                var expected=interval*1000<window?Outcome.Ready:Outcome.End;
                var result=s.Read(Kind.None,window,1+interval,1,2,3,12,true);
                Assert.AreEqual(expected,result);
                Debug.Log($"[GripWindow] sample={trial} ms={window} gap={interval*1000:F0} outcome={result}");
            }
        }

        [TestCase(30)]
        [TestCase(50)]
        [TestCase(65)]
        public void RejectedAnchorHasAtMostOneFrameToRecover(int duration)
        {
            var g=new DailyGripGuard();
            Assert.AreEqual(Outcome.Hold,g.Read(Kind.Anchor,duration,1,1,2,3,1,true));
            Assert.AreEqual(Outcome.End,g.Read(Kind.Anchor,duration,1.001,1,2,3,2,true));
            g.Reset();
            Assert.AreEqual(Outcome.Hold,g.Read(Kind.Anchor,duration,2,1,2,4,3,true));
            Assert.AreEqual(Outcome.Ready,g.Read(Kind.None,duration,2.015,1,2,4,4,true));
            Assert.AreEqual(Kind.None,g.Pending);
        }

        [Test]
        public void SessionObjectOrderGenerationAndFiniteChecksAreMandatory()
        {
            var g=new DailyGripGuard();
            Assert.AreEqual(Outcome.Reject,g.Read(Kind.Support,65,1,1,2,3,1,false));
            Assert.AreEqual(Outcome.Hold,g.Read(Kind.Support,65,1,1,2,3,1,true));
            Assert.AreEqual(Outcome.Reject,g.Read(Kind.None,65,1.01,1,2,3,2,false));
            Assert.AreEqual(Outcome.Reject,g.Read(Kind.None,65,1.02,1,3,3,2,true));
            Assert.AreEqual(Outcome.Reject,g.Read(Kind.None,65,1.03,1,2,4,2,true));
            Assert.AreEqual(Outcome.Reject,g.Read(Kind.None,65,1.04,2,2,3,2,true));
            Assert.AreEqual(Outcome.Reject,g.Read(Kind.None,65,1.05,1,2,3,1,true));
            Assert.AreEqual(Outcome.Reject,g.Read(Kind.None,65,double.NaN,1,2,3,2,true));
            Assert.AreEqual(Outcome.Reject,g.Read(Kind.None,65,.9,1,2,3,2,true));
            Assert.AreEqual(Outcome.End,g.Read(Kind.None,65,1.065,1,2,3,2,true));
            Assert.AreEqual(0,DailyGripGuard.Window(66));
            Assert.False(DailyGripGuard.Finite(new Pose(new Vector3(float.PositiveInfinity,0,0),Quaternion.identity)));
            Assert.False(DailyGripGuard.Finite(new Pose(Vector3.zero,new Quaternion())));
        }

        [TestCase(XRHandJointID.LittleTip,15)]
        [TestCase(XRHandJointID.ThumbTip,30)]
        [TestCase(XRHandJointID.Wrist,31)]
        [TestCase(XRHandJointID.Invalid,0)]
        public void PartialObservationsAreDiagnosticOnly(XRHandJointID missing,int fingers)
        {
            var l=new BareHandJointFrame();var r=new BareHandJointFrame();
            var source=new DailyInput(l,r,true){IsRunning=true};
            void Feed(BareHandJointFrame f,double at,bool loss)
            {
                f.BeginFrame(at);
                for(int i=0;i<BareHandJointFrame.JointCount;i++)
                {
                    var id=XRHandJointIDUtility.FromIndex(i);
                    if(!loss || missing!=XRHandJointID.Invalid && id!=missing)
                        f.SetJoint(id,Pose.identity);
                }
            }
            for(int i=0;i<3;i++)
            {
                Feed(l,1+i*2,false); Feed(r,1+i*2,false);
                Assert.True(source.TryGetJoints(SeatedHandSide.Left,out _));
                Assert.True(source.TryGetJoints(SeatedHandSide.Right,out _));
                long before=source.GetSourceEpoch(SeatedHandSide.Left);
                Feed(l,1.02+i*2,true);
                Assert.AreEqual(fingers,DailyInteraction.DigitMask(DailyInteraction.JointMask(l)));
                Assert.False(source.TryGetJoints(SeatedHandSide.Left,out _));
                Assert.AreEqual(before+1,source.GetSourceEpoch(SeatedHandSide.Left));
                Assert.AreEqual(1,source.GetSourceEpoch(SeatedHandSide.Right));
                Assert.AreEqual(missing==XRHandJointID.Invalid?0:25,l.ValidJointCount);
                Assert.False(source.TryGetJoints(SeatedHandSide.Left,out _));
                Assert.AreEqual(before+1,source.GetSourceEpoch(SeatedHandSide.Left));
            }
        }
    }
}
