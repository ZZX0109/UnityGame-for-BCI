using System;
using System.IO;
using Neuralife.VirtualHand.TrackedTasks;
using NUnit.Framework;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Neuralife.VirtualHand
{
    // Input fixtures in metres. No prop writes, simulated ownership or pre-set task progress.
    public class KitchenMotionTests
    {
        GameObject table;
        SimulationMode previous;
        TextWriter trace;
        TrackedDesk desk;
        BilateralTaskSuite s=>desk.Suite;
        int step;
        const float Dt=.02f;
        readonly float[] pads={.008f,.008f,.008f,.008f,.008f};
        readonly Vector3[] tips=new Vector3[5],chain=new Vector3[15];

        [SetUp] public void SetUp()
        {
            step=0;
            previous=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;
            table=GameObject.CreatePrimitive(PrimitiveType.Cube);
            table.transform.localScale=new Vector3(.9f,.05f,.52f);
            var dir=Environment.GetEnvironmentVariable("NEURALIFE_R2_TEST_TRACES");
            trace=TextWriter.Null;
            if(!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                trace=new StreamWriter(Path.Combine(dir,TestContext.CurrentContext.Test.Name+".ndjson"));
            }
            desk=new TrackedDesk(table.GetComponent<BoxCollider>(),trace);
        }
        [TearDown] public void TearDown()
        {
            desk?.Dispose();
            trace?.Dispose();
            Object.DestroyImmediate(table);
            Physics.simulationMode=previous;
        }
        void Input(int h,Vector3 p,Quaternion q,float half,int digit=1,Vector3? otherTips=null,double? at=null)
        {
            for(int j=0;j<5;j++)
            {
                float side=j==0?1:-1;
                tips[j]=p+q*(j==0 || j==digit?Vector3.forward*(side*(half+.008f)):(otherTips??Vector3.up*.19f));
                for(int k=0;k<3;k++) chain[j*3+k]=tips[j]+q*Vector3.forward*(side*(k+1)*.018f);
            }
            desk.Sample(h,true,tips,pads,new Pose(p+q*Vector3.up*.028f,q),at??step*Dt,chain);
        }
        void Sim()
        {
            desk.Step(step,true,step*Dt);
            step++;
            Physics.Simulate(Dt);
            desk.ObserveKnifeSolve();
        }
        void Move(BilateralProp left,BilateralProp right,Vector3 at,Quaternion q=default,int digit=1)
        {
            if(q.Equals(default(Quaternion))) q=Quaternion.identity;
            float pressure=step==0?-.018f:.004f;
            Input(0,left.Initial,left.InitialRotation,left.Size.z*.5f-pressure);
            Input(1,at,right.InitialRotation*q,(right==s.Knife?.014f:right.Size.z*.5f)-pressure,digit);
            Sim();
            if(step>=4)
            {
                Assert.True(left.Held && right.Held,$"step {step} {s.StatusLine} L={left.Held} R={right.Held} grip={desk.Objects[1].Phase} p={right.Position:F4} q={right.Rotation.eulerAngles:F1}");
                Assert.True(left.Body.useGravity && right.Body.useGravity);
            }
        }
        Action capturePour;
        internal static void PreviewPour(TrackedDesk live,Action capture)
        {
            var prior=Physics.simulationMode;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                new KitchenMotionTests{desk=live,capturePour=capture}.PourAndRightJug(true);
            }
            finally { Physics.simulationMode=prior; }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PourAndRightJug(bool aligned) => PourMotion(aligned,false);

        [Test] public void FreezeWhileFlowingProtectsVolume() => PourMotion(true,true);

        [Test] public void OppositeHandInterruptsFlow() => PourMotion(true,false,true);

        [Test] public void FingerAcrossStreamPausesThenResumes() => PourMotion(true,false,false,true);

        [Test] public void FullStreamMustClearWallEvenAtAnObliqueAngle()
        {
            Assert.True(BilateralTaskSuite.FitsOpening(.021f,1,.030f));
            Assert.False(BilateralTaskSuite.FitsOpening(.023f,1,.030f));
            Assert.False(BilateralTaskSuite.FitsOpening(.021f,.5f,.030f));
            Assert.False(BilateralTaskSuite.FitsOpening(0,0,.030f));
        }

        [Test] public void StreamChecksPhalangesPalmAndFiniteLength()
        {
            var hand=new TrackedBarriers(0);
            for(int i=0;i<5;i++) tips[i]=Vector3.left*.03f;
            for(int i=0;i<15;i++) chain[i]=Vector3.right*.03f;
            hand.Sample(new Pose(Vector3.left,Quaternion.identity),tips,pads,chain);
            bool Across(float end) => hand.BlocksStream(Vector3.up*.10f,Vector3.up*end,.005f);
            Assert.True(Across(-.02f));
            Assert.False(Across(.02f));
            hand.Sample(Pose.identity,tips,pads,chain);
            Assert.True(hand.BlocksStream(Vector3.up*.1f+Vector3.forward*.035f,Vector3.forward*.035f,.005f));
            hand.Hide();
            Assert.False(Across(-.02f));
        }

        [TestCase(0)] [TestCase(1)]
        public void OneHandLostMidPour(int hand) => PourMotion(true,false,lostHand:hand);

        [TestCase(4)] [TestCase(6)] [TestCase(8)]
        public void SilenceWhilePouring(int ticks) => PourMotion(true,false,silence:ticks);

        [TestCase(80)]
        [TestCase(160)]
        public void FirstSampleAfterStalledPhysics(int gapMs) => PourMotion(true,false,stallMs:gapMs);

        void PourMotion(bool aligned,bool freeze,bool obstruct=false,bool cover=false,int lostHand=-1,int silence=0,int stallMs=0)
        {
            var from=s.Jug.Initial;
            var above=from+Vector3.up*.155f;
            var destination=above+s.Jug.InitialRotation*new Vector3(aligned?-.248f:-.10f,0,-.02f);
            void Tick(Vector3 p,float angle=0) => Move(s.Cup,s.Jug,p,Quaternion.Euler(0,0,angle),2);
            for(int i=0;i<10;i++) Tick(from);
            for(int i=1;i<=80;i++) Tick(Vector3.Lerp(from,above,i/80f));
            for(int i=1;i<=125;i++) Tick(Vector3.Lerp(above,destination,i/125f));
            for(int i=1;i<=64;i++) Tick(destination,i);
            for(int i=0;i<37;i++)
            {
                Tick(destination,64);
                if(i==24 && aligned) capturePour?.Invoke();
                if(stallMs>0 && i==24)
                {
                    // Neither XR nor physics ran during this interval. The first
                    // sample after the gap is new and still inside the grips.
                    Assert.True(s.Flowing && s.OnTarget);
                    float volume=s.MilkInCupL;
                    double previous=(step-1)*Dt;
                    for(int k=0;k<4;k++)
                    {
                        double at=previous+stallMs*.001+k*Dt;
                        Input(0,s.Cup.Initial,s.Cup.InitialRotation,s.Cup.Size.z*.5f-.004f,at:at);
                        Input(1,destination,s.Jug.InitialRotation*Quaternion.Euler(0,0,64),
                            s.Jug.Size.z*.5f-.004f,2,at:at);
                        desk.Step(step++,true,at,at);
                        Physics.Simulate(Dt);
                        if(stallMs>=150)
                        {
                            Assert.False(s.Cup.Held || s.Jug.Held || s.Flowing,"No hold across a tracking timeout");
                            Assert.True(s.PourInterrupted && !s.PourSuccess);
                            Assert.AreEqual(volume,s.MilkInCupL);
                        }
                        else
                        {
                            Assert.True(s.Cup.Held && s.Jug.Held && s.Flowing);
                            Assert.AreEqual(volume+(k+1)*BilateralTaskSuite.PourFlowRateLPerSecond*Dt,s.MilkInCupL,1e-6f);
                        }
                    }
                    return;
                }
                if(silence>0 && i==24)
                {
                    Assert.True(s.Flowing && s.OnTarget);
                    double receipt=(step-1)*Dt;
                    float increment=BilateralTaskSuite.PourFlowRateLPerSecond*Dt;
                    for(int k=1;k<=silence;k++)
                    {
                        float before=s.MilkInCupL,seconds=s.ValidPourSeconds;
                        double now=step*Dt;
                        // A quiet Dynamic stream is different from explicit loss.
                        // Match ContactStep's invalidation at the 150 ms timeout.
                        bool lost=now-receipt>=.15;
                        if(lost)
                            for(int h=0;h<2;h++) desk.Sample(h,false,tips,pads,Pose.identity,now);
                        desk.Step(step++,lost,now,receipt);
                        Physics.Simulate(Dt);
                        Assert.AreEqual(k>=3,desk.ScorePaused);
                        Assert.AreEqual(!lost,s.Jug.Held);
                        Assert.AreEqual(!lost,s.Cup.Held);
                        Assert.False(s.PourSuccess);
                        Assert.AreEqual(k>=3?before:before+increment,s.MilkInCupL,1e-6f);
                        Assert.AreEqual(k>=3?seconds:seconds+Dt,s.ValidPourSeconds,1e-6f);
                    }
                    float paused=s.MilkInCupL;
                    if(silence>=8)
                    {
                        Assert.True(s.PourInterrupted);
                        for(int k=0;k<4;k++)
                        {
                            Input(0,s.Cup.Initial,s.Cup.InitialRotation,s.Cup.Size.z*.5f-.004f);
                            Input(1,destination,s.Jug.InitialRotation*Quaternion.Euler(0,0,64),s.Jug.Size.z*.5f-.004f,2);
                            Sim();
                            Assert.False(s.Flowing || s.PourSuccess || s.Cup.Held || s.Jug.Held);
                            Assert.AreEqual(paused,s.MilkInCupL);
                        }
                        return;
                    }
                    Tick(destination,64);
                    Assert.True(s.Flowing && !s.PourInterrupted);
                    Assert.AreEqual(paused+increment,s.MilkInCupL,1e-6f,"No catch-up for missing frames");
                    return;
                }
                if(lostHand>=0 && i==24)
                {
                    var lost=lostHand==0?s.Cup:s.Jug;
                    var other=lostHand==0?s.Jug:s.Cup;
                    Assert.True(s.Flowing && s.OnTarget && lost.Held && other.Held);
                    float volume=s.MilkInCupL;
                    for(int k=0;k<6;k++)
                    {
                        for(int h=0;h<2;h++)
                        {
                            if(h==lostHand) desk.Sample(h,false,tips,pads,Pose.identity,step*Dt);
                            else if(h==0) Input(0,s.Cup.Initial,s.Cup.InitialRotation,s.Cup.Size.z*.5f-.004f);
                            else Input(1,destination,s.Jug.InitialRotation*Quaternion.Euler(0,0,64),
                                s.Jug.Size.z*.5f-.004f,2);
                        }
                        Sim();
                        Assert.False(lost.Held || s.PourSuccess || s.Flowing || s.GuideVisible);
                        Assert.True(desk.ScorePaused && s.PourInterrupted,s.StatusLine);
                        Assert.Zero(lost.SupportMask);
                        Assert.True(other.Held,"lost the tracked side on the same callback");
                        Assert.AreEqual(volume,s.MilkInCupL);
                    }
                    return;
                }
                if(cover && i==24)
                {
                    Assert.True(s.Flowing && s.OnTarget);
                    float before=s.MilkInCupL,spill=s.MilkSpilledL,seconds=s.ValidPourSeconds;
                    Vector3 middle=(s.Lip+s.Impact)*.5f;
                    Input(0,s.Cup.Initial,s.Cup.InitialRotation,s.Cup.Size.z*.5f-.004f,1,
                        Quaternion.Inverse(s.Cup.InitialRotation)*(middle-s.Cup.Initial));
                    Input(1,destination,s.Jug.InitialRotation*Quaternion.Euler(0,0,64),s.Jug.Size.z*.5f-.004f,2);
                    Sim();
                    Assert.True(desk.ScorePaused && s.StreamBlocked,s.StatusLine);
                    Assert.False(s.Flowing || s.PourSuccess || s.GuideVisible);
                    Assert.AreEqual(before,s.MilkInCupL);
                    Assert.AreEqual(spill,s.MilkSpilledL);
                    Assert.AreEqual(seconds,s.ValidPourSeconds);
                    Tick(destination,64);
                    Assert.True(!desk.ScorePaused && !s.StreamBlocked && s.Flowing,s.StatusLine);
                    Assert.Greater(s.MilkInCupL,before);
                    return;
                }
                if(obstruct && i==24)
                {
                    Assert.True(s.Flowing && s.OnTarget);
                    float before=s.MilkInCupL;
                    var near=s.Jug.Position+s.Jug.Rotation*Vector3.forward*(s.Jug.Size.z*.5f+.004f);
                    Input(0,s.Cup.Initial,s.Cup.InitialRotation,s.Cup.Size.z*.5f-.004f,1,
                        Quaternion.Inverse(s.Cup.InitialRotation)*(near-s.Cup.Initial));
                    Input(1,destination,s.Jug.InitialRotation*Quaternion.Euler(0,0,64),s.Jug.Size.z*.5f-.004f,2);
                    Sim();
                    Assert.True(s.Cup.Held && s.Jug.Held && desk.ScorePaused,s.StatusLine);
                    Assert.False(s.Flowing || s.PourSuccess);
                    Assert.AreEqual(before,s.MilkInCupL);
                    Assert.Less(TrackedBarriers.PalmGap(desk.Objects[1],new Pose(s.Jug.Position,Quaternion.identity)),0);
                    return;
                }
                if(freeze && i==24)
                {
                    Assert.True(s.Flowing && s.OnTarget);
                    for(int j=1;j<=6;j++)
                    {
                        float before=s.MilkInCupL;
                        desk.Step(step,false,step*Dt);
                        step++;
                        Physics.Simulate(Dt);
                        if(j>=3) Assert.AreEqual(before,s.MilkInCupL,"no new pose for >=60 ms");
                    }
                    Assert.False(s.Flowing || s.PourSuccess || s.GuideVisible);
                    return;
                }
            }
            Assert.True(s.Flowing && !s.PourSuccess,s.StatusLine);
            Assert.AreEqual(aligned,s.OnTarget,s.StatusLine);
            bool sawReturnBand=false;
            for(int i=63;i>=0;i--)
            {
                Tick(destination,i);
                if(s.JugTilt>45 && s.JugTilt<55)
                {
                    sawReturnBand=true;
                    Assert.False(s.Flowing || s.PourSuccess,"Flow stopped but the jug was not upright yet.");
                }
            }
            Assert.True(sawReturnBand);
            Debug.Log("pour aligned="+aligned+" "+s.StatusLine);
            Assert.AreEqual(aligned,s.PourSuccess,s.StatusLine);
            if(aligned) Assert.That(s.MilkInCupL,Is.InRange(.20f,.30f));
            else Assert.Greater(s.MilkSpilledL,s.SpillLimitL);
        }
        [Test] public void CrossingCancelsAndCannotLatchOnFarSide()
        {
            for(int i=0;i<8;i++) Move(s.Cup,s.Jug,s.Jug.Initial);
            for(int i=0;i<6;i++)
            {
                Input(0,s.Cup.Initial,Quaternion.Euler(0,180,0),s.Cup.Size.z*.5f-.004f);
                Sim();
                if(i==0) Assert.AreEqual(3,desk.Objects[0].crossMask[0]&3);
                Assert.False(s.Cup.Held);
                Assert.Zero(s.Cup.SupportMask);
            }
        }

        [Test] public void RejectThroughCupButAllowPassingAbove()
        {
            var cup=desk.Objects[0];
            Assert.AreSame(s.Cup,cup.item);
            var edge=Vector3.right*.07f;
            Assert.True(cup.CrossedSolid(-edge,edge));
            var high=Vector3.up*.20f;
            Assert.False(cup.CrossedSolid(high-edge,high+edge));
        }

        [Test] public void MissingRadiusUsesMappedPad()
        {
            for(int i=0;i<5;i++)
                Assert.AreEqual(BareHandContactCheck.TrainingRadius(i,.081f,.01f),
                    BareHandContactCheck.TrainingRadius(i,.081f,0f));
        }

        [Test]
        public void PhysicsDelayDoesNotRenewDynamicReceipt()
        {
            Assert.False(TrackedDesk.Recent(1.02,1));
            Assert.False(TrackedDesk.Recent(double.NaN,1));
            Assert.False(TrackedDesk.Recent(1,1.045));
            desk.Step(step++,true,1.040,1);
            Assert.False(desk.ScorePaused);
            desk.Step(step++,false,1.060,1);
            Assert.True(desk.ScorePaused,"age is 60 ms since Dynamic, not 20 since FixedUpdate");
            desk.Step(step++,true,1.080,1.030);
            Assert.True(desk.ScorePaused,"late first consumption");
            desk.Step(step++,true,1.100,1.089);
            Assert.False(desk.ScorePaused);
        }

        [TestCase(30,40)] [TestCase(60,40)] [TestCase(90,40)]
        [TestCase(30,80)] [TestCase(60,80)] [TestCase(90,80)]
        [TestCase(30,160)] [TestCase(60,160)] [TestCase(90,160)]
        public void GripClockAtFixedCadence(int hz,int gapMs)
        {
            // The latest Dynamic callback is consumed once per 20 ms tick.
            // Simulate silence after t=200 ms through the end of the gap.
            int last=-1,acquired=-1,released=-1,paused=-1;
            var frame=new BareHandJointFrame();
            var c=s.Cup;
            bool valid=false;
            for(int ms=0;ms<=520;ms+=20)
            {
                int index=ms*hz/1000;
                // Do not replay a frame that would have fallen inside the outage.
                if(index*1000<=(200+gapMs)*hz) index=Math.Min(index,200*hz/1000);
                double now=ms/1000d,receipt=index/(double)hz;
                if(last!=index)
                {
                    frame.BeginFrame(receipt);
                    for(int j=0;j<BareHandJointFrame.JointCount;j++)
                        frame.SetJoint(UnityEngine.XR.Hands.XRHandJointIDUtility.FromIndex(j),Pose.identity);
                }
                bool timely=BareHandContactCheck.Timely(frame,now);
                bool fresh=last!=index || timely!=valid;
                if(fresh)
                {
                    if(!timely) desk.Sample(0,false,tips,pads,Pose.identity,now);
                    else Input(0,c.Initial,c.InitialRotation,c.Size.z*.5f+
                        (receipt<.080 || receipt>=.420 ? .020f : -.003f));
                }
                desk.DynamicSequence=index;
                desk.Step(step++,fresh,now,receipt);
                Physics.Simulate(Dt);
                if(c.Held && acquired<0) acquired=ms;
                if(!c.Held && acquired>=0 && released<0) released=ms;
                if(desk.ScorePaused && paused<0) paused=ms;
                if(released>=0) Assert.False(c.Held,"no re-grip until withdrawal");
                Assert.False(s.Flowing || s.PourSuccess);
                last=index;
                valid=timely;
            }
            Assert.That(acquired,Is.InRange(100,160));
            // At 30 Hz a 40 ms gap drops the 233 ms update. The next
            // eligible one is 267 ms and FixedUpdate sees it at 280 ms.
            Assert.AreEqual(gapMs>45 || hz==30 ? 260 : -1,paused);
            if(gapMs>=150) Assert.AreEqual(360,released);
            else Assert.That(released,Is.InRange(420,480));
            Debug.Log($"Clock fixture {hz} Hz gap={gapMs} acquire={acquired} pause={paused} release={released} ms");
        }

        [TestCase(30,0)] [TestCase(60,0)] [TestCase(90,0)]
        [TestCase(30,1)] [TestCase(60,1)] [TestCase(90,1)]
        public void OpenAndLoseAlternateHands(int hz,int openHand)
        {
            // One observed opening with the opposite hand still gripping,
            // then an invalid callback on that opposite side. Do not debounce
            // a second time on a physics tick with no new Dynamic callback.
            int consumed=-1,opened=-1,lost=-1;
            var held=openHand==0?s.Cup:s.Jug;
            var other=openHand==0?s.Jug:s.Cup;
            for(int ms=0;ms<=500;ms+=20)
            {
                int index=ms*hz/1000;
                double receipt=index/(double)hz;
                bool fresh=index!=consumed;
                if(fresh)
                {
                    for(int h=0;h<2;h++)
                    {
                        var prop=h==0?s.Cup:s.Jug;
                        if(h!=openHand && receipt>=.345 && receipt<.425)
                            desk.Sample(h,false,tips,pads,Pose.identity,step*Dt);
                        else
                            Input(h,prop.Initial,prop.InitialRotation,prop.Size.z*.5f+
                                (receipt<.06 || (h==openHand && receipt>=.205) ? .020f : -.003f));
                    }
                }
                desk.DynamicSequence=consumed=index;
                desk.Step(step++,fresh,ms/1000d,receipt);
                Physics.Simulate(Dt);
                if(ms<160) continue;
                if(receipt<.205) Assert.True(held.Held);
                else
                {
                    Assert.False(held.Held);
                    if(opened<0)
                    {
                        Assert.AreEqual("opened",desk.Objects[openHand].ReleaseReason);
                        opened=ms;
                    }
                }
                if(receipt<.345) Assert.True(other.Held);
                else
                {
                    Assert.False(other.Held,"No new ownership on return inside the vessel wall");
                    if(lost<0)
                    {
                        Assert.AreEqual("tracking_lost",desk.Objects[1-openHand].ReleaseReason);
                        lost=ms;
                    }
                }
                Assert.False(s.PourSuccess || s.Flowing);
            }
            Assert.That(opened,Is.InRange(205,258));
            Assert.That(lost,Is.InRange(345,398));
            Debug.Log($"Alternate {hz} Hz hand={openHand} open={opened} loss={lost} ms");
        }

        [Test] public void StaleStepPausesAndNewSampleResumes()
        {
            for(int i=0;i<10;i++) Move(s.Cup,s.Jug,s.Jug.Initial);
            desk.Step(step++,true,1.0);
            desk.Step(step++,false,1.02);
            Assert.False(desk.ScorePaused);
            desk.Step(step++,false,1.06);
            Assert.True(desk.ScorePaused);
            Assert.False(s.Flowing);
            desk.Step(step++,true,1.08);
            Assert.False(desk.ScorePaused);
        }

        [TestCase(true,false)]
        [TestCase(false,false)]
        [TestCase(true,true)]
        public void InsertFromOutsideWithTwoHands(bool aligned,bool obstructed) =>
            ApproachCap(aligned,obstructed,false);

        // The same full 72 mm stroke used to go through the blocking fingers.
        [Test] public void OverdrivingBlockedPenStopsAtFingerAndLosesSupport() =>
            ApproachCap(true,true,true);

        void ApproachCap(bool aligned,bool obstructed,bool forcePastBlock)
        {
            int firstBlock=-1;
            bool slipped=false;
            desk.Select(3);
            var start=s.Pen.Initial;
            var high=start+Vector3.up*.09f;
            var entry=high+Vector3.left*(aligned?.23f:.20f);
            void Tick(Vector3 at)
            {
                // Keep the three unused digits clear of the shaft, or deliberately
                // block the opening. Feed only joint samples, including the negative.
                Input(0,s.Cap.Initial-Vector3.up*.009f,Quaternion.identity,.0076f,
                    otherTips:obstructed?Vector3.up*.055f:Vector3.left*.08f);
                Input(1,at,Quaternion.identity,.0056f);
                Sim();
                if(obstructed)
                {
                    Assert.False(s.CapSeated);
                    Assert.Less(s.CapInsertDepthM,.001f);
                    if(s.InsertionBlocked && step>330 && firstBlock<0) firstBlock=step;
                }
                if(forcePastBlock && step>6 && !s.Pen.Held)
                {
                    Assert.True(s.Cap.Held && firstBlock>=0);
                    if(!slipped)
                    {
                        Assert.True(s.InsertionBlocked);
                        Assert.That(desk.Objects[0].ReleaseReason,Is.EqualTo("spring_drift"));
                        Assert.Greater(desk.Objects[0].DriftMm,25);
                    }
                    slipped=true;
                }
                else if(step>6) Assert.True(s.Pen.Held && s.Cap.Held,$"{step} {s.StatusLine} {s.Pen.Position:F4} {s.Cap.Position:F4}");
            }
            for(int i=0;i<10;i++) Tick(start);
            for(int i=1;i<=90;i++) Tick(Vector3.Lerp(start,high,i/90f));
            for(int i=1;i<=230;i++) Tick(Vector3.Lerp(high,entry,i/230f));
            Assert.False(s.CapSeated);
            for(int i=1;i<=72;i++)
            {
                // Stop the wrist after contact in the supported case. The
                // independent overdrive case continues the original trajectory.
                var y=firstBlock>=0 && !forcePastBlock ? firstBlock-330 : i;
                Tick(entry-Vector3.up*(.001f*y));
            }
            if(obstructed) Assert.Greater(firstBlock,330);
            if(forcePastBlock)
            {
                Assert.True(slipped && !s.Pen.Held);
                Assert.Greater(desk.Objects[0].clearance[0],.0005f,"fallen pen must separate");
                Assert.False(s.InsertionBlocked,"do not retain an obstruction after separation");
            }
            else Assert.AreEqual(obstructed,s.InsertionBlocked,s.StatusLine);
            Assert.AreEqual(aligned && !obstructed,s.CapSeated,s.StatusLine);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CarryBothEndsBeforeSettling(bool lift)
        {
            desk.Select(4);
            void Tick(float y,float z)
            {
                for(int h=0;h<2;h++)
                    Input(h,s.Tray.Initial+new Vector3(h==0?-.115f:.115f,.021f+y,z),
                        lift?Quaternion.identity:Quaternion.Euler(0,90,0),lift?.0058f:.0148f);
                Sim();
                if(!lift) Assert.Less(s.Tray.Position.y-s.Tray.Initial.y,.008f);
                if(step>5) Assert.True(s.TrayCarriedByBothHands,$"{step} {s.StatusLine} {s.Tray.Position:F4}");
            }
            for(int i=0;i<12;i++) Tick(0,0);
            // Unweight the tray against table friction without clearing 8 mm.
            float height=lift?.04f:.0078f;
            for(int i=1;i<=80;i++) Tick(height*i/80f,0);
            for(int i=1;i<=600;i++) Tick(height,i*.0003f);
            for(int i=1;i<=24;i++) Tick(height,.18f);
            Assert.Greater(s.Tray.Position.z-s.Tray.Initial.z,.10f);
            Assert.AreEqual(lift,s.TrayDelivered,s.StatusLine);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LostOrSameEndCannotCarry(bool sameEnd)
        {
            desk.Select(4);
            for(int i=0;i<125;i++)
            {
                var mid=s.Tray.Initial+Vector3.up*(.021f+Mathf.Clamp(i-10,0,80)*.0005f);
                Input(0,mid-Vector3.right*.115f,Quaternion.identity,.0058f);
                if(!sameEnd && i>=100)
                    desk.Sample(1,false,tips,pads,Pose.identity,step*Dt);
                else Input(1,mid+Vector3.right*(sameEnd?-.115f:.115f),Quaternion.identity,.0058f);
                Sim();
                if(!sameEnd && i==98) Assert.True(s.TrayCarriedByBothHands);
                if(sameEnd || i>=100) Assert.False(s.Tray.Held || s.TrayCarriedByBothHands);
                Assert.False(s.TrayDelivered);
            }
            Assert.AreEqual(!sameEnd,s.TrayDropped);
        }

        [TestCase(0)] [TestCase(1)]
        public void FastCloseRequiresSupportAndWithdrawalAfterLoss(int hand)
        {
            var p=hand==0?s.Cup:s.Jug;
            void Close(float clearance)
            {
                Input(hand,p.Initial,p.InitialRotation,p.Size.z*.5f+clearance);
                Sim();
            }
            Close(.025f);
            Close(-.003f);
            Assert.False(p.Held,"A single 28 mm approach cannot grant ownership");
            for(int k=0;k<4;k++) Close(-.003f);
            Assert.True(p.Held);
            desk.Sample(hand,false,tips,pads,Pose.identity,step*Dt);
            Sim();
            Assert.False(p.Held);
            for(int k=0;k<5;k++)
            {
                Close(-.003f);
                Assert.False(p.Held,"Recovery inside the wall is not a new grasp");
            }
            Close(.025f);
            for(int k=0;k<5;k++) Close(-.003f);
            Assert.True(p.Held,"Clean withdrawal permits a new contact");
        }

        [TestCase(0)]
        [TestCase(1)]
        public void RapidTipAcrossCupCannotRebind(int hand)
        {
            for(int i=0;i<8;i++) Move(s.Cup,s.Jug,s.Jug.Initial);
            var prop=hand==0?s.Cup:s.Jug;
            for(int i=0;i<4;i++)
            {
                Input(hand,prop.Initial,Quaternion.Euler(0,180,0),prop.Size.z*.5f-.004f);
                Sim();
                Assert.False(prop.Held);
                Assert.Zero(prop.SupportMask);
            }
        }

        [Test] public void InteriorProbeHasExitNormalWithoutFillingTheCap()
        {
            desk.Select(3);
            foreach(var c in desk.Objects)
            {
                var item=c.item;
                bool pen=item==s.Pen;
                var p=item.Position+Vector3.forward*(pen?.005f:.0077f);
                float d=c.Gap(p,0,out var n);
                Assert.Less(d,0,item.Name);
                Assert.Greater(Vector3.Dot(n,Vector3.forward),.99f);
                Assert.Greater(c.Gap(p+n*(.001f-d),0,out _),0);
                if(!pen) Assert.Greater(c.Gap(item.Position,0,out _),.006f);
                Assert.False(item.Held);
            }
            desk.Select(4);
            var tray=desk.Objects[0];
            var grip=s.Tray.Position+new Vector3(-.115f,.021f,.004f);
            Assert.That(tray.Gap(grip,0,out var normal),Is.EqualTo(-.002f).Within(.0001f));
            Assert.Greater(normal.z,.99f);
        }

        [Test] public void BladeIsNotAHandle()
        {
            desk.Select(1);
            for(int i=0;i<20;i++)
            {
                Input(0,s.Potato.Initial,Quaternion.identity,s.Potato.Size.z*.5f-(i==0?-.018f:.004f));
                Input(1,s.Knife.Initial-Vector3.right*.035f,Quaternion.identity,i==0?.02f:.0008f);
                Sim();
                if(i>4) Assert.True(s.Potato.Held);
                Assert.False(s.Knife.Held);
                Assert.Zero(s.SliceThicknessesM.Count);
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void OcclusionCannotGrantOrRestoreWithoutWithdrawal(int mode)
        {
            desk.Select(mode);
            var prop=new[]{s.Jug,s.Knife,s.Lid,s.Pen}[mode];
            var at=prop.Initial+(mode==1?Vector3.right*.045f:Vector3.zero);
            float edge=mode==1?.014f:prop.Size.z*.5f;
            for(int i=0;i<19;i++)
            {
                if(i==7 || i==8) desk.Sample(1,false,tips,pads,Pose.identity,step*Dt);
                else Input(1,at,Quaternion.identity,edge+(i==0 || i==13?.018f:mode==3?-.0004f:-.003f));
                Sim();
                if(i==6 || i==18) Assert.True(prop.Held,"no verified grip at step "+i);
                if(i>=7 && i<14)
                {
                    Assert.False(prop.Held);
                    Assert.Zero(prop.SupportMask);
                }
                Assert.False(s.PourSuccess || s.CapSeated || s.LidLiftedOff);
                Assert.Zero(s.SliceThicknessesM.Count);
            }
        }

        [TestCase(.020f, 1), TestCase(.025f, 1)]
        [TestCase(.020f, 3), TestCase(.025f, 3)]
        [TestCase(.020f, 4), TestCase(.025f, 4)]
        public void StationaryGripAfterLift(float dt,int mode)
        {
            float saved=Time.fixedDeltaTime;
            try
            {
                Time.fixedDeltaTime=dt;
                desk.Select(mode);
                bool tray=mode==4;
                var prop=tray?s.Tray:mode==3?s.Pen:s.Knife;
                float peak=0;
                for(int i=0;i<140;i++)
                {
                    float height=.112f*Mathf.Clamp01((i-10)*dt/1.3f);
                    if(tray)
                    {
                        for(int h=0;h<2;h++)
                            Input(h,prop.Initial+new Vector3(h==0?-.115f:.115f,.021f+height,0),
                                  Quaternion.identity,.0058f,at:i*dt);
                    }
                    else if(mode==3)
                    {
                        Input(0,s.Cap.Initial-Vector3.up*.009f,Quaternion.identity,.0076f,
                            otherTips:Vector3.left*.08f,at:i*dt);
                        Input(1,prop.Initial+Vector3.up*height,Quaternion.identity,.0056f,at:i*dt);
                    }
                    else
                    {
                        float pressure=i==0?-.018f:.004f;
                        Input(0,s.Potato.Initial,s.Potato.InitialRotation,s.Potato.Size.z*.5f-pressure,at:i*dt);
                        Input(1,prop.Initial+Vector3.right*.045f+Vector3.up*height,prop.InitialRotation,.014f-pressure,at:i*dt);
                    }
                    desk.Step(i,true,i*dt);
                    Physics.Simulate(dt);
                    if(i>=5) Assert.True((tray?s.TrayCarriedByBothHands:prop.Held) && prop.Body.useGravity,"lost grip at step "+i);
                    if(i>=100) peak=Mathf.Max(peak,prop.Body.velocity.magnitude);
                }
                Assert.Greater(prop.Position.y-prop.Initial.y,.09f);
                Debug.Log($"Settled {prop.Id} peak at {dt:F3} s = {peak*1000:F3} mm/s");
                Assert.Less(peak,.005f,"Stationary wrist should not pump energy into the handle");
            }
            finally { Time.fixedDeltaTime=saved; }
        }

        // The pads intentionally squeeze 4 mm. Measure additional one-sided
        // depth during steady cross-handle motion and at the first stop.
        [TestCase(.0017f, false), TestCase(.003f, true)]
        public void KnifeAcrossGripAndStop(float stride,bool reverse)
        {
            desk.Select(1);
            var grip=s.Knife.Initial+Vector3.right*.045f;
            for(int i=0;i<12;i++) Move(s.Potato,s.Knife,grip);
            for(int i=1;i<=60;i++) Move(s.Potato,s.Knife,grip+Vector3.up*(i*.0015f));
            var handle=desk.Objects[1];
            Assert.AreSame(s.Knife,handle.item);
            float cruise=0,stop=0,peak=0,rawCruise=0,rawStop=0;
            for(int i=0;i<48;i++)
            {
                int count=i<20?i+1:reverse?Mathf.Max(0,39-i):20;
                Move(s.Potato,s.Knife,grip+Vector3.up*.09f+Vector3.forward*(stride*count));
                // clearance is the incoming observation before Physics.Simulate.
                // Re-query the very same probes against the solved body.
                float incoming=-handle.clearance[1]*1000;
                float depth=-handle.SolvedKnifeGapMm();
                peak=Mathf.Max(peak,incoming);
                if(i>=4 && i<20 || reverse && i>=24 && i<40)
                {
                    rawCruise=Mathf.Max(rawCruise,incoming);
                    cruise=Mathf.Max(cruise,depth);
                }
                if(i>=(reverse?40:20))
                {
                    rawStop=Mathf.Max(rawStop,incoming);
                    stop=Mathf.Max(stop,depth);
                }
                Assert.LessOrEqual(depth,4.5f,"post-solve, including the reversal tick");
            }
            Debug.Log($"Handle {stride*1000:F1} mm/tick reverse={reverse} peak={peak:F3} incomingCruise={rawCruise:F3} incomingStop={rawStop:F3} cruise={cruise:F3} stop={stop:F3}");
            Assert.Zero(s.SliceThicknessesM.Count);
            Assert.Less(peak,8f,"incoming 8 mm pad centre inside handle");
            Assert.LessOrEqual(cruise,4.5f);
            Assert.LessOrEqual(stop,4.5f);
        }

        [Test] public void ThreeSeparateBladeStrokes()
        {
            desk.Select(1);
            Assert.AreEqual(3,desk.Objects.Count);
            Assert.IsNull(s.Potato.Root.GetComponent<FixedJoint>());
            Assert.That(s.Knife.Collider.bounds.size.z,Is.EqualTo(.002f).Within(.0001f));
            var grip=s.Knife.Initial+Vector3.right*.045f;
            var high=grip+Vector3.up*.112f;
            var centre=s.Potato.Initial+new Vector3(.08f,.0865f,0);
            void Tick(Vector3 p) => Move(s.Potato,s.Knife,p);
            for(int i=0;i<10;i++) Tick(grip);
            for(int i=1;i<=65;i++) Tick(Vector3.Lerp(grip,high,i/65f));
            for(int i=1;i<=75;i++) Tick(Vector3.Lerp(high,centre,i/75f));
            for(int n=1;n<=3;n++)
            {
                for(int i=1;i<=43;i++) Tick(centre-Vector3.up*(i*.001f));
                for(int i=0;i<8;i++) Tick(centre-Vector3.up*.043f);
                Debug.Log("blade "+s.StatusLine);
                Assert.AreEqual(n,s.SliceThicknessesM.Count,$"{s.StatusLine} blade={s.Knife.Position:F4} potato={s.Potato.Position:F4}");
                for(int i=42;i>=0;i--) Tick(centre-Vector3.up*(i*.001f));
            }
        }
        [TestCase(3)]
        [TestCase(4)]
        public void PassiveContactFollowsTrackingWithoutGrant(int mode)
        {
            desk.Select(mode);
            var point=table.transform.position+Vector3.up*.30f;
            Input(1,point,Quaternion.identity,.04f);
            Sim();
            var palm=GameObject.Find("Tracked palm 1");
            var segment=GameObject.Find("Tracked digit 1/3");
            Assert.True(palm && segment);
            Assert.True(palm.GetComponent<BoxCollider>().enabled);
            Assert.True(segment.GetComponent<CapsuleCollider>().enabled);
            foreach(var item in s.ActiveProps) Assert.False(item.Held);
            desk.Sample(1,false,tips,pads,Pose.identity,step*Dt);
            Sim();
            Assert.False(palm.activeSelf || segment.activeSelf);
        }

        [Test] public void TiltedCarryFailsEvenAfterLevelling()
        {
            desk.Select(4);
            float maxTilt=0;
            for(int i=0;i<355;i++)
            {
                float tilt=Mathf.Clamp(Mathf.Min(i-140,340-i)*.32f,0,32);
                var q=Quaternion.AngleAxis(tilt,Vector3.forward);
                var centre=s.Tray.Initial+Vector3.up*(.021f+Mathf.Clamp(i-10,0,120)*.0008f);
                for(int h=0;h<2;h++)
                    Input(h,centre+q*Vector3.right*(h==0?-.115f:.115f),q,.0058f);
                Sim();
                if(i==135) Assert.True(s.TrayCarriedByBothHands && s.Tray.Position.y>s.Tray.Initial.y+.07f);
                maxTilt=Mathf.Max(maxTilt,Vector3.Angle(s.Tray.Rotation*Vector3.up,Vector3.up));
                Assert.False(s.TrayDelivered);
            }
            Assert.Greater(maxTilt,BilateralTaskSuite.TraySpillTiltDeg);
            Assert.True(s.TrayTiltedSpill);
        }

        [Test] public void LockedLidCannotBeLiftedOff()
        {
            desk.Select(2);
            for(int i=0;i<80;i++)
            {
                Input(0,s.Jar.Initial,Quaternion.identity,.04f);
                Input(1,s.Lid.Initial+Vector3.up*Mathf.Max(0,i-10)*.0008f,Quaternion.identity,.021f);
                Sim();
                if(i==9) Assert.True(s.Lid.Held && s.Jar.Held);
                Assert.True(s.Threaded);
                Assert.False(s.Unlocked || s.LidLiftedOff);
                Assert.Less(s.RiseMm,40);
            }
        }

        [Test] public void LidRequiresTurnRegripsAndSeparateLift()
        {
            desk.Select(2);
            Assert.AreEqual(2,desk.Objects.Count);
            Assert.IsNull(s.Jar.Root.GetComponent<FixedJoint>());
            var p=s.Lid.Initial;
            void Tick(float yaw,float lift=0) => Move(s.Jar,s.Lid,p+Vector3.up*lift,Quaternion.Euler(0,yaw,0));
            for(int i=0;i<10;i++) Tick(0);
            for(int i=1;i<=25;i++) Tick(i);
            Assert.False(s.Unlocked || s.LidLiftedOff);
            Assert.That(s.LidTurnProgress,Is.LessThan(.01f),"clockwise cannot earn turns");
            for(int n=0;n<15 && !s.Unlocked;n++)
            {
                for(int i=1;i<=90 && !s.Unlocked;i++) Tick(-i);
                if(s.Unlocked) break;
                for(int i=0;i<8;i++)
                {
                    Input(0,s.Jar.Initial,Quaternion.identity,.04f);
                    Input(1,p,Quaternion.identity,i<5?.06f:.021f);
                    Sim();
                    if(i==3) Assert.False(s.Lid.Held);
                }
            }
            Assert.True(s.Unlocked && !s.LidLiftedOff,s.StatusLine);
            for(int i=1;i<=60;i++) Tick(-90,i*.001f);
            Assert.True(s.LidLiftedOff,s.StatusLine);
            Debug.Log("cap "+s.StatusLine);
        }
        [TestCase(1)]
        [TestCase(2)]
        public void ToolAloneCannotEarnProgress(int mode)
        {
            desk.Select(mode);
            var p=mode==1?s.Knife.Initial+Vector3.right*.045f:s.Lid.Initial;
            var from=p;
            for(int i=0;i<190;i++)
            {
                if(mode==1)
                {
                    var high=s.Potato.Initial+new Vector3(.08f,.0865f,0);
                    p=i<65?from+Vector3.up*Mathf.Max(0,i-5)*(.112f/60):
                        i<140?Vector3.Lerp(from+Vector3.up*.112f,high,(i-65)/75f):
                        high-Vector3.up*(Mathf.Min(i-140,43)*.001f);
                }
                var q=mode==1?Quaternion.identity:Quaternion.Euler(0,-Mathf.Max(0,i-5),0);
                Input(1,p,q,(mode==1?.014f:.025f)+(i==0?.018f:-.004f));
                Sim();
                if(i>5) Assert.True((mode==1?s.Knife:s.Lid).Held);
            }
            Assert.Zero(s.SliceThicknessesM.Count);
            Assert.Zero(s.LidTurnProgress);
            Assert.False(s.LidLiftedOff);
        }

        [Test] public void LoadedThumbCanRollOntoItsShaftButNeverThroughTheAxis()
        {
            var p=s.Jug.Initial;
            void Frame(float thumb)
            {
                tips[0]=p+Vector3.forward*thumb;
                tips[1]=p-Vector3.forward*(step==0?.075f:.049f);
                for(int d=2;d<5;d++) tips[d]=p+Vector3.up*.16f;
                for(int d=0;d<5;d++)
                    for(int j=0;j<3;j++)
                        chain[d*3+j]=tips[d]+Vector3.forward*((d==0?1:-1)*(j+1)*.020f);
                desk.Sample(1,true,tips,pads,new Pose(p,Quaternion.identity),step*Dt,chain);
                Sim();
            }
            Frame(.075f); Frame(.049f); Frame(.049f);
            Assert.True(s.Jug.Held);
            Frame(.022f);
            Assert.True(s.Jug.Held && s.Jug.SupportMask==3);
            Frame(-.010f);
            Assert.False(s.Jug.Held);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SidewaysCupMeetsVerticalPalmOnlyWhileTracked(bool tracked)
        {
            var cup=s.Cup;
            // Start on the side, rolling across the table towards the edge of the hand.
            var start=cup.Initial+Vector3.down*.0125f;
            cup.Body.rotation=Quaternion.Euler(90,0,0);
            cup.Body.position=start;
            cup.Body.velocity=Vector3.right*.65f;
            cup.Body.angularVelocity=Vector3.back*7;
            var wall=start+Vector3.right*.135f;
            for(int i=0;i<34;i++)
            {
                for(int j=0;j<5;j++) tips[j]=wall+Vector3.up*.15f;
                for(int j=0;j<15;j++) chain[j]=tips[j/3]+Vector3.up*(j%3+1)*.018f;
                desk.Sample(0,tracked || i==0,tips,pads,new Pose(wall,Quaternion.Euler(0,0,90)),step*Dt,chain);
                Sim();
                Assert.False(cup.Held || s.PourSuccess);
                if(tracked) Assert.Less(cup.Position.x,wall.x-.043f,"cup passed through palm at "+i);
            }
            Assert.Greater(cup.Position.x-start.x,tracked?.055f:.145f);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RollingPotatoMeetsSingleIndexWithoutOwnership(bool tracked)
        {
            desk.Select(1);
            var potato=s.Potato;
            potato.Body.velocity=Vector3.left*.48f;
            potato.Body.angularVelocity=Vector3.forward*7;
            var finger=potato.Initial+Vector3.left*.075f;
            float farthest=0;
            for(int i=0;i<24;i++)
            {
                for(int f=0;f<5;f++)
                {
                    tips[f]=f==1?finger-Vector3.forward*.026f:finger+Vector3.up*.14f;
                    for(int k=0;k<3;k++) chain[f*3+k]=tips[f]+Vector3.forward*(k+1)*.018f;
                }
                desk.Sample(1,tracked,tips,pads,new Pose(finger+Vector3.forward*.13f,Quaternion.identity),step*Dt,chain);
                Sim();
                farthest=Mathf.Max(farthest,potato.Initial.x-potato.Position.x);
                Assert.False(potato.Held || s.Knife.Held);
                Assert.Zero(s.SliceThicknessesM.Count);
            }
            if(tracked) Assert.That(farthest,Is.InRange(.025f,.038f));
            else Assert.Greater(farthest,.08f);
        }

        [Test] public void SubstituteDigitMustDebounceBeforePouring()
        {
            var p=s.Jug.Initial;
            void Grip(float pressure,int digit)
            {
                Input(1,p,Quaternion.identity,.045f-pressure,digit);
                Sim();
            }
            Grip(-.02f,1);
            Grip(.002f,1);Grip(.002f,1);
            Assert.True(s.Jug.Held && s.Jug.SupportMask==3);
            Grip(.002f,2);
            Assert.True(s.Jug.Held);
            Assert.Zero(s.Jug.SupportMask);
            Assert.False(s.Flowing);
            Grip(.002f,2);
            Assert.True(s.Jug.Held && s.Jug.SupportMask==5);
            Grip(-.03f,2);
            Assert.False(s.Jug.Held);
        }

        [Test] public void JugDroppedObliquelyCannotInterlockWithCup()
        {
            // Initial geometry in metres from an oblique just-released jug. Once
            // released neither body is constrained or moved by the test.
            var cup=s.Cup;
            var jug=s.Jug;
            cup.Body.rotation=Quaternion.Euler(-5,20,0);
            jug.Body.position=cup.Initial+new Vector3(.030f,.114f,.035f);
            jug.Body.rotation=Quaternion.Euler(-14,-14,14);
            jug.Body.velocity=Vector3.down*.45f;
            Physics.SyncTransforms();
            float worst=0;
            bool collided=false;
            for(int i=0;i<36;i++)
            {
                Sim();
                collided|=cup.Body.velocity.sqrMagnitude>.0025f;
                foreach(var a in cup.Profile.colliders)
                foreach(var b in jug.Profile.colliders)
                {
                    if(!a.bounds.Intersects(b.bounds)) continue;
                    if(Physics.ComputePenetration(a,a.transform.position,a.transform.rotation,
                        b,b.transform.position,b.transform.rotation,out _,out float depth))
                        worst=Mathf.Max(worst,depth);
                }
                Assert.False(cup.Held || jug.Held || s.PourSuccess);
            }
            Assert.True(collided,"the falling jug must transfer momentum to the cup");
            Assert.Less(worst,.002f,"penetration approaching the 3 mm wall thickness");
        }

        [Test] public void RollWithoutOppositionCannotAcquireOrHoldIndefinitely()
        {
            var p=s.Jug.Initial;
            void Tick(float angle,float radius)
            {
                for(int f=0;f<5;f++)
                {
                    var axis=Quaternion.Euler(0,f==0?0:angle,0)*Vector3.forward;
                    tips[f]=p+(f<2?axis*radius:Vector3.up*.18f);
                    for(int k=0;k<3;k++) chain[f*3+k]=tips[f]+axis*((k+1)*.016f);
                }
                desk.Sample(1,true,tips,pads,new Pose(p,Quaternion.identity),step*Dt,chain);
                Sim();
            }
            Tick(109,.08f); Tick(109,.049f); Tick(109,.049f);
            Assert.False(s.Jug.Held);
            Tick(126,.049f); Tick(126,.049f);
            Assert.True(s.Jug.Held);
            Tick(109,.049f);
            Assert.True(s.Jug.Held);
            Assert.Zero(s.Jug.SupportMask);
            Assert.False(s.Flowing);
            for(int i=0;i<4;i++) Tick(109,.049f);
            Assert.False(s.Jug.Held);
        }

        [Test] public void UpturnedHandsCatchWithoutOwningAndWithdrawalDrops()
        {
            var centre=s.Jug.Initial;
            var shelf=centre+Vector3.down*.14f;
            for(int i=0;i<96;i++)
            {
                // Move the desk out from under a free body, leaving only measured palm support.
                if(i==0) { table.transform.position=Vector3.left*2; Physics.SyncTransforms(); }
                for(int h=0;h<2;h++)
                    Input(h,shelf+Vector3.up*.028f+Vector3.right*((h==0?-1:1)*(i<70?.04f:.2f)),Quaternion.Euler(0,0,180),.14f);
                Sim();
                Assert.False(s.Jug.Held || s.PourSuccess);
                if(i==3) Assert.That(GameObject.Find("Tracked palm 0").transform.position.y,Is.EqualTo(shelf.y).Within(.001f));
                if(i==60) Assert.That(s.Jug.Position.y,Is.InRange(shelf.y+.03f,shelf.y+.07f));
            }
            Assert.Less(s.Jug.Position.y,shelf.y-.1f);
        }
    }
}
