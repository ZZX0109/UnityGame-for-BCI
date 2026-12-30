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
        // A pair can share the timestamp, dynamic update and revision.
        // Windows are unions of observed rows, never a sort by clock alone.
        [TestCase(208, false, false)]
        [TestCase(320, true, false)]
        [TestCase(2560, true, true)]
        public void CaptureKeepsFirstAndLastCauseOnce(int end, bool second, bool sustained)
        {
            string prefix=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            string file=prefix+"-0001.jsonl";
            var trace=new DailyInteraction.Trace(prefix);
            try
            {
                for (int i=0;i<=end;i++)
                {
                    double now=i/128d;
                    for (int side=0;side<2;side++)
                    {
                        bool initial=i==128 && side==0;
                        bool other=second && side==1 && (sustained?i>=224 && i<=end-64:i==224);
                        trace.Add(new DailyInteraction.Snapshot {now=now,dyn=i,side=side,
                            phase="sample",revision=i,signal=initial?"Partial":other?"SupportWeak":null});
                    }
                    trace.Poll(now,null,true);
                }
                Assert.False(System.IO.File.Exists(file),"Writing during a hold");
                trace.Write(end/128d,null,"stop");
                int previous=-1,count=0,first=0,last=0,missing=0;
                foreach(var line in System.IO.File.ReadLines(file))
                {
                    var row=JsonUtility.FromJson<DailyInteraction.Snapshot>(line);
                    int serial=(int)row.dyn*2+row.side;
                    if(count==0)Assert.AreEqual(128,serial,"First cause pre-roll lost");
                    Assert.AreEqual(serial+1,row.captureSequence);
                    Assert.AreEqual(sustained?2*(end-64+1)-4096:0,row.omittedRows);
                    if(previous>=0)
                    {
                        Assert.Greater(serial,previous,"Repeated or reordered capture");
                        if(serial>previous+1)
                        {
                            Assert.True(sustained && previous>=192*2+1 && serial<=(end-128)*2);
                            missing+=serial-previous-1;
                        }
                    }
                    if(row.signal=="Partial")first++;
                    if(row.signal=="SupportWeak" && row.dyn==(sustained?end-64:224))last++;
                    previous=serial;
                    count++;
                }
                Assert.AreEqual(1,first);
                Assert.AreEqual(second?1:0,last);
                Assert.AreEqual(end*2+1,previous);
                Assert.AreEqual(2*(end-64+1),count+missing);
                if(sustained)Assert.Greater(missing,0);
                else Assert.Zero(missing);
            }
            finally { if(System.IO.File.Exists(file))System.IO.File.Delete(file); }
        }

        [Test]
        public void WindowRetainsDistinctPhasesAndSubsequentPreRoll()
        {
            string prefix=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            var trace=new DailyInteraction.Trace(prefix);
            try
            {
                for(int i=0;i<=12;i++)
                {
                    double now=i/8d;
                    foreach(var phase in new[]{"physics","sample"})
                        trace.Add(new DailyInteraction.Snapshot {now=now,dyn=i,phase=phase,
                            signal=phase=="sample" && (i==4 || i==8)?"Bound":null});
                    // Flush before the next signal at the same clock value.
                    if(i==7)trace.Poll(1,null,false);
                    if(i==12)trace.Poll(now,null,false);
                }
                foreach(string tag in new[]{"0001","0002"})
                {
                    var rows=System.IO.File.ReadAllLines(prefix+"-"+tag+".jsonl");
                    Assert.AreEqual(tag=="0001"?16:18,rows.Length);
                    var a=JsonUtility.FromJson<DailyInteraction.Snapshot>(rows[0]);
                    var b=JsonUtility.FromJson<DailyInteraction.Snapshot>(rows[1]);
                    Assert.AreEqual(tag=="0001"?0:4,a.dyn);
                    Assert.AreEqual(a.dyn,b.dyn);
                    Assert.AreEqual("physics",a.phase);
                    Assert.AreEqual("sample",b.phase);
                }
            }
            finally
            {
                foreach(string tag in new[]{"0001","0002"})
                {
                    var file=prefix+"-"+tag+".jsonl";
                    if(System.IO.File.Exists(file))System.IO.File.Delete(file);
                }
            }
        }

        [TestCase(1,0,2,1,"左手杯子已脱手 · 目标偏差过大")]
        [TestCase(2,1,1,0,"右手奶壶已脱手 · 目标偏差过大")]
        public void OtherHandReleasePreservesCauseAndDeadline(int id,int side,int other,int peer,string expected)
        {
            var loss=new VesselLossNotice();
            Assert.IsNull(loss.Read(0));
            loss.Set(id,side,"SlipExceeded",null,5);
            loss.ClearFor(other,peer);
            Assert.AreEqual(expected,loss.Read(6.49));
            Assert.IsNull(loss.Read(6.5));
            loss.Set(id,side,null,"腕部失追",7);
            loss.ClearFor(id,peer);
            Assert.IsNull(loss.Read(7));
            loss.Set(id,side,"RecoveryTimeout",null,8);
            StringAssert.EndsWith("支撑超时",loss.Read(8));
            loss.ClearFor(other,side);
            Assert.IsNull(loss.Read(8));
        }

        [TestCase(true,true,true)]
        [TestCase(true,false,false)]
        [TestCase(false,true,false)]
        public void AssessmentDisplayCannotEnableHoldOrReleaseAids(bool guard,bool requested,bool expected)
        {
            var root=new GameObject("Displayed vessel fit");
            try
            {
                var w=new DailyWorld(root.transform);
                w.Table=w.Part(root.transform,PrimitiveType.Cube,"Work surface",Vector3.down*.022f,
                    new Vector3(.86f,.044f,.52f),Color.gray).GetComponent<Collider>();
                new PourTask().Build(w);
                w.BindPhysics(guard,true,0,true,requested,allowAssessmentDisplay:true);
                Assert.AreEqual(expected,w.ProtectPalm);
                Assert.AreEqual(expected?18:0,w.Surfaces.VesselTipMask);
                Assert.False(w.FirmVessels || w.PreserveReleasePose);
                var point=w.Bodies[1].position+new Vector3(0,.095f,.059f);
                Assert.AreEqual(expected?.0041f:0,w.Surfaces.Push(point,.013f,point,true).z,.00001f);
                Assert.AreEqual(Vector3.zero,w.Surfaces.Push(point,.013f,point));
            }
            finally {UnityEngine.Object.DestroyImmediate(root);}
        }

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

        [TestCase(false,false,50,true,true,false,false)]
        [TestCase(false,true,50,true,true,false,false)]
        [TestCase(true,true,0,true,true,false,false)]
        [TestCase(true,true,49,true,true,false,false)]
        [TestCase(true,false,50,true,true,false,false)]
        [TestCase(true,true,30,true,false,true,false)]
        [TestCase(true,true,50,false,true,false,true)]
        [TestCase(true,true,65,true,true,true,true)]
        [TestCase(true,true,50,false,false,false,false)]
        public void VesselReleaseAndPalmAreSeparatePracticeOptions(bool pour,bool guarded,int window,
            bool release,bool palm,bool expectedRelease,bool expectedPalm)
        {
            var root=new GameObject("Independent release and display");
            try
            {
                var world=new DailyWorld(root.transform);
                if(pour)
                {
                    world.Table=world.Part(root.transform,PrimitiveType.Cube,"Work surface",Vector3.down*.022f,
                        new Vector3(.86f,.044f,.52f),new Color(.28f,.35f,.40f)).GetComponent<Collider>();
                    new PourTask().Build(world);
                }
                else new BottleCapTask().Build(world);
                world.BindPhysics(guarded,false,window,release,palm);
                Assert.AreEqual(expectedRelease,world.PreserveReleasePose);
                Assert.AreEqual(expectedPalm,world.ProtectPalm);
                Assert.False(world.FirmVessels);
                foreach(int id in new[]{1,2})
                    Assert.AreEqual(expectedRelease,world.Bodies[id].GetComponent<Interaction.Grasp.Physics.PhysicalGraspBody>().PreserveReleasePose);
                if(!pour)return;
                var point=world.Bodies[1].position+new Vector3(0,.095f,.059f);
                var regular=world.Surfaces.Push(point,.013f,point);
                var padded=world.Surfaces.Push(point,.013f,point,true);
                Assert.AreEqual(Vector3.zero,regular);
                Assert.AreEqual(expectedPalm ? .0041f : 0f,padded.z,.00001f);
                Assert.AreEqual(expectedPalm ? 18 : 0,world.Surfaces.VesselTipMask);
                // Centre 5 mm outside the 45 mm wall. The fingertip probe
                // must still move outward, never relax table or raw contact.
                point=world.Bodies[1].position+new Vector3(0,.095f,.050f);
                for(int i=0;i<5;i++)
                {
                    var push=world.Surfaces.Push(point,.008f,point,false,i);
                    bool edge=expectedPalm && (i==1||i==4);
                    Assert.AreEqual(.008f*(edge?62f/77f:1f)-.005f,push.z,1e-5f);
                    Assert.Greater(push.z,0f);
                    Assert.AreEqual(.003f,world.Surfaces.Push(point,.008f,point).z,1e-5f);
                }
                // EditMode has not advanced physics since the primitive was scaled.
                // Verify the same 5 mm probe height against the synchronized desk.
                Physics.SyncTransforms();
                Assert.AreEqual(0f,world.Table.bounds.max.y,1e-5f);
                point=new Vector3(world.Table.bounds.center.x,world.Table.bounds.max.y+.005f,world.Table.bounds.center.z);
                Assert.AreEqual(.003f,world.Surfaces.Push(point,.008f,point,false,1).y,1e-5f);
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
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
                Assert.AreEqual(missing==XRHandJointID.LittleTip?"小指缺失":
                    missing==XRHandJointID.ThumbTip?"拇指缺失":
                    missing==XRHandJointID.Wrist?"腕部失追":"整手失追",source.TrackingIssue(0));
                Assert.IsNull(source.TrackingIssue(1));
                Assert.AreEqual(before,source.GetSourceEpoch(SeatedHandSide.Left));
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
